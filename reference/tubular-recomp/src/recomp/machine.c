/*
 * machine.c - memory, port I/O, timer, keyboard and boot of the recompiled program.
 *
 * The image is loaded at segment 0x1000 (linear 0x10000) so that segment 0 can hold
 * the real-mode interrupt vector table, which the game patches directly.
 *
 * Host services (timer interrupts, frame pacing, input) are driven from the game's
 * own vretrace polling of port 3DAh - the game spends its idle time there, so the
 * recompiled program never has to be run on a second thread.
 */
#include "cpu16.h"
#include "state.h"
#include "settings.h"
#include "overlay.h"
#include "music.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <setjmp.h>
#include <stdatomic.h>
#include <pthread.h>
#include <time.h>

uint8_t  g_mem[MEM_SIZE];
uint8_t  g_regs[0x400];
uint16_t g_cs = 0x1000;
uint16_t g_dgroup;
double   g_vtime;
double   g_time_quantum = 50e-6;
int      g_wall_clock;

jmp_buf  g_exit_jmp;
int      g_exit_code;

/* frontend options */
int      g_max_frames;
/* --fast-until N: do not pace to the wall clock before guest frame N, so a run can
 * be fast-forwarded to the point that is being looked at (the windowed frontend uses
 * it to reach the levels without sitting through the attract loop) */
int      g_pace_after_frames;
int      g_trace;
int      g_no_opl;
int      g_dump_every;
int      g_dump_from;
int      g_dump_capture;
int      g_mem_hash;
char     g_dump_dir[512];

/* debug */
int      g_watchdog;
uint32_t g_fun;
uint16_t g_entry;
uint8_t  g_iflag = 1;
uint32_t g_calltrace[CALLTRACE];
int      g_calltrace_pos;
/* Function entries made by the program itself, i.e. while no host service (timer
 * interrupt, keyboard delivery) is running.  The interrupt handlers are entered
 * from within host_poll() and fill the normal call trace several times per tick,
 * so a program that spins inside one function shows up here and nowhere else. */
uint32_t g_outer_trace[OUTER_TRACE];
int      g_outer_pos;
static int in_host_tick;
static unsigned long long poll_calls;
uint8_t  g_hits[8192];
int      g_watch_ds;
int      g_log_calls;
int g_log_frame = -1;          /* --log-frame N: trace the calls of one frame */
/* GUEST_WATCH=linear_addr:length[:frame] - report writes to a guest address range,
 * optionally only while the frame counter equals `frame` */
static int      watch_writes;
static uint32_t watch_writes_addr;
static uint32_t watch_writes_len;
static int      watch_writes_frame = -1;
/* GUEST_WATCH_READ=linear:length[:frame] - the same for reads, so a value that one
 * build reads differently can be compared even though nothing was written */
static int      watch_reads;
static uint32_t watch_reads_addr;
static uint32_t watch_reads_len;
static int      watch_reads_frame = -1;
static int      ship_watch;             /* SHIP_WATCH: report implausible ship steps */
/* GUEST_SAMPLE<n>=linear:length[:from[:to]] - print those bytes once per guest frame
 * (up to four ranges, they share one output line).  A per-frame sample is the only
 * way to see a *jump*: the watchpoints show the individual writes, this shows the
 * state the frame ended with. */
#define MAX_SAMPLE 4
struct sample_range { int on; uint32_t addr, len; int from, to; };
static struct sample_range samples[MAX_SAMPLE] = {
    { 0, 0, 0, 0, -1 }, { 0, 0, 0, 0, -1 }, { 0, 0, 0, 0, -1 }, { 0, 0, 0, 0, -1 }
};
static int sample_any;

static int frame_count;


static void watch_range(const char *env, int *on, uint32_t *addr, uint32_t *len, int *frame)
{
    const char *s = getenv(env);
    if (!s) return;
    unsigned long a = 0, n = 0;
    long f = -1;
    int got = sscanf(s, "%lx:%lx:%ld", &a, &n, &f);
    if (got >= 2 && n) {
        *addr = (uint32_t)a;
        *len = (uint32_t)n;
        *frame = (int)f;
        *on = 1;
    }
}

/* GUEST_WATCH / GUEST_WATCH_READ arm the watchpoints in mem_write8() / mem_read8(). */
static void watch_init(void)
{
    watch_range("GUEST_WATCH", &watch_writes, &watch_writes_addr, &watch_writes_len,
                &watch_writes_frame);
    watch_range("GUEST_WATCH_READ", &watch_reads, &watch_reads_addr, &watch_reads_len,
                &watch_reads_frame);
    const char *sw = getenv("SHIP_WATCH");
    if (sw && *sw && *sw != '0') ship_watch = 1;
    for (int k = 0; k < MAX_SAMPLE; k++) {
        char env[32];
        snprintf(env, sizeof env, k ? "GUEST_SAMPLE%d" : "GUEST_SAMPLE", k + 1);
        const char *s = getenv(env);
        if (!s) continue;
        unsigned long a = 0, n = 0;
        long f = 0, t = -1;
        int got = sscanf(s, "%lx:%lx:%ld:%ld", &a, &n, &f, &t);
        if (got >= 2 && n) {
            samples[k].addr = (uint32_t)a;
            samples[k].len = (uint32_t)n;
            samples[k].from = (int)f;
            samples[k].to = (int)t;
            samples[k].on = 1;
            sample_any = 1;
        }
    }
}

/* functions the user wants announced (--mark), printed once per entry */
#define MAX_MARKS 8
static uint32_t marks[MAX_MARKS];
static int mark_count;

static int is_marked(uint32_t addr)
{
    for (int i = 0; i < mark_count; i++) if (marks[i] == addr) return 1;
    return 0;
}

static void record_entry(uint32_t addr);   /* defined with the state fixtures below */
static void run_replay(void);
static void print_replay_report(void);

/* per-function state fixtures (see the state section at the bottom of this file):
 * the paths, the entry-recording bookkeeping and the replay state */
static char state_in_path[512];
static char state_out_path[512];
static char record_dir[512];
static char record_one_path[512];
static uint32_t record_one_addr;
static int      record_count;
static uint8_t  recorded[8192];
static uint16_t replay_target;
static uint16_t replay_entry_sp;
static uint16_t replay_entry_cs;   /* the CS the fixture was entered with */
static int      replay_active;
static int      replay_result;              /* 0 = not run, 1 = returned, 2 = budget, 3 = exit */
static unsigned long long replay_poll_base;
static unsigned long long replay_budget = 2000000ull;
static unsigned long long replay_polls_used;

void machine_mark(uint32_t addr)
{
    if (mark_count < MAX_MARKS) marks[mark_count++] = addr;
}

void recomp_enter(uint32_t addr)
{
    record_entry(addr);
    g_fun = addr;
    g_calltrace[g_calltrace_pos++ & (CALLTRACE - 1)] = addr;
    if (!in_host_tick) g_outer_trace[g_outer_pos++ & (OUTER_TRACE - 1)] = addr;
    g_hits[addr >> 3] |= (uint8_t)(1u << (addr & 7));
    if (mark_count && is_marked(addr))
        printf("mark: fn_%06x entered at frame %d (t=%.2f s)\n", addr, frame_count, g_vtime);
    if (g_watch_ds && R16(0x106) != 0x1ffd) {
        printf("ds=%04x entering fn_%06x; previous:", R16(0x106), addr);
        for (int i = 8; i > 0; i--)
            printf(" %06x", g_calltrace[(g_calltrace_pos - i - 1) & (CALLTRACE - 1)]);
        printf("\n");
        g_watch_ds = 0;
    }
    if (g_log_calls > 0) {
        printf("entry fn_%06x ds=%04x sp=%04x\n", addr, R16(0x106), R16(0x10));
        g_log_calls--;
    }
    if (g_log_frame >= 0 && frame_count == g_log_frame)
        printf("frame: %d fn_%06x ds=%04x sp=%04x\n", frame_count, addr, R16(0x106), R16(0x10));
}

static void print_hits(void)
{
    printf("  functions executed:");
    int n = 0;
    for (int a = 0; a < 0x10000; a++)
        if (g_hits[a >> 3] & (1u << (a & 7))) {
            printf(" %04x", a);
            if (++n % 24 == 0) printf("\n                    ");
        }
    printf(" (%d)\n", n);
}

static void print_calltrace(void)
{
    printf("  recent calls:");
    for (int i = 0; i < 12; i++)
        printf(" %06x", g_calltrace[(g_calltrace_pos - 12 + i) & (CALLTRACE - 1)]);
    printf("\n  outer calls:");
    for (int i = 0; i < 12; i++)
        printf(" %06x", g_outer_trace[(g_outer_pos - 12 + i) & (OUTER_TRACE - 1)]);
    printf("\n");
}

/* scheduled key presses: frame -> scancode, released `hold` frames later */
#define MAX_PRESS 64
struct press {
    int frame, scan, hold;
};
static struct press presses[MAX_PRESS];
static int press_count;

static double now_seconds(void)
{
    struct timespec ts;
    timespec_get(&ts, TIME_UTC);
    return (double)ts.tv_sec + (double)ts.tv_nsec / 1e9;
}

/* ---------------------------------------------------------------- memory --- */
/* the loaded image's code segment, i.e. the bytes the static recompilation cannot
 * follow: a guest write there is self-modifying code, which the generated C does not
 * see (the interpreter does), so a replay that hits one is not comparable */
static uint32_t code_lo, code_hi;
static unsigned long code_writes;

uint8_t mem_read8(uint32_t a)
{
    if (a >= 0xa0000u && a < 0xb0000u) return vga_read8(a - 0xa0000u);
    uint8_t v = g_mem[a & 0x1fffffu];
    if (watch_reads) {
        if ((watch_reads_frame < 0 || frame_count == watch_reads_frame)
            && a >= watch_reads_addr && a < watch_reads_addr + watch_reads_len) {
            static unsigned long n;
            printf("read: #%lu %06x -> %02x at fn_%06x ds=%04x si=%04x di=%04x ax=%04x dx=%04x\n",
                   n++, a, v, g_fun, R16(0x106), R16(0x18), R16(0x1c), R16(0x0), R16(0x8));
        }
    }
    return v;
}

uint16_t mem_read16(uint32_t a)
{
    return (uint16_t)(mem_read8(a) | (mem_read8(a + 1) << 8));
}

uint32_t mem_read32(uint32_t a)
{
    return (uint32_t)mem_read16(a) | ((uint32_t)mem_read16(a + 2) << 16);
}

/* SHIP_WATCH=1: report an implausible step of the player ship together with the guest
 * call chain that stored it.  The steering code (FUN_0000_60ba) moves the ship by the
 * magnitude of one mouse step, which is a few pixels per update, so a step of tens of
 * pixels means some other code wrote X or Y - or that the mouse handed over a step that
 * large.  Both cases are visible here: the magnitude, the camera and the accumulators
 * are printed next to the call chain. */
static int ship_watch_have_x, ship_watch_have_y;
static uint16_t ship_watch_x, ship_watch_y;
unsigned long ship_steps;
static int mouse_mvx, mouse_mvy;            /* motion not yet handed out by fn 0Bh */

static void ship_watch16(uint32_t a, uint16_t v)
{
    uint32_t rec = DG_AT(0x10e);                /* player 1 object record */
    int is_x = (a == rec);
    int is_y = (a == rec + 2);
    if (!is_x && !is_y) return;
    uint16_t *last = is_x ? &ship_watch_x : &ship_watch_y;
    int *have = is_x ? &ship_watch_have_x : &ship_watch_have_y;
    if (*have) {
        int d = (int)(int16_t)v - (int)(int16_t)*last;
        if (d > 12 || d < -12) {
            ship_steps++;
            printf("ship: frame %d %c %d -> %d (%+d) at fn_%06x ctrl=%02x mag=%d,%d"
                   " speed=%d cam=%d,%d state=%d\n",
                   frame_count, is_x ? 'X' : 'Y', (int)(int16_t)*last, (int)(int16_t)v, d,
                   g_fun, MEM8(rec + 0x1ff), (int)(int16_t)MEM16(rec + 0x202),
                   (int)(int16_t)MEM16(rec + 0x204), (int)(int16_t)MEM16(rec + 0x206),
                   (int)(int16_t)MEM16(rec + 0x4), (int)(int16_t)MEM16(rec + 0x6),
                   (int)(int16_t)MEM16(rec + 0x208));
            printf("  stack %04x:%04x:", R16(0x104), R16(0x010));
            for (int i = 0; i < 24; i++) {
                uint16_t sp = (uint16_t)(R16(0x010) + i * 2);
                printf(" %04x", MEM16(((uint32_t)R16(0x104) * 16u + sp) & 0xfffffu));
            }
            printf("\n  mouse vel=%d,%d acc=%d,%d prev=%d,%d pending=%d,%d\n",
                   (int16_t)MEM16(DG_AT(0x7a5c)), (int16_t)MEM16(DG_AT(0x7a5e)),
                   (int16_t)MEM16(DG_AT(0x7a60)), (int16_t)MEM16(DG_AT(0x7a62)),
                   (int16_t)MEM16(DG_AT(0x7a64)), (int16_t)MEM16(DG_AT(0x7a66)),
                   mouse_mvx, mouse_mvy);
        }
    }
    *last = v;
    *have = 1;
}

void mem_write8(uint32_t a, uint8_t v)
{
    if (watch_writes) {
        if ((watch_writes_frame < 0 || frame_count == watch_writes_frame)
            && a >= watch_writes_addr && a < watch_writes_addr + watch_writes_len) {
            static unsigned long n;
            printf("watch: #%lu frame %d write %06x <- %02x at fn_%06x ds=%04x es=%04x si=%04x di=%04x\n",
                   n++, frame_count, a, v, g_fun, R16(0x106), R16(0x100), R16(0x018), R16(0x01c));
        }
    }
    if (a >= 0xa0000u && a < 0xb0000u) { vga_write8(a - 0xa0000u, v); return; }
    if (a >= code_lo && a < code_hi) code_writes++;
    g_mem[a & 0x1fffffu] = v;
}

void mem_write16(uint32_t a, uint16_t v)
{
    if (ship_watch) ship_watch16(a, v);
    mem_write8(a, (uint8_t)v);
    mem_write8(a + 1, (uint8_t)(v >> 8));
}

void mem_write32(uint32_t a, uint32_t v)
{
    mem_write16(a, (uint16_t)v);
    mem_write16(a + 2, (uint16_t)(v >> 16));
}

/* --------------------------------------------------------------- keyboard --- */
static uint8_t kbd_scancode;
static uint8_t kbd_xlat_status;

void kbd_push(uint8_t scancode)
{
    if (overlay_key(scancode)) return;          /* the port's own menu took it */
    kbd_scancode = scancode;
    uint16_t off = MEM16(0x24);
    uint16_t seg = MEM16(0x26);
    if (g_trace)
        fprintf(stderr, "kbd: scancode %02x at frame %d (handler %04x:%04x, iflag=%d, queue=%d)\n",
                scancode, frame_count, seg, off, g_iflag, MEM16(DG_AT(0x5cd6)));
    if (off != 0 && seg == g_cs && g_iflag) {
        uint8_t saved_if = g_iflag;
        guest_call(off);
        g_iflag = saved_if;
    }
}

void kbd_push_ascii(uint8_t scancode, uint8_t ascii)
{
    uint16_t tail = MEM16(0x41c);
    uint16_t head = MEM16(0x41a);
    uint16_t next = (uint16_t)((tail + 2) & 0x1e);
    if (next != head) {
        MEMW16(0x400 + tail, (uint16_t)(ascii | (scancode << 8)));
        MEMW16(0x41c, next);
    }
    kbd_push(scancode);
    kbd_xlat_status = 0;
}

/* ------------------------------------------------------------------ mouse --- */
/* The game detects an int 33h driver at startup (FUN_0000_0fb2), hides its cursor
 * and then polls fn 3 (position plus buttons) and fn 0Bh (relative motion) from its
 * input reader FUN_0000_0fe6.  The motion becomes the same cursor-up/down bits the
 * keyboard and the gameport produce, and the driver cursor is never shown, so the
 * runtime only has to keep position, motion and buttons.  Events arrive from the
 * window thread and are accumulated under a lock; the next int 33h call folds them
 * into the guest state (int 33h always runs on the guest thread). */
int g_no_mouse;
static pthread_mutex_t mouse_lock = PTHREAD_MUTEX_INITIALIZER;
static int mouse_post_dx, mouse_post_dy, mouse_post_buttons;
static int mouse_x = 160, mouse_y = 100;    /* guest pixels */
static int mouse_buttons;
unsigned long mouse_polls;
/* what the guest took out of fn 0Bh: how often it asked, and how many units it got.
 * A steering problem then shows up as motion that was posted but never handed over
 * (the guest was not polling) or as units that are too large for one poll. */
static unsigned long mouse_motion_calls, mouse_units;

void mouse_post(int dx, int dy, int buttons)
{
    pthread_mutex_lock(&mouse_lock);
    mouse_post_dx += dx;
    mouse_post_dy += dy;
    mouse_post_buttons = buttons;
    pthread_mutex_unlock(&mouse_lock);
}

static void mouse_fetch(void)
{
    pthread_mutex_lock(&mouse_lock);
    int dx = mouse_post_dx, dy = mouse_post_dy, b = mouse_post_buttons;
    mouse_post_dx = mouse_post_dy = 0;
    pthread_mutex_unlock(&mouse_lock);
    mouse_mvx += dx;
    mouse_mvy += dy;
    mouse_buttons = b;
    int w, h;
    vga_live_size(&w, &h);
    mouse_x += dx;
    mouse_y += dy;
    if (mouse_x < 0) mouse_x = 0;
    if (mouse_y < 0) mouse_y = 0;
    if (mouse_x > w - 1) mouse_x = w - 1;
    if (mouse_y > h - 1) mouse_y = h - 1;
}

/* the raw host-side button state, for the port's own menu */
int input_mouse_buttons(void)
{
    pthread_mutex_lock(&mouse_lock);
    int b = mouse_post_buttons;
    pthread_mutex_unlock(&mouse_lock);
    return b;
}

/* How much motion one int 33h fn 0Bh call may carry per axis.  A 35 Hz poll and a
 * fast period mouse stayed far below this; the limit only cuts motion that piled up
 * while the guest was not polling (see mouse_int33). */
#define MOUSE_STEP_MAX 512

static int mouse_step_max(int v)
{
    if (v > MOUSE_STEP_MAX) return MOUSE_STEP_MAX;
    if (v < -MOUSE_STEP_MAX) return -MOUSE_STEP_MAX;
    return v;
}

void mouse_int33(void)
{
    mouse_polls++;
    mouse_fetch();
    if (overlay_owns_buttons()) {
        /* the port owns the confirm in the menu and on its page, so the buttons stay
         * hidden; motion passes through, the guest steers the selection with it.  While
         * the text is still flying in the guest keeps them - a press there is what skips
         * the animation. */
        mouse_buttons = 0;
    }
    switch (R16(0x000)) {
    case 0x00:                                  /* reset / detect */
        mouse_x = 160;
        mouse_y = 100;
        mouse_mvx = mouse_mvy = 0;
        mouse_buttons = 0;
        R16(0x000) = g_no_mouse ? 0x0000 : 0xffff;   /* AX = driver present */
        R16(0x00c) = g_no_mouse ? 0 : 2;             /* BX = buttons */
        break;
    case 0x03:                                  /* position and button state */
        R16(0x004) = (uint16_t)mouse_x;
        R16(0x008) = (uint16_t)mouse_y;
        R16(0x00c) = (uint16_t)mouse_buttons;
        break;
    case 0x04:                                  /* set position */
        mouse_x = (int16_t)R16(0x004);
        mouse_y = (int16_t)R16(0x008);
        mouse_mvx = mouse_mvy = 0;
        break;
    case 0x0b:                                  /* motion since the last call */
        if (overlay_hides_motion()) {
            /* one of the menu screens is up: the port's cursor has taken over the
             * selection, so the guest must not see the motion at all */
            R16(0x004) = 0;
            R16(0x008) = 0;
            mouse_mvx = mouse_mvy = 0;
            break;
        }
        /* A driver hands out the motion of one frame, and the game is built for that
         * size: FUN_0000_60ba adds dx*(speed+1)/2 to a leaky velocity (vel*8/9), adds
         * the velocity to an integrator and takes the change of the integrator as the
         * step, so `n` counts move the ship about n/144 pixels.  Motion heaps up here
         * whenever the guest does not poll - the level fade, a respawn, the menus -
         * and one delivery of a few thousand counts then moves the ship by up to 255
         * pixels in a single frame (measured: 44000 counts -> a 131 pixel jump, and a
         * velocity of -16782, which is far outside the range the guest's own
         * vel*8/9 / IDIV arithmetic is happy with).  Hand out at most one frame's worth
         * per axis and drop the rest: the ship then follows the mouse instead of
         * jumping across the screen after a pause. */
        R16(0x004) = (uint16_t)(int16_t)mouse_step_max(mouse_mvx);
        R16(0x008) = (uint16_t)(int16_t)mouse_step_max(mouse_mvy);
        if (getenv("TUBULAR_MOUSE_LOG") && (mouse_mvx > 200 || mouse_mvx < -200 ||
                                           mouse_mvy > 200 || mouse_mvy < -200))
            printf("fn0b: frame %d pending %d,%d -> %d,%d\n", frame_count,
                   mouse_mvx, mouse_mvy, (int)(int16_t)R16(0x004), (int)(int16_t)R16(0x008));
        if (mouse_mvx || mouse_mvy) {
            mouse_motion_calls++;
            mouse_units += (unsigned long)(abs(mouse_mvx) + abs(mouse_mvy));
        }
        mouse_mvx = mouse_mvy = 0;
        break;
    default:                                    /* 01/02 show/hide, 05/06 press data */
        break;
    }
}

/* scheduled mouse events (--mouse FRAME:DX:DY[:BUTTONS[:HOLD]]) */
#define MAX_MOUSE 64
struct mouse_ev { int frame, dx, dy, buttons, hold; };
static struct mouse_ev mouse_evs[MAX_MOUSE];
static int mouse_ev_count;

void machine_schedule_mouse(int frame, int dx, int dy, int buttons, int hold)
{
    if (mouse_ev_count >= MAX_MOUSE) return;
    mouse_evs[mouse_ev_count].frame = frame;
    mouse_evs[mouse_ev_count].dx = dx;
    mouse_evs[mouse_ev_count].dy = dy;
    mouse_evs[mouse_ev_count].buttons = buttons;
    mouse_evs[mouse_ev_count].hold = hold > 0 ? hold : 6;
    mouse_ev_count++;
}

/* ------------------------------------------------------------------ ports --- */
static uint8_t  pit_low, pit_high, pit_write_phase;
static uint32_t pit_divisor = 0x10000u;
static double   pit_epoch;
static int      pit_running = 1;            /* the counter is running towards an IRQ0 */
static int      pit_irq_pending;            /* IRQ0 latched, waiting for STI */
static uint32_t pit_latch;
static int      pit_latch_phase;            /* 0 = not latched, 1 = low byte read */
static uint8_t  pic_imr;
unsigned long dac_writes;

/* ------------------------------------------------------------- gameport --- */
/* Port 201h drives four 558 one-shots (joystick A X/Y, joystick B X/Y): a write
 * fires them and each axis bit reads high until its capacitor has charged, which
 * takes 24 us plus about 11 ns per ohm of the pot.  The game measures an axis by
 * counting loop passes until the bit drops (FUN_0000_0f82) and remembers the
 * counts of the first probe as the stick's centre (FUN_0000_0e7c); every later
 * read is compared against them (FUN_0000_0ebe), so the stick steers like the
 * mouse does.  Buttons are level signals, 1 = released.
 *
 * The one-shots are timed with a counter that advances once per port read: the
 * guest's timing loop (FUN_0000_0f82) reads 201h once per pass, so one tick is
 * one count of the value the game stores.  Timing it in real microseconds of the
 * virtual clock instead would quantise the counts by the runtime's 50 us clock
 * step (+-13 counts), which is wider than the game's own dead zone.  A tick is
 * 3 us, the cost of the five instructions of a pass on a 4.77 MHz 8086, so a
 * centred stick counts to ~190 and the full range is 8..375 - the same order as
 * on the original machine.  Positions arrive from the window thread; the last
 * posted value is all a port read needs, so it is kept under a lock.
 *
 * Both ports are modelled, A on bits 0/1 (axes) and 4/5 (buttons), B on bits 2/3 and
 * 6/7, so two players can each fly with a stick (the OPTIONS page's Joyport1/Joyport2).
 * A port nobody reported a stick for keeps its axis bits low, i.e. it times out at
 * once, which is what it did before stick B was modelled. */
int g_no_joy;
unsigned long joy_reads;
static pthread_mutex_t joy_lock = PTHREAD_MUTEX_INITIALIZER;
struct joy_stick {
    int x, y;                                    /* 0 = left/up, 65535 = right/down */
    int buttons;                                 /* bit 0 = button 1, bit 1 = button 2 */
    int active;                                  /* a stick is wired up on this port */
};
static struct joy_stick joy_sticks[2];
static unsigned joy_ticks;                       /* port reads since the last trigger */

#define JOY_PULSE_BASE 24.2e-6                   /* 24.2 us, no resistance */
#define JOY_PULSE_FULL 1100e-6                   /* + 11 ns per ohm, 100k pot */
#define JOY_TICK_US    3.0                       /* one pass of FUN_0000_0f82 */

static double joy_pulse(int pos)
{
    return JOY_PULSE_BASE + (double)pos * (JOY_PULSE_FULL / 65535.0);
}

/* which = 0 is gameport A (Joyport1), 1 is gameport B (Joyport2) */
static void joy_post_stick(int which, int x, int y, int buttons)
{
    if (g_no_joy) return;
    if (x < 0) x = 0; else if (x > 65535) x = 65535;
    if (y < 0) y = 0; else if (y > 65535) y = 65535;
    pthread_mutex_lock(&joy_lock);
    joy_sticks[which].x = x;
    joy_sticks[which].y = y;
    joy_sticks[which].buttons = buttons & 3;
    joy_sticks[which].active = 1;
    pthread_mutex_unlock(&joy_lock);
}

void joy_post(int x, int y, int buttons)
{
    joy_post_stick(0, x, y, buttons);
}

void joy_post2(int x, int y, int buttons)
{
    joy_post_stick(1, x, y, buttons);
}

/* Whether a real stick is plugged in on that gameport.  The windowed frontend reports
 * the first successful joyGetPosEx before the guest boots, and that is what makes
 * player 1's (and 2's) default control source a stick on a first start (settings.c,
 * docs/enhancements.md #19).  A headless build - and a --no-joy run, which models a
 * machine without a gameport - never sets it, so the original defaults stay. */
static int pad_present[2];

void input_pad_seen(int which)
{
    if (!g_no_joy && which >= 0 && which < 2) pad_present[which] = 1;
}

int input_pad_present(int which)
{
    return which >= 0 && which < 2 ? pad_present[which] : 0;
}

/* the raw host-side button states of either stick, for the port's own menu */
int input_joy_buttons(void)
{
    pthread_mutex_lock(&joy_lock);
    int b = joy_sticks[0].buttons | joy_sticks[1].buttons;
    pthread_mutex_unlock(&joy_lock);
    return b;
}

/* scheduled stick positions (--joy / --joy2 FRAME:X:Y[:BUTTONS[:HOLD]]) */
#define MAX_JOY 16
struct joy_ev { int stick, frame, x, y, buttons, hold; };
static struct joy_ev joy_evs[MAX_JOY];
static int joy_ev_count;

static void schedule_joy_at(int stick, int frame, int x, int y, int buttons, int hold)
{
    if (joy_ev_count >= MAX_JOY) return;
    joy_evs[joy_ev_count].stick = stick;
    joy_evs[joy_ev_count].frame = frame;
    joy_evs[joy_ev_count].x = x;
    joy_evs[joy_ev_count].y = y;
    joy_evs[joy_ev_count].buttons = buttons;
    joy_evs[joy_ev_count].hold = hold > 0 ? hold : 6;
    joy_ev_count++;
}

void machine_schedule_joy(int frame, int x, int y, int buttons, int hold)
{
    schedule_joy_at(0, frame, x, y, buttons, hold);
}

void machine_schedule_joy2(int frame, int x, int y, int buttons, int hold)
{
    schedule_joy_at(1, frame, x, y, buttons, hold);
}

/* --------------------------------------------------------------- OPL2 --- */
/* The AdLib detect (FUN_0000_0752) resets both timers, reads 0x00, starts timer 1
 * with preset 0xFF and expects 0xC0 (IRQ + T1 flag) about 80 us later.  Timer 1
 * counts in 80 us steps, timer 2 in 320 us steps, and overflow sets the flag of a
 * timer whose mask bit was latched as clear by the last IRQ-reset write. */
uint8_t  opl[256];
static uint8_t opl_addr;
static uint8_t opl_status_flags;            /* bits 5/6 as they appear on port 0x388 */
static uint8_t opl_t1_mask, opl_t2_mask;
static uint8_t opl_t1_run, opl_t2_run;
static double  opl_t1_epoch, opl_t2_epoch;
unsigned long  opl_writes;

static double opl_timeout(int t2)
{
    uint8_t preset = opl[t2 ? 3 : 2];
    return (double)(256u - preset) * (t2 ? 320e-6 : 80e-6);
}

static uint8_t opl_status(void)
{
    uint8_t s;
    if (opl_t1_run && g_vtime - opl_t1_epoch >= opl_timeout(0)) {
        opl_t1_run = 0;
        if (!opl_t1_mask) opl_status_flags |= 0x40;
    }
    if (opl_t2_run && g_vtime - opl_t2_epoch >= opl_timeout(1)) {
        opl_t2_run = 0;
        if (!opl_t2_mask) opl_status_flags |= 0x20;
    }
    s = (uint8_t)(opl_status_flags ? (opl_status_flags | 0x80) : 0x00);
    if (g_trace) fprintf(stderr, "opl status -> %02x at %.6f (t1 %d %.6f)\n", s, g_vtime, opl_t1_run, opl_t1_epoch);
    return s;
}


/* The counter is derived from the guest clock, which is also what the video timing
 * uses, so a guest that measures the PIT count between two 3DA events gets a
 * consistent number (FUN_0000_0c0b/0c18/0c38 do exactly that to calibrate the
 * timer).  guest_time_fine() keeps the poll resolution of that clock, so the count
 * advances smoothly instead of in 60-count steps.  A counter latch (an OUT 43h with the
 * channel and the read/write bits both 00, which is what timer_read_counter issues)
 * makes both byte reads return the same instant, like the real 8253. */
static uint32_t pit_live_count(void)
{
    double elapsed = guest_time_fine() - pit_epoch;
    uint32_t ticks = (uint32_t)(elapsed * 1193182.0);
    return (pit_divisor - (ticks % pit_divisor)) & 0xffff;
}

static uint8_t pit_count_byte(int port, int hi)
{
    if (port != 0x40) return 0xff;
    if (pit_latch_phase) {
        uint8_t v = (pit_latch_phase == 1) ? (uint8_t)pit_latch : (uint8_t)(pit_latch >> 8);
        pit_latch_phase = (pit_latch_phase == 1) ? 2 : 0;
        return v;
    }
    uint32_t count = pit_live_count();
    return hi ? (uint8_t)(count >> 8) : (uint8_t)count;
}

uint8_t port_in(uint16_t port)
{
    switch (port) {
    case 0x40: return pit_count_byte(0x40, 0);
    case 0x41: case 0x42: return 0xff;
    case 0x43: return 0xff;
    case 0x60: return kbd_scancode;
    case 0x61: return 0x20;
    case 0x64: return 0x14;
    case 0x201: {                            /* gameport: axis one-shots + buttons */
        joy_reads++;
        if (joy_ticks < 0x100000) joy_ticks++;
        pthread_mutex_lock(&joy_lock);
        struct joy_stick a = joy_sticks[0], b = joy_sticks[1];
        pthread_mutex_unlock(&joy_lock);
        if (!a.active && !b.active) return 0xf0;   /* no gameport: buttons up, axes timed out */
        double dt = (double)joy_ticks * JOY_TICK_US * 1e-6;
        uint8_t v = 0xf0;                    /* bits 4-7 high = buttons released */
        if (a.active) {
            if (dt < joy_pulse(a.x)) v |= 0x01;    /* joystick A X */
            if (dt < joy_pulse(a.y)) v |= 0x02;    /* joystick A Y */
            if (a.buttons & 1) v &= (uint8_t)~0x10;    /* pressed pulls the bit low */
            if (a.buttons & 2) v &= (uint8_t)~0x20;
        }
        if (b.active) {
            if (dt < joy_pulse(b.x)) v |= 0x04;    /* joystick B X */
            if (dt < joy_pulse(b.y)) v |= 0x08;    /* joystick B Y */
            if (b.buttons & 1) v &= (uint8_t)~0x40;
            if (b.buttons & 2) v &= (uint8_t)~0x80;
        }
        if (overlay_owns_buttons()) v |= 0xf0;  /* the port owns the confirm */
        return v;
    }
    case 0x388: return g_no_opl ? 0x06 : opl_status();   /* OPL2 status: timer flags / IRQ */
    case 0x389: return 0;
    case 0x3c6: return 0xff;
    case 0x3c8: case 0x3c9: return 0;
    case 0x3cc: return 0x63;
    case 0x3ce: return gc_index;
    case 0x3cf: return gc[gc_index & 15];
    case 0x3d4: return crtc_index;
    case 0x3d5: return crtc[crtc_index & 63];
    case 0x3d8: case 0x3d9: case 0x3da: case 0x3db:
        host_tick();
        return vga_status();
    case 0x3c0: return attr_index;
    case 0x3c1: return attr[attr_index & 31];
    case 0x3c4: return seq_index;
    case 0x3c5: return seq[seq_index & 7];
    default: return 0xff;
    }
}

void port_out(uint16_t port, uint8_t value)
{
    switch (port) {
    case 0x20: pic_imr = value; break;
    case 0x201: joy_ticks = 0; break;         /* any write triggers the axis one-shots */
    case 0x40:
        if (!pit_write_phase) { pit_low = value; pit_write_phase = 1; }
        else {
            pit_high = value;
            pit_write_phase = 0;
            uint32_t d = (uint32_t)pit_low | ((uint32_t)pit_high << 8);
            pit_divisor = d ? d : 0x10000u;
            pit_epoch = guest_time_fine();
            pit_running = 1;
        }
        break;
    case 0x43:
        pit_write_phase = 0;
        pit_latch_phase = 0;
        /* SC=00 (channel 0) and RW=00: latch the current count for the next two
         * reads, which is what timer_read_counter issues before reading the low and
         * the high byte; a mode-set write (0x36 / 0x30) clears the latch instead. */
        if ((value & 0xf0) == 0x00) {
            pit_latch = pit_live_count();
            pit_latch_phase = 1;
        }
        break;
    case 0x61: break;
    case 0x388: opl_addr = value; break;
    case 0x389: opl_write(opl_addr, value); break;
    case 0x3c2: vga_misc_write(value); break;
    case 0x3c0:
        if (attr_flip) attr[attr_index & 31] = value;
        else attr_index = value & 0x3f;
        attr_flip = !attr_flip;
        break;
    case 0x3c4: seq_index = value; break;
    case 0x3c5:
        if (g_trace) fprintf(stderr, "seq[%d]=%02x frame=%d\n", seq_index & 7, value, frame_count);
        seq[seq_index & 7] = value;
        vga_crt_reload();                  /* the clocking mode sets the character width */
        break;
    case 0x3c7:
    case 0x3c8:
        dac_index = value; dac_component = 0; break;
    case 0x3c9:
        dac_writes++;
        dac[dac_index][dac_component] = value & 0x3f;
        if (++dac_component == 3) { dac_component = 0; dac_index++; }
        break;
    case 0x3ce: gc_index = value; break;
    case 0x3cf: gc[gc_index & 15] = value; break;
    case 0x3d4: crtc_index = value; break;
    case 0x3d5:
        crtc[crtc_index & 63] = value;
        vga_crt_reload();                  /* timing registers feed the beam */
        if (g_trace && (crtc_index == 0x0c || crtc_index == 0x0d))
            fprintf(stderr, "crtc[%02x]=%02x frame=%d scroll=%04x/%04x\n",
                    crtc_index, value, frame_count,
                    MEM16(DG_AT(0x5c4c)), MEM16(DG_AT(0x5c4e)));
        break;
    default: break;
    }
}

void opl_write(uint8_t reg, uint8_t value)
{
    opl_writes++;
    uint8_t old = opl[reg];
    opl[reg] = value;
    if (g_trace) fprintf(stderr, "opl out %02x=%02x at %.6f\n", reg, value, g_vtime);
    if (reg != 0x04) {
        opl_synth_write(reg, value);
        return;
    }
    if (value & 0x80) {                     /* IRQ reset: clears flags, latches masks */
        opl_status_flags = 0;
        opl_t1_mask = (value >> 5) & 1;
        opl_t2_mask = (value >> 6) & 1;
    }
    /* the start bits act on the 0 -> 1 edge, and the preset is what the timer
     * counters are loaded with at that moment */
    if ((value & 1) && !(old & 1)) { opl_t1_run = 1; opl_t1_epoch = g_vtime; }
    else if (!(value & 1)) opl_t1_run = 0;
    if ((value & 2) && !(old & 2)) { opl_t2_run = 1; opl_t2_epoch = g_vtime; }
    else if (!(value & 2)) opl_t2_run = 0;
}

/* ------------------------------------------------------------ host ticking --- */
/* Time is a virtual counter advanced by the recompiled code itself, so the guest
 * sees the CPU speed the machine model describes (a 1994 PC, not the host) and a
 * headless run is deterministic and as fast as the host allows.  --wall/-windowed
 * keeps that clock but paces it to the wall clock, so the game plays at its
 * original speed; the guest still measures time the way its delay loops expect. */
static double last_poll, frame_accum;
static int    tick_count;
static unsigned long long outer_polls;
static unsigned long last_vga_writes;
static int    last_stall_ticks;
static int    poll_skip;
static int    stall_frames;
static int    tick_count_public;
static double wall_start;

/* PIT channel 0 raises IRQ0 once every `pit_divisor` counts of its 1.193182 MHz
 * input, counted from the write that programmed it; after one request it stays
 * quiet until it is programmed again.  That is what the game relies on: its tick
 * handler waits for the vertical retrace (FUN_0000_091d) and only then reprograms
 * the divisor (FUN_0000_0bfa), so the next period starts at the top of a frame.
 * The measured divisor is 398 blanking pulses plus the vertical blanking interval
 * the measurement starts in, i.e. 13.8 ms - a little under one frame - so every tick
 * lands on a retrace: one game step per displayed frame, 70.09 Hz.
 *
 * Delivering the tick from a free-running rate (dt * 1.193182e6 / divisor, as this
 * file did before) ignores that re-arming and gives the bare divisor rate instead;
 * with the old 100 us display-enable period that was 23.9 Hz and the game moved at
 * about a third of its speed.  The counter's phase is what makes it follow the CRT. */
static void run_timer_isr(void);

static void pit_deliver_ticks(void)
{
    double period = (double)pit_divisor / 1193182.0;
    if (period < 1e-6) period = 1e-6;
    if (pit_running && guest_time_fine() - pit_epoch >= period) {
        pit_running = 0;
        pit_irq_pending = 1;
    }
    if (pit_irq_pending && g_iflag) {
        pit_irq_pending = 0;
        run_timer_isr();
    }
}

static void host_pace(void)
{
    if (g_pace_after_frames && frame_count < g_pace_after_frames) {
        wall_start = 0.0;                   /* re-synchronise when pacing resumes */
        return;
    }
    double now = now_seconds();
    if (wall_start == 0.0) wall_start = now - g_vtime;
    double target = now - wall_start;
    double ahead = g_vtime - target;
    if (ahead <= 0.001) return;
    if (ahead > 0.02) ahead = 0.02;
    struct timespec ts;
    ts.tv_sec = 0;
    ts.tv_nsec = (long)(ahead * 1e9);
    nanosleep(&ts, NULL);
}

int timer_ticks(void) { return tick_count_public; }

/* guest frames run so far (the counter --frames and --fast-until count) */
int machine_frames(void) { return frame_count; }

/* The guest clock advances one g_time_quantum per 64 polls, which is too coarse for
 * the video status register and the PIT counter: the game measures the length of
 * horizontal blanking pulses against the timer to calibrate its tick rate
 * (FUN_0000_0c38).  This is the same clock with the poll resolution kept, so both
 * the CRT and the counter see sub-quantum time and agree with each other. */
double guest_time_fine(void)
{
    return (double)poll_calls * (g_time_quantum / 64.0);
}

static volatile int exit_requested;

void machine_request_exit(void) { exit_requested = 1; }

static void machine_tick_count(void);

static void run_timer_isr(void)
{
    uint16_t off = MEM16(0x20), seg = MEM16(0x22);
    if (off != 0 && seg == g_cs) {
        uint8_t saved_if = g_iflag;
        tick_count++;
        tick_count_public = tick_count;
        guest_call(off);
        g_iflag = saved_if;          /* the handler's IRET restores the interrupted flags */
    }
    /* FUN_0000_0bfa reprograms the divisor at the end of the handler, which re-arms
     * the counter at the top of the frame.  If nobody handled the request (no handler
     * installed yet) the counter simply keeps counting. */
    if (!pit_running) {
        pit_epoch = guest_time_fine();
        pit_running = 1;
    }
}

static uint8_t ascii_of_scancode(uint8_t sc)
{
    if (sc >= 0x02 && sc <= 0x0b) return (uint8_t)('1' + (sc - 0x02));
    if (sc == 0x0c) return '-';
    if (sc == 0x0d) return '=';
    if (sc >= 0x10 && sc <= 0x19) return (uint8_t)('q' + (sc - 0x10));
    if (sc >= 0x1e && sc <= 0x26) return (uint8_t)('a' + (sc - 0x1e));
    if (sc >= 0x2c && sc <= 0x32) return (uint8_t)('z' + (sc - 0x2c));
    switch (sc) {
    case 0x01: return 0x1b;
    case 0x0e: return 0x08;
    case 0x0f: return 0x09;
    case 0x1c: return 0x0d;
    case 0x39: return ' ';
    default:   return 0;
    }
}

void machine_schedule_press(int frame, int scancode, int hold)
{
    if (press_count >= MAX_PRESS) return;
    presses[press_count].frame = frame;
    presses[press_count].scan = scancode;
    presses[press_count].hold = hold > 0 ? hold : 6;
    press_count++;
}

/* Scheduled key presses keyed on the poll counter instead of the frame counter
 * (--press-poll).  host_poll() is called at every backward branch, so this pins the
 * press to the exact point in the program's inner loops where the windowed frontend
 * delivered it, which is what a nondeterministic input-timing bug needs to be
 * reproduced and then compared against the oracle. */
struct poll_press {
    unsigned long long at, release_at;
    int scan;
};
static struct poll_press poll_presses[MAX_PRESS];
static int poll_press_count;

void machine_schedule_press_poll(unsigned long long at, int scancode, unsigned long long hold)
{
    if (poll_press_count >= MAX_PRESS) return;
    poll_presses[poll_press_count].at = at;
    poll_presses[poll_press_count].release_at = at + (hold ? hold : 2000);
    poll_presses[poll_press_count].scan = scancode;
    poll_press_count++;
}

static void deliver_poll_presses(void)
{
    for (int i = 0; i < poll_press_count; i++) {
        if (poll_presses[i].at && poll_calls >= poll_presses[i].at) {
            poll_presses[i].at = 0;
            kbd_push_ascii((uint8_t)poll_presses[i].scan,
                           ascii_of_scancode((uint8_t)poll_presses[i].scan));
        }
        if (poll_presses[i].release_at && poll_calls >= poll_presses[i].release_at) {
            poll_presses[i].release_at = 0;
            kbd_push((uint8_t)(poll_presses[i].scan | 0x80));
        }
    }
}

/* The windowed frontend posts scancodes from the window thread; the guest thread
 * delivers them inside host_poll(), where it is safe to run the guest's int 9. */
#define INJ_SIZE 64
static uint8_t inj_buf[INJ_SIZE];
static atomic_int inj_head, inj_tail;

void input_inject(uint8_t scancode)
{
    int head = atomic_load_explicit(&inj_head, memory_order_relaxed);
    int next = (head + 1) & (INJ_SIZE - 1);
    if (next == atomic_load_explicit(&inj_tail, memory_order_acquire)) return;
    inj_buf[head] = scancode;
    atomic_store_explicit(&inj_head, next, memory_order_release);
}

static void deliver_injected(void)
{
    int tail = atomic_load_explicit(&inj_tail, memory_order_relaxed);
    /* Leave the transitions queued while IRQs are disabled. kbd_push() cannot
     * call the guest handler then, and losing a break code leaves a key held. */
    while (g_iflag && tail != atomic_load_explicit(&inj_head, memory_order_acquire)) {
        uint8_t sc = inj_buf[tail];
        tail = (tail + 1) & (INJ_SIZE - 1);
        atomic_store_explicit(&inj_tail, tail, memory_order_release);
        kbd_push(sc);
    }
}

/* Called from every backward branch of the recompiled code and from the game's
 * vretrace polling, so hardware interrupts reach the guest even in tight loops.
 * The clock is only sampled every 64th call to keep the cost negligible. */
void host_poll(void)
{
    poll_calls++;
    if (replay_active && poll_calls - replay_poll_base > replay_budget) {
        printf("replay: poll budget %llu reached inside fn_%06x\n", replay_budget, g_fun);
        replay_result = 2;
        replay_polls_used = poll_calls - replay_poll_base;
        g_exit_code = 96;
        in_host_tick = 0;
        longjmp(g_exit_jmp, 1);
    }
    if (++poll_skip < 64) return;
    poll_skip = 0;
    g_vtime += g_time_quantum;
    if (g_wall_clock) host_pace();
    /* interrupt handlers run inside this call and may wait for the video
       retrace, so virtual time keeps advancing there - only the services below
       are what must not nest */
    if (in_host_tick) return;
    in_host_tick = 1;
    outer_polls++;

    double now = g_vtime;
    if (last_poll == 0.0) last_poll = now;
    double dt = now - last_poll;
    last_poll = now;
    sound_advance(dt);
    vga_frame_poll();                    /* the picture the frontend renders */

    pit_deliver_ticks();
    deliver_injected();
    deliver_poll_presses();

    if (g_trace) {
        static uint16_t last_ds;
        static int ds_reports;
        if (R16(0x106) != last_ds) {
            if (ds_reports++ < 40)
                printf("ds: %04x -> %04x at fn_%06x\n", last_ds, R16(0x106), g_fun);
            last_ds = R16(0x106);
        }
    }

    frame_accum += dt;
    if (frame_accum >= vga_frame_period()) {
        frame_accum -= vga_frame_period();
        if (frame_accum >= vga_frame_period() || frame_accum < 0.0) frame_accum = 0;
        frame_count++;
        settings_poll();                 /* the OPTIONS page changed a value? */
        overlay_tick();                  /* the port's own menu, if it is up */
        for (int i = 0; i < press_count; i++) {
            if (presses[i].frame == frame_count)
                kbd_push_ascii((uint8_t)presses[i].scan, ascii_of_scancode((uint8_t)presses[i].scan));
            if (presses[i].frame + presses[i].hold == frame_count)
                kbd_push((uint8_t)(presses[i].scan | 0x80));   /* break code */
        }
        for (int i = 0; i < mouse_ev_count; i++) {
            if (mouse_evs[i].frame == frame_count) {
                /* a scripted mouse also drives the port's menu cursor (guest pixels) */
                overlay_pointer_move(mouse_evs[i].dx * 16, mouse_evs[i].dy * 16);
                mouse_post(mouse_evs[i].dx, mouse_evs[i].dy, mouse_evs[i].buttons);
            }
            if (mouse_evs[i].buttons && mouse_evs[i].frame + mouse_evs[i].hold == frame_count)
                mouse_post(0, 0, 0);                       /* release */
        }
        for (int i = 0; i < joy_ev_count; i++) {
            if (joy_evs[i].frame == frame_count) {
                if (joy_evs[i].stick) joy_post2(joy_evs[i].x, joy_evs[i].y, joy_evs[i].buttons);
                else joy_post(joy_evs[i].x, joy_evs[i].y, joy_evs[i].buttons);
            }
            if (joy_evs[i].buttons && joy_evs[i].frame + joy_evs[i].hold == frame_count) {
                /* release the buttons */
                if (joy_evs[i].stick) joy_post2(joy_evs[i].x, joy_evs[i].y, 0);
                else joy_post(joy_evs[i].x, joy_evs[i].y, 0);
            }
        }
        /* A guest that waits for the timer interrupt (the intro and menu loops spend
         * most of their time in the tick wait) does not write to the screen, so a stall
         * is only reported when neither the video output nor the tick counter moved. */
        if (vga_write_count != last_vga_writes || tick_count != last_stall_ticks) {
            last_vga_writes = vga_write_count;
            last_stall_ticks = tick_count;
            stall_frames = 0;
        } else if (++stall_frames == 60) {
            printf("machine: guest stalled in fn_%06x at frame %d\n", g_fun, frame_count);
            print_calltrace();
            print_hits();
        }
        if (g_mem_hash) {
            uint32_t h = 2166136261u;
            for (uint32_t a = 0; a < 0xa0000u; a++) { h ^= g_mem[a]; h *= 16777619u; }
            printf("hash %d ram=%08x vga=%08x polls=%llu ticks=%d\n", frame_count, h,
                   vga_state_hash(), poll_calls, tick_count_public);
        }
        if (sample_any) {
            int first = 1;
            for (int k = 0; k < MAX_SAMPLE; k++) {
                if (!samples[k].on) continue;
                if (frame_count < samples[k].from) continue;
                if (samples[k].to >= 0 && frame_count > samples[k].to) continue;
                if (first) { printf("sample %d", frame_count); first = 0; }
                for (uint32_t i = 0; i < samples[k].len; i++)
                    printf(" %02x", mem_read8(samples[k].addr + i));
                printf(" |");
            }
            if (!first) printf("\n");
        }
        if (g_dump_every > 0 && frame_count >= g_dump_from
            && (frame_count % g_dump_every) == 0) {
            char path[600];
            if (g_dump_capture)
                snprintf(path, sizeof path, "%s/cap_%04d.ppm", g_dump_dir, frame_count);
            else
                snprintf(path, sizeof path, "%s/frame_%04d.ppm", g_dump_dir, frame_count);
            if (g_dump_capture) vga_dump_capture(path);
            else vga_dump_ppm(path);
        }
        if (exit_requested || (g_max_frames > 0 && frame_count >= g_max_frames)) {
            g_exit_code = 0;
            in_host_tick = 0;
            longjmp(g_exit_jmp, 1);
        }
        machine_tick_count();
    }
    in_host_tick = 0;
}

/* The guest reads the interrupt vector table and the BIOS data area directly
 * (the memory-size / delay calibration multiplies the int 0 and int 2 vector words),
 * so both are filled with the values DOS would have provided.  Every vector points
 * at an IRET in the BIOS segment; the ones the runtime services are replaced when
 * the guest installs its own handlers or calls through dos_int(). */
static void ivt_setup(void)
{
    for (int v = 0; v < 256; v++) {
        g_mem[v * 4 + 0] = 0x00;               /* offset 0x0100 */
        g_mem[v * 4 + 1] = 0x01;
        g_mem[v * 4 + 2] = 0x00;               /* segment 0xf000 */
        g_mem[v * 4 + 3] = 0xf0;
    }
    g_mem[0xf0000 + 0x100] = 0xcf;             /* IRET */

    MEMW16(0x410, 0x0021);                     /* equipment: 80x25 colour, one disk */
    MEMW16(0x413, 640);                        /* base memory in KiB */
    MEMW16(0x41a, 0x1e);                       /* keyboard buffer empty */
    MEMW16(0x41c, 0x1e);
    MEMW16(0x449, 0x13);                       /* current video mode */
    MEMW16(0x44a, 320);                        /* columns */
    MEMW16(0x44c, 0x8000);                     /* regen buffer size */
    MEMW16(0x463, 0x3d4);                      /* CRTC base port */
    g_mem[0x465] = 0x29;                       /* mode control register */
    g_mem[0x484] = 24;                         /* rows - 1 */
    MEMW16(0x485, 16);                         /* character height */
    MEMW16(0x475, 1);                          /* hard disks */
}

void machine_tick_count(void)
{
    /* BIOS tick counter at 0x40:0x6c, 18.2 ticks per second */
    uint32_t t = (uint32_t)(g_vtime * 18.2065);
    MEMW32(0x46c, t);
}

static void psp_setup(uint16_t psp_seg)
{
    uint32_t base = (uint32_t)psp_seg * 16;
    memset(g_mem + base, 0, 0x100);
    g_mem[base + 0] = 0xcd;                 /* int 20h */
    g_mem[base + 1] = 0x20;
    MEMW16(base + 2, 0x9fff);
    g_mem[base + 5] = 0xcd;                 /* int 21h / retf, used by delay loops */
    g_mem[base + 6] = 0x21;
    g_mem[base + 7] = 0xcb;
    MEMW16(base + 0x2c, 0);
    g_mem[base + 0x80] = 0;
    g_mem[base + 0x81] = 0x0d;
}

void machine_reset_registers(void)
{
    memset(g_regs, 0, 0x400);
    R16(0x102) = g_cs;                      /* CS */
    R16(0x106) = (uint16_t)(g_cs + 0x0ffd); /* DS, replaced by the relocated startup */
    R16(0x104) = (uint16_t)(g_cs + 0x1c1a); /* SS */
    R16(0x010) = 0x0400;                    /* SP */
    R16(0x100) = 0x0f00;                    /* ES = PSP */
}

/* ---------------------------------------------------------------- booting --- */
/* Loads a program image and applies its layout (the dgroup segment, the entry IP and
 * the relocations the original startup code would have performed).  The image is
 * ordinary memory, so a distribution can boot it straight out of its data file. */
static int boot_image(const void *image, size_t size, const char *layout_text,
                      uint16_t load_segment)
{
    uint32_t base = (uint32_t)load_segment * 16;
    if (size == 0 || base + (uint32_t)size >= MEM_SIZE) return -1;
    memcpy(g_mem + base, image, size);

    g_cs = load_segment;
    vga_init();
    ivt_setup();
    psp_setup(0x0f00);

    unsigned entry_ip = 0x10;
    for (const char *p = layout_text; p && *p; ) {
        char line[256];
        size_t k = 0;
        while (*p && *p != '\n' && k + 1 < sizeof line) line[k++] = *p++;
        while (*p && *p != '\n') p++;
        if (*p == '\n') p++;
        line[k] = 0;
        unsigned site, value;
        if (sscanf(line, "dgroup=0x%x", &site) == 1) g_dgroup = (uint16_t)site;
        if (sscanf(line, "ip=0x%x", &site) == 1) entry_ip = site;
        if (sscanf(line, "reloc=0x%x,0x%x", &site, &value) == 2)
            MEMW16(base + site, (uint16_t)(MEM16(base + site) + load_segment));
    }

    machine_reset_registers();
    /* everything below the data segment is code the recompilation cannot rewrite */
    code_lo = base;
    code_hi = g_dgroup ? (uint32_t)(g_cs + g_dgroup) * 16u : base + (uint32_t)size;
    watch_init();
    guest_reset((uint16_t)entry_ip);
    /* a joystick posted for frame 0 is the position the game's startup probe
       (FUN_0000_0e7c) takes as the stick's centre; it measures both ports */
    for (int i = 0; i < joy_ev_count; i++) {
        if (joy_evs[i].frame > 0) continue;
        if (joy_evs[i].stick) joy_post2(joy_evs[i].x, joy_evs[i].y, joy_evs[i].buttons);
        else joy_post(joy_evs[i].x, joy_evs[i].y, joy_evs[i].buttons);
    }
    pit_epoch = guest_time_fine();
    /* settings.ini holds the OPTIONS page of PART2; PART1 has no such table (the
     * words would land past its image), so only patch where they exist */
    if ((uint32_t)(g_cs + g_dgroup) * 16u + 0x8704u <= base + (uint32_t)size)
        settings_apply();
    return 0;
}

/* the whole file in memory (malloc'd, NUL-terminated so a layout reads as text) */
static char *read_whole_file(const char *path, size_t *size)
{
    FILE *f = fopen(path, "rb");       /* binary: a text-mode fread stops short of the size */
    if (!f) return NULL;
    if (fseek(f, 0, SEEK_END) != 0) { fclose(f); return NULL; }
    long len = ftell(f);
    if (len < 0 || fseek(f, 0, SEEK_SET) != 0) { fclose(f); return NULL; }
    char *buf = malloc((size_t)len + 1);
    if (!buf) { fclose(f); return NULL; }
    if (fread(buf, 1, (size_t)len, f) != (size_t)len) { free(buf); fclose(f); return NULL; }
    fclose(f);
    buf[len] = 0;
    if (size) *size = (size_t)len;
    return buf;
}

int machine_boot(const char *image_path, const char *layout_path, uint16_t load_segment)
{
    size_t size = 0;
    char *image = read_whole_file(image_path, &size);
    if (!image) { fprintf(stderr, "cannot open %s\n", image_path); return -1; }
    char *layout = layout_path ? read_whole_file(layout_path, NULL) : NULL;
    int rc = boot_image(image, size, layout, load_segment);
    free(image);
    free(layout);
    return rc;
}

int machine_boot_image(const void *image, size_t size, const char *layout_text,
                       uint16_t load_segment)
{
    return boot_image(image, size, layout_text, load_segment);
}

/* ------------------------------------------------------------- div guard --- */
static unsigned long div_errors;

unsigned div_guard_zero(unsigned d)
{
    if (d) return d;
    if (div_errors++ < 4)
        printf("machine: divide by zero in fn_%06x\n", g_fun);
    return 1;
}

/* --------------------------------------------------------------- reboot --- */
/* The windowed frontend runs two programs in one process, the way TUBWORLD.BAT ran
 * PART1 (the logo screen) and then PART2 (the game).  Between them the machine is
 * rebooted: everything below the program - RAM, the devices, the DOS layer, the
 * timers, the input and the counters - goes back to the value a fresh process
 * starts with.  What a reboot does not touch is configuration: the frontend options
 * (--frames, --press, --music, the dump paths), the DOS roots, the settings, and the
 * positions the host last posted for the mouse, the joystick and the keyboard queue,
 * which are wires to the outside world rather than machine state. */
static void host_state_reset(void)
{
    memset(g_mem, 0, sizeof g_mem);
    memset(g_regs, 0, sizeof g_regs);
    g_dgroup = 0;
    g_vtime = 0.0;
    g_fun = 0;
    g_entry = 0;
    g_iflag = 1;
    g_exit_code = 0;
    exit_requested = 0;
    memset(g_calltrace, 0, sizeof g_calltrace);
    g_calltrace_pos = 0;
    memset(g_outer_trace, 0, sizeof g_outer_trace);
    g_outer_pos = 0;
    memset(g_hits, 0, sizeof g_hits);
    code_writes = 0;
    code_lo = code_hi = 0;
    div_errors = 0;
    ship_watch_have_x = ship_watch_have_y = 0;
    ship_steps = 0;

    /* guest clock, frame counter and the timers driven from it */
    frame_count = 0;
    poll_calls = 0;
    outer_polls = 0;
    poll_skip = 0;
    in_host_tick = 0;
    last_poll = 0.0;
    frame_accum = 0.0;
    wall_start = 0.0;
    stall_frames = 0;
    last_vga_writes = 0;
    last_stall_ticks = 0;
    tick_count = 0;
    tick_count_public = 0;
    pit_low = pit_high = 0;
    pit_write_phase = 0;
    pit_divisor = 0x10000u;
    pit_epoch = 0.0;
    pit_running = 1;
    pit_irq_pending = 0;
    pit_latch = 0;
    pit_latch_phase = 0;
    pic_imr = 0;
    dac_writes = 0;

    /* input */
    kbd_scancode = 0;
    kbd_xlat_status = 0;
    /* Discard queued input at reboot without writing the window thread's head. */
    atomic_store_explicit(&inj_tail,
                          atomic_load_explicit(&inj_head, memory_order_acquire),
                          memory_order_release);
    mouse_x = 160;
    mouse_y = 100;
    mouse_buttons = 0;
    mouse_post_dx = mouse_post_dy = mouse_post_buttons = 0;
    mouse_mvx = mouse_mvy = 0;
    mouse_motion_calls = mouse_units = 0;
    mouse_polls = 0;
    joy_ticks = 0;
    joy_reads = 0;

    /* OPL2 */
    memset(opl, 0, sizeof opl);
    opl_addr = 0;
    opl_status_flags = 0;
    opl_t1_mask = opl_t2_mask = 0;
    opl_t1_run = opl_t2_run = 0;
    opl_t1_epoch = opl_t2_epoch = 0.0;
    opl_writes = 0;
    opl_effect_reset();

    /* the devices and the DOS layer */
    vga_reset();
    dos_reset();
    bios_reset();
}

int machine_reboot(const char *image_path, const char *layout_path, uint16_t load_segment)
{
    printf("machine: reboot\n");
    host_state_reset();
    return machine_boot(image_path, layout_path, load_segment);
}

int machine_reboot_image(const void *image, size_t size, const char *layout_text,
                         uint16_t load_segment)
{
    printf("machine: reboot\n");
    host_state_reset();
    return boot_image(image, size, layout_text, load_segment);
}

/* --------------------------------------------------------------- watchdog --- */
/* A monitor thread samples the generated code's current function so a guest that
 * spins without touching any port can still be located. */
static volatile int monitor_run;
static pthread_t    monitor_tid;

static void *monitor_thread(void *arg)
{
    (void)arg;
    unsigned long last_writes = vga_write_count;
    int frozen = 0;
    while (monitor_run) {
        struct timespec ts = { 1, 0 };
        if (nanosleep(&ts, NULL) != 0) break;
        if (!monitor_run) break;
        unsigned long w = vga_write_count;
        if (w == last_writes) frozen++; else frozen = 0;
        last_writes = w;
        printf("watchdog: fn_%06x frame=%d writes=%lu outer=%06x%s\n", g_fun, frame_count, w,
               g_outer_trace[(g_outer_pos - 1) & (OUTER_TRACE - 1)],
               frozen ? " (no video output)" : "");
        {   /* the return addresses on the guest stack name the active call chain */
            uint16_t ss = R16(0x104), sp = R16(0x10);
            printf("          ss:sp=%04x:%04x stack:", ss, sp);
            for (int i = 0; i < 14; i++)
                printf(" %04x", MEM16((uint32_t)ss * 16u + (uint16_t)(sp + 2 * i)));
            printf("\n");
        }
        fflush(stdout);
    }
    return NULL;
}

void host_tick(void) { host_poll(); }

void machine_run(void)
{
    int replay = state_in_path[0] != 0;
    if (g_watchdog) {
        monitor_run = 1;
        pthread_create(&monitor_tid, NULL, monitor_thread, NULL);
    }
    if (replay) {
        if (setjmp(g_exit_jmp) == 0) {
            run_replay();
        } else {
            replay_active = 0;
            if (replay_result != 2) replay_result = 3;   /* the guest left through a longjmp */
            replay_polls_used = poll_calls - replay_poll_base;
        }
        print_replay_report();
        if (state_out_path[0])
            machine_state_write_file(state_out_path, replay_target, R16(0x10));
    } else {
        if (setjmp(g_exit_jmp) == 0) guest_start();
        if (record_count) printf("state: recorded %d function entries\n", record_count);
    }
    monitor_run = 0;
    printf("machine: exit %d in fn_%06x after %d timer ticks, %d frames, %lu vga writes, %llu polls (outer %llu, vtime %.3f s)\n", g_exit_code, g_fun, tick_count, frame_count, vga_write_count, poll_calls, outer_polls, g_vtime);
    printf("  ivt8=%04x:%04x ivt9=%04x:%04x cs=%04x ticks=%d polls=%llu\n", MEM16(0x22), MEM16(0x20), MEM16(0x26), MEM16(0x24), g_cs, tick_count, poll_calls);
    printf("  regs: ax=%04x bx=%04x cx=%04x dx=%04x si=%04x di=%04x bp=%04x sp=%04x ds=%04x es=%04x ss=%04x flags=%04x\n",
           R16(0x00), R16(0x0c), R16(0x04), R16(0x08), R16(0x18), R16(0x1c),
           R16(0x14), R16(0x10), R16(0x106), R16(0x100), R16(0x104), R16(0x200));
    print_calltrace();
    print_hits();
    printf("  vga writes=%lu nonzero=%lu off=%lx..%lx\n", vga_write_count, vga_nz_writes, vga_min_off, vga_max_off);
    printf("  frames latched=%lu changed=%lu (displayed size %dx%d)\n", vga_latch_count, vga_frame_changes, vga_width(), vga_height());
    printf("  vram nonzero bytes=%lu  video_seg=%04x\n", vga_nz_bytes(), MEM16(DG_AT(0x63b6)));
    printf("  dac_writes=%lu video_mode=%02x attr=", dac_writes, video_mode);
    for (int i = 0; i < 16; i++) printf("%02x ", attr[i]);
    { int nzp = 0; for (int i = 0; i < 256; i++) if (dac[i][0] | dac[i][1] | dac[i][2]) nzp++; printf("\n  palette entries set=%d", nzp); }
    printf("\n  dac=");
    for (int i = 0; i < 8; i++) printf("%d/%d/%d ", dac[i][0], dac[i][1], dac[i][2]);
    printf("\n  gfx: cb=%04x line=%04x scroll=%04x/%04x flag=%02x inisr=%02x\n", MEM16(DG_AT(0x5c4a)), MEM16(DG_AT(0x5c44)), MEM16(DG_AT(0x5c4c)), MEM16(DG_AT(0x5c4e)), MEM8(DG_AT(0x5c50)), MEM8(DG_AT(0x5c51)));
    printf("\n  game: mode=%02x players=%02x state=%04x spawn_table=%04x level=%02x menu=%02x\n", MEM8(DG_AT(0x103)), MEM8(DG_AT(0x52c2)), MEM16(DG_AT(0x52bc)), MEM16(DG_AT(0x6b70)), MEM8(DG_AT(0x63b5)), MEM8(DG_AT(0x8450)));
    settings_poll();
    settings_print();
    overlay_print();
    music_print();
    printf("\n  sound: present=%04x mode=%02x opl_writes=%lu status=%02x opl[2]=%02x opl[4]=%02x\n", MEM16(DG_AT(0x52c0)), MEM8(DG_AT(0x101)), opl_writes, opl_status(), opl[2], opl[4]);
    {
        int audio_open; unsigned long audio_writes, audio_errors, audio_starved;
        double audio_seconds;
        sound_playback_stats(&audio_open, &audio_writes, &audio_errors, &audio_starved,
                             &audio_seconds);
        if (audio_open || audio_writes || audio_errors)
            printf("  audio: out=%d writes=%lu errors=%lu starved=%lu played=%.2fs\n",
                   audio_open, audio_writes, audio_errors, audio_starved, audio_seconds);
    }
    printf("\n  mouse: driver=%02x x=%d y=%d buttons=%02x polls=%lu motion=%lu/%lu units\n",
           MEM8(DG_AT(0x5db0)), mouse_x, mouse_y, mouse_buttons, mouse_polls,
           mouse_motion_calls, mouse_units);
    pthread_mutex_lock(&joy_lock);
    struct joy_stick a = joy_sticks[0], b = joy_sticks[1];
    pthread_mutex_unlock(&joy_lock);
    printf("\n  joy: active=%d x=%d y=%d buttons=%02x reads=%lu guest axes=%02x dir1=%02x dir2=%02x"
           " centre=%04x/%04x cur=%04x/%04x\n",
           a.active, a.x, a.y, a.buttons, joy_reads,
           MEM8(DG_AT(0x5da4)), MEM8(DG_AT(0x5da5)), MEM8(DG_AT(0x5da6)),
           MEM16(DG_AT(0x5d94)), MEM16(DG_AT(0x5d96)), MEM16(DG_AT(0x5d9c)), MEM16(DG_AT(0x5d9e)));
    printf("  joy2: active=%d x=%d y=%d buttons=%02x centre=%04x/%04x cur=%04x/%04x\n",
           b.active, b.x, b.y, b.buttons,
           MEM16(DG_AT(0x5d98)), MEM16(DG_AT(0x5d9a)), MEM16(DG_AT(0x5da0)), MEM16(DG_AT(0x5da2)));
    printf("\n  seq=");
    for (int i = 0; i < 5; i++) printf("%02x ", seq[i]);
    printf("\n  writes: chain=%lu planar=%lu mode=%lu/%lu/%lu/%lu alu=%lu/%lu/%lu/%lu rot=%lu/%lu/%lu/%lu/%lu/%lu/%lu/%lu bitmask=%lu setreset=%lu\n",
           vga_chain_writes, vga_planar_writes,
           vga_mode_count[0], vga_mode_count[1], vga_mode_count[2], vga_mode_count[3],
           vga_alu_count[0], vga_alu_count[1], vga_alu_count[2], vga_alu_count[3],
           vga_rotate_count[0], vga_rotate_count[1], vga_rotate_count[2], vga_rotate_count[3],
           vga_rotate_count[4], vga_rotate_count[5], vga_rotate_count[6], vga_rotate_count[7],
           vga_bitmask_count, vga_setreset_count);
    printf("\n  gc=");
    for (int i = 0; i < 9; i++) printf("%02x ", gc[i]);
    printf("\n");
    fflush(stdout);
}

void machine_shutdown(void) {}

int machine_dump_mem(uint32_t addr, int len, const char *path)
{
    FILE *f = fopen(path, "wb");
    if (!f) return -1;
    for (int i = 0; i < len; i++) fputc(mem_read8(addr + (uint32_t)i), f);
    return fclose(f);
}

/* the recompiled code calls these when control leaves a function unexpectedly */
#ifndef ORACLE
void jump_out(uint16_t offset)
{
    /* tail jump into another function: continue there */
    guest_call(offset);
}
#endif

void bad_call(uint16_t offset)
{
    fprintf(stderr, "machine: bad call to %04x:0000\n", offset);
    fflush(stderr);
    g_exit_code = 99;
    longjmp(g_exit_jmp, 1);
}

/* The program calls into the middle of a function (shared tails, script handlers
 * loaded from pointer tables) at an address that is not an instruction of it - the
 * analysis has the wrong function start or the data table points at a slightly
 * different address.  Report each one once; the fix is to add the address as a
 * function entry point in tools/ghidra/entries/<target>.txt. */
void bad_entry(uint16_t offset)
{
    static uint16_t seen[64];
    static int n;
    for (int i = 0; i < n; i++) if (seen[i] == offset) return;
    if (n < (int)(sizeof seen / sizeof seen[0])) seen[n++] = offset;
    printf("machine: entry %04x is not an instruction of fn_%06x (from", offset, g_fun);
    for (int i = 10; i > 0; i--)
        printf(" %06x", g_calltrace[(g_calltrace_pos - i - 1) & (CALLTRACE - 1)]);
    printf(")\n");
}

/* ---------------------------------------------- per-function state fixtures ---
 * A fixture is the whole machine state when one function was entered, so that the
 * function can be replayed alone - in this build or in the other one - and its
 * result compared byte for byte (docs/oracle.md, "Per-function harness").  Three
 * ways to use it:
 *
 *   --state-dir DIR            record every function entry of a normal run
 *   --call ADDR --state-out F  record the entry of one function
 *   --call ADDR --state F      replay that function from the fixture, then write
 *                              the resulting state (--state-out) for the diff
 *
 * Replaying from the entry of a function starts the machine at a recorded point of
 * a real run, so the function sees exactly the registers, memory, video card, timer
 * phase and DOS state it saw in the original. */
void machine_state_in(const char *path)
{
    snprintf(state_in_path, sizeof state_in_path, "%s", path);
}

void machine_state_out(const char *path)
{
    snprintf(state_out_path, sizeof state_out_path, "%s", path);
}

void machine_record_state_dir(const char *dir)
{
    snprintf(record_dir, sizeof record_dir, "%s", dir);
}

void machine_record_state_call(uint32_t addr, const char *path)
{
    record_one_addr = addr;
    snprintf(record_one_path, sizeof record_one_path, "%s", path);
}

void machine_set_replay_budget(unsigned long long polls)
{
    replay_budget = polls;
}

/* Replay a function other than the one the fixture was recorded at: the state is a
 * real machine state, the entry point is ours.  That is how a function no recorded
 * run enters can still be compared between the builds ("synthetic entry"). */
static uint32_t override_target;            /* 0 = take the fixture's own target */

void machine_override_target(uint32_t addr)
{
    override_target = addr;
}

int machine_state_write_file(const char *path, uint32_t target_ip, uint32_t entry_sp)
{
    StateOut *s = state_out_open(path, target_ip, entry_sp, (uint32_t)frame_count);
    if (!s) return -1;
#define F(n, v) state_out_field(s, n, 0, &(v), (uint32_t)sizeof(v))
    state_out_field(s, "regs", 0, g_regs, (uint32_t)sizeof g_regs);
    state_out_field(s, "mem", 1, g_mem, (uint32_t)sizeof g_mem);
    F("cpu.cs", g_cs);
    F("cpu.dgroup", g_dgroup);
    F("cpu.iflag", g_iflag);
    F("cpu.entry", g_entry);
    F("clock.polls", poll_calls);
    F("clock.quantum", g_time_quantum);
    F("clock.last_poll", last_poll);
    F("clock.frame_accum", frame_accum);
    F("clock.frames", frame_count);
    F("clock.ticks", tick_count);
    F("clock.outer_polls", outer_polls);
    F("pit.low", pit_low);
    F("pit.high", pit_high);
    F("pit.write_phase", pit_write_phase);
    F("pit.divisor", pit_divisor);
    F("pit.epoch", pit_epoch);
    F("pit.running", pit_running);
    F("pit.irq_pending", pit_irq_pending);
    F("pit.latch", pit_latch);
    F("pit.latch_phase", pit_latch_phase);
    F("pic.imr", pic_imr);
    F("opl.addr", opl_addr);
    F("opl.status_flags", opl_status_flags);
    F("opl.t1_mask", opl_t1_mask);
    F("opl.t2_mask", opl_t2_mask);
    F("opl.t1_run", opl_t1_run);
    F("opl.t2_run", opl_t2_run);
    F("opl.t1_epoch", opl_t1_epoch);
    F("opl.t2_epoch", opl_t2_epoch);
    F("opl.writes", opl_writes);
    state_out_field(s, "opl.regs", 0, opl, (uint32_t)sizeof opl);
    F("kbd.scancode", kbd_scancode);
    F("kbd.xlat_status", kbd_xlat_status);
    F("mouse.x", mouse_x);
    F("mouse.y", mouse_y);
    F("mouse.mvx", mouse_mvx);
    F("mouse.mvy", mouse_mvy);
    F("mouse.buttons", mouse_buttons);
    F("mouse.polls", mouse_polls);
    F("joy.x", joy_sticks[0].x);
    F("joy.y", joy_sticks[0].y);
    F("joy.buttons", joy_sticks[0].buttons);
    F("joy.active", joy_sticks[0].active);
    F("joy2.x", joy_sticks[1].x);
    F("joy2.y", joy_sticks[1].y);
    F("joy2.buttons", joy_sticks[1].buttons);
    F("joy2.active", joy_sticks[1].active);
    F("joy.ticks", joy_ticks);
#undef F
    vga_state_write(s);
    dos_state_write(s);
    bios_state_write(s);
    return state_out_close(s);
}

int machine_state_read_file(const char *path)
{
    StateIn *s = state_in_open(path);
    if (!s) return -1;
    replay_target = (uint16_t)state_in_target(s);
    replay_entry_sp = (uint16_t)state_in_entry_sp(s);
    if (override_target) replay_target = (uint16_t)override_target;
    int rc = 0;
#define R(n, v) do { if (rc == 0 && state_in_field(s, n, &(v), (uint32_t)sizeof(v)) != 0) rc = -1; } while (0)
    if (state_in_field(s, "regs", g_regs, (uint32_t)sizeof g_regs) != 0) rc = -1;
    if (state_in_field(s, "mem", g_mem, (uint32_t)sizeof g_mem) != 0) rc = -1;
    R("cpu.cs", g_cs);
    R("cpu.dgroup", g_dgroup);
    R("cpu.iflag", g_iflag);
    R("cpu.entry", g_entry);
    R("clock.polls", poll_calls);
    R("clock.quantum", g_time_quantum);
    R("clock.last_poll", last_poll);
    R("clock.frame_accum", frame_accum);
    R("clock.frames", frame_count);
    R("clock.ticks", tick_count);
    R("clock.outer_polls", outer_polls);
    R("pit.low", pit_low);
    R("pit.high", pit_high);
    R("pit.write_phase", pit_write_phase);
    R("pit.divisor", pit_divisor);
    R("pit.epoch", pit_epoch);
    /* the PIT phase fields only exist in fixtures recorded with the frame-locked
     * timer; older recordings load with the counter simply running */
    if (state_in_has(s, "pit.running") == 0) R("pit.running", pit_running);
    else pit_running = 1;
    if (state_in_has(s, "pit.irq_pending") == 0) R("pit.irq_pending", pit_irq_pending);
    else pit_irq_pending = 0;
    /* the rate-based scheduler's accumulator, only in older fixtures; consumed so
     * they still load, but it no longer drives anything */
    if (state_in_has(s, "clock.pending_ticks") == 0) {
        double legacy_pending;
        state_in_field(s, "clock.pending_ticks", &legacy_pending, (uint32_t)sizeof legacy_pending);
    }
    R("pit.latch", pit_latch);
    R("pit.latch_phase", pit_latch_phase);
    R("pic.imr", pic_imr);
    R("opl.addr", opl_addr);
    R("opl.status_flags", opl_status_flags);
    R("opl.t1_mask", opl_t1_mask);
    R("opl.t2_mask", opl_t2_mask);
    R("opl.t1_run", opl_t1_run);
    R("opl.t2_run", opl_t2_run);
    R("opl.t1_epoch", opl_t1_epoch);
    R("opl.t2_epoch", opl_t2_epoch);
    R("opl.writes", opl_writes);
    if (state_in_field(s, "opl.regs", opl, (uint32_t)sizeof opl) != 0) rc = -1;
    R("kbd.scancode", kbd_scancode);
    R("kbd.xlat_status", kbd_xlat_status);
    R("mouse.x", mouse_x);
    R("mouse.y", mouse_y);
    R("mouse.mvx", mouse_mvx);
    R("mouse.mvy", mouse_mvy);
    R("mouse.buttons", mouse_buttons);
    R("mouse.polls", mouse_polls);
    R("joy.x", joy_sticks[0].x);
    R("joy.y", joy_sticks[0].y);
    R("joy.buttons", joy_sticks[0].buttons);
    R("joy.active", joy_sticks[0].active);
    R("joy2.x", joy_sticks[1].x);
    R("joy2.y", joy_sticks[1].y);
    R("joy2.buttons", joy_sticks[1].buttons);
    R("joy2.active", joy_sticks[1].active);
    R("joy.ticks", joy_ticks);
#undef R
    if (rc == 0 && vga_state_read(s) != 0) rc = -1;
    if (rc == 0 && dos_state_read(s) != 0) rc = -1;
    if (rc == 0 && bios_state_read(s) != 0) rc = -1;
    if (rc == 0) vga_crt_reload();      /* the beam follows the restored registers */
    const char *pending = state_in_pending(s);
    if (pending && rc == 0) {
        fprintf(stderr, "state: field %s of %s was not used\n", pending, path);
        rc = -1;
    }
    state_in_close(s);
    if (rc != 0) return -1;
    tick_count_public = tick_count;
    /* The guest clock is a function of the poll count (one poll is one 64th of a
     * quantum), so restoring the counter restores the clock exactly and the timer
     * keeps firing at the same phase. */
    g_vtime = (double)(poll_calls / 64) * g_time_quantum;
    poll_skip = (int)(poll_calls % 64);
    return 0;
}

/* Called from recomp_enter(), i.e. before the first instruction of a function runs,
 * so the fixture is exactly the state the function is entered with. */
static void record_entry(uint32_t addr)
{
    if (record_one_path[0]) {
        if (addr != record_one_addr) return;
        if (machine_state_write_file(record_one_path, addr, R16(0x10)) == 0)
            printf("state: recorded fn_%06x entry at frame %d -> %s\n",
                   addr, frame_count, record_one_path);
        record_one_path[0] = 0;                   /* once */
        return;
    }
    if (!record_dir[0] || addr >= 0x10000u) return;
    if (recorded[addr >> 3] & (uint8_t)(1u << (addr & 7))) return;
    recorded[addr >> 3] |= (uint8_t)(1u << (addr & 7));
    char path[600];
    snprintf(path, sizeof path, "%s/fn_%06x.bin", record_dir, addr);
    /* a fixture that is already there wins: several runs (the attract loop, a
     * played game) then accumulate coverage instead of overwriting each other */
    FILE *have = fopen(path, "rb");
    if (have) { fclose(have); record_count++; return; }
    if (machine_state_write_file(path, addr, R16(0x10)) == 0) record_count++;
}

/* The replay: restore the fixture, call the one function and stop when its stack
 * frame is left (or when the poll budget is spent, which is what a function that
 * waits for the timer or a key hits). */
static void run_replay(void)
{
    if (machine_state_read_file(state_in_path) != 0) {
        printf("replay: cannot load %s\n", state_in_path);
        g_exit_code = 95;
        return;
    }
    guest_reset(replay_target);
    replay_poll_base = poll_calls;
    code_writes = 0;
    replay_entry_cs = R16(0x102);
    replay_active = 1;
    replay_result = 1;
    guest_replay(replay_target);
    replay_active = 0;
    replay_polls_used = poll_calls - replay_poll_base;
}

static void print_replay_report(void)
{
    static const char *causes[] = { "none", "ret", "budget", "exit" };
    printf("replay: fn=%06x cause=%s exit=%d polls=%llu ticks=%d frames=%d sp=%04x cs=%04x csdelta=%d code=%lu\n",
           replay_target, causes[replay_result & 3], g_exit_code, replay_polls_used,
           tick_count_public, frame_count, R16(0x10), R16(0x102),
           R16(0x102) != replay_entry_cs, code_writes);
    uint32_t ram = 2166136261u;
    for (uint32_t a = 0; a < 0xa0000u; a++) { ram ^= g_mem[a]; ram *= 16777619u; }
    uint32_t regh = 2166136261u;
    for (uint32_t i = 0; i < sizeof g_regs; i++) { regh ^= g_regs[i]; regh *= 16777619u; }
    printf("replay: regs=%08x ram=%08x vga=%08x ax=%04x bx=%04x cx=%04x dx=%04x si=%04x di=%04x bp=%04x\n",
           regh, ram, vga_state_hash(), R16(0x000), R16(0x00c), R16(0x004), R16(0x008),
           R16(0x018), R16(0x01c), R16(0x014));
}
