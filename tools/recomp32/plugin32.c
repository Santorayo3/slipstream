/*
 * plugin32.c - the host (plugin32.h).
 *
 * Threading.  The guest is a recursive call stack of translated bodies; it cannot be
 * paused and resumed from another thread.  So it runs on a thread of its own and *parks*
 * itself inside the machine's retrace hook (runtime32.c port_in -> g_frame_hook).  The
 * caller wakes it for exactly one frame and waits for the next park.  Nothing else touches
 * g_mem while the guest is parked, so the state a caller reads is a consistent frame.
 *
 * Booting to a race does not need the handshake: the hook runs at full speed until the
 * race phase appears in guest RAM and only then parks, which is the same free run the
 * harness makes (and the same poll counts).
 */
#include "recomp32.h"
#include "le32.h"
#include "simstate.h"
#include "dos32.h"
#include "slipstrm_recomp.h"
#include "state32.h"

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdio.h>
#include <io.h>
#include <stdlib.h>
#include <string.h>

#include "plugin32.h"

/* The scan codes the profile binds (docs/unity-plan.md section 6: bit 0 = throttle,
 * bit 1 = fire, bit 2 = weapon; the arrows drive the two sticky axes). */
#define SCAN_THROTTLE 0x39
#define SCAN_FIRE     0x38
#define SCAN_SELECT   0x1d
#define SCAN_UP       0x48
#define SCAN_DOWN     0x50
#define SCAN_LEFT     0x4b
#define SCAN_RIGHT    0x4d

/* Player 2's binding record (0x492CA, docs/formats/constants.md and tools/README.md
 * "The controls"): O/P the first axis, Q/A the second, M/X/Z the three buttons. */
#define SCAN2_THROTTLE 0x32
#define SCAN2_FIRE     0x2d
#define SCAN2_SELECT   0x2c
#define SCAN2_UP       0x10
#define SCAN2_DOWN     0x1e
#define SCAN2_LEFT     0x18
#define SCAN2_RIGHT    0x19

/* FUN_000586F2, the race setup a fixture is captured at (docs/formats/race-config.md): it
 * takes the track id in AX and saves it to [0x592D6] in its first instructions. */
#define RACE_SETUP_ENTRY 0x000586f2u

static HANDLE g_go;                 /* caller -> guest: run one frame */
static HANDLE g_parked;             /* guest -> caller: at a frame boundary */
static HANDLE g_closed;             /* guest -> caller: parked for good (the host is closing) */
static HANDLE g_thread;
static volatile LONG g_park;        /* 1 = park at every retrace edge */
static volatile LONG g_ended;       /* 1 = the program ended */
static volatile LONG g_closing;
static volatile LONG g_want;        /* the controls the caller asked for */
static unsigned g_applied;          /* the keys currently held */
static volatile LONG g_want2;       /* player 2's controls (split screen) */
static unsigned g_applied2;
static volatile LONG g_frames;      /* frame boundaries reached */
static volatile LONG g_session;     /* incremented by every open: a stale thread sees a new one */
static __declspec(thread) LONG t_session;   /* the guest thread's own session id */
static volatile LONG g_open;
static int g_started;
static uint32_t g_guest_entry;      /* what the guest thread enters: 0 = the program's own */
static int g_from_fixture;          /* 1 = opened with slip_machine_open_state */
static char g_error[512];
static char g_log_path[1024];       /* where the guest's own diagnoses go (slip_set_log) */
static int g_host_stderr = -1;      /* the host's own stderr, restored when the session closes */

void slip_set_log(const char *path)
{
    snprintf(g_log_path, sizeof g_log_path, "%s", path ? path : "");
}

static void set_error(const char *what)
{
    snprintf(g_error, sizeof g_error, "%s", what ? what : "");
}

/* ---- termination ----------------------------------------------------------------- */
/* runtime32.c calls this where the harness exits (DOS termination, a machine fault, its
 * poll budget) through END_RUN.  A plugin host cannot exit the player process - that would
 * take the whole Editor with it - so the guest thread blocks here for ever, and the caller
 * learns `slip_ended()` and `g_error`.  `g_closed` is set as well: the thread will never
 * park at a frame boundary again, and the host's next open must not wait 15 s for it. */
static void plugin_terminate(const char *why)
{
    InterlockedExchange(&g_ended, 1);
    if (!strcmp(why, "dos")) set_error("the program returned to DOS");
    else if (!strcmp(why, "fault")) set_error("the machine stopped on a fault");
    else if (!strcmp(why, "budget")) set_error("the machine stopped at its budget");
    else if (!g_error[0]) set_error("the machine stopped");
    SetEvent(g_parked);
    SetEvent(g_closed);
    for (;;) Sleep(1000);
}

/* ---- the frame boundary ------------------------------------------------------------ */
static void apply_key_set(volatile LONG *want_slot, unsigned *applied,
                          const unsigned char *codes)
{
    unsigned want = (unsigned)InterlockedCompareExchange(want_slot, 0, 0);
    unsigned diff = want ^ *applied;
    for (int i = 0; i < 7; i++) {
        unsigned bit = 1u << i, code;
        if (!(diff & bit)) continue;
        switch (bit) {
            case SLIP_CONTROL_THROTTLE: code = codes[0]; break;
            case SLIP_CONTROL_FIRE:     code = codes[1]; break;
            case SLIP_CONTROL_SELECT:   code = codes[2]; break;
            case SLIP_CONTROL_UP:       code = codes[3]; break;
            case SLIP_CONTROL_DOWN:     code = codes[4]; break;
            case SLIP_CONTROL_LEFT:     code = codes[5]; break;
            case SLIP_CONTROL_RIGHT:    code = codes[6]; break;
            default: code = 0; break;
        }
        if (!code) continue;
        guest_key((uint8_t)((want & bit) ? code : (code | 0x80)));
    }
    *applied = want;
}

static const unsigned char g_player1_keys[7] = {
    SCAN_THROTTLE, SCAN_FIRE, SCAN_SELECT, SCAN_UP, SCAN_DOWN, SCAN_LEFT, SCAN_RIGHT,
};

static const unsigned char g_player2_keys[7] = {
    SCAN2_THROTTLE, SCAN2_FIRE, SCAN2_SELECT, SCAN2_UP, SCAN2_DOWN, SCAN2_LEFT, SCAN2_RIGHT,
};

static void apply_controls(void)
{
    apply_key_set(&g_want, &g_applied, g_player1_keys);
    apply_key_set(&g_want2, &g_applied2, g_player2_keys);
}

static int guest_u32(uint32_t addr)
{
    if (addr + 4 > GUEST_RAM_SIZE) return 0;
    return (int)((uint32_t)g_mem[addr] | ((uint32_t)g_mem[addr + 1] << 8) |
                 ((uint32_t)g_mem[addr + 2] << 16) | ((uint32_t)g_mem[addr + 3] << 24));
}

static unsigned guest_u16(uint32_t addr)
{
    if (addr + 2 > GUEST_RAM_SIZE) return 0;
    return (unsigned)g_mem[addr] | ((unsigned)g_mem[addr + 1] << 8);
}

static unsigned g_seen_phase = ~0u; /* the phase word last reported (a boot says when it changed) */

int slip_is_race(void)
{
    uint32_t phase = (uint32_t)guest_u32(0x543f0);
    uint32_t ents;
    if (phase != g_seen_phase) {
        g_seen_phase = phase;
        if (phase == 0x11u || phase == 0x12u || phase == 0x13u)
            fprintf(stderr, "race: phase 0x%x at poll %llu (records %u, ents %08x)\n",
                    phase, host_polls(), (unsigned)guest_u16(0x54444u),
                    (unsigned)guest_u32(0x26628u));
    }
    if (phase != 0x11u && phase != 0x12u && phase != 0x13u) return 0;
    if (guest_u16(0x54444u) == 0) return 0;
    /* The phase word and the record count are written during the load, before the race
     * exists.  A race is running when the entity list has been built and the first craft
     * has a world position - the spawn writes it (docs/formats/records.md). */
    ents = (uint32_t)guest_u32(0x26628);
    if (ents < 0x10000u || (uint64_t)ents + 20u * 0xaeu > GUEST_RAM_SIZE) return 0;
    {
        uint32_t p = ents + 0xaeu + 0x14u;
        if (!guest_u32(p) && !guest_u32(p + 4) && !guest_u32(p + 8)) return 0;
    }
    return 1;
}

/* The host is closing, or this thread belongs to a session that ended: it must never touch
 * g_mem again.  Tell the host it is parked for good, then sleep here for the life of the
 * process.  Reached from the frame hook *and* from the poll hook: the program does not always
 * come back to its retrace wait, and a thread that could not be reclaimed would make every
 * later session's slip_machine_open fail ("the machine from the previous session did not
 * stop" - measured, and what made the race scene fall back to its one-record capture). */
static int guest_must_park(void)
{
    if (!InterlockedCompareExchange(&g_closing, 1, 1) && t_session == g_session) return 0;
    fprintf(stderr, "plugin: guest thread %ld parks for good (session %ld, closing %d, polls %llu)\n",
            (long)t_session, (long)InterlockedCompareExchange(&g_session, 0, 0),
            (int)InterlockedCompareExchange(&g_closing, 0, 0), host_polls());
    SetEvent(g_closed);
    for (;;) Sleep(1000);
}

static void plugin_poll_hook(void)
{
    (void)guest_must_park();
}

static void plugin_frame_hook(void)
{
    if (guest_must_park()) return;
    if (!InterlockedCompareExchange(&g_park, 0, 0)) return;
    if (InterlockedIncrement(&g_frames) == 1)
        fprintf(stderr, "plugin: first frame boundary at poll %llu (phase 0x%x, records %u, ents %08x)\n",
                host_polls(), (unsigned)guest_u32(0x543f0u), (unsigned)guest_u16(0x54444u),
                (unsigned)guest_u32(0x26628u));
    SetEvent(g_parked);
    if (WaitForSingleObject(g_go, INFINITE) != WAIT_OBJECT_0) return;
    /* The frame about to run samples its input from the key table, so the caller's keys
     * are delivered here - before the guest continues. */
    apply_controls();
}

/* ---- the guest thread --------------------------------------------------------------- */
static DWORD WINAPI guest_thread(LPVOID unused)
{
    t_session = (LONG)(intptr_t)unused;
    fprintf(stderr, "plugin: session %ld guest thread started (entry %08x)\n",
            (long)t_session, g_guest_entry ? g_guest_entry : (unsigned)RECOMP_ENTRY_ADDR);
    call_near(g_guest_entry ? g_guest_entry : RECOMP_ENTRY_ADDR);
    fprintf(stderr, "plugin: the program's entry returned\n");
    set_error("the program's entry returned");
    InterlockedExchange(&g_ended, 1);
    SetEvent(g_closed);
    SetEvent(g_parked);
    return 0;
}

static int start_guest(void)
{
    if (g_started) return 1;
    if (InterlockedCompareExchange(&g_ended, 1, 1)) return 0;
    g_thread = CreateThread(NULL, 4u << 20, guest_thread, (LPVOID)(intptr_t)InterlockedCompareExchange(&g_session, 0, 0), 0, NULL);
    if (!g_thread) { set_error("cannot start the machine thread"); return 0; }
    g_started = 1;
    if (WaitForSingleObject(g_parked, 180000) != WAIT_OBJECT_0) {
        set_error("the machine did not reach its first frame");
        return 0;
    }
    if (InterlockedCompareExchange(&g_ended, 1, 1) && !g_frames) {
        set_error(g_error[0] ? g_error : "the machine stopped before its first frame");
        return 0;
    }
    return 1;
}

static int read_file(const char *path, uint8_t **data, size_t *len)
{
    FILE *f = fopen(path, "rb");
    long n;
    uint8_t *b;
    if (!f) return 0;
    if (fseek(f, 0, SEEK_END) != 0) { fclose(f); return 0; }
    n = ftell(f);
    if (n <= 0) { fclose(f); return 0; }
    if (fseek(f, 0, SEEK_SET) != 0) { fclose(f); return 0; }
    b = (uint8_t *)malloc((size_t)n);
    if (!b) { fclose(f); return 0; }
    if (fread(b, 1, (size_t)n, f) != (size_t)n) { free(b); fclose(f); return 0; }
    fclose(f);
    *data = b;
    *len = (size_t)n;
    return 1;
}

int slip_build_image(const char *exe_path, void *dst, int capacity, char *err, int err_len)
{
    uint8_t *exe = NULL, *image = NULL;
    size_t exe_len = 0, image_len = 0;
    uint32_t entry = 0, stack = 0;
    char why[512];
    int result = 0;

    if (err && err_len) err[0] = 0;
    if (!read_file(exe_path, &exe, &exe_len)) {
        if (err && err_len) snprintf(err, err_len, "cannot read %s", exe_path);
        return 0;
    }
    if (!le_build_image(exe, exe_len, le_slipstrm_bases, &image, &image_len,
                        &entry, &stack, why, sizeof why)) {
        if (err && err_len) snprintf(err, err_len, "%s", why);
    } else if ((int)image_len > capacity) {
        if (err && err_len) snprintf(err, err_len, "the image is %u bytes, the buffer %d", (unsigned)image_len, capacity);
    } else {
        memcpy(dst, image, image_len);
        result = (int)image_len;
    }
    (void)entry;
    (void)stack;
    free(exe);
    free(image);
    return result;
}

/* Parks the guest for good and waits until it can no longer touch the machine.  A Unity
 * play session reloads the managed side while this DLL keeps its statics, so a second
 * session must be able to start from a machine whose previous thread is out of the way. */
static int shutdown_guest(unsigned timeout_ms)
{
    if (!g_thread) return 1;
    InterlockedExchange(&g_closing, 1);
    SetEvent(g_go);
    if (WaitForSingleObject(g_closed, timeout_ms) != WAIT_OBJECT_0) return 0;
    CloseHandle(g_thread);
    g_thread = NULL;
    g_started = 0;
    return 1;
}

/* Everything slip_machine_open() and slip_machine_open_state() share: a fresh session, the
 * image, the devices, the events - and no guest thread yet (it starts lazily, at the entry
 * g_guest_entry names). */
static int machine_open_common(const char *exe_path, const char *res_root, char *err, int err_len)
{
    uint8_t *exe = NULL, *image = NULL;
    size_t exe_len = 0, image_len = 0;
    uint32_t entry = 0, stack = 0;
    char why[512];
    int stale = 0;

    if (err && err_len) err[0] = 0;
    g_error[0] = 0;

    /* One machine per process, and a Unity play session does not unload this DLL: whatever
     * thread a previous session left behind is parked for good before the machine's memory
     * is rebuilt.  (A managed session that ended without OnDestroy - a domain reload - is
     * exactly this case.) */
    stale = g_thread != NULL;
    if (stale && !shutdown_guest(15000)) {
        set_error("the machine from the previous session did not stop");
        goto failed;
    }
    InterlockedIncrement(&g_session);        /* a new generation; a stale thread sees it */
    InterlockedExchange(&g_open, 0);
    g_started = 0;
    g_thread = NULL;
    if (g_go) { CloseHandle(g_go); g_go = NULL; }
    if (g_parked) { CloseHandle(g_parked); g_parked = NULL; }
    if (g_closed) { CloseHandle(g_closed); g_closed = NULL; }

    /* the guest's own progress messages are diagnoses, not the game's output: they go to
     * the file the host named (slip_set_log, or SLIP_LOG) and nowhere else.  The file must
     * be readable while the machine runs - a fault that parks the guest never reaches the
     * flush at exit - so stderr is unbuffered here.  The host's own stderr is put aside
     * first: this is a library, and a host that loses its error stream cannot report a
     * failure to open the machine at all. */
    { const char *log = g_log_path[0] ? g_log_path : getenv("SLIP_LOG");
      if (g_host_stderr < 0) g_host_stderr = _dup(_fileno(stderr));
      if (log && *log) { (void)!freopen(log, "w", stderr); }
      else { (void)!freopen("NUL", "w", stderr); }
      setvbuf(stderr, NULL, _IONBF, 0); }
    fprintf(stderr, "plugin: session %ld open (build " __DATE__ " " __TIME__ ")%s\n",
            (long)InterlockedCompareExchange(&g_session, 0, 0), stale ? " (a previous machine was parked)" : "");

    if (!read_file(exe_path, &exe, &exe_len)) {
        set_error("cannot read SLIPSTRM.EXE");
        goto failed;
    }
    if (!le_build_image(exe, exe_len, le_slipstrm_bases, &image, &image_len,
                        &entry, &stack, why, sizeof why)) {
        set_error(why);
        goto failed;
    }
    free(exe);
    exe = NULL;
    (void)entry;
    if (image_len > GUEST_RAM_SIZE || stack > GUEST_RAM_SIZE) {
        set_error("the image does not fit the machine's RAM");
        goto failed;
    }

    memset(g_mem, 0, sizeof g_mem);
    memcpy(g_mem, image, image_len);
    free(image);
    image = NULL;

    g_go = CreateEventW(NULL, FALSE, FALSE, NULL);
    g_parked = CreateEventW(NULL, FALSE, FALSE, NULL);
    g_closed = CreateEventW(NULL, FALSE, FALSE, NULL);
    if (!g_go || !g_parked || !g_closed) { set_error("cannot create the machine's events"); goto failed; }

    g_plugin_terminate = plugin_terminate;
    /* A new session is a new machine, and its clock starts at zero.  Everything the host
     * schedules - the front-end presses and clicks, the pokes, the tape - is an *absolute*
     * poll count, so a session that inherited the previous one's clock would find every
     * scheduled event already in the past: the presses and clicks would all fire at once
     * and the front end would never be walked (measured: the second play session of an
     * editor could not reach a race).  It goes before machine_prepare() because every
     * device model samples this clock while it initialises. */
    host_set_clock(0, 0);
    if (!machine_prepare(res_root)) { set_error("the machine did not boot"); goto failed; }
    g_frame_hook = plugin_frame_hook;
    g_poll_hook = plugin_poll_hook;
    InterlockedExchange(&g_park, 1);
    InterlockedExchange(&g_ended, 0);
    InterlockedExchange(&g_closing, 0);
    InterlockedExchange(&g_want, 0);
    g_applied = 0;
    InterlockedExchange(&g_want2, 0);
    g_applied2 = 0;
    g_frames = 0;
    g_started = 0;
    g_guest_entry = 0;
    g_from_fixture = 0;
    g_seen_phase = ~0u;
    g_open = 1;
    return 1;

failed:
    free(exe);
    free(image);
    if (err && err_len) snprintf(err, err_len, "%s", g_error);
    return 0;
}

int slip_machine_open(const char *exe_path, const char *res_root, char *err, int err_len)
{
    return machine_open_common(exe_path, res_root, err, err_len);
}

int slip_machine_open_state(const char *exe_path, const char *res_root,
                            const char *fixture, char *err, int err_len)
{
    guest_state st;
    if (!machine_open_common(exe_path, res_root, err, err_len)) return 0;
    if (!fixture || !*fixture) {
        set_error("slip_machine_open_state: no fixture");
        goto failed;
    }
    if (!state_load_file(fixture, &st)) {
        set_error("slip_machine_open_state: cannot read the fixture");
        goto failed;
    }
    fprintf(stderr, "plugin: state %s entry=%08x target=%08x polls=%llu esp=%08x\n",
            fixture, st.entry, st.target, (unsigned long long)st.polls, st.entry_esp);
    if (!state_apply(&st)) {
        state_free(&st);
        set_error("slip_machine_open_state: the fixture did not apply completely");
        goto failed;
    }
    if (!st.entry) {
        state_free(&st);
        set_error("slip_machine_open_state: the fixture names no entry");
        goto failed;
    }
    g_guest_entry = st.target ? st.target : st.entry;
    state_free(&st);
    g_from_fixture = 1;
    /* The machine is entered at a body's first instruction with a stack this host builds, so a
     * POPFD/IRETD early in that body can restore flags from whatever is there and clear IF -
     * and the retrace tick, which is what advances the guest's clock, is only delivered with IF
     * set (runtime32.c host_poll).  A frame boundary has interrupts enabled by construction, so
     * the gates are re-armed here.  Measured 2026-12-12: without this the race ran 60 frames a
     * second with [0x12e54] frozen at the fixture's own value. */
    runtime_irq_reset();
    /* The fixture's machine has already been given every script event up to its poll; a
     * host that schedules the same script must not see them delivered a second time. */
    input_skip_before(host_polls());
    return 1;

failed:
    slip_machine_close();
    if (err && err_len) snprintf(err, err_len, "%s", g_error);
    return 0;
}

/* The player's driver record - the one whose +0x02 word is 0, the record the garage's own
 * FUN_0004BAEF finds (docs/formats/garage.md) - or 0 when the fixture has none. */
static uint32_t player_driver_record(void)
{
    unsigned count = guest_u16(0x54444u);
    for (unsigned r = 0; r < count; r++) {
        uint32_t p = 0x54446u + r * 0x4eu;
        if (guest_u16(p + 2u) == 0) return p;
    }
    return 0;
}

/* Player `player`'s driver record (0 = player 1, 1 = player 2 - the values the loader copies
 * into [0x543DD]/[0x543DF] at 0x588BD..0x588E5), or 0 when the table has none. */
static uint32_t player_record(unsigned player)
{
    unsigned count = guest_u16(0x54444u);
    for (unsigned r = 0; r < count; r++) {
        uint32_t p = 0x54446u + r * 0x4eu;
        if (guest_u16(p + 2u) == (unsigned)player) return p;
    }
    return 0;
}

/* Writes the garage's loadout into one driver record, exactly where the original's garage
 * writes it: record +0x04 cash, +0x32/+0x36 weapon ids, +0x3A/+0x3E rounds, +0x42 turbo
 * index, +0x46 systems mask (docs/formats/garage.md: 0x4C05F/0x4C07C, 0x4C0BE/0x4C0DB,
 * 0x4C19A, 0x4C3F0/0x4C3F8). */
static int apply_loadout_at(uint32_t rec, const slip_loadout *lo, const char *caller)
{
    if (!lo) return 1;
    if (lo->left_weapon < -1 || lo->left_weapon > 11 ||
        lo->right_weapon < -1 || lo->right_weapon > 11) {
        set_error("slip_loadout_set: a weapon id is -1 (empty) or 0..11");
        return 0;
    }
    if (lo->left_ammo < -1 || lo->left_ammo > 9 || lo->right_ammo < -1 || lo->right_ammo > 9) {
        set_error("slip_loadout_set: the rounds are -1 (Blaster) or 0..9");
        return 0;
    }
    if (lo->turbo < -1 || lo->turbo > 4) {
        set_error("slip_loadout_set: the turbo index is -1 (none) or 0..4");
        return 0;
    }
    if (lo->systems < 0 || lo->systems > 7) {
        set_error("slip_loadout_set: the systems mask is 0..7");
        return 0;
    }
    if (lo->cash < 0) {
        set_error("slip_loadout_set: the cash cannot be negative");
        return 0;
    }
    mem_write32(rec + 0x04u, (uint32_t)lo->cash);
    mem_write32(rec + 0x32u, (uint32_t)lo->left_weapon);
    mem_write32(rec + 0x36u, (uint32_t)lo->right_weapon);
    mem_write32(rec + 0x3au, (uint32_t)lo->left_ammo);
    mem_write32(rec + 0x3eu, (uint32_t)lo->right_ammo);
    mem_write32(rec + 0x42u, (uint32_t)lo->turbo);
    mem_write32(rec + 0x46u, (uint32_t)lo->systems);
    fprintf(stderr, "plugin: %s: record 0x%x cash %d weapons %d/%d (%d/%d rounds) turbo %d systems 0x%x\n",
            caller, rec, lo->cash, lo->left_weapon, lo->right_weapon, lo->left_ammo,
            lo->right_ammo, lo->turbo, lo->systems);
    return 1;
}

static int apply_loadout(const slip_loadout *lo, const char *caller)
{
    uint32_t rec;
    if (!lo) return 1;
    rec = player_driver_record();
    if (!rec) {
        set_error("slip_loadout_set: no player driver record (+0x02 == 0) in the driver table "
                  "at 0x54444 - the machine has not built its records yet");
        return 0;
    }
    return apply_loadout_at(rec, lo, caller);
}

/* The AI records' aggression class, the word table FUN_00058448 reads at 0x586DB indexed by
 * the record's field index (1..9). */
static const unsigned char g_ai_class[10] = { 0, 0, 0, 1, 1, 1, 2, 2, 3, 3 };

/* The record state FUN_0005854F / FUN_00058580 write for a player record: the vehicle, the
 * player slot (+0x02: 0 player 1, 1 player 2), the two-player cash (0xBB8, 0x585FB..0x5860D),
 * the field index copied into +0x0A/+0x24/+0x26, the +0x4A marker 3, both damage words zero
 * (0x585C2) and the empty weapon block and fitted-turbo defaults of 0x585D1. */
static void write_player_record(uint32_t rec, unsigned vehicle, unsigned slot, unsigned field,
                                unsigned count)
{
    mem_write16(rec + 0x00u, (uint16_t)vehicle);
    mem_write16(rec + 0x02u, (uint16_t)slot);
    mem_write32(rec + 0x04u, 0xbb8u);
    mem_write16(rec + 0x08u, 0);
    mem_write16(rec + 0x0au, (uint16_t)field);
    mem_write16(rec + 0x24u, (uint16_t)field);
    mem_write16(rec + 0x26u, (uint16_t)field);
    mem_write16(rec + 0x4au, 3);
    mem_write32(rec + 0x2au, 0);
    mem_write32(rec + 0x2eu, 0);
    mem_write32(rec + 0x32u, 0xffffffffu);
    mem_write32(rec + 0x36u, 0xffffffffu);
    mem_write32(rec + 0x3au, 0);
    mem_write32(rec + 0x3eu, 0);
    mem_write32(rec + 0x42u, 0);
    mem_write32(rec + 0x46u, 0);
    (void)count;
}

/* The two-player split-screen race, rebuilt from the single-race fixture (docs/formats/
 * race-config.md, "Two players").  The fixture was captured after FUN_00058448 built ten
 * records for one player, so the records are rewritten the way that builder would have
 * built them with [0x543F4] = 1: record 0 player 1 (vehicle `vehicle`), record 1 player 2
 * (vehicle `second_vehicle`, slot +0x02 = 1), and for a ten-record field the eight AI
 * records 2..9 the remaining eight vehicles, numbered 8..1 as the builder's loop index. */
static int apply_two_player(const slip_race_config *cfg, unsigned mode, unsigned vehicle,
                            char *err, int err_len)
{
    unsigned count = guest_u16(0x54444u);
    unsigned v1, v2, field, r;
    unsigned char used[11];
    uint32_t rec;
    (void)err; (void)err_len;

    if (mode != 0x12u) {
        fprintf(stderr, "plugin: race config refused: two players is the Single Race mode (0x12),"
                        " the fixture is 0x%x\n", mode);
        set_error("slip_race_config_set: two_player needs a Single Race fixture (mode 0x12)");
        return 0;
    }
    v1 = cfg->vehicle ? (unsigned)cfg->vehicle : vehicle;
    v2 = (unsigned)cfg->second_vehicle;
    field = cfg->field ? (unsigned)cfg->field : 10u;
    if (cfg->vehicle < 0 || cfg->vehicle > 10 || v1 < 1 || v1 > 10) {
        set_error("slip_race_config_set: the first vehicle is 1..10");
        return 0;
    }
    if (v2 < 1 || v2 > 10) {
        set_error("slip_race_config_set: two_player needs second_vehicle 1..10");
        return 0;
    }
    if (v2 == v1) {
        set_error("slip_race_config_set: the two players cannot share a vehicle "
                  "(the second showroom refuses the first player's craft)");
        return 0;
    }
    if (field != 2 && field != 10) {
        set_error("slip_race_config_set: two_player field is 2 (Head to Head) or 10 (Single Race)");
        return 0;
    }
    if (count < field) {
        set_error("slip_race_config_set: the fixture has fewer driver records than two_player "
                  "field asks for (it needs a ten-record Single Race fixture)");
        return 0;
    }

    if (field == 10) {
        memset(used, 0, sizeof used);
        used[v1] = 1;
        used[v2] = 1;
        for (r = 2; r < 10; r++) {
            unsigned v, pick, index = 10u - r;
            rec = 0x54446u + r * 0x4eu;
            v = guest_u16(rec + 0x00u);
            if (v < 1 || v > 10 || used[v]) {
                for (pick = 1, v = 0; pick <= 10; pick++)
                    if (!used[pick]) { v = pick; break; }
                mem_write16(rec + 0x00u, (uint16_t)v);
            }
            used[v] = 1;
            mem_write16(rec + 0x0au, (uint16_t)index);
            mem_write16(rec + 0x24u, (uint16_t)index);
            mem_write16(rec + 0x26u, (uint16_t)index);
            mem_write16(rec + 0x4au, (uint16_t)g_ai_class[index]);
            /* FUN_00058641: the AI weapons come from the vehicle's own table entries. */
            mem_write32(rec + 0x32u, guest_u32(0x58675u + 4u * v));
            mem_write32(rec + 0x3au, guest_u32(0x5869du + 4u * v));
            mem_write32(rec + 0x36u, 0xffffffffu);
            mem_write32(rec + 0x3eu, 0);
            mem_write32(rec + 0x42u, 0);
            mem_write32(rec + 0x46u, 0);
        }
    }

    write_player_record(0x54446u, v1, 0, field, count);
    write_player_record(0x54446u + 0x4eu, v2, 1, field - 1u, count);
    mem_write32(0x54440u, field);
    mem_write16(0x54444u, (uint16_t)field);
    mem_write16(0x543f8u, (uint16_t)v1);
    mem_write16(0x543fau, (uint16_t)v2);
    mem_write32(0x543f4u, 1);
    mem_write16(0x54402u, 1);
    fprintf(stderr, "plugin: race config: two players, field %u, vehicles %u/%u, vehicles: "
                    "p1 %u, p2 %u\n", field, v1, v2, v1, v2);
    return 1;
}

/* The configuration the fixture cannot honour is refused, not silently ignored: the words
 * the setup has already consumed are checked so a caller learns at once that (say) the
 * car cannot change from this fixture (docs/formats/race-config.md, "What the fixture
 * carries"). */
int slip_race_config_set(const slip_race_config *cfg, char *err, int err_len)
{
    unsigned mode, vehicle, row = 0, id = 0, mapped;
    if (err && err_len) err[0] = 0;
    if (!g_open) { set_error("slip_race_config_set: no machine is open"); goto failed; }
    if (!g_from_fixture) {
        set_error("slip_race_config_set: the machine was opened at the program's entry; the front "
                  "end writes these words itself, so a fixture boot is the only one they steer");
        goto failed;
    }
    if (g_started) {
        set_error("slip_race_config_set: the configuration must be set before the guest starts");
        goto failed;
    }
    if (!cfg) return 1;                          /* nothing asked for: the fixture's own race */

    mode = (unsigned)guest_u32(0x543f0u);
    vehicle = (unsigned)guest_u16(0x543f8u);
    if (cfg->mode && (unsigned)cfg->mode != mode) {
        fprintf(stderr, "plugin: race config refused: mode asked 0x%x, the fixture is 0x%x\n",
                (unsigned)cfg->mode, mode);
        set_error("the mode is decided before the fixture's entry (the countdown and the record "
                  "count are already built); capture the fixture earlier to choose it");
        goto failed;
    }
    if (cfg->two_player) {
        if (!apply_two_player(cfg, mode, vehicle, err, err_len)) goto failed;
    } else {
        if (cfg->vehicle && (unsigned)cfg->vehicle != vehicle) {
            fprintf(stderr, "plugin: race config refused: vehicle asked %d, the fixture is %u\n",
                    cfg->vehicle, vehicle);
            set_error("the vehicle is decided before the fixture's entry (FUN_00058448 has built the "
                      "driver records); capture the fixture earlier to choose it");
            goto failed;
        }
        if (cfg->second_vehicle || cfg->has_second_loadout || cfg->field) {
            set_error("slip_race_config_set: second_vehicle, has_second_loadout and field are "
                      "two_player settings - set two_player = 1 to use them");
            goto failed;
        }
    }
    if (cfg->track_row < 0 || cfg->track_row > 10 || cfg->track_id < 0 || cfg->track_id > 11) {
        set_error("slip_race_config_set: the track row is 1..10 and the id 1..10");
        goto failed;
    }
    row = (unsigned)cfg->track_row;
    id = (unsigned)cfg->track_id;
    if (row && !id) id = g_mem[0x54e0fu + row];  /* the original's own row -> id table */
    if (row) {
        mapped = g_mem[0x54e0fu + row];
        if (id != mapped) {
            fprintf(stderr, "plugin: race config refused: row %u maps to id %u\n", row, mapped);
            set_error("the row and the track id disagree with the guest's own byte[0x54E0F+row]");
            goto failed;
        }
        mem_write16(0x5b358u, (uint16_t)row);
    }
    if (id) {
        uint16_t before = (uint16_t)R16(0x000);
        mem_write16(0x543fcu, (uint16_t)id);
        /* The setup does not read [0x543FC] for everything: FUN_000586F2 takes the track in
         * **AX** and stores it to [0x592D6] at 0x586F8, and the globe loader (0x587BE), the
         * per-track tables (0x58940, 0x58A9C) and the spawn's start slot (0x591DF) all read
         * that copy.  Only the geometry loader FUN_0004B298 reads the word itself (0x4B2C3).
         * A fixture is resumed at the setup's first instruction with the registers the walk
         * had - AX = 6 on the Arizona fixture - so the word alone switched the .TRD/.TRC the
         * machine builds and left the grid, the globe and the per-track tables on the
         * fixture's track.  Measured 2026-12-14: [0x543FC] 7, [0x592D6] 6, record 0's slot
         * 0x1EB2 (CAN's last slot) with AMAZON.TRD loaded.  The argument (and the copy, for a
         * fixture captured after 0x586F8) therefore moves with the word. */
        mem_write16(0x592d6u, (uint16_t)id);
        if (g_guest_entry == RACE_SETUP_ENTRY) R16(0x000) = (uint16_t)id;
        fprintf(stderr, "plugin: race config: row %u -> track id %u (mode 0x%x, vehicle %u, AX %u -> %u)\n",
                row, id, mode, vehicle, (unsigned)before, (unsigned)id);
    }
    if (cfg->two_player && cfg->has_second_loadout) {
        uint32_t second = player_record(1);
        if (!second) {
            set_error("slip_race_config_set: no second player record (+0x02 == 1) in the driver table");
            goto failed;
        }
        if (!apply_loadout_at(second, &cfg->second_loadout, "race config, player 2")) goto failed;
    }
    if (cfg->has_loadout && !apply_loadout(&cfg->loadout, "race config")) goto failed;
    g_error[0] = 0;                              /* the last call did not fail */
    return 1;

failed:
    if (err && err_len) snprintf(err, err_len, "%s", g_error);
    return 0;
}

int slip_loadout_set(const slip_loadout *loadout, char *err, int err_len)
{
    if (err && err_len) err[0] = 0;
    if (!g_open) {
        set_error("slip_loadout_set: no machine is open");
        goto failed;
    }
    if (!apply_loadout(loadout, "loadout")) goto failed;
    g_error[0] = 0;
    return 1;

failed:
    if (err && err_len) snprintf(err, err_len, "%s", g_error);
    return 0;
}

void slip_machine_close(void)
{
    /* The guest thread cannot be unwound, so it is parked for good in the frame hook and
     * the caller waits until it is there: after this returns nothing touches g_mem again,
     * which is what lets a new play session open a fresh machine. */
    if (!g_open) return;
    InterlockedExchange(&g_open, 0);
    shutdown_guest(15000);
    if (g_go) { CloseHandle(g_go); g_go = NULL; }
    if (g_parked) { CloseHandle(g_parked); g_parked = NULL; }
    if (g_closed) { CloseHandle(g_closed); g_closed = NULL; }
    /* the host's own error stream comes back to it */
    if (g_host_stderr >= 0) {
        (void)!freopen("CONOUT$", "w", stderr);
        _dup2(g_host_stderr, _fileno(stderr));
        _close(g_host_stderr);
        g_host_stderr = -1;
    }
}

int slip_script_press(unsigned long long at, unsigned long long release_at, int scan)
{
    return press_add(at, release_at, (unsigned)scan);
}

int slip_script_mouse(unsigned long long at, int event, int dx, int dy)
{
    return mouse_add(at, event, dx, dy);
}

int slip_script_poke(unsigned long long at, uint32_t addr, int len, uint32_t value)
{
    return poke_add(at, addr, (unsigned)len, (unsigned)value);
}

/* Waits for the guest to reach its next frame boundary.  A fixed timeout is wrong in both
 * directions: the program legitimately spends seconds on a load (measured: 8 to 10 s to the
 * race on a busy box, and the first frames after a race loads are the slowest), while a
 * screen that never waits for the display would hang the host for ever.  So the *progress*
 * of the machine decides: as long as its poll clock moves, the guest is working and the wait
 * goes on; only a guest that has stopped polling is reported, and a wait that outlasts a
 * whole race is reported too. */
static int wait_for_frame(unsigned *idle_ms_out)
{
    unsigned long long last = host_polls();
    unsigned waited = 0, idle = 0;
    for (;;) {
        if (WaitForSingleObject(g_parked, 200) == WAIT_OBJECT_0) {
            if (idle_ms_out) *idle_ms_out = idle;
            return 1;
        }
        waited += 200;
        unsigned long long now = host_polls();
        if (now != last) { last = now; idle = 0; }
        else idle += 200;
        /* not a single poll in 5 s: the thread is gone, not busy */
        if (idle >= 5000) { if (idle_ms_out) *idle_ms_out = idle; return 0; }
        /* polling, but no frame boundary in half a minute: the program is on a screen that
         * does not wait for the display (the standings screen is the one we know; the
         * slowest legitimate frame measured is a load of about ten seconds) */
        if (waited >= 30000) { if (idle_ms_out) *idle_ms_out = idle; return 0; }
    }
}

int slip_step(void)
{
    if (!g_open || InterlockedCompareExchange(&g_ended, 1, 1)) return 0;
    if (!start_guest()) return 0;
    SetEvent(g_go);
    unsigned idle = 0;
    if (!wait_for_frame(&idle)) {
        fprintf(stderr, "plugin: no frame boundary (polls %llu, %u ms without progress)\n",
                host_polls(), idle);
        set_error(idle >= 5000 ? "the machine stopped running"
                               : "the program is on a screen that does not wait for the display");
        return 0;
    }
    return InterlockedCompareExchange(&g_ended, 1, 1) ? 0 : 1;
}

unsigned long long slip_guest_ms(void) { return (unsigned long long)(uint32_t)guest_u32(0x12e54u); }

/* Why the guest's clock is (or is not) moving: the three gates host_poll needs before it
 * delivers the retrace tick, the timer's tick and delivery counters, the PIT's divisor and
 * reloads, and the clock itself.  Returns the number of words written (RUNTIME_IRQ_STATE_WORDS).
 * Diagnosis only - nothing in the port's behaviour depends on it. */
int slip_irq_state(int *out) { return runtime_irq_state(out); }

/* The race's one-shot voices as the machine's own play pass saw them (runtime32.c).  Returns
 * RUNTIME_SOUND_STATE_BYTES, or 0 before the first play pass. */
int slip_sound_state(void *dst, int len) { return runtime_sound_state(dst, len); }

long long slip_run_until_ms(unsigned long long target_ms, int max_frames)
{
    int n = 0;
    while (slip_guest_ms() < target_ms) {
        if (n >= max_frames) break;
        if (!slip_step()) return -1;
        n++;
    }
    return n;
}

long long slip_run_frames(int frames)
{
    int n = 0;
    if (frames <= 0) return 0;
    for (; n < frames; n++) if (!slip_step()) return -1;
    return n;
}

long long slip_run_to_race(long long max_frames)
{
    if (!g_open || InterlockedCompareExchange(&g_ended, 1, 1)) return -1;
    if (!start_guest()) return -1;
    if (slip_is_race()) return 0;
    for (long long i = 0; i < max_frames; i++) {
        if (!slip_step()) return -1;
        if (slip_is_race()) return i + 1;
    }
    return -1;
}

long long slip_run_to_start(long long max_frames)
{
    if (!slip_is_race()) return -1;
    for (long long i = 0; i < max_frames; i++) {
        if (!guest_u16(0x54408u)) return i;
        if (!slip_step()) return -1;
    }
    return -1;
}

void slip_set_controls(unsigned controls)
{
    InterlockedExchange(&g_want, (LONG)controls);
}

void slip_set_controls2(unsigned controls)
{
    InterlockedExchange(&g_want2, (LONG)controls);
}

unsigned long long slip_polls(void) { return host_polls(); }

int slip_record(void *dst, int len)
{
    if (!dst || len < (int)SIM_RECORD_SIZE) return 0;
    simstate_build((uint8_t *)dst);
    return (int)SIM_RECORD_SIZE;
}

int slip_read(uint32_t addr, void *dst, int len)
{
    if (!dst || len < 0 || addr + (uint32_t)len > GUEST_RAM_SIZE) return 0;
    memcpy(dst, g_mem + addr, (size_t)len);
    return len;
}

uint32_t slip_read32(uint32_t addr) { return (uint32_t)guest_u32(addr); }
int slip_ended(void) { return InterlockedCompareExchange(&g_ended, 1, 1) ? 1 : 0; }

/* Why the machine stopped, or why the last call failed - the string slip_machine_open would
 * have returned, kept current afterwards.  Without it a session whose guest faulted long
 * after a successful open reports only that it stopped, which names no cause. */
int slip_error(char *dst, int len)
{
    if (!dst || len <= 0) return 0;
    snprintf(dst, (size_t)len, "%s", g_error);
    return (int)strlen(dst);
}
int slip_frame_count(void) { return (int)g_frames; }
