/*
 * vga.c - VGA emulation for the recompiled game.
 *
 * Tubular Worlds runs in mode 12h (640x480, 16 colours, planar): the CPU sees one
 * 64 KiB window at A000:0000 but there are four bit planes behind it, selected by
 * the sequencer map mask.  The blitter of the game uses the map mask, the bit mask
 * and write modes 0/2, so those are what this file implements.
 */
#include "cpu16.h"
#include "settings.h"
#include "state.h"
#include <stdio.h>
#include <string.h>
#include <stdlib.h>
#include <math.h>
#include <time.h>
#include <pthread.h>
#include <sys/stat.h>

static uint8_t plane[4][0x10000];
/* The graphics controller's four latches: a CPU read of video memory loads all four
 * from the four planes at that address, and the write modes feed them back (write mode
 * 1 copies them to the planes; modes 0/2/3 use them for the ALU and the bit mask).
 * The game's row copies (`MOVSB` under write mode 1, FUN_0000_1ca0) depend on this:
 * with the latches taken from the destination byte instead, such a copy writes the one
 * byte the read-map register selects into all four planes and the row shows up as a
 * 4x horizontal stretch of a single plane. */
static uint8_t gc_latch[4];

uint8_t seq_index, seq[8];
uint8_t gc_index, gc[16];
uint8_t crtc_index, crtc[64];
uint8_t attr_index, attr[32];
int     attr_flip;
uint8_t dac[256][3];
uint8_t dac_index;
int     dac_component;
uint8_t video_mode = 3;

/* The playfield's row geometry.  The generated playfield renderers use these globals
 * instead of the original 320/80 constants, and the renderer below uses them for the
 * mode X picture, so the guest and the display always agree.  320/80 in 4:3. */
int g_pf_w = 320, g_pf_row = 80, g_pf_rm1 = 79, g_pf_wm1 = 319,
    g_pf_wrap = 7680, g_pf_spawn = 328;

/* The status panel below the line-compare split is a fixed 320-pixel picture (one
 * plane row of 80 bytes) that the guest redraws row by row with the playfield's row
 * stride.  When the width changes, the rows already in video memory keep the old
 * pitch - the GET READY / GAME OVER cards take the panel of the last playfield frame
 * along - so they are moved to the new stride here.  Without it the panel is read
 * with the wrong pitch and falls apart into stripes. */
static void panel_restride(int old_row, int new_row)
{
    uint8_t band[32 * 80];
    int lc, rows, r, p;

    if (video_mode != 0x13 || old_row == new_row) return;
    lc = (crtc[0x18] & 0xff) | ((crtc[0x07] & 0x10) << 4) | ((crtc[0x09] & 0x40) << 3);
    if (!lc) return;
    rows = 200 - (lc + 1) / 2;                 /* picture rows below the split */
    if (rows <= 0 || rows > 32) return;        /* not the status panel layout */
    for (p = 0; p < 4; p++) {
        /* the band is staged first: at a growing stride a written row would otherwise
         * land on the source of a row that has not been read yet */
        for (r = 0; r < rows; r++)
            memcpy(band + r * 80, plane[p] + (size_t)r * old_row, 80);
        for (r = 0; r < rows; r++)
            memcpy(plane[p] + (size_t)r * new_row, band + r * 80, 80);
    }
}

void vga_playfield_set(int width)
{
    int old_row = g_pf_row;
    if (width != 432) width = 320;
    g_pf_w = width;
    g_pf_row = width / 4;
    g_pf_rm1 = g_pf_row - 1;
    g_pf_wm1 = width - 1;
    g_pf_wrap = 24 * width;
    g_pf_spawn = width + 8;
    panel_restride(old_row, g_pf_row);
    {   /* diagnostic: force the spawn horizon, to run the wide picture with the
         * original (320) object timeline when comparing against the oracle */
        const char *s = getenv("TUBULAR_WIDE_SPAWN");
        if (s && *s) g_pf_spawn = atoi(s);
    }
}

/* ------------------------------------------------------------ CRT timing --- */
/* The picture's time base comes out of the adapter's own registers, the way a real
 * VGA derives it:
 *
 *   dot clock  25.175 MHz (misc output 3CCh bits 2-3 = 00) or 28.322 MHz (= 01)
 *   scanline   (horizontal total 0x00 + 5) characters of 8 dots (9 with the clocking
 *              mode bit clear) - one horizontal period
 *   frame      (vertical total 0x06/0x07 + 2) scanlines
 *
 * Mode 13h/X programs 100 characters of 8 dots and 449 scanlines, i.e. 31.78 us per
 * scanline (31.47 kHz) and 70.09 Hz per frame.
 *
 * Port 3DAh bit 0 is the blanking output ("display enable"): one pulse per scanline,
 * held high for the whole vertical blanking interval.  The game *measures* it -
 * FUN_0000_0c38 times 398 pulses with the PIT, starting inside a vertical blanking
 * interval, and FUN_0000_0b24 feeds that count into the PIT as the tick divisor.
 * 398 pulses plus the blanking it started in are 13.8 ms, a little under one frame,
 * so the timer expires just before the next retrace; the tick handler waits for the
 * retrace (FUN_0000_091d) and re-arms the PIT after it, which is what locks the
 * game's tick to one per displayed frame (70.09 Hz).  The game advances everything
 * it shows from that tick.
 *
 * The first version of this file made one pulse 100 us wide so the calibration would
 * "come out stable" and ran a 60 Hz frame; together with a free-running tick rate
 * that made the game's own timer run at 23.9 Hz, i.e. the game moved at about a
 * third of its real speed. */
static double  crt_line = 1.0 / (25175000.0 / 800.0);  /* one scanline */
static double  crt_frame = 449.0 / (25175000.0 / 800.0);
static int     crt_vdisp_end = 400;         /* first blanked scanline */
static int     crt_vret_start = 412, crt_vret_end = 414;
static double  crt_hblk_from = 0.84, crt_hblk_to = 0.98;   /* blanking in a scanline */
static uint8_t misc_out = 0x63;             /* 3CCh: colour, 25 MHz, 400 lines */

/* Recompute the time base from the registers.  Called whenever the guest programs
 * the CRTC, the sequencer clocking mode or the misc output, so the beam follows what
 * the adapter was told to do. */
static void crt_update(void)
{
    int cw = (seq[1] & 0x01) ? 8 : 9;
    double dot = ((misc_out & 0x0c) == 0x04) ? 1.0 / 28322000.0 : 1.0 / 25175000.0;
    int hchars = crtc[0x00] + 5;
    int lines = (crtc[0x06] | ((crtc[0x07] & 0x01) << 8) | ((crtc[0x07] & 0x20) << 4)) + 2;
    int vdend, vrstart, vrend, hbstart, hbend, mask = 0x3f;
    double line;

    if (hchars < 20 || hchars > 0x200 || lines < 100) {
        /* nothing programmed yet (before the first mode set): mode 13h timing */
        hchars = 100; lines = 449; cw = 8;
        dot = 1.0 / 25175000.0;
    }
    line = (double)hchars * (double)cw * dot;

    vdend   = (crtc[0x12] | ((crtc[0x07] & 0x02) << 7) | ((crtc[0x07] & 0x40) << 3)) + 1;
    vrstart = crtc[0x10] | ((crtc[0x07] & 0x04) << 6) | ((crtc[0x07] & 0x80) << 2);
    vrend   = crtc[0x11] & 0x0f;
    if (vrend <= (vrstart & 0x0f)) vrend += 16;
    vrend += vrstart - (vrstart & 0x0f);
    hbstart = crtc[0x04];
    hbend   = (crtc[0x03] & 0x1f) | ((crtc[0x05] & 0x80) >> 2);
    if (hbend <= (hbstart & mask)) hbend += mask + 1;
    hbend += hbstart - (hbstart & mask);

    if (vdend <= 0 || vdend > lines) vdend = lines * 9 / 10;
    if (vrstart >= lines) vrstart = lines - 4;
    if (vrend >= lines) vrend = vrstart + 2;
    if (vrend <= vrstart) vrend = vrstart + 1;

    crt_line = line;
    crt_frame = line * (double)lines;
    crt_vdisp_end = vdend;
    crt_vret_start = vrstart;
    crt_vret_end = vrend;
    crt_hblk_from = (double)hbstart / (double)hchars;
    crt_hblk_to = (double)hbend / (double)hchars;
}

/* seconds per displayed frame (the frontend's frame counter and --frames use it) */
double vga_frame_period(void) { return crt_frame; }

double vga_frame_phase(void)
{
    double p = fmod(g_vtime / crt_frame, 1.0);
    return p < 0.0 ? p + 1.0 : p;
}

/* --------------------------------------------------------- frame latching --- */
/* A real CRT scans the frame out of the adapter while the CPU keeps drawing, so
 * the picture is the adapter state the beam found when it passed.  The display
 * path therefore renders a snapshot taken at the start of vertical retrace, when
 * the beam has seen the whole frame: the guest is free to keep drawing, flip pages
 * and reprogram the CRTC (and the windowed frontend renders on its own thread)
 * without the picture ever mixing two frames. */
static uint8_t shown_plane[4][0x10000];
static uint8_t shown_dac[256][3];
static uint8_t shown_crtc[64], shown_attr[32], shown_seq[8], shown_gc[16];
static uint8_t shown_mode;
static int     shown_valid;
/* The playfield row geometry the latched planes were *drawn* with.  The width can
 * change between two latches (wide_level_begin() when a level starts, the menu when
 * it opens), so the picture has to be decoded with the geometry of its own frame:
 * with the live stride a 320-pixel snapshot read at 432 pixels per row shifts by 112
 * pixels for every row below the first (docs/enhancements.md #5). */
static int     shown_pf_w = 320, shown_pf_row = 80;
static pthread_mutex_t shown_lock = PTHREAD_MUTEX_INITIALIZER;
/* index of the guest frame the beam snapshot belongs to (vga_frame_poll) */
static long    crt_latch_index = -1;
unsigned long vga_latch_count;
unsigned long vga_frame_changes;    /* latches whose picture differed from the previous one */
/* set by a frontend that wants to know when a new frame is ready (the windowed one
 * presents from it); called after the snapshot is complete, from the guest thread */
void (*vga_frame_notify)(void);

/* Debug aid: one line per latched frame with the camera the beam found (the scroll
 * variables the presenter interpolates).  See --cam-log. */
int vga_camera_log;
static int split_row(void);
static uint32_t start_of(const uint8_t *c);
static int disp_pf_w(void);
static int disp_pf_row(void);

/* ------------------------------------------------------- state capture ---
 * A picture cannot say *which* byte is wrong, so a capture writes what the picture was
 * made of: the rendered frame, the four planes with their registers, the DAC, and the
 * whole guest RAM - all copied at the same latch, so nothing moves between them.
 *
 *   F12 in the windowed build, or TUBULAR_CAPTURE_AT=<frame> headless, writes
 *   captures/cap_NNN.{txt,ppm,vga,dac,ram}.  TUBULAR_CAPTURE=<dir> moves the
 *   directory (the frontend points it next to the executable). */
static char capture_dir[520] = "captures";
static int  capture_request;
static int  capture_at = -1;

void vga_set_capture_dir(const char *dir)
{
    if (dir && *dir) snprintf(capture_dir, sizeof capture_dir, "%s", dir);
}

void vga_request_capture(void) { capture_request = 1; }

/* TUBULAR_CAPTURE=<dir> and TUBULAR_CAPTURE_AT=<frame> script a capture without a
 * window, so the frontend and the headless build share one code path. */
static void capture_init(void)
{
    const char *d = getenv("TUBULAR_CAPTURE");
    if (d && *d) vga_set_capture_dir(d);
    const char *at = getenv("TUBULAR_CAPTURE_AT");
    if (at && *at) capture_at = atoi(at);
}

static void capture_now(void)
{
    char prefix[600], path[700];
    int n;
    mkdir(capture_dir);                 /* EEXIST is fine */
    for (n = 1; n < 1000; n++) {        /* never overwrite an earlier capture */
        snprintf(path, sizeof path, "%s/cap_%03d.txt", capture_dir, n);
        FILE *e = fopen(path, "rb");
        if (!e) break;
        fclose(e);
    }
    snprintf(prefix, sizeof prefix, "%s/cap_%03d", capture_dir, n);

    long s = (long)start_of(crtc) * 4 + (long)((attr[0x13] >> 1) & 3);
    snprintf(path, sizeof path, "%s.txt", prefix);
    FILE *f = fopen(path, "w");
    if (f) {
        fprintf(f, "frame=%d\nlatch=%lu\nmode=%02x\n", machine_frames(), vga_latch_count, video_mode);
        fprintf(f, "start=%05x\npan=%d\ns=%ld\ncam_x=%ld\ncam_y=%ld\nsplit=%d\n",
                (unsigned)start_of(crtc), (attr[0x13] >> 1) & 3, s,
                s % disp_pf_w(), s / disp_pf_w(), split_row());
        fprintf(f, "pf_w=%d\npf_row=%d\npf_spawn=%d\npf_wrap=%d\n",
                disp_pf_w(), disp_pf_row(), g_pf_spawn, g_pf_wrap);
        fprintf(f, "aspect=%s\nfullscreen=%d\n", settings_aspect() ? "16:9" : "4:3",
                settings_fullscreen());
        fprintf(f, "fn=%06x\ndgroup=%04x\n", g_fun, g_dgroup);
        fprintf(f, "dg_77=%04x\ndg_79=%04x\ndg_7f=%04x\ndg_87=%04x\ndg_1d8a=%04x\n",
                MEM16(DG_AT(0x77)), MEM16(DG_AT(0x79)), MEM16(DG_AT(0x7f)),
                MEM16(DG_AT(0x87)), MEM16(DG_AT(0x1d8a)));
        fprintf(f, "dac_bytes=%d\nplane_bytes=%d\nram_bytes=%d\n",
                768, 4 * 0x10000, 0x200000);
        fclose(f);
    }
    snprintf(path, sizeof path, "%s.ppm", prefix);
    vga_dump_ppm(path);                 /* the latched picture, palette applied */
    snprintf(path, sizeof path, "%s.vga", prefix);
    vga_dump_raw(path);                 /* planes + registers the picture came from */
    snprintf(path, sizeof path, "%s.dac", prefix);
    f = fopen(path, "wb");
    if (f) { fwrite(dac, 1, sizeof dac, f); fclose(f); }
    snprintf(path, sizeof path, "%s.ram", prefix);
    machine_dump_mem(0, 0x200000, path);
    printf("capture: %s.* (frame %d, aspect %s)\n", prefix, machine_frames(),
           settings_aspect() ? "16:9" : "4:3");
    fflush(stdout);
    capture_request = 0;
}

void vga_latch_frame(void)
{
    int want_capture = 0;
    pthread_mutex_lock(&shown_lock);
    int changed = !shown_valid
               || memcmp(shown_plane, plane, sizeof plane) != 0
               || memcmp(shown_crtc, crtc, sizeof crtc) != 0
               || memcmp(shown_attr, attr, sizeof attr) != 0
               || memcmp(shown_dac, dac, sizeof dac) != 0
               || shown_mode != video_mode;
    memcpy(shown_plane, plane, sizeof plane);
    memcpy(shown_dac, dac, sizeof dac);
    memcpy(shown_crtc, crtc, sizeof crtc);
    memcpy(shown_attr, attr, sizeof attr);
    memcpy(shown_seq, seq, sizeof seq);
    memcpy(shown_gc, gc, sizeof gc);
    shown_mode = video_mode;
    shown_pf_w = g_pf_w;
    shown_pf_row = g_pf_row;
    shown_valid = 1;
    vga_latch_count++;
    if (changed) vga_frame_changes++;
    if (vga_camera_log) {
        long s = (long)start_of(crtc) * 4 + (long)((attr[0x13] >> 1) & 3);
        printf("cam %lu t=%.6f mode=%02x start=%05x pan=%d s=%ld x=%ld y=%ld split=%d changed=%d\n",
               vga_latch_count, g_vtime, video_mode, (unsigned)start_of(crtc), (attr[0x13] >> 1) & 3,
               s, s % shown_pf_w, s / shown_pf_w, split_row(), changed);
    }
    if (capture_request || (capture_at > 0 && (long)capture_at == (long)vga_latch_count))
        want_capture = 1;
    pthread_mutex_unlock(&shown_lock);
    /* after the unlock: the dumps take the same lock, and this thread is still the
     * guest's, so the registers and planes have not moved since the latch */
    if (want_capture) capture_now();
    if (vga_frame_notify) vga_frame_notify();
}

/* Called from host_poll() once per poll cycle: takes the snapshot as soon as the
 * beam enters the vertical retrace of a frame that has no snapshot yet.  With a
 * large --quantum the guest can step over the whole retrace window, so a frame
 * that arrives out of order is latched at the next poll instead. */
void vga_frame_poll(void)
{
    long idx = (long)floor(g_vtime / crt_frame);
    if (idx <= crt_latch_index) return;
    if (crt_latch_index >= 0 && idx == crt_latch_index + 1
        && (int)floor((g_vtime - (double)idx * crt_frame) / crt_line) < crt_vret_start)
        return;                            /* in the active part: wait for retrace */
    vga_latch_frame();
    crt_latch_index = idx;
}

/* what the renderer sees: the latched frame once there is one, the live state
 * before the first retrace (and for the diagnostics that dump raw planes) */
static int      disp_mode(void) { return shown_valid ? shown_mode : video_mode; }
static const uint8_t *disp_crtc(void) { return shown_valid ? shown_crtc : crtc; }
static const uint8_t *disp_attr(void) { return shown_valid ? shown_attr : attr; }
static const uint8_t *disp_plane(int p) { return shown_valid ? shown_plane[p] : plane[p]; }
static const uint8_t *disp_dac(int i) { return shown_valid ? shown_dac[i] : dac[i]; }
/* the playfield geometry of the displayed frame (see shown_pf_w) */
static int disp_pf_w(void) { return shown_valid ? shown_pf_w : g_pf_w; }
static int disp_pf_row(void) { return shown_valid ? shown_pf_row : g_pf_row; }

/* CRTC tables a VGA BIOS programs for the modes the game uses.  The CRT timing
 * above is derived from these registers, so they have to be the real ones. */
static const uint8_t crtc_13h[25] = {
    0x5f,0x4f,0x50,0x82,0x54,0x80,0xbf,0x1f,0x00,0x41,0x00,0x00,0x00,0x00,0x00,0x00,
    0x9c,0x8e,0x8f,0x28,0x40,0x96,0xb9,0xa3,0xff
};
static const uint8_t crtc_12h[25] = {
    0x5f,0x4f,0x50,0x82,0x54,0x80,0x0b,0x3e,0x00,0x40,0x00,0x00,0x00,0x00,0x00,0x00,
    0xea,0x8c,0xdf,0x28,0x00,0xe7,0x04,0xe3,0xff
};

void vga_mode_set(uint8_t mode)
{
    video_mode = mode;
    /* a new mode starts at the original 320/80 geometry; wide.c enables the wide
     * playfield when a level's playfield is set up (docs/enhancements.md #5) */
    vga_playfield_set(320);
    /* the BIOS leaves the VGA in a defined state: all planes writable, bit mask open */
    seq[0] = 0x03; seq[1] = 0x00; seq[2] = 0x0f; seq[3] = 0x00; seq[4] = 0x06;
    gc[0] = 0x00; gc[1] = 0x00; gc[2] = 0x00; gc[3] = 0x00;
    gc[4] = 0x00; gc[5] = 0x00; gc[6] = 0x00; gc[7] = 0x00; gc[8] = 0xff;
    attr_flip = 0;
    if (mode == 0x13) {
        seq[1] = 0x01;                     /* 8-dot character clock */
        memcpy(crtc, crtc_13h, sizeof crtc_13h);
        misc_out = 0x63;                   /* colour, 25 MHz, 400 lines */
    }
    else if (mode == 0x12) {
        seq[1] = 0x01;
        memcpy(crtc, crtc_12h, sizeof crtc_12h);
        misc_out = 0xe3;                   /* colour, 25 MHz, 480 lines */
        memset(plane, 0, sizeof plane);
        crtc[0x11] = 0x0c;                 /* unlock CRTC 0-7 */
        crtc[0x13] = 0x00;
    }
    crt_update();
}

/* the guest reprogrammed a register the beam depends on (3C2h misc output, the
 * sequencer clocking mode, the CRTC) */
void vga_crt_reload(void) { crt_update(); }

void vga_misc_write(uint8_t value) { misc_out = value; crt_update(); }

void vga_init(void)
{
    capture_init();
    memset(plane, 0, sizeof(plane));
    memset(seq, 0, sizeof(seq));
    memset(gc, 0, sizeof(gc));
    memset(crtc, 0, sizeof(crtc));
    memset(attr, 0, sizeof(attr));
    for (int i = 0; i < 256; i++) {
        dac[i][0] = dac[i][1] = dac[i][2] = (uint8_t)i;
    }
    seq_index = gc_index = crtc_index = 0;
    attr_index = 0;
    attr_flip = 0;
    dac_index = 0;
    dac_component = 0;
    video_mode = 3;
    crt_update();                       /* the beam starts on the mode 13h time base */
}

/* A reboot (the windowed frontend plays PART1's logo and then boots the game): the
 * latched picture, the beam's position inside the frame and the write statistics
 * belong to the program that just exited.  The register and plane image is
 * vga_init()'s job; this is what it leaves alone. */
void vga_reset(void)
{
    pthread_mutex_lock(&shown_lock);
    shown_valid = 0;
    memset(shown_plane, 0, sizeof(shown_plane));
    memset(shown_dac, 0, sizeof(shown_dac));
    memset(shown_crtc, 0, sizeof(shown_crtc));
    memset(shown_attr, 0, sizeof(shown_attr));
    memset(shown_seq, 0, sizeof(shown_seq));
    memset(shown_gc, 0, sizeof(shown_gc));
    shown_mode = 0;
    shown_pf_w = 320;
    shown_pf_row = 80;
    pthread_mutex_unlock(&shown_lock);
    crt_latch_index = -1;
    capture_request = 0;
    vga_latch_count = 0;
    vga_frame_changes = 0;
    vga_write_count = vga_nz_writes = 0;
    vga_min_off = 0xffffffffu;
    vga_max_off = 0;
    memset(vga_mode_count, 0, sizeof(vga_mode_count));
    memset(vga_alu_count, 0, sizeof(vga_alu_count));
    memset(vga_rotate_count, 0, sizeof(vga_rotate_count));
    vga_bitmask_count = vga_setreset_count = 0;
    vga_chain_writes = vga_planar_writes = 0;
    vga_playfield_set(320);
}

void vga_set_dac(uint8_t index, uint8_t r, uint8_t g, uint8_t b)
{
    dac[index][0] = r & 63;
    dac[index][1] = g & 63;
    dac[index][2] = b & 63;
}

unsigned long vga_write_count;
unsigned long vga_nz_writes;
unsigned long vga_min_off = 0xffffffffu, vga_max_off;
/* histogram of the write paths the guest used (diagnostics) */
unsigned long vga_mode_count[4], vga_alu_count[4], vga_rotate_count[8];
unsigned long vga_bitmask_count, vga_setreset_count, vga_chain_writes, vga_planar_writes;

void vga_write8(uint32_t offset, uint8_t value)
{
    vga_write_count++;
    if (value) vga_nz_writes++;
    if (offset < vga_min_off) vga_min_off = offset;
    if (offset > vga_max_off) vga_max_off = offset;
    if (g_trace && vga_write_count <= 24)
        fprintf(stderr, "vga[%lu] off=%05x val=%02x map=%02x bm=%02x sr=%02x gc3=%02x mode=%d\n",
                vga_write_count, offset, value, seq[2], gc[8], gc[0], gc[3], gc[5] & 3);
    offset &= 0xffff;
    /* chain-4 on (plain mode 13h): the CPU sees one linear buffer and the adapter
     * picks the plane from the low address bits.  Off (mode X, what the game switches
     * to) every byte is one byte of one plane, selected by the map mask. */
    if (video_mode != 0x12 && (seq[4] & 0x08)) {
        int p = (int)(offset & 3);
        vga_chain_writes++;
        if (seq[2] & (1 << p)) plane[p][offset >> 2] = value;
        return;
    }
    vga_planar_writes++;
    uint8_t map_mask = seq[2] & 0x0f;
    uint8_t set_reset = gc[0];
    uint8_t enable_sr = gc[1];
    int rotate = gc[3] & 7;
    int alu = (gc[3] >> 3) & 3;
    uint8_t bitmask = gc[8];
    int write_mode = gc[5] & 3;
    vga_mode_count[write_mode]++;
    vga_alu_count[alu]++;
    vga_rotate_count[rotate]++;
    if (bitmask != 0xff) vga_bitmask_count++;
    if (enable_sr) vga_setreset_count++;

    if (write_mode == 1) {
        /* write mode 1 copies the latches to the planes: the CPU data, the rotate and
         * ALU stage and the bit mask are not used, only the memory plane write enable */
        for (int p = 0; p < 4; p++)
            if (map_mask & (1 << p)) plane[p][offset] = gc_latch[p];
        return;
    }

    for (int p = 0; p < 4; p++) {
        if (!(map_mask & (1 << p))) continue;
        uint8_t latch = gc_latch[p];
        uint8_t v = (write_mode == 2) ? (((value >> p) & 1) ? 0xff : 0x00) : value;
        if (rotate) v = (uint8_t)((v >> rotate) | (v << (8 - rotate)));
        uint8_t sr = (enable_sr & (1 << p)) ? ((set_reset & (1 << p)) ? 0xff : 0x00) : v;
        switch (alu) {
        case 0: v = sr; break;
        case 1: v = sr & latch; break;
        case 2: v = sr | latch; break;
        case 3: v = sr ^ latch; break;
        }
        v = (uint8_t)((v & bitmask) | (latch & ~bitmask));
        plane[p][offset] = v;
    }
}

uint8_t vga_read8(uint32_t offset)
{
    offset &= 0xffff;
    if (video_mode != 0x12 && (seq[4] & 0x08)) {
        uint32_t o = offset >> 2;
        int p = (int)(offset & 3);
        for (int i = 0; i < 4; i++) gc_latch[i] = plane[i][o];
        return plane[p][o];
    }
    for (int p = 0; p < 4; p++) gc_latch[p] = plane[p][offset];
    return gc_latch[gc[4] & 3];
}

/* 3DAh status: bit 0 = 1 during blanking, bit 3 = 1 during vertical retrace, both
 * derived from the CRT timing above so the guest sees what the adapter's registers
 * describe.  The game measures bit 0 to calibrate its tick (see the CRT timing
 * comment at the top of this file) and bit 3 to wait for the frame, and it samples
 * them from its own polling loops, whose resolution (one pass of `in al,3DAh` plus
 * the loop around it, well under a microsecond in the recompiled code) is far finer
 * than the 31.78 us of a scanline, so no aliasing is involved - the numbers the
 * guest computes are the hardware's. */
static uint8_t status_phase(void)
{
    double t = guest_time_fine();
    double in_frame = fmod(t, crt_frame);
    double line_pos;
    int line;

    if (in_frame < 0.0) in_frame += crt_frame;
    line = (int)(in_frame / crt_line);
    if (line >= crt_vret_start && line <= crt_vret_end) return 0x09;   /* retrace */
    if (line >= crt_vdisp_end) return 0x01;                             /* vblank */

    line_pos = in_frame / crt_line;
    line_pos -= floor(line_pos);
    if (crt_hblk_from <= crt_hblk_to)
        return (line_pos >= crt_hblk_from && line_pos <= crt_hblk_to) ? 0x01 : 0x00;
    return (line_pos >= crt_hblk_from || line_pos <= crt_hblk_to) ? 0x01 : 0x00;
}

uint8_t vga_status(void)
{
    return status_phase();
}

/* Line compare (CRTC 0x18, bits 8 and 9 in 0x07 bit 4 and 0x09 bit 6, exactly what
 * FUN_0000_08c5 programs) clears the row counter and the memory address counter when
 * the raster reaches it, so the rows below the split are fetched from address 0 of
 * the window again.  The game keeps the status panel at the top of video memory and
 * uses the split to show it under the playfield. */
static int line_compare(void)
{
    const uint8_t *c = disp_crtc();
    return (c[0x18] & 0xff) | ((c[0x07] & 0x10) << 4) | ((c[0x09] & 0x40) << 3);
}

/* Picture row the split starts at, -1 when there is none.  The register counts CRT
 * scanlines; mode 13h is displayed with the BIOS's 400-line timing (two scanlines per
 * memory row), so one 320x200 picture row is two counts.  This is the same mapping
 * DOSBox uses: split_line = (line_compare + 1) / lines_scaled. */
static int split_row(void)
{
    int lc = line_compare();
    if (!lc) return -1;
    return disp_mode() == 0x13 ? (lc + 1) / 2 : lc + 1;
}

/* The CRTC start address selects the first byte of the visible window.  The game
 * programs mode X (unchained) and puts the CRTC into byte addressing (reg 0x17 bit
 * 6), so the register is the byte offset inside a plane; in word/dword addressing
 * it counts 4-byte units.  Its timer ISR reloads the register from the scroll
 * variables on every tick, so the dump has to apply it. */
static uint32_t start_of(const uint8_t *c)
{
    uint32_t s = (((uint32_t)(c[0x0c] & 0xff) << 8) | (c[0x0d] & 0xff)) & 0xffff;
    return (c[0x17] & 0x40) ? s : (s * 4u) & 0xffff;   /* 0x40 = byte addressing */
}

static uint32_t display_start(void)
{
    return start_of(disp_crtc());
}

/* first byte position of picture row y (mode X: the frame's own bytes per plane per
 * row, 80 in 4:3 and 108 in 16:9); below the split the CRTC has reset the memory
 * address counter to 0 */
static uint32_t row_base(int y, int split)
{
    if (split >= 0 && y >= split)
        return ((uint32_t)(y - split) * (uint32_t)disp_pf_row()) & 0xffff;
    return (display_start() + (uint32_t)y * (uint32_t)disp_pf_row()) & 0xffff;
}

/* ------------------------------------------------ the scrolled playfield ---
 * In the layout the game uses (mode X, unchained) one plane byte is one pixel and the
 * four planes hold every fourth pixel, so the plane memory is one linear pixel stream:
 * pixel p lives in plane p & 3 at byte p >> 2.  The beam starts the picture at
 *
 *     S = 4 * (CRTC start address) + (attribute controller panning >> 1)
 *
 * and one picture row is 80 plane bytes = 320 pixels, so picture row y starts at
 * S + 320y.  S split by 320 is the camera: x = S % 320 is the column the first pixel
 * comes from, y = S / 320 the level row the playfield starts at.  Both move by the
 * game's own scroll step - one pixel, or one whole 320-pixel row (docs/enhancements.md).
 *
 * pix_index_stream() reads that stream without the line compare split, so it also
 * answers for the guard rows just above and below the playfield; pix_index() is the
 * picture as the beam shows it, with the split applied.
 */
static int pix_index_stream(int x, int y)
{
    int pan = (disp_attr()[0x13] >> 1) & 3;
    int sx = x + pan;
    uint32_t off = (display_start() + (uint32_t)y * (uint32_t)disp_pf_row() +
                    (uint32_t)(sx >> 2)) & 0xffff;
    return disp_plane(sx & 3)[off];
}

/* The attribute controller's panning register (0x13) shifts the window left by up to
 * three pixels; the 320-pixel modes run a doubled dot clock, so a panning step of two
 * is one pixel - the game writes (scroll & 3) * 2 there.  A pixel-panning split also
 * resets the panning, so the status panel below the split is not shifted (DOSBox
 * VGA_ProcessSplit does the same). */
static int pix_index(int x, int y)
{
    int split = split_row();
    if (split >= 0 && y >= split) {
        /* The status panel is always 320 pixels wide.  In 16:9 the panel memory rows
         * are 432 pixels wide (the guest draws it with the wide row stride), so the
         * 320-pixel panel is shown in the centre and the rest of the row is black. */
        int w = disp_pf_w();
        if (w != 320) {
            int hx = x - (w - 320) / 2;
            if (hx < 0 || hx >= 320) return 0;
            x = hx;
        }
        uint32_t off = ((uint32_t)(y - split) * (uint32_t)disp_pf_row() +
                        (uint32_t)(x >> 2)) & 0xffff;
        return disp_plane(x & 3)[off];
    }
    return pix_index_stream(x, y);
}

/* colour of one pixel, both video modes */
static void pixel_rgb(int x, int y, uint8_t *rgb)
{
    int c;
    if (disp_mode() == 0x13) {
        c = pix_index(x, y);
    }
    else {
        int off = y * 80 + (x >> 3);
        int bit = 7 - (x & 7);
        int index = 0;
        for (int p = 0; p < 4; p++)
            if (disp_plane(p)[off] & (1 << bit)) index |= 1 << p;
        c = disp_attr()[index & 15] & 0x3f;
    }
    const uint8_t *d = disp_dac(c);
    rgb[0] = (uint8_t)(d[0] * 255 / 63);
    rgb[1] = (uint8_t)(d[1] * 255 / 63);
    rgb[2] = (uint8_t)(d[2] * 255 / 63);
}

int vga_width(void)  { return disp_mode() == 0x13 ? disp_pf_w() : 640; }
int vga_height(void) { return disp_mode() == 0x13 ? 200 : 480; }

/* First row of the status panel in the displayed picture, -1 when it has none.  The
 * windowed frontend needs it to tell a level (a scrolled playfield with a panel) from
 * the other screens, and to put the port's shield bar into the free columns beside the
 * panel of the 16:9 picture (docs/enhancements.md #8). */
int vga_split_row(void)
{
    pthread_mutex_lock(&shown_lock);
    int r = disp_mode() == 0x13 ? split_row() : -1;
    pthread_mutex_unlock(&shown_lock);
    return r;
}

/* The palette the beam is showing (the latched DAC, 256 x RGB, six bits each) and the
 * full-brightness palette at DGROUP:0x58c2.  The game's palette slots ramp the table at
 * 0x55c2 toward 0x58c2 and upload 0x55c2, so during a fade 0x58c2 is the palette the
 * fade runs to.  The windowed frontend picks the shield bar's colours in that palette
 * and draws them with the displayed value, which is how the bars fade in with the rest
 * of the picture (docs/enhancements.md #8). */
void vga_display_palette(uint8_t *rgb6)
{
    pthread_mutex_lock(&shown_lock);
    memcpy(rgb6, shown_valid ? shown_dac : dac, 256 * 3);
    pthread_mutex_unlock(&shown_lock);
}

void vga_target_palette(uint8_t *rgb6)
{
    for (uint32_t i = 0; i < 256u * 3u; i++) rgb6[i] = MEM8(DG_AT(0x58c2) + i);
}

/* the mode the guest is running right now, for the input coordinate space */
void vga_live_size(int *w, int *h)
{
    *w = video_mode == 0x13 ? g_pf_w : 640;
    *h = video_mode == 0x13 ? 200 : 480;
}

unsigned long vga_nz_bytes(void)
{
    unsigned long n = 0;
    for (int i = 0; i < 0x10000; i++) if (plane[0][i]) n++;
    return n;
}

/* Raw dump for debugging: a header with the register state followed by the four
 * planes, all taken from the live state the guest produced (unlike the PPM and
 * RGBA paths, which render the frame latched at retrace). */
/* ---- state hash -------------------------------------------------------------
 * --mem-hash prints one hash per frame of everything the guest can observe: RAM
 * below the video window and the video card (planes, CRTC/sequencer/graphics/
 * attribute registers, DAC).  Diffing two builds' logs names the first frame whose
 * machine state differs, which is where a translation bug has to be looked for -
 * much earlier and much more precise than comparing rendered pictures. */
static uint32_t hash_bytes(uint32_t h, const void *p, size_t n)
{
    const uint8_t *b = (const uint8_t *)p;
    while (n--) { h ^= *b++; h *= 16777619u; }
    return h;
}

uint32_t vga_state_hash(void)
{
    uint32_t h = 2166136261u;
    for (int p = 0; p < 4; p++) h = hash_bytes(h, plane[p], sizeof plane[p]);
    h = hash_bytes(h, seq, sizeof seq);
    h = hash_bytes(h, gc, sizeof gc);
    h = hash_bytes(h, crtc, sizeof crtc);
    h = hash_bytes(h, attr, sizeof attr);
    h = hash_bytes(h, dac, sizeof dac);
    h = hash_bytes(h, &video_mode, sizeof video_mode);
    return h;
}

/* ---- state fixture (state.c) ------------------------------------------------
 * Everything the guest can read back from the adapter, so a function that draws
 * can be replayed on its own and its result compared byte for byte.  The latched
 * (displayed) copy is deliberately absent: it is derived from the live state and
 * cannot influence the guest. */
#define VW(n, v) state_out_field(s, n, 0, &(v), (uint32_t)sizeof(v))
#define VR(n, v) do { if (state_in_field(s, n, &(v), (uint32_t)sizeof(v)) != 0) return -1; } while (0)

void vga_state_write(struct StateOut *s)
{
    static const char *names[4] = { "vga.plane0", "vga.plane1", "vga.plane2", "vga.plane3" };
    for (int p = 0; p < 4; p++)
        state_out_field(s, names[p], 1, plane[p], sizeof plane[p]);
    state_out_field(s, "vga.seq", 0, seq, sizeof seq);
    state_out_field(s, "vga.gc", 0, gc, sizeof gc);
    state_out_field(s, "vga.crtc", 0, crtc, sizeof crtc);
    state_out_field(s, "vga.attr", 0, attr, sizeof attr);
    state_out_field(s, "vga.dac", 0, dac, sizeof dac);
    VW("vga.seq_index", seq_index);
    VW("vga.gc_index", gc_index);
    VW("vga.crtc_index", crtc_index);
    VW("vga.attr_index", attr_index);
    VW("vga.attr_flip", attr_flip);
    VW("vga.dac_index", dac_index);
    VW("vga.dac_component", dac_component);
    VW("vga.mode", video_mode);
}

int vga_state_read(struct StateIn *s)
{
    static const char *names[4] = { "vga.plane0", "vga.plane1", "vga.plane2", "vga.plane3" };
    for (int p = 0; p < 4; p++)
        if (state_in_field(s, names[p], plane[p], sizeof plane[p]) != 0) return -1;
    if (state_in_field(s, "vga.seq", seq, sizeof seq) != 0) return -1;
    if (state_in_field(s, "vga.gc", gc, sizeof gc) != 0) return -1;
    if (state_in_field(s, "vga.crtc", crtc, sizeof crtc) != 0) return -1;
    if (state_in_field(s, "vga.attr", attr, sizeof attr) != 0) return -1;
    if (state_in_field(s, "vga.dac", dac, sizeof dac) != 0) return -1;
    VR("vga.seq_index", seq_index);
    VR("vga.gc_index", gc_index);
    VR("vga.crtc_index", crtc_index);
    VR("vga.attr_index", attr_index);
    VR("vga.attr_flip", attr_flip);
    VR("vga.dac_index", dac_index);
    VR("vga.dac_component", dac_component);
    VR("vga.mode", video_mode);
    return 0;
}

int vga_dump_raw(const char *path)
{
    FILE *f = fopen(path, "wb");
    if (!f) return -1;
    fprintf(f, "mode=%02x start=%05x seq4=%02x map=%02x crtc0c=%02x crtc0d=%02x crtc14=%02x crtc17=%02x crtc18=%02x attr13=%02x\n",
            video_mode, (unsigned)start_of(crtc), seq[4], seq[2],
            crtc[0x0c], crtc[0x0d], crtc[0x14], crtc[0x17], crtc[0x18], attr[0x13]);
    fwrite(plane, 1, sizeof plane, f);
    return fclose(f);
}

int vga_dump_ppm(const char *path)
{
    if (g_trace) {
        unsigned long nz[4] = { 0, 0, 0, 0 };
        for (int p = 0; p < 4; p++)
            for (int i = 0; i < 0x10000; i++)
                if (plane[p][i]) nz[p]++;
        fprintf(stderr, "frame %s: mode %02x planes %lu %lu %lu %lu\n",
                path, video_mode, nz[0], nz[1], nz[2], nz[3]);
    }
    FILE *f = fopen(path, "wb");
    if (!f) return -1;
    pthread_mutex_lock(&shown_lock);
    int w = vga_width(), h = vga_height();
    fprintf(f, "P6\n%d %d\n255\n", w, h);
    for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++) {
            uint8_t rgb[3];
            pixel_rgb(x, y, rgb);
            fwrite(rgb, 1, 3, f);
        }
    pthread_mutex_unlock(&shown_lock);
    fclose(f);
    return 0;
}

void vga_present(void)
{
    /* the host frontend pulls the image with vga_dump_ppm / vga_frame_rgba */
}

/* Renders the latched picture into `dst` (top-down 32bpp BGRA) and reports the size it
 * drew, so the caller's geometry is the geometry of the pixels it got - the guest can
 * latch a frame with another playfield width while the window is composing.  Returns
 * 0 when nothing was written. */
int vga_frame_rgba(uint8_t *dst, int pitch, int *out_w, int *out_h)
{
    pthread_mutex_lock(&shown_lock);
    int w = vga_width(), h = vga_height();
    if (w * 4 > pitch) {             /* the caller sized the buffer for another mode */
        pthread_mutex_unlock(&shown_lock);
        return 0;
    }
    for (int y = 0; y < h; y++) {
        uint8_t *row = dst + (size_t)y * pitch;
        for (int x = 0; x < w; x++) {
            uint8_t rgb[3];
            pixel_rgb(x, y, rgb);
            row[x * 4 + 0] = rgb[2];
            row[x * 4 + 1] = rgb[1];
            row[x * 4 + 2] = rgb[0];
            row[x * 4 + 3] = 255;
        }
    }
    pthread_mutex_unlock(&shown_lock);
    *out_w = w;
    *out_h = h;
    return 1;
}

/* -------------------------------------------------- camera aware capture ---
 * The latched picture with the camera that produced it, for a frontend that wants to
 * move the playfield between two guest frames.  The capture is
 *
 *      row 0 .. split+2*guard-1   the playfield, guard rows of the level above and below
 *                                 it (its own picture row -guard .. split+guard-1)
 *      then                        the status panel, exactly as the beam shows it
 *
 * so the playfield can be slid by up to `guard` pixels in either direction without
 * reaching the end of the image, and the panel never moves.  The guard *rows* are the
 * level itself - the bytes the game wrote just outside the window - and are captured per
 * frame so they are as fresh as the picture.  The guard *columns* are the picture's own
 * edge column, because the camera moves along the level as a linear stream: the pixels
 * next to a row in memory belong to the rows above and below, not beside it. */
static void rgb_of(const uint8_t *d, uint8_t *out)
{
    out[0] = (uint8_t)(d[2] * 255 / 63);   /* B */
    out[1] = (uint8_t)(d[1] * 255 / 63);   /* G */
    out[2] = (uint8_t)(d[0] * 255 / 63);   /* R */
    out[3] = 255;
}

int vga_capture_frame(uint8_t *dst, int pitch, int guard, struct vga_capture *out)
{
    memset(out, 0, sizeof *out);
    pthread_mutex_lock(&shown_lock);
    int mode = disp_mode(), w = vga_width(), h = vga_height(), split = split_row();
    int chain = shown_valid ? shown_seq[4] : seq[4];
    int cap_w = w + 2 * guard;
    out->w = w;
    out->h = h;
    out->split = split;
    out->guard = guard;
    /* Only the scrolled playfield can be interpolated: the unchained mode X layout has
       the linear pixel stream the camera moves in, and a line compare split is what
       separates the playfield from the stationary status panel.  Everything else (the
       640x480 intro screens, a menu, a mode change) is presented as it was latched.
       dst == NULL asks for the camera and the geometry only. */
    if (mode != 0x13 || (chain & 0x08) || split <= 0 || split >= h ||
        guard < 0 || cap_w > VGA_CAP_MAX_W || h + 2 * guard > VGA_CAP_MAX_H ||
        (dst && cap_w * 4 > pitch)) {
        pthread_mutex_unlock(&shown_lock);
        return 0;
    }
    int pf_h = split + 2 * guard;
    out->ok = 1;
    out->cap_w = cap_w;
    out->cap_h = h + 2 * guard;
    long s = (long)display_start() * 4 + (long)((disp_attr()[0x13] >> 1) & 3);
    out->cam_x = s % w;
    out->cam_y = s / w;
    if (!dst) {
        pthread_mutex_unlock(&shown_lock);
        return 1;
    }
    uint8_t pal[256][4];
    for (int i = 0; i < 256; i++) rgb_of(disp_dac(i), pal[i]);

    for (int r = 0; r < pf_h; r++) {
        uint8_t *row = dst + (size_t)r * pitch;
        int y = r - guard;
        for (int i = 0; i < cap_w; i++) {
            /* Only the *rows* outside the window are real level: the camera runs along
               the level as a linear stream, so the pixel before a row in memory is the end
               of the row above and the pixel after it is the start of the row below - not
               the neighbouring picture column.  A slide of less than a pixel would show one
               of those as a one-pixel stripe of unrelated colour along the edge, so the
               horizontal guard repeats the edge column instead. */
            int x = i - guard;
            if (x < 0) x = 0;
            else if (x >= w) x = w - 1;
            int c = pix_index_stream(x, y);
            memcpy(row + (size_t)i * 4, pal[c], 4);
        }
    }
    for (int y = split; y < h; y++) {
        uint8_t *row = dst + (size_t)(pf_h + y - split) * pitch;
        for (int i = 0; i < cap_w; i++) {
            int x = i - guard;
            if (x < 0) x = 0;
            else if (x >= w) x = w - 1;      /* the panel is never moved: edge pixels */
            int c = pix_index(x, y);
            memcpy(row + (size_t)i * 4, pal[c], 4);
        }
    }
    pthread_mutex_unlock(&shown_lock);
    return 1;
}

/* Debug aid: the capture as a PPM, guard band included, so the pixels the presenter
 * would translate into can be looked at (--dump-capture). */
int vga_dump_capture(const char *path)
{
    static uint8_t buf[VGA_CAP_MAX_W * VGA_CAP_MAX_H * 4];
    struct vga_capture cap;
    if (!vga_capture_frame(buf, VGA_CAP_MAX_W * 4, 8, &cap)) return -1;
    FILE *f = fopen(path, "wb");
    if (!f) return -1;
    fprintf(f, "P6\n%d %d\n255\n", cap.cap_w, cap.cap_h);
    for (int y = 0; y < cap.cap_h; y++)
        for (int x = 0; x < cap.cap_w; x++)
            fwrite(buf + ((size_t)y * VGA_CAP_MAX_W + x) * 4, 1, 3, f);
    fclose(f);
    fprintf(stderr, "capture %s: cam %ld,%ld split %d guard %d\n",
            path, cap.cam_x, cap.cam_y, cap.split, cap.guard);
    return 0;
}
