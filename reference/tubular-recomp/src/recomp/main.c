/*
 * main.c - headless frontend for the recompiled game.
 *
 *   recomp <image> <layout> [--install DIR] [--frames N] [--dump DIR --every N]
 *
 * It runs the program until it exits (or until --frames frames have been produced)
 * and can write the VGA screen as PPM files, which is what the reference tests use.
 */
#include "cpu16.h"
#include "state.h"
#include "settings.h"
#include "music.h"
#include "pack.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/stat.h>

/* Render one .ZMP through the game's own player code.  The song is placed in a
 * spare guest segment and FUN_0000_00ae / FUN_0000_f860 / FUN_0000_0471 are called
 * exactly the way the level loader does, so the register stream (and therefore the
 * sound) is the original rather than a re-implementation. */
static int render_song(const char *path, const char *wav_path, int loops, int mute)
{
    FILE *f = fopen(path, "rb");
    if (!f) { fprintf(stderr, "render: cannot open %s\n", path); return -1; }
    fseek(f, 0, SEEK_END);
    long len = ftell(f);
    fseek(f, 0, SEEK_SET);
    if (len <= 0 || len > 0xff00 || len < 0x8b4) {
        fprintf(stderr, "render: %s is not a usable .ZMP (%ld bytes)\n", path, len);
        fclose(f);
        return -1;
    }
    const uint16_t seg = 0x3000;
    uint32_t base = (uint32_t)seg * 16u;
    if (base + (uint32_t)len >= MEM_SIZE) {
        fprintf(stderr, "render: song does not fit in guest memory\n");
        fclose(f);
        return -1;
    }
    if (fread(g_mem + base, 1, (size_t)len, f) != (size_t)len) {
        fprintf(stderr, "render: short read from %s\n", path);
        fclose(f);
        return -1;
    }
    fclose(f);

    int loop_tick = g_mem[base + 0x0d] | (g_mem[base + 0x0e] << 8);
    if (loop_tick <= 0) loop_tick = 1;

    /* FUN_0000_00ae(BL=mode, BH=minimum tracks per frame), then FUN_0000_f860(AX=
     * number of tracks to mute, SI=level event table).  The level loader uses
     * BL=1, BH=2 and AX=1, which is why track 0 is silent in the game. */
    R16(0x100) = seg;
    R16(0x00c) = 0x0201;
    guest_call(0x00ae);

    /* fn_f860 starts the player through fn_0120, which overwrites the stream
     * pointers of the first AX tracks with 0xffff.  Save the file's pointers so
     * mute==0 can start the song with every track active, which is how START and
     * the menu songs are started. */
    uint8_t saved[11][8];
    for (int t = 0; t < 11; t++)
        memcpy(saved[t], g_mem + base + 0x1f6 + t * 0x1a + 0x0a, 8);

    R16(0x100) = seg;
    R16(0x000) = (uint16_t)(mute > 0 ? mute : 1);
    R16(0x018) = 0x6303;
    guest_call(0xf860);
    if (mute == 0) {
        for (int t = 0; t < 11; t++) {
            uint8_t *rec = g_mem + base + 0x1f6 + t * 0x1a;
            memcpy(rec + 0x02, saved[t], 8);
            memcpy(rec + 0x0a, saved[t], 8);
        }
    }

    int frames_per_tick = MEM16(((uint32_t)(g_cs + g_dgroup) * 16u) + 0x52c7);
    if (frames_per_tick <= 0) frames_per_tick = 5;
    long frames = (long)loop_tick * (long)frames_per_tick * (long)loops;
    printf("render: %s loop=%d ticks frames/tick=%d mute=%d frames=%ld\n",
           path, loop_tick, frames_per_tick, mute, frames);

    if (sound_init(wav_path) != 0) return -1;
    for (long i = 0; i < frames; i++) {
        R16(0x100) = seg;
        guest_call(0x0471);
        sound_advance(1.0 / 70.09);
    }
    sound_shutdown();
    return 0;
}


int main(int argc, char **argv)
{
    setvbuf(stdout, NULL, _IONBF, 0);
    if (argc < 3) {
        fprintf(stderr, "usage: %s <image> <layout> [--install DIR] [--music DIR] [--pack FILE] [--frames N] [--dump DIR] [--every N] [--dump-capture] [--press FRAME:SCAN] [--press-poll POLLS:SCAN] [--joy FRAME:X:Y[:BTN[:HOLD]]] [--joy2 FRAME:X:Y[:BTN[:HOLD]]] [--record FILE.wav] [--trace] [--parity] [--render-song FILE.ZMP --record OUT.wav [--render-loops N] [--render-mute N]]\n"
                        "       %s --diff-state A --diff-state B          compare two state fixtures\n"
                        "       %s <image> <layout> --call ADDR --state F [--state-out G] [--call-polls N]\n"
                        "       %s <image> <layout> --state-dir DIR [--frames N]          record every entry\n",
                argv[0], argv[0], argv[0], argv[0]);
        return 2;
    }
    const char *image = argv[1];
    const char *layout = argv[2];
    const char *install = "assets/install";
    const char *saves = "saves";
    const char *music = "assets/music";
    const char *dump_vram = NULL;
    const char *dump_mem = NULL;
    const char *record = NULL;
    const char *render_song_path = NULL;
    int render_loops = 1;
    int render_mute = 1;
    const char *state_in = NULL, *state_out = NULL, *state_dir = NULL;
    const char *diff_state[2] = { NULL, NULL };
    int diff_state_n = 0;
    int call_seen = 0;
    int parity = 0;
    uint32_t call_addr = 0;

    const char *pack_files[4] = { NULL, NULL, NULL, NULL };
    int pack_n = 0;
    for (int i = 3; i < argc; i++) {
        if (!strcmp(argv[i], "--install") && i + 1 < argc) install = argv[++i];
        else if (!strcmp(argv[i], "--saves") && i + 1 < argc) saves = argv[++i];
        else if (!strcmp(argv[i], "--music") && i + 1 < argc) music = argv[++i];
        else if (!strcmp(argv[i], "--pack") && i + 1 < argc && pack_n < 4) pack_files[pack_n++] = argv[++i];
        else if (!strcmp(argv[i], "--frames") && i + 1 < argc) g_max_frames = atoi(argv[++i]);
        else if (!strcmp(argv[i], "--dump") && i + 1 < argc) {
            snprintf(g_dump_dir, sizeof g_dump_dir, "%s", argv[++i]);
        }
        else if (!strcmp(argv[i], "--every") && i + 1 < argc) g_dump_every = atoi(argv[++i]);
        else if (!strcmp(argv[i], "--dump-from") && i + 1 < argc) g_dump_from = atoi(argv[++i]);
        else if (!strcmp(argv[i], "--dump-capture")) g_dump_capture = 1;
        else if (!strcmp(argv[i], "--cam-log")) vga_camera_log = 1;
        else if (!strcmp(argv[i], "--mem-hash")) g_mem_hash = 1;
        else if (!strcmp(argv[i], "--press") && i + 1 < argc) {
            char spec[64] = "";
            snprintf(spec, sizeof spec, "%s", argv[++i]);
            char *f = spec, *s = strchr(spec, ':');
            int hold = 0;
            if (s) {
                *s++ = 0;
                char *h = strchr(s, ':');
                if (h) { *h++ = 0; hold = (int)strtol(h, NULL, 10); }
                machine_schedule_press((int)strtol(f, NULL, 10),
                                       (int)strtol(s, NULL, 16), hold);
            }
        }
        else if (!strcmp(argv[i], "--press-poll") && i + 1 < argc) {
            char spec[64] = "";
            snprintf(spec, sizeof spec, "%s", argv[++i]);
            char *f = spec, *s = strchr(spec, ':');
            unsigned long hold = 0;
            if (s) {
                *s++ = 0;
                char *h = strchr(s, ':');
                if (h) { *h++ = 0; hold = strtoul(h, NULL, 10); }
                machine_schedule_press_poll(strtoull(f, NULL, 10),
                                            (int)strtol(s, NULL, 16), hold);
            }
        }
        else if (!strcmp(argv[i], "--mouse") && i + 1 < argc) {
            char spec[64] = "";
            snprintf(spec, sizeof spec, "%s", argv[++i]);
            int v[5] = { 0, 0, 0, 0, 0 };
            int n = 0;
            for (char *p = spec; *p && n < 5; ) {
                v[n++] = atoi(p);
                p = strchr(p, ':');
                if (!p) break;
                p++;
            }
            if (n >= 3) machine_schedule_mouse(v[0], v[1], v[2], n > 3 ? v[3] : 0, n > 4 ? v[4] : 0);
        }
        else if (!strcmp(argv[i], "--no-mouse")) g_no_mouse = 1;
        else if (!strcmp(argv[i], "--joy") && i + 1 < argc) {
            char spec[64] = "";
            snprintf(spec, sizeof spec, "%s", argv[++i]);
            int v[5] = { 0, 32768, 32768, 0, 0 };
            int n = 0;
            for (char *p = spec; *p && n < 5; ) {
                v[n++] = atoi(p);
                p = strchr(p, ':');
                if (!p) break;
                p++;
            }
            if (n >= 3) machine_schedule_joy(v[0], v[1], v[2], n > 3 ? v[3] : 0, n > 4 ? v[4] : 0);
        }
        else if (!strcmp(argv[i], "--joy2") && i + 1 < argc) {
            char spec[64] = "";
            snprintf(spec, sizeof spec, "%s", argv[++i]);
            int v[5] = { 0, 32768, 32768, 0, 0 };
            int n = 0;
            for (char *p = spec; *p && n < 5; ) {
                v[n++] = atoi(p);
                p = strchr(p, ':');
                if (!p) break;
                p++;
            }
            if (n >= 3) machine_schedule_joy2(v[0], v[1], v[2], n > 3 ? v[3] : 0, n > 4 ? v[4] : 0);
        }
        else if (!strcmp(argv[i], "--no-joy")) g_no_joy = 1;
        else if (!strcmp(argv[i], "--mark") && i + 1 < argc) machine_mark((uint32_t)strtoul(argv[++i], NULL, 16));
        else if (!strcmp(argv[i], "--quantum") && i + 1 < argc) g_time_quantum = atof(argv[++i]) * 1e-6;
        else if (!strcmp(argv[i], "--wall")) g_wall_clock = 1;
        else if (!strcmp(argv[i], "--trace")) g_trace = 1;
        else if (!strcmp(argv[i], "--no-sound")) g_no_opl = 1;
        else if (!strcmp(argv[i], "--watchdog")) g_watchdog = 1;
        else if (!strcmp(argv[i], "--watch-ds")) g_watch_ds = 1;
        else if (!strcmp(argv[i], "--parity")) parity = 1;
        else if (!strcmp(argv[i], "--log-calls") && i + 1 < argc) g_log_calls = atoi(argv[++i]);
        else if (!strcmp(argv[i], "--log-frame") && i + 1 < argc) g_log_frame = atoi(argv[++i]);
        else if (!strcmp(argv[i], "--dump-vram") && i + 1 < argc) dump_vram = argv[++i];
        else if (!strcmp(argv[i], "--dump-mem") && i + 1 < argc) dump_mem = argv[++i];
        else if (!strcmp(argv[i], "--record") && i + 1 < argc) record = argv[++i];
        else if (!strcmp(argv[i], "--render-song") && i + 1 < argc) render_song_path = argv[++i];
        else if (!strcmp(argv[i], "--render-loops") && i + 1 < argc) render_loops = atoi(argv[++i]);
        else if (!strcmp(argv[i], "--render-mute") && i + 1 < argc) render_mute = atoi(argv[++i]);
        /* per-function differential harness (docs/oracle.md) */
        else if (!strcmp(argv[i], "--call") && i + 1 < argc) {
            call_addr = (uint32_t)strtoul(argv[++i], NULL, 16);
            call_seen = 1;
        }
        else if (!strcmp(argv[i], "--state") && i + 1 < argc) state_in = argv[++i];
        else if (!strcmp(argv[i], "--state-out") && i + 1 < argc) state_out = argv[++i];
        else if (!strcmp(argv[i], "--state-dir") && i + 1 < argc) state_dir = argv[++i];
        else if (!strcmp(argv[i], "--state-dir")) state_dir = ".";
        else if (!strcmp(argv[i], "--call-polls") && i + 1 < argc)
            machine_set_replay_budget(strtoull(argv[++i], NULL, 0));
        else if (!strcmp(argv[i], "--diff-state") && i + 1 < argc && diff_state_n < 2)
            diff_state[diff_state_n++] = argv[++i];
    }
    if (diff_state_n == 2) {
        int d = state_diff(diff_state[0], diff_state[1]);
        printf("state diff: %s\n", d == 0 ? "identical" : d > 0 ? "DIFFERENT" : "error");
        return d > 0 ? 1 : d < 0 ? 2 : 0;
    }
    if (state_dir) {
        if (mkdir(state_dir)) { /* existing directory is fine */ }
        machine_record_state_dir(state_dir);
    }
    if (state_in) {
        machine_state_in(state_in);
        if (state_out) machine_state_out(state_out);
        if (call_seen) {
            machine_override_target(call_addr);
            printf("harness: replaying fn_%06x from %s\n", call_addr, state_in);
        }
    }
    else if (call_seen && state_out) machine_record_state_call(call_addr, state_out);

    if (g_dump_every && !g_dump_dir[0]) snprintf(g_dump_dir, sizeof g_dump_dir, "out");
    if (g_dump_dir[0]) mkdir(g_dump_dir);

    dos_set_install_root(install);
    dos_set_save_root(saves);
    music_set_root(music);
    for (int i = 0; i < pack_n; i++) pack_add(pack_files[i]);
    settings_init(argv[0]);
    /* A state comparison (--mem-hash, --state, --state-dir, --state-out) compares this
     * build with the oracle, i.e. with the original bytes.  That comparison is only
     * defined for the original configuration: the 16:9 playfield rewrites the guest's
     * own row geometry and the port's shield gives the guest points the original never
     * gets.  So the comparison modes pin those two port-only settings themselves -
     * whatever settings.ini says - and --parity does the same for any other run
     * (docs/oracle.md, "State parity needs the original configuration").
     *
     * --render-song is the exception: it renders a .ZMP through the guest's own player
     * and must record that player's OPL2 output, so it always plays Original too. */
    if (parity || g_mem_hash || state_in || state_dir || state_out || render_song_path)
        settings_set_parity(1);
    if (machine_boot(image, layout, 0x1000) != 0) {
        fprintf(stderr, "boot failed\n");
        return 1;
    }
    if (render_song_path) {
        if (!record) {
            fprintf(stderr, "--render-song needs --record FILE.wav\n");
            machine_shutdown();
            return 2;
        }
        int rc = render_song(render_song_path, record, render_loops, render_mute);
        machine_shutdown();
        return rc == 0 ? 0 : 1;
    }
    sound_init(record);
    machine_run();
    if (dump_vram) vga_dump_raw(dump_vram);
    if (dump_mem) {
        unsigned long a = 0, n = 0;
        char path[512] = "";
        if (sscanf(dump_mem, "%lx:%lx:%511s", &a, &n, path) == 3)
            machine_dump_mem((uint32_t)a, (int)n, path);
        else
            fprintf(stderr, "--dump-mem wants linear:length:path\n");
    }
    sound_shutdown();
    machine_shutdown();
    return 0;
}
