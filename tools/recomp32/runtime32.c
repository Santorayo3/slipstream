/*
 * runtime32.c - the headless machine the generated 32-bit translation runs on.
 *
 * This is the compile target for EmitC32's output and the seed of the real runtime:
 * flat guest memory, the register file, port I/O, DOS/DPMI service entry points and
 * the x87 helpers.  Nothing here is a model of a device yet - the point of this file
 * is that the whole translation links and starts, so the next step (the VGA/VESA,
 * PIT/PIC, DOS 21h and DPMI 31h models) has a program to run.
 *
 * Usage:  slipstrm32 [image] [--polls N] [--max-entries N] [--dump-mem lo:hi]
 *         [--state FILE] [--state-entry ADDR:FILE] [--state-out FILE] [--call ADDR]
 *         [--state-dir DIR] [--state-at N:FILE] [--diff-state A --diff-state B]
 *         image defaults to ../import/slipstrm.img relative to the working directory.
 *
 * Everything the guest observably changes lives in g_mem / g_regs / g_st, so the
 * state-parity harness of the 16-bit project (--mem-hash, --dump-mem) applies
 * unchanged once the device models exist.
 */
#include "recomp32.h"
#include "dos32.h"
#include "i386.h"
#include "oracle32.h"
#include "opl.h"
#include "vga.h"
#include "pit.h"
#include "intr.h"
#include "sb16.h"
#include "dma32.h"
#include "slipstrm_recomp.h"
#include "simstate.h"
#include "tape.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <math.h>
#include <intrin.h>

uint8_t  g_mem[GUEST_RAM_SIZE];
uint8_t  g_regs[0x1400];
fpu_t    g_st[8];
int      g_iflag;
uint32_t g_entry;

/* ---- run controls ------------------------------------------------------------ */
static unsigned long long g_polls;
static unsigned long long g_max_polls;
static unsigned long long g_entries;
static unsigned long long g_max_entries;

/* Diagnostics enabled.  Computed once per machine from the trace/watch/state/simulation
 * options (diag_compute, below).  When 0 the machine skips the per-access ring, the
 * entry trace bookkeeping and the call-stack check; neither the guest's state nor its
 * timing depends on them. */
static int g_diag = 1;

/* set by a host that owns the machine (plugin32.c): the hook that parks the guest thread
 * when the program ends or the machine faults.  Declared here because the fault paths
 * below come before the port model that defines the pointers. */
void (*g_plugin_terminate)(const char *why);

/* A run that cannot continue - a guest memory fault, an unmodelled INT, the DOS
 * termination, a budget - ends the process the harness runs in.  A build loaded into
 * another program must not do that: the whole Editor or player would go with it.  There
 * the host is told why the run ended and parks this thread for good, and the caller sees
 * `slip_ended()` instead of a vanishing application. */
#define END_RUN(why, code) do {                    \
        if (g_plugin_terminate) g_plugin_terminate(why); \
        exit(code);                                \
    } while (0)

/* defined with the tape writer; the input delivery calls it before the section is reached */
static void tape_event(uint8_t kind, uint8_t code, int16_t x, int16_t y, uint16_t buttons);
static unsigned long long g_int_calls[256];
static unsigned long long g_io_in, g_io_out;
/* Which ports the guest actually touches: the machine work is driven by this table, and a
 * port that is polled but never modelled shows up here before it shows up as a hang. */
static unsigned g_port_hits[0x10000];
static int      g_in_isr;                       /* inside a delivered interrupt handler */
static int      g_no_irq;                       /* SLIP_NO_IRQ=1: deliver nothing (for A/B) */
static unsigned long long g_timer_ticks;        /* tick reports from pit_tick() */
static unsigned long long g_timer_delivered;    /* ticks actually handed to the guest */
static unsigned long long g_tick_chain;         /* ticks the BIOS handler completed for a chain */

/* The sound module's one-shot voices and listener as they stand at the race loop's play pass
 * (FUN_0004b4db, entered at 0x4b4db).  The race loop registers a frame's sounds earlier in the
 * frame and FUN_0004b498 clears the 20 slots immediately after the play pass (0x58d0a), so a
 * host that reads guest memory at the parked frame boundary always sees an empty table: the
 * sounds were already played and forgotten.  The plugin exports this snapshot instead
 * (slip_sound_state) - 20 voices of 0x14 bytes, then the 0x18-byte listener block. */
static uint8_t  g_snd_voices[20 * 0x14];
static uint8_t  g_snd_listener[0x18];
static unsigned g_snd_passes;                   /* play passes seen; 0 = nothing captured yet */
static void     sound_snapshot(void);
/* The last few places an interrupt interrupted the guest, so a fault that shows up after a
 * handler returned still names the body that was running (the entry ring cannot: the
 * handler's own entries overwrite it). */
static uint32_t g_irq_from[8];
static int      g_irq_from_n;
static uint32_t g_pc_hint;

/* The program's execution engine: the generated C by default, the interpreter (i386.c)
 * under --oracle.  Every delivery path goes through this, so the guest is entered in
 * whichever implementation is the program - that is what makes the two builds the same
 * machine with two CPUs. */
static void machine_enter(uint32_t handler, uint16_t cs)
{
    /* A handler that is module code is not part of the translation: the SOS driver
     * installed its IRQ7 body through INT 31h 0205h with *its own selector* (base 0x800000),
     * and the body table has no entry for it.  The selector's base is the reliable test -
     * every client vector is a flat one - and the interpreter is what runs it. */
    if (dos32_seg_base(cs) != 0) i386_call_handler(handler, cs);
    else if (oracle_active()) i386_enter(handler);
    else call_near(handler);
}

/* ---- state parity harness ------------------------------------------------------ */
/* The oracle compares state, never pictures.  A run is characterised by an FNV-1a hash
 * of guest RAM plus the register file, taken at the same point in both builds; the
 * first differing hash names the window, --dump-mem then names the bytes, and a
 * watchpoint names the function that wrote them.  Until the PIT exists the only clock
 * available is the poll counter, so a hash is taken every --mem-hash N polls and at
 * exit.  Everything is printed to stderr, like the rest of the trace. */
static int              g_hash_on;               /* --mem-hash given */
static int              g_port_report;           /* --port-report given */
static const char      *g_dump_fb;               /* --dump-fb path */
static const char      *g_dump_regs;             /* --dump-regs path */
static unsigned long long g_hash_every;          /* polls between hashes; 0 = at exit only */
static unsigned long long g_hash_n;
static uint32_t         g_hash_lo, g_hash_hi = GUEST_RAM_SIZE;

#define MAX_DUMPS 8
static struct { uint32_t lo, len; char path[512]; } g_dumps[MAX_DUMPS];
static int              g_dumps_n;
static unsigned long long g_dump_at;             /* --dump-at N: dump when entry N is reached */
static unsigned long long g_dump_every;          /* --dump-every N: dump the same ranges every N polls */
static unsigned         g_dump_seq;
static int              g_dump_verbose;          /* SLIP_DUMP_LOG: one line per sequence dump */

/* GUEST_WATCH=a:len reports writes, GUEST_WATCH_READ=a:len reads, in the 16-bit
 * project's format: the address, the value and the function that did it. */
static int      g_watch_w, g_watch_r;
static uint32_t g_watch_w_lo, g_watch_w_hi, g_watch_r_lo, g_watch_r_hi;
static unsigned long long g_watch_n;
static unsigned long      g_watch_print_max;   /* SLIP_WATCH_MAX: stop printing after n hits */

/* SLIP_WATCH_VALUE=lo:hi (hex): report every store of a value in that range.  For a
 * pointer that ends up wild, the write that produced it is what has to be named, and a
 * watchpoint on the *address* cannot see it because the address is only known afterwards. */
static uint32_t g_watch_v_lo, g_watch_v_hi;
static int      g_watch_v;

/* SLIP_TRACE_POLL=lo:hi: the poll-site address of every poll in that range, so the two
 * builds' visit orders can be compared line by line. */
static unsigned long long g_trace_poll_lo, g_trace_poll_hi;

static void watch_value_init(void)
{
    const char *s = getenv("SLIP_WATCH_VALUE");
    unsigned long lo = 0, hi = 0;
    if (s && sscanf(s, "%lx:%lx", &lo, &hi) == 2 && hi >= lo) {
        g_watch_v = 1; g_watch_v_lo = (uint32_t)lo; g_watch_v_hi = (uint32_t)hi;
    }
}

static inline void watch_value(uint32_t a, uint64_t v)
{
    if (g_watch_v && (uint32_t)v >= g_watch_v_lo && (uint32_t)v <= g_watch_v_hi)
        fprintf(stderr, "value: %08x <- %08x at pc=%08x esp=%08x\n", a, (unsigned)v,
                g_pc_hint, R32(0x010));
}

/* ---- the track fill probe -------------------------------------------------------
 * SLIP_FILL_LOG=lo:hi (polls) + SLIP_FILL_MAX=n logs the renderer's own fill path for
 * the panels drawn in that window: the panel's mode byte, its material, the *second*
 * material the fill draws its edge pass with, the panel's depth, the three projected
 * corners and the three ramp colours the fill mixes.  The generated bodies call
 * fill_probe() from those sites; the values all live in the renderer's own globals, so
 * the probe reads the machine's memory, never a picture. */
static int                 g_fill_on, g_fill_max = 200;
static unsigned long long  g_fill_lo, g_fill_hi;
static unsigned            g_fill_n;

static void fill_probe_init(void)
{
    const char *s = getenv("SLIP_FILL_LOG");
    unsigned long long lo = 0, hi = 0;
    if (s && sscanf(s, "%llx:%llx", &lo, &hi) == 2 && hi >= lo) {
        g_fill_on = 1; g_fill_lo = lo; g_fill_hi = hi;
    }
    if ((s = getenv("SLIP_FILL_MAX")) != NULL) g_fill_max = (int)strtol(s, NULL, 0);
}

void fill_probe(const char *tag, unsigned a, unsigned b, unsigned c)
{
    char line[512];
    if (!g_fill_on) return;
    if (g_polls < g_fill_lo || g_polls > g_fill_hi) return;
    if (g_fill_n >= (unsigned)g_fill_max) return;
    g_fill_n++;
    snprintf(line, sizeof line,
             "fill: #%u %-7s a=%08x b=%08x c=%08x | mat=%u second=%u depth=%08x\n",
             g_fill_n, tag, a, b, c,
             (unsigned)MEM16(0x0003f061), (unsigned)MEM16(0x0003f034), MEM32(0x0003f07c));
    fputs(line, stderr);
    snprintf(line, sizeof line,
             "fillc: corners=%08x,%08x,%08x,%08x,%08x,%08x fog=%08x,%08x,%08x,%08x,%08x light=%08x,%08x,%08x polls=%llu\n",
             MEM32(0x0003f041), MEM32(0x0003f045), MEM32(0x0003f049), MEM32(0x0003f04d),
             MEM32(0x0003f051), MEM32(0x0003f055),
             MEM32(0x00018228), MEM32(0x0001822c), MEM32(0x00018230), MEM32(0x0001825c),
             MEM32(0x00018238), MEM32(0x00018250), MEM32(0x00018254), MEM32(0x00018258), g_polls);

    fputs(line, stderr);
}
/* The pattern probe: a pass's table is a flat u16 array of indices into the projected-vertex
 * array at [0x18884] (64-byte records - the same array FUN_00019354 walks for the depth).
 * Emits, per index, the record's *source* coordinates (+0x24/+0x26/+0x28, the box-pool vertex
 * before projection) and the projected ones (+0x00/+0x04/+0x08), so a pass can be matched to
 * the .TRC's vertex pool without guessing.  Same window and cap as fill_probe. */
void pattern_probe(unsigned table, unsigned count)
{
    char line[512];
    unsigned k, idx, rec, base;
    if (!g_fill_on) return;
    if (g_polls < g_fill_lo || g_polls > g_fill_hi) return;
    if (g_fill_n >= (unsigned)g_fill_max) return;
    g_fill_n++;
    base = MEM32(0x00018884);
    snprintf(line, sizeof line, "pat: table=%08x count=%u base=%08x polls=%llu\n", table, count, base,
             g_polls);
    fputs(line, stderr);
    for (k = 0; k < count && k < 16; k++) {
        idx = MEM16(table + k * 2);
        rec = base + idx * 0x40;
        snprintf(line, sizeof line, "pat:   %u idx=%u src=%08x,%08x,%08x proj=%08x,%08x,%08x\n", k, idx,
                 MEM32(rec + 0x24), MEM32(rec + 0x26), MEM32(rec + 0x28),
                 MEM32(rec + 0x00), MEM32(rec + 0x04), MEM32(rec + 0x08));
        fputs(line, stderr);
    }
    if (table == 0x410ae) {
        /* after the two border passes and the body pass the lattice is projected: the block's
         * 29 slots with their words, their projected flag and their projected position */
        for (k = 0; k < 29; k++) {
            rec = base + k * 0x40;
            snprintf(line, sizeof line, "rA: %2u w24=%04x w26=%04x w28=%04x f=%x\n", k,
                     MEM16(rec + 0x24), MEM16(rec + 0x26), MEM16(rec + 0x28), MEM32(rec + 0x14) & 0xff);
            fputs(line, stderr);
            snprintf(line, sizeof line, "rB: %2u x=%08x y=%08x z=%08x\n", k, MEM32(rec + 0x00),
                     MEM32(rec + 0x04), MEM32(rec + 0x08));
            fputs(line, stderr);
        }
    }
}

/* The generator probe (fn_0001dcf7): the routine that fills a block of 64-byte vertex records in
 * the frame's vertex store from a caller table of source words.  Only the tunnel-floor mode
 * (0x89) is traced, so the lines are the geometry of the panel being asked about. */
void gen_probe(unsigned edi, unsigned esi, unsigned eax_, unsigned ecx, unsigned ebx)
{
    char line[512];
    unsigned k, w[16];
    if (!g_fill_on) return;
    if (g_polls < g_fill_lo || g_polls > g_fill_hi) return;
    if (g_fill_n >= (unsigned)g_fill_max) return;
    if (MEM16(0x0003f061) != 17) return;
    g_fill_n++;
    snprintf(line, sizeof line, "gen: mat=%u n=%u esi=%08x cb1=%08x cb2=%08x rb=%d state=%08x\n",
             (unsigned)MEM16(0x0003f061), ecx, esi, edi, eax_, (int)ebx, MEM32(0x00018174));
    fputs(line, stderr);
    for (k = 0; k < 16; k++) w[k] = MEM16(esi + k * 2);
    snprintf(line, sizeof line, "genw: %04x %04x %04x %04x %04x %04x %04x %04x %04x %04x %04x %04x\n",
             w[0], w[1], w[2], w[3], w[4], w[5], w[6], w[7], w[8], w[9], w[10], w[11]);
    fputs(line, stderr);
}

/* The ceiling-light probe (mode 0x01, FUN_0003F5BE): prints the two palette indices the fill uses -
 * [0x3EFD6] base and [0x3EFDA] lit - with the phase source [0x3F078], and the value FUN_0001ABCB
 * returns, which picks the four-light or the eight-light variant. */
void light_probe(const char *tag, unsigned a, unsigned b, unsigned c)
{
    char line[512];
    if (!g_fill_on) return;
    if (g_polls < g_fill_lo || g_polls > g_fill_hi) return;
    if (g_fill_n >= (unsigned)g_fill_max) return;
    if (MEM16(0x0003f061) != 18 && MEM16(0x0003f061) != 32) return;
    g_fill_n++;
    unsigned t = MEM32(0x0003f078) & 0x1fff;
    snprintf(line, sizeof line,
             "light %-5s a=%08x b=%08x c=%08x mat=%u base=%u lit=%u t=%04x phase=%u\n", tag, a, b, c,
             (unsigned)MEM16(0x0003f061), MEM32(0x0003efd6), MEM32(0x0003efda), t, ((t ^ 0x1fff) >> 11));
    fputs(line, stderr);
}
static void watch_init(void)
{
    const char *s;
    unsigned long a, n;
    if ((s = getenv("GUEST_WATCH")) && sscanf(s, "%lx:%lx", &a, &n) == 2 && n) {
        g_watch_w = 1; g_watch_w_lo = (uint32_t)a; g_watch_w_hi = (uint32_t)(a + n);
    }
    if ((s = getenv("GUEST_WATCH_READ")) && sscanf(s, "%lx:%lx", &a, &n) == 2 && n) {
        g_watch_r = 1; g_watch_r_lo = (uint32_t)a; g_watch_r_hi = (uint32_t)(a + n);
    }
    /* SLIP_WATCH_MAX=n stops *printing* after n hits and keeps counting: a watched range
     * inside a per-frame loop prints thousands of identical lines a second, and what the
     * first few memories say is the whole point. */
    if ((s = getenv("SLIP_WATCH_MAX")) != NULL) g_watch_print_max = strtoul(s, NULL, 0);
    watch_value_init();
}

/* The pc hint names the last function *entry*, which says nothing about which of a body's
 * instructions stored here: the caller address does, and build32.ps1 writes slipstrm32.map
 * so "caller=006xxxxx" can be named as fn_XXXXXXXX. */
static void watch_hit(int write, uint32_t a, unsigned n, uint64_t v, const void *ret)
{
    if (g_watch_print_max == 0 || g_watch_n < g_watch_print_max)
        fprintf(stderr, "watch: #%llu %s %08x (%u) %s %08llx at pc=%08x esp=%08x caller=%p"
                " polls=%llu es=%04x gs=%04x fs=%04x\n",
                g_watch_n, write ? "write" : "read ", a, n, write ? "<-" : "->",
                (unsigned long long)v, g_pc_hint, R32(0x010), ret, g_polls,
                R16(0x100), R16(0x10a), R16(0x108));
    g_watch_n++;
}

static inline void watch_mem(int write, uint32_t a, unsigned n, uint64_t v, const void *ret)
{
    /* A span *overlaps* the watched range - a bulk store or a DOS read that starts before
     * the range and covers it is exactly the store a start-address test misses (the heap
     * block at 0x86B020 was filled by a 64 KiB resource read that began at 0x861508). */
    if (write ? (g_watch_w && a < g_watch_w_hi && a + n > g_watch_w_lo)
              : (g_watch_r && a < g_watch_r_hi && a + n > g_watch_r_lo))
        watch_hit(write, a, n, v, ret);
}


/* The watchpoints have to see every store, not only the translated code's: the 386
 * interpreter the sound drivers run in and the DOS read service both write g_mem
 * directly, and a store that bypasses the watch is exactly the one a corruption hunt
 * cannot find. */
void guest_store(uint32_t a, unsigned n, uint64_t v)
{
    watch_mem(1, a, n, v, _ReturnAddress());
    watch_value(a, v);
}

void guest_touch(uint32_t a, unsigned n)      /* a bulk write whose values are unknown */
{
    watch_mem(1, a, n, 0, _ReturnAddress());
}

void guest_load(uint32_t a, unsigned n, uint64_t v)
{
    watch_mem(0, a, n, v, _ReturnAddress());
}

static uint64_t fnv(uint64_t h, const void *p, size_t n)
{
    const uint8_t *b = (const uint8_t *)p;
    while (n--) { h ^= *b++; h *= 0x100000001b3ULL; }
    return h;
}

/* ram is hashed on its own so that a differing line names the *kind* of state that
 * moved: guest memory, or the register file (the instruction pointer makes the whole
 * hash differ whenever the two builds are not at the same instruction). */
static void hash_report(const char *why)
{
    uint64_t h = 0xcbf29ce484222325ULL;
    size_t n = g_hash_hi > g_hash_lo ? (size_t)(g_hash_hi - g_hash_lo) : 0;
    h = fnv(h, g_mem + g_hash_lo, n);
    uint64_t ram = h;
    /* The whole register file except the two segment-base *caches* (0x110 FS, 0x114 GS):
     * the emitted code keeps seg_base() results there because Ghidra lifts FS:[x] to
     * base+offset with the base in a variable of its own, and the interpreter resolves the
     * base through the descriptor and never needs them.  They are derived state, recomputed
     * from the selector the moment it is loaded, so a difference in them is not a state
     * difference - and including them made `all=` differ for the whole race while every
     * byte of RAM agreed, which hid what the hash is for. */
    static const struct { uint32_t off, len; } skip[] = { { 0x110, 8 } };
    uint32_t pos = 0;
    for (unsigned k = 0; k < sizeof skip / sizeof skip[0]; k++) {
        h = fnv(h, g_regs + pos, skip[k].off - pos);
        pos = skip[k].off + skip[k].len;
    }
    h = fnv(h, g_regs + pos, 0x1200 - pos);
    h = fnv(h, g_st, sizeof g_st);
    fprintf(stderr, "hash %llu %s ram=%016llx all=%016llx polls=%llu entries=%llu pc=%08x\n",
            g_hash_n++, why, (unsigned long long)ram, (unsigned long long)h,
            g_polls, g_entries, g_pc_hint);
}

static void dump_now(const char *tag)
{
    for (int i = 0; i < g_dumps_n; i++) {
        FILE *f = fopen(g_dumps[i].path, "wb");
        if (!f) { fprintf(stderr, "dump: cannot write %s\n", g_dumps[i].path); continue; }
        fwrite(g_mem + g_dumps[i].lo, 1, g_dumps[i].len, f);
        fclose(f);
        fprintf(stderr, "dump: %s %08x+%x (%s, polls=%llu entries=%llu)\n",
                g_dumps[i].path, g_dumps[i].lo, g_dumps[i].len, tag, g_polls, g_entries);
    }
}

/* --dump-every N: the same ranges again every N polls, with the sequence number appended
 * (<path>.<seq>), so a frame sequence - a video decoder's output page - can be read back
 * afterwards without re-running the program once per frame. */
static void dump_sequence(void)
{
    char path[600];
    for (int i = 0; i < g_dumps_n; i++) {
        snprintf(path, sizeof path, "%s.%06u", g_dumps[i].path, g_dump_seq);
        FILE *f = fopen(path, "wb");
        if (!f) { fprintf(stderr, "dump: cannot write %s\n", path); continue; }
        fwrite(g_mem + g_dumps[i].lo, 1, g_dumps[i].len, f);
        fclose(f);
    }
    if (g_dump_verbose)
        fprintf(stderr, "dump: sequence %u at polls=%llu entries=%llu\n", g_dump_seq, g_polls, g_entries);
    g_dump_seq++;
}

/* ---- memory ------------------------------------------------------------------ */
/* The last few memory accesses, so a wild pointer shows the stride and where the walk
 * started, not just where it ended. */
#define ACCESS_RING 64
/* ret is the return address inside the emitted body that made the access: the guest pc
 * hint only names the last function *entry*, which is not enough to say which of a
 * body's instructions walked off the end of RAM.  build32.ps1 writes slipstrm32.map so
 * the address can be named as fn_XXXXXXXX. */
static struct access_ent { uint32_t a; const void *ret; uint8_t n; uint8_t write; }
    g_access[ACCESS_RING];
static unsigned g_access_n;

static void trace_print(void);
static void report(void);
/* the last few offsets the dispatcher entered: a fault names the body it happened in,
 * and the entries before it are the chain that reached that body */
#define ENTRY_RING 32
static uint32_t g_prev_ring[ENTRY_RING];
static unsigned g_prev_n;
static uint32_t g_prev_entry;

static void guest_bad_mem(uint32_t a, unsigned n)
{
    fprintf(stderr, "guest: memory access out of range: 0x%08x + %u (ram is 0x%x)"
            " polls=%llu entries=%llu in_isr=%d esp=%08x pc=%08x prev_entry=%08x\n",
            a, n, GUEST_RAM_SIZE, g_polls, g_entries, g_in_isr, R32(0x010), g_pc_hint,
            g_prev_entry);
    fprintf(stderr, "guest: eax=%08x ebx=%08x ecx=%08x edx=%08x esi=%08x edi=%08x ebp=%08x\n",
            R32(0x000), R32(0x00c), R32(0x004), R32(0x008), R32(0x018), R32(0x01c), R32(0x014));
    fprintf(stderr, "guest: last accesses:");
    for (int i = 0; i < ACCESS_RING; i++) {
        unsigned k = (g_access_n + i) % ACCESS_RING;
        if (!g_access[k].a) continue;
        fprintf(stderr, " %s%x/%u", g_access[k].write ? "w" : "r", g_access[k].a, g_access[k].n);
    }
    fprintf(stderr, "\n");
    fprintf(stderr, "guest: last accesses by caller:");
    for (int i = ACCESS_RING - 16; i < ACCESS_RING; i++) {
        unsigned k = (g_access_n + i) % ACCESS_RING;
        if (!g_access[k].a) continue;
        fprintf(stderr, " %s%x/%u@%p", g_access[k].write ? "w" : "r", g_access[k].a,
                g_access[k].n, g_access[k].ret);
    }
    fprintf(stderr, "\n");
    fprintf(stderr, "guest: interrupted at:");
    for (int i = 0; i < 8; i++) fprintf(stderr, " %08x", g_irq_from[(g_irq_from_n + i) & 7]);
    fprintf(stderr, "\n");
    fprintf(stderr, "guest: entered:");
    for (int i = 0; i < ENTRY_RING; i++)
        fprintf(stderr, " %08x", g_prev_ring[(g_prev_n + i) % ENTRY_RING]);
    fprintf(stderr, "\n");
    trace_print();
    /* --dump-mem is the way the state at a fault is kept: without it the run exits with
     * the evidence still in g_mem and nothing to diff. */
    dump_now("fault");
    END_RUN("fault", 4);
}

static inline void mem_check(uint32_t a, unsigned n, unsigned write, const void *ret)
{
    struct access_ent *e = &g_access[g_access_n++ % ACCESS_RING];
    e->a = a; e->n = (uint8_t)n; e->write = (uint8_t)(write != 0); e->ret = ret;
    if (a > GUEST_RAM_SIZE - n) guest_bad_mem(a, n);
}

static inline void mem_bounds(uint32_t a, unsigned n)
{
    if (a > GUEST_RAM_SIZE - n) guest_bad_mem(a, n);
}

uint8_t  mem_read8(uint32_t a)
{
    uint8_t v;
    if (g_diag) { mem_check(a, 1, 0, _ReturnAddress()); v = g_mem[a]; watch_mem(0, a, 1, v, _ReturnAddress()); return v; }
    mem_bounds(a, 1); return g_mem[a];
}
uint16_t mem_read16(uint32_t a)
{
    uint16_t v;
    if (g_diag) { mem_check(a, 2, 0, _ReturnAddress()); memcpy(&v, g_mem + a, 2); watch_mem(0, a, 2, v, _ReturnAddress()); return v; }
    mem_bounds(a, 2); memcpy(&v, g_mem + a, 2); return v;
}
uint32_t mem_read32(uint32_t a)
{
    uint32_t v;
    if (g_diag) { mem_check(a, 4, 0, _ReturnAddress()); memcpy(&v, g_mem + a, 4); watch_mem(0, a, 4, v, _ReturnAddress()); return v; }
    mem_bounds(a, 4); memcpy(&v, g_mem + a, 4); return v;
}
uint64_t mem_read64(uint32_t a)
{
    uint64_t v;
    if (g_diag) { mem_check(a, 8, 0, _ReturnAddress()); memcpy(&v, g_mem + a, 8); watch_mem(0, a, 8, v, _ReturnAddress()); return v; }
    mem_bounds(a, 8); memcpy(&v, g_mem + a, 8); return v;
}
void mem_write8(uint32_t a, uint8_t v)
{
    if (g_diag) { mem_check(a, 1, 1, _ReturnAddress()); watch_mem(1, a, 1, v, _ReturnAddress()); watch_value(a, v); g_mem[a] = v; return; }
    mem_bounds(a, 1); g_mem[a] = v;
}
void mem_write16(uint32_t a, uint16_t v)
{
    if (g_diag) { mem_check(a, 2, 1, _ReturnAddress()); watch_mem(1, a, 2, v, _ReturnAddress()); watch_value(a, v); memcpy(g_mem + a, &v, 2); return; }
    mem_bounds(a, 2); memcpy(g_mem + a, &v, 2);
}
void mem_write32(uint32_t a, uint32_t v)
{
    if (g_diag) { mem_check(a, 4, 1, _ReturnAddress()); watch_mem(1, a, 4, v, _ReturnAddress()); watch_value(a, v); memcpy(g_mem + a, &v, 4); return; }
    mem_bounds(a, 4); memcpy(g_mem + a, &v, 4);
}
void mem_write64(uint32_t a, uint64_t v)
{
    if (g_diag) { mem_check(a, 8, 1, _ReturnAddress()); watch_mem(1, a, 8, v, _ReturnAddress()); watch_value(a, v); memcpy(g_mem + a, &v, 8); return; }
    mem_bounds(a, 8); memcpy(g_mem + a, &v, 8);
}

uint64_t mem_read_n(uint32_t a, unsigned n)
{
    uint64_t v = 0;
    if (g_diag) {
        mem_check(a, n, 0, _ReturnAddress());
        for (unsigned i = 0; i < n && i < 8; i++) v |= (uint64_t)g_mem[a + i] << (8 * i);
        watch_mem(0, a, n, v, _ReturnAddress());
        return v;
    }
    mem_bounds(a, n);
    for (unsigned i = 0; i < n && i < 8; i++) v |= (uint64_t)g_mem[a + i] << (8 * i);
    return v;
}

void mem_write_n(uint32_t a, unsigned n, uint64_t v)
{
    if (g_diag) {
        mem_check(a, n, 1, _ReturnAddress());
        watch_mem(1, a, n, v, _ReturnAddress());
        for (unsigned i = 0; i < n && i < 8; i++) g_mem[a + i] = (uint8_t)(v >> (8 * i));
        return;
    }
    mem_bounds(a, n);
    for (unsigned i = 0; i < n && i < 8; i++) g_mem[a + i] = (uint8_t)(v >> (8 * i));
}

/* ---- ports ------------------------------------------------------------------- */
/* SLIP_TRACE_PORT=n prints the first n port accesses with the value and the address of
 * the instruction that made them: the sound driver's dialogue with the card is the
 * evidence a card model has to answer. */
static long g_port_trace;

/* SLIP_OPLLOG=path writes every OPL2 register write as {u64 poll, u16 port, u8 value} so
 * the music driver's stream can be replayed and compared (the loop policy question). */
static FILE *g_opl_log;
static int g_opl_log_open;

static void opl_log_write(uint16_t port, uint8_t value)
{
    unsigned char rec[11];
    if (!g_opl_log_open) {
        const char *path = getenv("SLIP_OPLLOG");
        g_opl_log_open = 1;
        if (path && *path) g_opl_log = fopen(path, "wb");
    }
    if (!g_opl_log) return;
    memcpy(rec, &g_polls, 8);
    rec[8] = (unsigned char)(port & 0xff);
    rec[9] = (unsigned char)(port >> 8);
    rec[10] = value;
    fwrite(rec, 1, sizeof(rec), g_opl_log);
}

/* ---- the gameport at 0x201 ------------------------------------------------------ */
/* FUN_0002089a times each axis by writing 0x201 to trigger the four one-shots and counting
 * reads of 0x201 while the axis's bit is still set.  The model counts in those reads, so a
 * host stick produces the same count whatever the host's speed: an axis with a count of C
 * is set for C reads, and FUN_0002089a's NEG turns it into the raw value C + 2.  The guest's
 * calibration block (0x1FBE8, FUN_00020546/FUN_000207bd) then normalises the raw value; with
 * the block gameport_calibrate writes (centre REST + 2, ranges ±REST) the result is the
 * stick position the host set, ±0x4000.  With the counts at zero (the harness, whose host
 * never sets a stick) and the buttons released, the port answers 0xF0 as it always did. */
#define GAMEPORT_REST 400
static volatile int g_joy_count[4];     /* reads an axis stays set after a trigger */
static unsigned g_joy_left[4];          /* reads left of the current trigger */
static unsigned g_joy_buttons = 0xf0u;  /* bits 4..7, active low: 1 = released */

/* A stick position in the guest's own axis units (axis 1 positive right, axis 2 positive
 * down; ±0x4000 is full deflection).  The centre reads REST, the ends 0 and 2*REST. */
void gameport_set_stick(int port, int axis1, int axis2)
{
    int i = (port & 1) * 2;
    int a[2];
    a[0] = axis1;
    a[1] = axis2;
    for (int k = 0; k < 2; k++) {
        long v = a[k], n;
        if (v > 0x4000) v = 0x4000;
        if (v < -0x4000) v = -0x4000;
        n = v >= 0 ? (v * GAMEPORT_REST + 0x2000) / 0x4000
                   : -((-v * GAMEPORT_REST + 0x2000) / 0x4000);
        g_joy_count[i + k] = (int)(GAMEPORT_REST + n);
    }
}

/* Marks both sticks calibrated and writes the ranges FUN_000207bd normalises with: centre
 * REST + 1 and ±REST, the inverse of the raw value a stick produces.  (The raw value is one
 * above the count: FUN_0002089a's counting loop calls host_poll, which delivers the frame's
 * timer callback - FUN_0002090b reads 0x201 for the buttons once - during the loop.)  The
 * guest reads the flags at 0x1FBE8 in its startup check (FUN_0004989c). */
void gameport_calibrate(void)
{
    for (unsigned i = 0; i < 2; i++) {
        g_mem[0x1fbe8u + i] = 1;
        MEMW16(0x1fbea + i * 2u, (uint16_t)(0x10000 - GAMEPORT_REST));
        MEMW16(0x1fbee + i * 2u, (uint16_t)GAMEPORT_REST);
        MEMW16(0x1fbf2 + i * 2u, (uint16_t)(0x10000 - GAMEPORT_REST));
        MEMW16(0x1fbf6 + i * 2u, (uint16_t)GAMEPORT_REST);
        MEMW16(0x1fbfa + i * 2u, (uint16_t)(GAMEPORT_REST + 1));
        MEMW16(0x1fbfe + i * 2u, (uint16_t)(GAMEPORT_REST + 1));
    }
}

/* set by a host that steps the machine frame by frame (recomp32.h) */
void (*g_frame_hook)(void);
/* set by a host that must be able to stop the guest from any poll site (recomp32.h) */
void (*g_poll_hook)(void);
static int g_retrace_up;

static void port_trace_hit(int out, uint16_t port, unsigned value)
{
    if (g_port_trace == 0) return;
    if (g_port_trace > 0) {
        g_port_trace--;
        fprintf(stderr, "port: %s %03x %s %02x at %08x\n", out ? "out" : "in ",
                port, out ? "<-" : "->", value, g_pc_hint);
    }
}

uint8_t port_in(uint16_t port)
{
    uint8_t v = 0xff;
    g_io_in++;
    g_port_hits[port & 0xffff]++;
    if (port == 0x388) v = opl_in(port);            /* the OPL2 status register */
    else if (port == 0x389) v = opl_in(port);       /* write-only: open bus */
    else if (sb16_has_port(port)) v = sb16_in(port);
    else if (dma_has_port(port)) v = dma_in(port);  /* 8237 address/count/status */
    else if (vga_has_port(port)) v = vga_in(port);  /* 0x3DA retrace, 0x3C7..0x3C9 DAC */
    else if (pit_has_port(port)) v = pit_in(port);  /* 0x40: the delay counter */
    else if (intr_has_port(port)) v = intr_in(port); /* 0x20/0x21, 0xA0/0xA1: the PICs */
    else if (port == 0x201) {
        /* the gameport: every read counts against the axes a write triggered */
        unsigned gv = g_joy_buttons & 0xf0u;
        for (int i = 0; i < 4; i++) {
            if (g_joy_left[i]) { gv |= 1u << i; g_joy_left[i]--; }
        }
        v = (uint8_t)gv;
    }
    if (port == 0x3da || port == 0x3ba) {
        /* The guest's frame boundary: FUN_0002CB82 leaves its second loop on the first
         * read with the retrace bit set, so the rising edge of bit 3 is the moment every
         * frame's work starts.  A host that wants one frame per call parks here. */
        int up = (v & 0x08) != 0;
        if (up && !g_retrace_up && g_frame_hook) g_frame_hook();
        g_retrace_up = up;
    }
    port_trace_hit(0, port, v);
    return v;
}

void port_out(uint16_t port, uint8_t value)
{
    g_io_out++;
    g_port_hits[port & 0xffff]++;
    if (port == 0x388 || port == 0x389) { opl_out(port, value); opl_log_write(port, value); }
    else if (sb16_has_port(port)) sb16_out(port, value);
    else if (dma_has_port(port)) dma_out(port, value);
    else if (vga_has_port(port)) vga_out(port, value);
    else if (pit_has_port(port)) pit_out(port, value);
    else if (intr_has_port(port)) intr_out(port, value);
    else if (port == 0x201) {
        /* a write triggers the four one-shots */
        for (int i = 0; i < 4; i++) g_joy_left[i] = (unsigned)g_joy_count[i];
    }
    port_trace_hit(1, port, value);
}

/* ---- interrupts -------------------------------------------------------------- */
/* Deliver a hardware interrupt to the handler the guest installed for it.
 *
 * The translation has no single EIP to hand back: a body is a C function and the address
 * being executed lives in the C call stack.  So delivery pushes the guest's frame the way
 * the CPU would (EFLAGS, CS, EIP - the last entered body address stands in for EIP) and
 * *calls* the handler; the handler's IRET returns through the C call, and the interrupted
 * body continues where it was.  The pushed EIP is therefore visible to a handler that
 * inspects its caller but never used to resume - which is why it is the body address and
 * not the exact instruction. */
uint32_t guest_flags(void)
{
    return 0x2u
         | (R8(0x200) ? 0x0001u : 0)     /* CF */
         | (R8(0x202) ? 0x0004u : 0)     /* PF */
         | (R8(0x204) ? 0x0010u : 0)     /* AF */
         | (R8(0x206) ? 0x0040u : 0)     /* ZF */
         | (R8(0x207) ? 0x0080u : 0)     /* SF */
         | (R8(0x208) ? 0x0100u : 0)     /* TF */
         | (g_iflag   ? 0x0200u : 0)     /* IF */
         | (R8(0x20a) ? 0x0400u : 0)     /* DF */
         | (R8(0x20b) ? 0x0800u : 0)     /* OF */
         | (R8(0x20d) ? 0x4000u : 0)     /* NT - part of the dword PUSHFD/IRET carry */
         | (R8(0x211) ? 0x40000u : 0)    /* the four bits Ghidra keeps beyond OF */
         | (R8(0x212) ? 0x80000u : 0)
         | (R8(0x213) ? 0x100000u : 0)
         | (R8(0x214) ? 0x200000u : 0);
}

/* The IRETD at the end of a handler pops EFLAGS into the flag *register*; the translated
 * code keeps its condition codes in R8(0x200..0x20b), which the handler's own instructions
 * will have overwritten - so the interrupted flags come back from the frame we pushed.
 * The emitter calls this after its own POPFD/IRETD too (Ghidra writes EFLAGS as one dword
 * and never decomposes it), so the two builds put the same bytes back.
 *
 * The five bytes beyond OF are part of that: the emitter decomposes a whole-EFLAGS write
 * into R8(0x20d) (NT) and R8(0x211..0x214) as well, so a save/restore that stops at OF
 * leaves them stale.  Measured at the first shot fired: R8(0x20d) was 1 in the
 * translation and 0 in the interpreter while both shadows said EFLAGS=0x203, and the two
 * bytes it then reached (0x29960, 0x29AD4) differed by exactly 0x4000 from poll 38 798 336
 * until the value was rewritten. */
void set_guest_flags(uint32_t f)
{
    R8(0x200) = (f & 0x0001u) ? 1 : 0;
    R8(0x202) = (f & 0x0004u) ? 1 : 0;
    R8(0x204) = (f & 0x0010u) ? 1 : 0;
    R8(0x206) = (f & 0x0040u) ? 1 : 0;
    R8(0x207) = (f & 0x0080u) ? 1 : 0;
    R8(0x208) = (f & 0x0100u) ? 1 : 0;
    R8(0x209) = (f & 0x0200u) ? 1 : 0;
    R8(0x20a) = (f & 0x0400u) ? 1 : 0;
    R8(0x20b) = (f & 0x0800u) ? 1 : 0;
    R8(0x20d) = (f & 0x4000u) ? 1 : 0;
    R8(0x211) = (f & 0x40000u) ? 1 : 0;
    R8(0x212) = (f & 0x80000u) ? 1 : 0;
    R8(0x213) = (f & 0x100000u) ? 1 : 0;
    R8(0x214) = (f & 0x200000u) ? 1 : 0;
    g_iflag   = (f & 0x0200u) ? 1 : 0;
}

static void deliver_vector(uint8_t vec, int irq)
{
    uint32_t handler = dos32_vector(vec);
    uint32_t esp_in = R32(0x010);
    static int vec_trace = -1;
    if (vec_trace < 0) { const char *e = getenv("SLIP_TRACE_VEC"); vec_trace = e != NULL; }
    if (vec_trace)
        fprintf(stderr, "vec: deliver %02x irq=%d handler=%08x (in_isr=%d pc=%08x sel=%04x base=%08x code=%02x %02x %02x %02x)\n",
                vec, irq, handler, g_in_isr, g_pc_hint, dos32_vector_sel(vec),
                dos32_seg_base(dos32_vector_sel(vec)),
                g_mem[handler], g_mem[handler + 1], g_mem[handler + 2], g_mem[handler + 3]);
    if (!handler) return;
    /* a 32-bit interrupt gate pushes EFLAGS, CS and EIP as *dwords* - IRETD pops twelve
     * bytes, so the CS slot must be a full dword or every interrupt leaks two bytes of the
     * guest's stack (and the handler reads a CS of "0x0202" out of EFLAGS) */
    R32(0x010) -= 4; MEMW32(R32(0x010), guest_flags());
    R32(0x010) -= 4; MEMW32(R32(0x010), R16(0x102));
    R32(0x010) -= 4; MEMW32(R32(0x010), g_pc_hint);
    g_irq_from[g_irq_from_n++ & 7] = g_pc_hint;
    uint32_t saved_flags = guest_flags();
    g_iflag = 0;                                    /* an interrupt gate clears IF */
    g_in_isr++;
    if (irq >= 0) intr_note_delivery(irq, handler);
    /* The CPU saves no general registers: a handler that uses one and does not push it
     * hands the interrupted code a different value.  Snapshotting the file names a
     * handler (or a translated body) that breaks that contract at the delivery that
     * broke it, instead of leaving a wild pointer to be found later. */
    uint32_t regs_in[8];
    for (int i = 0; i < 8; i++) regs_in[i] = R32((uint32_t)i * 4);
    machine_enter(handler, dos32_vector_sel(vec));
    g_in_isr--;
    if (vec == 8) {
        static const char *nm[8] = { "eax", "ecx", "edx", "ebx", "esp", "ebp", "esi", "edi" };
        static int logged_regs;
        for (int i = 0; i < 8 && logged_regs < 3; i++) {
            if (i == 4) continue;                   /* esp is checked below */
            uint32_t now = R32((uint32_t)i * 4);
            if (now != regs_in[i]) {
                fprintf(stderr, "intr: vector %02x left %s=%08x (was %08x) polls=%llu depth=%d esp=%08x/%08x"
                        " prev_entry=%08x entries:", vec, nm[i], now, regs_in[i], g_polls, g_in_isr + 1, esp_in, R32(0x010),
                        g_prev_entry);
                for (int k = 0; k < ENTRY_RING; k++)
                    fprintf(stderr, " %08x", g_prev_ring[(g_prev_n + k) % ENTRY_RING]);
                fprintf(stderr, "\n");
                logged_regs++;
            }
        }
    }
    set_guest_flags(saved_flags);                   /* the IRETD's restore */
    /* A handler's IRETD gives the stack back; if it does not, every frame the
     * deliverer pushed stays on the guest stack and the interrupted code's own
     * push/pop pairs start reading the leftovers.  Reporting the difference names
     * the delivery bug immediately instead of a wild pointer a million polls later. */
    if (R32(0x010) != esp_in)
        fprintf(stderr, "intr: vector %02x returned with esp %08x, entered with %08x"
                " (%d bytes leaked) polls=%llu pc=%08x\n",
                vec, R32(0x010), esp_in, (int)(esp_in - R32(0x010)), g_polls, g_pc_hint);
    if (irq >= 0 && intr_in_service(irq)) {
        static int logged[16];
        if (!logged[irq & 15])
            fprintf(stderr, "intr: IRQ%d handler returned without an EOI\n", irq);
        logged[irq & 15] = 1;
        intr_eoi(irq);
    }
}

/* The default timer handler a chaining client falls through to.
 *
 * The guest's 08h handler is a converted real-mode one: when its own count has not
 * expired it sends no EOI and jumps to the vector it saved with INT 31h 0204h before
 * installing itself - the default tick handler, which belongs to the machine, not to
 * the program.  In the original that is the BIOS tick: count 18.2 Hz in the BIOS data
 * area, call the user timer hook at INT 1Ch, send the EOI the client skipped, and
 * IRET - the IRET being what gives the interrupt frame back.  Without it every tick
 * left twelve bytes on the guest stack (measured: esp fell 12 bytes per delivery), so
 * the interrupted code's push/pop pairs read the leftovers and the first 0x8000-byte
 * table the video init builds walked off the end of its buffer.
 *
 * The address is not a translated body, so the dispatcher asks here before it looks
 * for one. */
static uint32_t g_prev_entry;
static uint32_t g_jump_lo, g_jump_hi;
static int g_jumps_shown;
int guest_machine_handler(uint32_t offset)
{
    /* Every entry passes through here, so this is where a transfer can be named: the
     * machine itself never jumps into the program, and a body is only ever entered from
     * the body that preceded it.  SLIP_TRACE_JUMP=lo:hi prints the previous entry when a
     * transfer lands in a range - the way a jump into a data region shows itself. */
    if (g_diag) {
        if (g_jump_hi && offset >= g_jump_lo && offset <= g_jump_hi && g_jumps_shown < 8) {
            uint32_t sp = R32(0x010);
            g_jumps_shown++;
            fprintf(stderr, "entry: %08x <- %08x (esp %08x, chain:", offset, g_prev_entry, sp);
            for (int i = 0; i < 10; i++) {
                uint32_t a = sp + (uint32_t)(i * 4), v = 0;
                if (a <= GUEST_RAM_SIZE - 4) memcpy(&v, g_mem + a, 4);
                fprintf(stderr, " %08x", v);
            }
            fprintf(stderr, ")\n");
        }
        g_prev_entry = offset;
        g_prev_ring[g_prev_n++ % ENTRY_RING] = offset;
    }
    if (offset != MACHINE_BIOS_TICK) return 0;
    g_tick_chain++;
    MEMW32(0x46C, MEM32(0x46C) + 1);        /* 0040:006C, the BIOS tick counter */
    deliver_vector(0x1C, -1);               /* INT 1Ch: the user hook (none installed here) */
    if (intr_in_service(0)) intr_eoi(0);    /* the EOI the chaining handler delegated */
    /* The IRET this stands in for: the frame the deliverer pushed is IP, CS, FLAGS, so the
     * CS slot goes back into the register before the stack pointer does - otherwise the
     * far jump's own `CS = alias` stays behind and every later `PUSH CS` in the program
     * (INT 33h 000Ch takes its handler as CS:offset) hands out the machine's selector. */
    R16(0x102) = (uint16_t)mem_read16(R32(0x010) + 4u);
    /* ...and so are the flags: an IRET is what gives them back, and the frame the
     * deliverer pushed carries the interrupted code's own.  Measured: a replayed handler
     * (fn_000289D7) came back with pf/zf/af of the handler's last arithmetic instead of
     * the frame's, while the interpreter's IRETD restored them - the only remaining
     * per-function difference that was not a documented model deviation. */
    uint32_t frame_flags = mem_read32(R32(0x010) + 8u);
    R32(0x010) += 12;
    set_guest_flags(frame_flags);
    return 1;
}

/* ---- the keyboard -------------------------------------------------------------- */
/* A key reaches the machine the way IRQ1 does, and the machine hands it on the way the
 * BIOS does: the program's own INT 15h/AH=4F hook first - the input module it copies into
 * a DOS block is such a hook, and it *consumes* the scan code and sets a bit in its key
 * table - and only a scan code the hook declines goes into the BIOS buffer INT 16h reads.
 *
 * SLIP_PRESS=<poll>:<scancode>[:<hold>][, ...] schedules presses, in hexadecimal, so a run
 * can prove what the program does with a key.  The make code is delivered at that poll and
 * the break code (scan code | 0x80) `hold` polls later, which is what the hook's "release
 * clears bits 0 and 1" path needs. */
#define MAX_PRESSES 16
static struct { unsigned long long at, release_at; uint8_t scan; int down; } g_press[MAX_PRESSES];
static int g_presses;
static unsigned long long g_keys_served;

static void press_init(void)
{
    /* The script belongs to this machine: a host that boots the program again in the same
     * process (a Unity play session does not unload the plugin) has to schedule its own
     * presses, and a list that still held the previous session's would silently drop them
     * once it was full.  Measured: the third play session of one editor never reached a
     * race, because MAX_PRESSES was reached and the front end was never walked. */
    g_presses = 0;
    g_keys_served = 0;
    const char *s = getenv("SLIP_PRESS");
    while (s && *s) {
        unsigned long at = 0, scan = 0, hold = 8;
        int n = 0;
        if (sscanf(s, "%lx:%lx:%lx%n", &at, &scan, &hold, &n) < 2 || !n) break;
        if (!press_add(at, at + (hold ? hold : 8), (unsigned)scan)) break;
        s += n;
        while (*s == ',' || *s == ' ') s++;
    }
    if (s && *s) fprintf(stderr, "key: SLIP_PRESS list truncated at %d presses\n", g_presses);
}

/* One scheduled press; the harness fills the list from SLIP_PRESS, a plugin host calls it
 * directly (recomp32.h).  The make code goes in at `at` and the break at `release_at`. */
int press_add(unsigned long long at, unsigned long long release_at, unsigned scan)
{
    if (g_presses >= MAX_PRESSES || scan > 0x7f) return 0;
    g_press[g_presses].at = at;
    g_press[g_presses].release_at = release_at;
    g_press[g_presses].scan = (uint8_t)scan;
    g_press[g_presses].down = 0;
    g_presses++;
    g_diag = 1;
    return 1;
}

static uint8_t ascii_of(uint8_t sc)
{
    if (sc >= 0x02 && sc <= 0x0b) return (uint8_t)('1' + (sc - 0x02));
    if (sc == 0x0c) return '-';
    if (sc == 0x0d) return '=';
    if (sc >= 0x10 && sc <= 0x19) return (uint8_t)('q' + (sc - 0x10));
    if (sc >= 0x1e && sc <= 0x26) return (uint8_t)('a' + (sc - 0x1e));
    if (sc >= 0x2c && sc <= 0x32) return (uint8_t)('z' + (sc - 0x2c));
    switch (sc) {
    case 0x01: return 0x1b;     /* esc */
    case 0x0e: return 0x08;     /* backspace */
    case 0x0f: return 0x09;     /* tab */
    case 0x1c: return 0x0d;     /* enter */
    case 0x39: return ' ';      /* space */
    default:   return 0;
    }
}

/* What the BIOS does with one scan code: run the protected-mode side's INT 15h/AH=4F hook
 * (real-mode code in a DOS block) and store the key only if the hook did not consume it. */
static void machine_key(uint8_t scan)
{
    uint32_t rm = dos32_rm_vector(0x15);
    int consumed = 0;
    static int key_trace = -1;
    if (key_trace < 0) { const char *e = getenv("SLIP_TRACE_KEY"); key_trace = e != NULL; }
    g_keys_served++;
    tape_event((scan & 0x80) ? TAPE_EV_KEY_BREAK : TAPE_EV_KEY_MAKE,
               (uint8_t)(scan & 0x7f), 0, 0, 0);
    if (key_trace)
        fprintf(stderr, "key: scan %02x at poll %llu -> real-mode INT 15h %08x\n",
                scan, g_polls, rm);
    if (rm) {
        uint16_t seg = (uint16_t)(rm >> 16), off = (uint16_t)rm;
        uint16_t sel = dos32_rm_alias(seg);
        if (sel) {
            /* the frame an INT pushes in real mode: IP, CS, FLAGS as words (the hook
             * edits the FLAGS slot to say whether it swallowed the key) */
            uint32_t esp0 = R32(0x010), eax0 = R32(0x000), fl = guest_flags();
            R32(0x010) -= 2; MEMW16(R32(0x010), (uint16_t)fl);
            R32(0x010) -= 2; MEMW16(R32(0x010), 0);
            R32(0x010) -= 2; MEMW16(R32(0x010), 0);
            R32(0x000) = 0x4F00u | scan;
            if (i386_call_far16(off, sel)) consumed = !R8(0x200);
            if (key_trace)
                fprintf(stderr, "key:   hook returned cf=%d (consumed=%d)\n",
                        (int)R8(0x200), consumed);
            R32(0x010) = esp0;
            R32(0x000) = eax0;
            set_guest_flags(fl);
        }
    }
    if (!consumed) dos32_kbd_push(scan, ascii_of(scan));
}

static void press_tick(void)
{
    for (int i = 0; i < g_presses; i++) {
        if (!g_press[i].down && g_press[i].at != ~0ull && g_polls >= g_press[i].at) {
            machine_key(g_press[i].scan);
            g_press[i].down = 1;
        } else if (g_press[i].down && g_polls >= g_press[i].release_at) {
            machine_key((uint8_t)(g_press[i].scan | 0x80));
            g_press[i].down = 0;
            g_press[i].at = ~0ull;              /* one shot: make, then break */
        }
    }
}

void guest_key(uint8_t scan) { machine_key(scan); }

/* SLIP_POKE=<poll>:<addr>:<len>:<value>[, ...] writes `len` bytes of `value` (little endian,
 * len 1..4) into guest RAM once, when the poll count first reaches `poll`.  It is a *harness
 * input*, applied to both builds from the same command line, so a parity run stays a parity
 * run.  It exists to reach state the front end only produces by a route the harness cannot
 * script - the attract race's autopilot switch [0x50254] is the case that matters, because
 * with it set FUN_000512D9 hands FUN_0005135E's triple to the physics for the player's record
 * too, and a Single Race can then finish and show the results. */
#define MAX_POKES 8
static struct { unsigned long long at; uint32_t addr; unsigned len, value; int done; } g_poke[MAX_POKES];
static int g_pokes;

static void poke_init(void)
{
    g_pokes = 0;                        /* per session, for the reason press_init() gives */
    const char *s = getenv("SLIP_POKE");
    while (s && *s) {
        unsigned long at = 0, addr = 0, len = 0, value = 0;
        int n = 0;
        if (sscanf(s, "%lx:%lx:%lx:%lx%n", &at, &addr, &len, &value, &n) < 4 || !n) break;
        if (!poke_add(at, (uint32_t)addr, (unsigned)len, (unsigned)value)) break;
        s += n;
        while (*s == ',' || *s == ' ') s++;
    }
    if (s && *s) fprintf(stderr, "poke: SLIP_POKE list truncated at %d pokes\n", g_pokes);
}

int poke_add(unsigned long long at, uint32_t addr, unsigned len, unsigned value)
{
    if (g_pokes >= MAX_POKES || len == 0 || len > 4) return 0;
    g_poke[g_pokes].at = at;
    g_poke[g_pokes].addr = addr;
    g_poke[g_pokes].len = len;
    g_poke[g_pokes].value = value;
    g_poke[g_pokes].done = 0;
    g_pokes++;
    g_diag = 1;
    return 1;
}

static void poke_tick(void)
{
    static int poke_trace = -1;
    if (poke_trace < 0) { const char *e = getenv("SLIP_TRACE_POKE"); poke_trace = e != NULL; }
    for (int i = 0; i < g_pokes; i++) {
        if (g_poke[i].done || g_polls < g_poke[i].at) continue;
        g_poke[i].done = 1;
        for (unsigned k = 0; k < g_poke[i].len; k++)
            MEMW8(g_poke[i].addr + k, (uint8_t)(g_poke[i].value >> (8 * k)));
        if (poke_trace)
            fprintf(stderr, "poke: %08x (%u) <- %08x at poll %llu\n",
                    g_poke[i].addr, g_poke[i].len, g_poke[i].value, g_polls);
    }
}

/* SLIP_MOUSE=<poll>:<event>:<dx>:<dy>[, ...]  - event 1 = movement, 2 = left button down,
 * 4 = left button up (the driver's event-mask bits).  The driver moves the cursor, then
 * calls the handler the program installed with INT 33h 000Ch with AX = the event, which is
 * exactly how the program's own mouse handler learns about it. */
#define MAX_EVENTS 64                  /* clicks in a row (One Player, vehicle, Accept, ...) */
static struct { unsigned long long at; int event, dx, dy; } g_mouse_ev[MAX_EVENTS];
static int g_mouse_ev_n;
static unsigned long long g_mouse_served;

static void mouse_init(void)
{
    g_mouse_ev_n = 0;                   /* per session, for the reason press_init() gives */
    g_mouse_served = 0;
    const char *s = getenv("SLIP_MOUSE");
    while (s && *s) {
        unsigned long at = 0, ev = 0, dx = 0, dy = 0;
        int n = 0;
        if (sscanf(s, "%lx:%lx:%ld:%ld%n", &at, &ev, &dx, &dy, &n) < 2 || !n) break;
        if (!mouse_add(at, (int)ev, (int)(int32_t)(uint32_t)dx, (int)(int32_t)(uint32_t)dy)) break;
        s += n;
        while (*s == ',' || *s == ' ') s++;
    }
    if (s && *s) fprintf(stderr, "mouse: SLIP_MOUSE list truncated at %d events\n", g_mouse_ev_n);
}

/* One scheduled mouse event (recomp32.h); the plugin host's front-end script is the same
 * list the harness's SLIP_MOUSE builds. */
int mouse_add(unsigned long long at, int event, int dx, int dy)
{
    if (g_mouse_ev_n >= MAX_EVENTS) return 0;
    g_mouse_ev[g_mouse_ev_n].at = at;
    g_mouse_ev[g_mouse_ev_n].event = event;
    g_mouse_ev[g_mouse_ev_n].dx = dx;
    g_mouse_ev[g_mouse_ev_n].dy = dy;
    g_mouse_ev_n++;
    g_diag = 1;
    return 1;
}

static void machine_mouse(int event, int dx, int dy)
{
    uint16_t mask = 0;
    uint32_t handler;
    static int mouse_trace = -1;
    if (mouse_trace < 0) { const char *e = getenv("SLIP_TRACE_MOUSE"); mouse_trace = e != NULL; }
    g_mouse_served++;
    tape_event(TAPE_EV_MOUSE, 0, (int16_t)dx, (int16_t)dy, (uint16_t)event);
    if (dx || dy) dos32_mouse_move(dx, dy);
    if (event & 2) dos32_mouse_buttons(1);
    if (event & 4) dos32_mouse_buttons(0);
    handler = dos32_mouse_handler(&mask);
    if (mouse_trace) {
        /* the client reads the position with INT 33h 0003h; printing the driver's own
         * position is what makes a script's geometry checkable (a click that misses is a
         * delta problem, and this is the only place the absolute position is known) */
        int mb, mx, my;
        dos32_mouse_state(&mb, &mx, &my);
        fprintf(stderr, "mouse: event %d at poll %llu at (%d,%d) -> handler %08x mask %04x"
                " (buttons %d) %s\n", event, g_polls, mx, my, handler, mask, mb,
                (handler && (mask & event)) ? "delivering" : "no handler");
    }
    if (!handler || !(mask & event)) return;
    /* The driver *is* the machine here, so it owns the interrupted context: it calls the
     * client's event handler from its own interrupt service routine, which saves the whole
     * register file (and the flags its IRET gives back) before it loads the handler's
     * arguments, and restores them afterwards.  Skipping that save handed the interrupted
     * code the callback arguments instead of its own registers: a button-up delivered
     * inside the timer handler's prologue - before its PUSH EBX/ECX/EDX - left dx=0000009b
     * (the cursor row) and bx=0 (no buttons) in fn_0002CB95's dirty-rectangle blit, whose
     * `SUB EDI,EBX`/`ADD EDI,EDX` then aimed the copy at the top of guest RAM instead of
     * the framebuffer, and the blit's rep movsd walked off the end of memory. */
    uint32_t saved[8];
    for (int i = 0; i < 8; i++) saved[i] = R32((uint32_t)i * 4);
    uint32_t saved_flags = guest_flags();
    R32(0x000) = (uint32_t)event;
    dos32_mouse_state((int *)&R32(0x00c), (int *)&R32(0x004), (int *)&R32(0x008));
    /* The driver calls the client's handler with a far call, and the handler at 0x1FED6
     * returns with RETF: a 32-bit far call pushes EIP and CS as two dwords, so the frame
     * is eight bytes.  Without it the RETF ate eight bytes of the interrupted code's own
     * frame - measured on the vehicle screen, where two button events moved ESP up by
     * 16 and the row blit's POP EDI/ESI read its neighbours' saved values, so the blit
     * freed a pointer it had computed from the wrong table entry. */
    uint32_t esp_in = R32(0x010);
    R32(0x010) -= 4; MEMW32(R32(0x010), (uint32_t)R16(0x102));   /* the caller's CS */
    R32(0x010) -= 4; MEMW32(R32(0x010), 0u);                     /* the driver's EIP */
    /* The callback is entered with AX/BX/CX/DX loaded, so this snapshot only says whether
     * it handed the driver its arguments back - a canary for a handler whose body was cut
     * short (a PUSHAD with no POPAD shows up here at once).  The interrupted file is put
     * back from `saved` below either way. */
    uint32_t regs_in[8];
    for (int i = 0; i < 8; i++) regs_in[i] = R32((uint32_t)i * 4);
    machine_enter(handler, R16(0x102));
    static const char *nm[8] = { "eax", "ecx", "edx", "ebx", "esp", "ebp", "esi", "edi" };
    static int logged;
    for (int i = 0; i < 8 && logged < 3; i++) {
        if (i == 4) continue;
        if (R32((uint32_t)i * 4) != regs_in[i]) {
            fprintf(stderr, "mouse: handler %08x left %s=%08x (was %08x) polls=%llu"
                    " esp=%08x/%08x\n", handler, nm[i], R32((uint32_t)i * 4), regs_in[i],
                    g_polls, esp_in, R32(0x010));
            logged++;
        }
    }
    if (R32(0x010) != esp_in)
        fprintf(stderr, "mouse: handler %08x returned with esp %08x, entered with %08x"
                " (%d bytes leaked) polls=%llu\n", handler, R32(0x010), esp_in,
                (int)(esp_in - R32(0x010)), g_polls);
    /* the driver's PUSHAD/POPAD (and the frame its IRET gives back): this is what makes
     * the delivery invisible to the code it interrupted */
    R32(0x010) = esp_in;
    for (int i = 0; i < 8; i++)
        if (i != 4) R32((uint32_t)i * 4) = saved[i];
    set_guest_flags(saved_flags);
}

static void mouse_tick(void)
{
    for (int i = 0; i < g_mouse_ev_n; i++) {
        if (g_mouse_ev[i].at == ~0ull || g_polls < g_mouse_ev[i].at) continue;
        machine_mouse(g_mouse_ev[i].event, g_mouse_ev[i].dx, g_mouse_ev[i].dy);
        g_mouse_ev[i].at = ~0ull;
    }
}

void input_skip_before(unsigned long long polls)
{
    for (int i = 0; i < g_presses; i++) {
        if (g_press[i].at == ~0ull || g_press[i].at >= polls) continue;
        if (g_press[i].release_at < polls) g_press[i].at = ~0ull;   /* make and break past */
        else g_press[i].down = 1;                                   /* held across the start */
    }
    for (int i = 0; i < g_mouse_ev_n; i++)
        if (g_mouse_ev[i].at != ~0ull && g_mouse_ev[i].at < polls) g_mouse_ev[i].at = ~0ull;
    for (int i = 0; i < g_pokes; i++)
        if (!g_poke[i].done && g_poke[i].at < polls) g_poke[i].done = 1;
}


/* ---- the closed-loop keyboard driver (SLIP_AUTO) --------------------------------------
 * A lap needs the craft flown, and this harness has no window, so the input has to be
 * derived from the machine's own state: the controller reads the car's 16.16 world
 * position out of the race's entity list ([0x26628] + 0xAE + 0x14/0x18/0x1c), takes the
 * heading from the position's own history and presses the keys the game reads.  Nothing
 * in the guest is written, so this is still *input*: both builds compute the same keys
 * from the same state and a parity run stays a parity run.  Every decision is printed, so
 * the schedule it produces can be recorded and replayed as a fixed press list.
 *
 * The course is followed the way the game itself judges it, along the track's slot graph.
 * [0x33D40] is the slot array, [0x33D44] the box table: a slot names its box at +2 and
 * its own 16.16 origin at +0x12/+0x16/+0x1a, and the box holds a validity word at +4 and
 * six signed 1/1024-unit bounds at +8..+0x12 (FUN_000384ed/FUN_00038524).  The lap is
 * decided on the last->first slot transition (FUN_0005a4ec), so the driver is given the
 * route as a list of slot offsets and steers at the origin of the next one - the centre of
 * its box, the point furthest from its walls - advancing when the car's own box test says
 * it has entered that slot.  Re-measuring the test in the host instead of reading the
 * car's cached pointer keeps the progress monotone through a wall contact.
 *
 *   SLIP_AUTO_SLOTS="1eb2,87a,858,..."  the lap route, slot offsets relative to [0x33d40]
 *   SLIP_AUTO_EVERY=<hex polls>         controller period   (default 0x8000)
 *   SLIP_AUTO_AT=<hex poll>             first decision      (default 0x2400000)
 *   SLIP_AUTO_LOOK=<metres>             look-ahead along the route (default 6)
 *   SLIP_AUTO_NEAR=<metres>             path mode arrival radius (default 0.8)
 *   SLIP_AUTO_LOG=1                     print every decision
 *
 * The craft is the entity the player's driver record names (its handle at +0x1a is a byte
 * offset into [0x26628]) and the arrows drive the two *sticky* analogue axes the game
 * exposes at 0x54420/0x54422, so the driver servos those axes; see the notes on
 * FUN_00059904/FUN_00059A05.  Space is not a control - it ends the race - so it is never
 * pressed.
 */
#define AUTO_SLOT_MAX 128
#define AUTO_PATH_MAX 512
#define AUTO_HIST     6
#define AUTO_KEY_L 0
#define AUTO_KEY_R 1
#define AUTO_KEY_U 2
#define AUTO_KEY_D 3
#define AUTO_KEY_SPACE 4
static unsigned short g_aslot[AUTO_SLOT_MAX];
static struct { double ox, oy, oz, lo[3], hi[3]; int ok; } g_aroute[AUTO_SLOT_MAX];
static struct { double x, y, z; } g_apath[AUTO_PATH_MAX];
static int      g_apathn, g_apathi, g_arejoin;
static unsigned long long g_astall2;
static int      g_astall2i;
static double   g_auto_near = 0.8;
static double   g_auto_look = 6.0;
static int      g_aslotn, g_asloti, g_aroute_ok, g_auto_on, g_auto_log;
static unsigned long long g_auto_next, g_auto_period, g_auto_at;
static uint8_t  g_auto_key[5];
static double   g_ahist[AUTO_HIST][3];
static unsigned long long g_astall_at;
static int      g_astall_i;
static int      g_ahist_i, g_ahist_n;

static uint32_t gm32(uint32_t a) { uint32_t v; memcpy(&v, g_mem + (a & (GUEST_RAM_SIZE - 1)), 4); return v; }
static double   gm16_16(uint32_t a) { return (double)(int32_t)gm32(a) / 65536.0; }
static int      gm16(uint32_t a) { int16_t v; memcpy(&v, g_mem + (a & (GUEST_RAM_SIZE - 1)), 2); return v; }
static unsigned gm16u(uint32_t a) { uint16_t v; memcpy(&v, g_mem + (a & (GUEST_RAM_SIZE - 1)), 2); return v; }

/* ---- the slot graph, and the closed route (SLIP_DUMP_SLOTS) ---------------------------
 * The course is a graph, not a chain, and the lap is one transition of it: FUN_0005A4EC
 * reads the array's first and last slot from the header words at +4 and +6 and counts a lap
 * on last -> first (and sets the backwards flag at +0x22 on first -> last).
 *
 * A slot record names its box at +2, up to three neighbours at +4/+8/+0xC and its own
 * 16.16 origin at +0x12/+0x16/+0x1a; the box holds a mesh offset at +4 (0 = no geometry,
 * the slot cannot be entered) and six signed 1/1024-unit bounds at +8..+0x12, which
 * FUN_00038524 compares against position-origin after scaling them by 64.
 *
 * The two forward neighbours are stored in a geometric order, not as "prev/next" - at
 * 0x0860 the previous slot is +8 and at 0x083e it is +4 - and near 0x1e5e the track forks
 * into two drivable continuations that rejoin at 0x1ace.  So the walk picks, at every
 * slot, the neighbour whose origin lies furthest along the direction the walk is already
 * travelling (the test a driver applies), preferring a slot it has not seen yet so that
 * the two-slot parallel lanes around 0x0b1a/0x081c cannot trap it in a 2-cycle.
 *
 *   SLIP_DUMP_SLOTS=<hex poll>[:<file>]  dump the route once the array is loaded
 */
#define SLOT_WALK_MAX 128
static int slots_dump(const char *path)
{
    uint32_t sbase = gm32(0x33D40), bbase = gm32(0x33D44);
    if (sbase < 0x10000 || sbase > GUEST_RAM_SIZE - 0x1000) return 0;
    if (bbase < 0x10000 || bbase > GUEST_RAM_SIZE - 0x1000) return 0;
    unsigned w0 = gm16u(sbase), w2 = gm16u(sbase + 2);
    unsigned first = gm16u(sbase + 4), last = gm16u(sbase + 6);
    if (!first || !last) return 0;                 /* the track is not in memory yet */
    if (gm16u(sbase + first) == 0 && gm16u(sbase + first + 2) == 0) return 0;

    static unsigned short route[SLOT_WALK_MAX];
    int n = 0, closed = 0;
    unsigned cur = first, prev = last;
    for (int i = 0; i < SLOT_WALK_MAX; i++) {
        route[n] = (unsigned short)cur;
        double ox = gm16_16(sbase + cur + 0x12), oy = gm16_16(sbase + cur + 0x16),
               oz = gm16_16(sbase + cur + 0x1a);
        unsigned box = bbase + gm16u(sbase + cur + 2);
        double bx[3], bz[3];
        int valid = gm16u(box + 4) != 0;
        for (int k = 0; k < 3; k++) {
            bx[k] = gm16(box + 8 + 4 * k) * (64.0 / 65536.0);
            bz[k] = gm16(box + 0xa + 4 * k) * (64.0 / 65536.0);
        }
        fprintf(stderr, "slots: %2d %04x type %u box %04x origin (%7.3f,%6.3f,%7.3f)"
                " box %s x[%+6.2f..%+6.2f] y[%+5.2f..%+5.2f] z[%+6.2f..%+6.2f] n=[%04x %04x %04x]\n",
                n, cur, gm16u(sbase + cur), gm16u(sbase + cur + 2), ox, oy, oz,
                valid ? "geometry" : "EMPTY",
                bx[0], bz[0], bx[1], bz[1], bx[2], bz[2],
                gm16u(sbase + cur + 4), gm16u(sbase + cur + 8), gm16u(sbase + cur + 0xC));
        n++;
        double hx = ox - gm16_16(sbase + prev + 0x12), hz = oz - gm16_16(sbase + prev + 0x1a);
        double hn = sqrt(hx * hx + hz * hz);
        if (hn > 0) { hx /= hn; hz /= hn; }
        unsigned best = 0;
        double bestdot = -2;
        for (int k = 0; k < 3; k++) {
            unsigned cand = gm16u(sbase + cur + 4 + 4 * k);
            if (!cand || cand == prev || cand >= 0x10000) continue;
            double cx = gm16_16(sbase + cand + 0x12) - ox;
            double cz = gm16_16(sbase + cand + 0x1a) - oz;
            double cn = sqrt(cx * cx + cz * cz);
            if (cn <= 0) continue;
            double dot = (cx * hx + cz * hz) / cn;
            int was = 0;
            for (int j = 0; j < n; j++) if (route[j] == cand) was = 1;
            if (was) dot -= 0.5;
            if (dot > bestdot) { bestdot = dot; best = cand; }
        }
        if (!best) { fprintf(stderr, "slots: dead end at %04x\n", cur); break; }
        if (best == first) { closed = 1; break; }
        prev = cur;
        cur = best;
    }
    fprintf(stderr, "slots: array %08x boxes %08x w0=%04x w2=%04x first=%04x last=%04x"
            " -> %d slot(s), %s\n", sbase, bbase, w0, w2, first, last, n,
            closed ? "closed" : "NOT CLOSED");
    if (!closed) return 1;
    fprintf(stderr, "slots: route");
    for (int i = 0; i < n; i++) fprintf(stderr, "%s%04x", i ? "," : " ", route[i]);
    fprintf(stderr, "\n");
    if (path && *path) {
        FILE *f = fopen(path, "wb");
        if (!f) fprintf(stderr, "slots: cannot write %s\n", path);
        else {
            for (int i = 0; i < n; i++) fprintf(f, "%s%04x", i ? "," : "", route[i]);
            fprintf(f, "\n");
            fclose(f);
            fprintf(stderr, "slots: wrote %d slot(s) to %s\n", n, path);
        }
    }
    return 1;
}

static void slots_tick(void)
{
    static int on = -1, done;
    static unsigned long long at;
    static char path[512];
    if (on < 0) {
        const char *e = getenv("SLIP_DUMP_SLOTS");
        on = 0;
        if (e && *e) {
            char *end;
            at = strtoull(e, &end, 16);
            if (*end == ':' && end[1]) {
                strncpy(path, end + 1, sizeof path - 1);
                for (char *p = path; *p; p++) if (*p == '/') *p = '\\';
            }
            on = 1;
            fprintf(stderr, "slots: dumping at poll %llu%s%s\n", at, path[0] ? " to " : "", path);
        }
    }
    if (!on || done || g_polls < at) return;
    if (!slots_dump(path)) return;                 /* not loaded yet: retry next poll */
    done = 1;
}

/* SLIP_AI_LOG=1 records where the opponents are.  They fly the course for a living, so
 * their own trajectories are a proven racing line and the cheapest way to learn a route
 * the player's craft has never completed; SLIP_AI_EVERY sets the sampling period. */
static void ai_tick(void)
{
    static int on = -1, ents = 14;
    static unsigned long long next, period;
    if (on < 0) {
        const char *e = getenv("SLIP_AI_LOG");
        on = (e && *e && *e != '0');
        period = 0x40000;
        if ((e = getenv("SLIP_AI_EVERY"))) period = strtoull(e, NULL, 16);
        if ((e = getenv("SLIP_AI_ENTS"))) ents = atoi(e);
        if (on) fprintf(stderr, "ai: logging %d opponents every %llu polls\n", ents, period);
    }
    if (!on || g_polls < next) return;
    next = g_polls + period;
    uint32_t base = gm32(0x26628);
    if (base < 0x10000 || base > GUEST_RAM_SIZE - 0x1000) return;
    for (int i = 2; i < 2 + ents && i < 20; i++) {
        uint32_t e = base + 0xAE * (uint32_t)i;
        fprintf(stderr, "ai: poll=%llu ent=%d %.3f %.3f %.3f\n", g_polls, i,
                gm16_16(e + 0x14), gm16_16(e + 0x18), gm16_16(e + 0x1c));
    }
}

static void auto_key(int i, uint8_t scan, int want)
{
    if (g_auto_key[i] == want) return;
    g_auto_key[i] = (uint8_t)want;
    machine_key(want ? scan : (uint8_t)(scan | 0x80));
}

static void auto_release(void)
{
    auto_key(AUTO_KEY_L, 0x4b, 0); auto_key(AUTO_KEY_R, 0x4d, 0);
    auto_key(AUTO_KEY_U, 0x48, 0); auto_key(AUTO_KEY_D, 0x50, 0);
    auto_key(AUTO_KEY_SPACE, 0x39, 0);
}

static void auto_init(void)
{
    const char *s = getenv("SLIP_AUTO_PATH");
    const char *e;
    if (s && *s) {                                     /* a recorded line, point by point */
        g_auto_on = 1;
        while (*s && g_apathn < AUTO_PATH_MAX) {
            int n = 0;
            double x, y, z;
            if (sscanf(s, "%lf,%lf,%lf%n", &x, &y, &z, &n) != 3) break;
            g_apath[g_apathn].x = x; g_apath[g_apathn].y = y; g_apath[g_apathn].z = z;
            g_apathn++;
            s += n;
            while (*s == ';' || *s == ' ') s++;
        }
    }
    if (!g_auto_on) {
        s = getenv("SLIP_AUTO_SLOTS");
        if (!s || !*s) return;
        g_auto_on = 1;
    }
    g_auto_period = 0x8000;
    g_auto_at = 0x2400000;
    if ((e = getenv("SLIP_AUTO_EVERY"))) g_auto_period = strtoull(e, NULL, 16);
    if ((e = getenv("SLIP_AUTO_AT"))) g_auto_at = strtoull(e, NULL, 16);
    if ((e = getenv("SLIP_AUTO_NEAR"))) g_auto_near = atof(e);
    if ((e = getenv("SLIP_AUTO_LOOK"))) g_auto_look = atof(e);
    g_auto_log = getenv("SLIP_AUTO_LOG") != NULL;
    if (g_apathn) {
        fprintf(stderr, "auto: %d path point(s), period %llu polls, near %.2f, start at %llu\n",
                g_apathn, g_auto_period, g_auto_near, g_auto_at);
        return;
    }
    s = getenv("SLIP_AUTO_SLOTS");
    while (*s && g_aslotn < AUTO_SLOT_MAX) {
        char *end;
        unsigned long v = strtoul(s, &end, 16);
        if (end == s) break;
        if (v && v < 0x10000) g_aslot[g_aslotn++] = (unsigned short)v;
        s = end;
        while (*s == ',' || *s == ';' || *s == ' ') s++;
    }
    fprintf(stderr, "auto: %d slot(s) on the route, period %llu polls, start at %llu\n",
            g_aslotn, g_auto_period, g_auto_at);
}

/* The track's slot table is only built when a track loads, so the route's origins and
 * boxes are lifted out of guest memory on the first decision and then kept.  [0x33D40]
 * is only a valid slot array once the header names the first and last slot (words at +4
 * and +6, which is what FUN_0005a4ec compares against), so a decision that arrives before
 * the track has loaded has to wait instead of caching an empty array. */
static void auto_read_route(void)
{
    uint32_t sbase = gm32(0x33D40), bbase = gm32(0x33D44);
    if (sbase < 0x10000 || sbase > GUEST_RAM_SIZE - 0x100) return;
    if (bbase < 0x10000 || bbase > GUEST_RAM_SIZE - 0x100) return;
    if (gm16u(sbase + 4) == 0 || gm16u(sbase + 6) == 0) return;
    for (int k = 0; k < g_aslotn; k++) {
        uint32_t s = sbase + g_aslot[k];
        g_aroute[k].ox = gm16_16(s + 0x12);
        g_aroute[k].oy = gm16_16(s + 0x16);
        g_aroute[k].oz = gm16_16(s + 0x1a);
        uint32_t box = bbase + gm16u(s + 2);
        g_aroute[k].ok = gm16u(box + 4) != 0;
        for (int i = 0; i < 3; i++) {
            g_aroute[k].lo[i] = gm16(box + 8 + 4 * i) * (64.0 / 65536.0);
            g_aroute[k].hi[i] = gm16(box + 0xa + 4 * i) * (64.0 / 65536.0);
        }
    }
    g_aroute_ok = 1;
    if (g_auto_log)
        for (int k = 0; k < g_aslotn; k++)
            fprintf(stderr, "auto: route %d slot 0x%04x origin (%7.3f,%7.3f,%7.3f) box %s"
                    " x[%+6.2f..%+6.2f] y[%+5.2f..%+5.2f] z[%+6.2f..%+6.2f]\n", k,
                    g_aslot[k], g_aroute[k].ox, g_aroute[k].oy, g_aroute[k].oz,
                    g_aroute[k].ok ? "valid" : "EMPTY",
                    g_aroute[k].lo[0], g_aroute[k].hi[0], g_aroute[k].lo[1],
                    g_aroute[k].hi[1], g_aroute[k].lo[2], g_aroute[k].hi[2]);
}

static int auto_in_slot(int k, double x, double y, double z)
{
    if (k < 0 || k >= g_aslotn || !g_aroute[k].ok) return 0;
    return x >= g_aroute[k].ox + g_aroute[k].lo[0] && x <= g_aroute[k].ox + g_aroute[k].hi[0] &&
           y >= g_aroute[k].oy + g_aroute[k].lo[1] && y <= g_aroute[k].oy + g_aroute[k].hi[1] &&
           z >= g_aroute[k].oz + g_aroute[k].lo[2] && z <= g_aroute[k].oz + g_aroute[k].hi[2];
}

/* The player's craft is the entity its own driver record names.  [0x592d0] is the record
 * list (count u16 at +0, then 0x4e-byte records), the player is the record whose type word
 * at +2 is 0 and its handle at +0x1a is the entity's *byte* offset into [0x26628] - 0x6cc
 * in Practice, i.e. entity 10, while the nine opponents are 1..9.  Reading entity 1 instead
 * is a stationary opponent, which is why a driver aimed at the wrong craft never moved. */
static uint32_t auto_player_entity(void)
{
    uint32_t list = gm32(0x592D0), base = gm32(0x26628);
    if (list < 0x10000 || list > GUEST_RAM_SIZE - 0x100) return 0;
    if (base < 0x10000 || base > GUEST_RAM_SIZE - 0x1000) return 0;
    unsigned n = gm16u(list);
    if (!n || n > 32) return 0;
    for (unsigned k = 0; k < n; k++) {
        uint32_t rec = list + 2 + 0x4E * k;
        if (gm16u(rec + 2) != 0) continue;
        unsigned h = gm16u(rec + 0x1A);
        if (!h || h >= 0x1000) return 0;
        return base + h;
    }
    return 0;
}

/* Pure pursuit on the route polyline (closed through the finish line).  The craft's
 * position is projected onto the nearest segment, and the aim point is `look` metres
 * further along the route.  This survives a wall contact (the projection simply lands on
 * an earlier segment) and it starts turning before a corner, which a "steer at the next
 * slot centre" rule does not: measured, that rule overshot the 0x1e5e fork at 3.8 m/s and
 * then circled the craft for 90 M polls. */
static int route_carrot(double px, double pz, double look,
                        double *tx, double *ty, double *tz)
{
    int best = 0, best_seg = 0;
    double bt = 0, bd = 1e18;
    for (int k = 0; k < g_aslotn; k++) {
        int k2 = (k + 1) % g_aslotn;
        if (!g_aroute[k].ok || !g_aroute[k2].ok) continue;
        double ax = g_aroute[k].ox, az = g_aroute[k].oz;
        double sx = g_aroute[k2].ox - ax, sz = g_aroute[k2].oz - az;
        double len2 = sx * sx + sz * sz;
        double t = len2 > 0 ? ((px - ax) * sx + (pz - az) * sz) / len2 : 0;
        if (t < 0) t = 0;
        if (t > 1) t = 1;
        double qx = ax + sx * t, qz = az + sz * t;
        double d = (px - qx) * (px - qx) + (pz - qz) * (pz - qz);
        if (d < bd) { bd = d; best = k; bt = t; best_seg = k; }
    }
    if (bd > 900.0) return (int)bd;                /* off the course: no carrot */
    double left = look;
    int k = best_seg;
    double fx = g_aroute[best_seg].ox +
                (g_aroute[(best_seg + 1) % g_aslotn].ox - g_aroute[best_seg].ox) * bt;
    double fy = g_aroute[best_seg].oy +
                (g_aroute[(best_seg + 1) % g_aslotn].oy - g_aroute[best_seg].oy) * bt;
    double fz = g_aroute[best_seg].oz +
                (g_aroute[(best_seg + 1) % g_aslotn].oz - g_aroute[best_seg].oz) * bt;
    double step = sqrt((g_aroute[(best_seg + 1) % g_aslotn].ox - g_aroute[best_seg].ox) *
                       (g_aroute[(best_seg + 1) % g_aslotn].ox - g_aroute[best_seg].ox) +
                       (g_aroute[(best_seg + 1) % g_aslotn].oz - g_aroute[best_seg].oz) *
                       (g_aroute[(best_seg + 1) % g_aslotn].oz - g_aroute[best_seg].oz)) *
                 (1.0 - bt);
    for (int guard = 0; guard < g_aslotn; guard++) {
        int nk = (k + 1) % g_aslotn;
        if (step >= left) {
            double f = left / step;
            *tx = fx + (g_aroute[nk].ox - fx) * f;
            *ty = fy + (g_aroute[nk].oy - fy) * f;
            *tz = fz + (g_aroute[nk].oz - fz) * f;
            return 0;
        }
        left -= step;
        fx = g_aroute[nk].ox; fy = g_aroute[nk].oy; fz = g_aroute[nk].oz;
        k = nk;
        step = sqrt((g_aroute[(k + 1) % g_aslotn].ox - fx) *
                    (g_aroute[(k + 1) % g_aslotn].ox - fx) +
                    (g_aroute[(k + 1) % g_aslotn].oz - fz) *
                    (g_aroute[(k + 1) % g_aslotn].oz - fz));
        if (step <= 0) return -1;
    }
    *tx = fx; *ty = fy; *tz = fz;
    return 0;
}

static void auto_tick(void)
{
    if (!g_auto_on || g_polls < g_auto_at || g_polls < g_auto_next) return;
    g_auto_next = g_polls + g_auto_period;
    uint32_t car = auto_player_entity();
    if (!car) return;
    double px = gm16_16(car + 0x14), py = gm16_16(car + 0x18), pz = gm16_16(car + 0x1c);
    if (!g_aroute_ok) auto_read_route();
    if (!g_aroute_ok) return;

    g_ahist[g_ahist_i][0] = px; g_ahist[g_ahist_i][1] = py; g_ahist[g_ahist_i][2] = pz;
    g_ahist_i = (g_ahist_i + 1) % AUTO_HIST;
    if (g_ahist_n < AUTO_HIST) g_ahist_n++;

    double hx = 0, hz = 0;                            /* heading over the whole window, so a
                                                       * single wall bounce cannot flip it */
    if (g_ahist_n > 1) {
        int newest = (g_ahist_i + AUTO_HIST - 1) % AUTO_HIST;
        int oldest = (g_ahist_i + AUTO_HIST - g_ahist_n) % AUTO_HIST;
        double dx = g_ahist[newest][0] - g_ahist[oldest][0];
        double dz = g_ahist[newest][2] - g_ahist[oldest][2];
        double d = sqrt(dx * dx + dz * dz);
        if (d > 1.0 / 4096.0) { hx = dx / d; hz = dz / d; }
    }

    double tx, ty, tz;
    if (g_apathn) {                                   /* follow a recorded line point by point:
                                                       * a flown line is the only evidence that
                                                       * a gap in the geometry is passable */
        for (;;) {                                     /* advance on arrival, and also once the
                                                       * car is past the point along the line: a
                                                       * lateral error of a metre must not freeze
                                                       * the index behind the craft */
            if (g_apathi >= g_apathn) { auto_release(); return; }
            double dx = g_apath[g_apathi].x - px, dz = g_apath[g_apathi].z - pz;
            double d = sqrt(dx * dx + dz * dz);
            double sx = 0.0, sz = 0.0;
            if (g_apathi + 1 < g_apathn) {
                sx = g_apath[g_apathi + 1].x - g_apath[g_apathi].x;
                sz = g_apath[g_apathi + 1].z - g_apath[g_apathi].z;
            }
            int past = (dx * sx + dz * sz) < 0.0;
            if (!(d < g_auto_near || (past && d < 6.0))) break;
            if (g_auto_log)
                fprintf(stderr, "auto: poll=%llu pass point %d at (%.3f, %.3f) dist %.3f\n",
                        g_polls, g_apathi, px, pz, d);
            g_apathi++;
        }
        if (g_astall2i != g_apathi) { g_astall2i = g_apathi; g_astall2 = g_polls; }
        else if (g_polls - g_astall2 > 0x200000) {
            /* no progress for 2 s of race time: the index has lost the craft, so jump to the
             * first point of the line that is actually reachable (this is what a driver does
             * after a wall contact - rejoin the line, do not chase a point behind the wall) */
            int moved = 0;
            for (int k = g_apathi + 1; k < g_apathi + 60 && k < g_apathn; k++) {
                double ex = g_apath[k].x - px, ez = g_apath[k].z - pz;
                if (ex * ex + ez * ez < 144.0) { g_apathi = k; moved = 1; break; }
            }
            if (!moved && g_apathi + 1 < g_apathn) g_apathi++;
            g_astall2 = g_polls;
            g_astall2i = g_apathi;
            if (g_auto_log)
                fprintf(stderr, "auto: poll=%llu stalled: index moved to %d at (%.3f, %.3f)\n",
                        g_polls, g_apathi, px, pz);
        }
        tx = g_apath[g_apathi].x; ty = g_apath[g_apathi].y; tz = g_apath[g_apathi].z;
        {   /* rejoin: when the craft is well off the line, aim at the nearest point ahead
             * instead of at the one after it - a diagonal chase into a doorway is exactly
             * how it gets pinned against the wall beside it */
            double ddx = tx - px, ddz = tz - pz;
            if (ddx * ddx + ddz * ddz > 2.25) {
                int best = g_apathi;
                double bd = ddx * ddx + ddz * ddz;
                for (int k = g_apathi + 1; k < g_apathi + 24 && k < g_apathn; k++) {
                    double ex = g_apath[k].x - px, ez = g_apath[k].z - pz;
                    double d2 = ex * ex + ez * ez;
                    if (d2 < bd) { bd = d2; best = k; }
                }
                g_arejoin = best;
                tx = g_apath[best].x; ty = g_apath[best].y; tz = g_apath[best].z;
            }
        }
    } else {
        double cxx, cyy, czz;
        if (route_carrot(px, pz, g_auto_look, &cxx, &cyy, &czz) != 0) {
            auto_release();
            return;
        }
        tx = cxx; ty = cyy; tz = czz;
    }
    double ax = tx - px, az = tz - pz;
    double dist = sqrt(ax * ax + az * az);
    double err = atan2(ax, az) - atan2(hx, hz);
    while (err > 3.14159265358979) err -= 6.28318530717959;
    while (err < -3.14159265358979) err += 6.28318530717959;

    /* The keys do not steer the craft, they move the *stick*: FUN_00059a05 subtracts the
     * frame delta from the axis word while a key is held and leaves the word where it is
     * when the key is released, so an axis parked at full lock keeps the craft turning and
     * a bang-bang driver spirals (measured: the craft circled from 65 M to 130 M polls
     * after one overshoot at the 0x1e5e fork).  The driver therefore servos the axes it can
     * read back at 0x54420/0x54422 (x = 0x4b/0x4d, y = 0x48/0x50) instead of pressing a key
     * for as long as the error says.  A key is held until the axis reaches the value the
     * heading error asks for and then released. */
    double want_x = err * 1.6, want_y = -(ty - py) * 0.8;
    if (want_x > 1) want_x = 1; else if (want_x < -1) want_x = -1;
    if (want_y > 1) want_y = 1; else if (want_y < -1) want_y = -1;
    double cur_x = (double)gm16(0x54420) / 16384.0;
    double cur_y = (double)gm16(0x54422) / 16384.0;
    int left = 0, right = 0, up = 0, down = 0;
    if (cur_x < want_x - 0.08) right = 1;
    else if (cur_x > want_x + 0.08) left = 1;
    /* the second axis runs the other way (measured: 0x48 drives it to -1, 0x50 to +1, and
     * +1 descends), so "up" presses 0x48 for a *negative* axis value */
    if (cur_y < want_y - 0.08) down = 1;
    else if (cur_y > want_y + 0.08) up = 1;

    /* The arrows are the whole driving control: the binding record at 0x492ba is
     * scheme 0 with 4b/4d/48/50 (left, right, up, down) on the two stick axes, and the
     * three action keys 39/38/1d (space, alt, ctrl).  Space is *not* a throttle - the
     * race loop tests that scan code at 0x58d3a and returns, so a held space ends the
     * race after one frame (measured: 673 frame iterations without it, 1 with it).
     * The craft accelerates by itself. */
    auto_key(AUTO_KEY_L, 0x4b, left);
    auto_key(AUTO_KEY_R, 0x4d, right);
    auto_key(AUTO_KEY_U, 0x48, up);
    auto_key(AUTO_KEY_D, 0x50, down);
    if (g_auto_log)
        fprintf(stderr, "auto: poll=%llu pos=(%7.3f,%7.3f,%7.3f) at %d/%d"
                " target (%7.3f,%6.3f,%7.3f) dist=%6.3f err=%+.3f stick=(%+.2f,%+.2f) want=(%+.2f,%+.2f) keys=%c%c%c%c\n",
                g_polls, px, py, pz, g_asloti, g_aslotn,
                tx, ty, tz, dist, err, cur_x, cur_y, want_x, want_y,
                left ? 'L' : '-', right ? 'R' : '-', up ? 'U' : '-', down ? 'D' : '-');
}

/* An interrupt is a modelled service: the emitted code calls dos_int(vector) with the
 * argument registers already loaded.  SLIP_TRACE_INT=1 prints every call with the
 * registers DOS/DPMI services actually read; a vector that is not modelled is reported
 * with its arguments once and then ignored, so a run shows how far it gets. */
static int trace_int(void)
{
    static int on = -1;
    if (on < 0) { const char *e = getenv("SLIP_TRACE_INT"); on = (e && *e && *e != '0'); }
    return on;
}

void dos_int(uint8_t vector)
{
    g_int_calls[vector]++;
    if (trace_int() || g_int_calls[vector] <= 3)
        fprintf(stderr, "guest: INT %02xh ax=%04x bx=%04x cx=%04x dx=%04x si=%04x di=%04x"
                " ds=%04x es=%04x flags=%08x esp=%08x fn=%08x%s\n",
                vector, R16(0x000), R16(0x00c), R16(0x004), R16(0x008),
                R16(0x018), R16(0x01c), R16(0x106), R16(0x100), R32(0x280), R32(0x010),
                g_pc_hint,
                g_int_calls[vector] == 4 && !trace_int() ? " (-further calls suppressed)" : "");
    if (!dos32_int(vector))
        fprintf(stderr, "guest: INT %02xh is not modelled (ax=%04x)\n", vector, R16(0x000));
    /* DOS termination does not return: continuing past the INT runs whatever follows it,
     * which on the original machine never executes (that is how a corrupted ESP appeared
     * at the end of the exit path). */
    if (dos32_exited()) {
        fprintf(stderr, "guest: the program terminated (INT 21h 4Ch)\n");
        oracle_replay_end("exit");
        END_RUN("dos", 0);
    }
}

void call_far(uint32_t pointer_address)
{
    /* The 48-bit pointer lives in guest memory (the emitted code hands over its
     * address, e.g. `CALLF [EBP+8]`).  A pointer whose selector has a base of its own
     * is a loaded driver module - the executable builds those descriptors through
     * DPMI (INT 31h 0000h/0007h) - so the interpreter runs it on this stack and
     * returns when it does a far return to us.  Anything else is a real-mode callback,
     * which is still unmodelled. */
    uint32_t off = mem_read32(pointer_address);
    uint16_t sel = mem_read16(pointer_address + 4);
    uint32_t base = dos32_seg_base(sel);
    uint32_t lin = base + off;
    static int far_trace = -1;
    if (far_trace < 0) { const char *e = getenv("SLIP_TRACE_FAR"); far_trace = e != NULL; }

    /* A far call is the DOS/4GW callback path; the banner was the bring-up's main tool and
     * is off by default now (SLIP_TRACE_FAR=1): it costs a line per call and the boot makes
     * thousands of them.  Nothing it prints is state. */
    if (far_trace) {
        fprintf(stderr, "guest: CALL FAR %08x:%04x (slot %08x) -> linear %08x",
                off, sel, pointer_address, lin);
        if (lin + 8 <= GUEST_RAM_SIZE)
            fprintf(stderr, ", bytes %02x %02x %02x %02x %02x %02x %02x %02x\n",
                    g_mem[lin], g_mem[lin + 1], g_mem[lin + 2], g_mem[lin + 3],
                    g_mem[lin + 4], g_mem[lin + 5], g_mem[lin + 6], g_mem[lin + 7]);
        else
            fprintf(stderr, "\n");
    }

    if (base == 0 && dos32_is_our_selector(sel)) {
        /* The program's own far pointers are `(CS, linear)` - the client's code selector is
         * flat (DOS/4GW's flat model), and 0x672BB, 0x10F08 are linear addresses in the
         * image.  That is a call into the translated program, so it is a translated call:
         * the emitted CALLF pushed CS + the return offset on the guest stack, and the
         * callee's far RET pops them. */
        call_near(lin);
        return;
    }

    if (base != 0) {
        /* A module answers with pointers in its own DS.  The callers that use them are in
         * the translator's book, because the caller's own instructions say so: both
         * `FUN_00064E1A` (resume 0x64E32, the SOS driver record) and `FUN_000699AC`
         * (resume 0x699C4, the music driver record) do `LDS ESI,[EBP+0x10]; MOV ESI,EDX;
         * REP MOVSB`, i.e. EDX is a DS-relative pointer at exactly those two boundaries.
         * The translation addresses memory absolutely, so there - and only there - the
         * pointer is converted to the linear address it denotes: the same bytes the
         * machine would read through DS.  Offsets and selectors that stay inside a
         * structure are left as the module produced them, because that is what the next
         * CALLF needs. */
        uint32_t resume = R32(0x010) <= GUEST_RAM_SIZE - 4 ? mem_read32(R32(0x010)) : 0;
        if (!i386_call_far(off, sel)) {
            fprintf(stderr, "guest: the loaded module stopped without returning\n");
            END_RUN("fault", 10);
        }
        if (resume == 0x64e32u || resume == 0x699c4u) {
            fprintf(stderr, "guest: module returned its record at DS:%08x -> linear %08x\n",
                    R32(0x008), R32(0x008) + base);
            R32(0x008) += base;
        }
        return;
    }

    fprintf(stderr, "       the target has no base of its own: a real-mode callback,"
            " which this machine does not model yet\n");
    trace_print();
    END_RUN("fault", 5);
}

/* ---- control transfer -------------------------------------------------------- */
#define TRACE_RING 64
static uint32_t g_trace[TRACE_RING];
static unsigned g_trace_n;

static void trace_ring_print(void)
{
    unsigned i;
    fprintf(stderr, "guest: recent entries:");
    for (i = 0; i < TRACE_RING && i < g_trace_n; i++)
        fprintf(stderr, " %08x", g_trace[(g_trace_n - 1 - i) % TRACE_RING]);
    fprintf(stderr, "\n");
}

static void trace_print(void)
{
    uint32_t esp = R32(0x010);
    trace_ring_print();
    /* The emitted CALL pushes its return address on the guest stack, so a fault report
     * that prints a run of stack dwords also prints the call chain: every value in the
     * code object is a return address, and the frame above it is the body that was
     * running.  Only read it when ESP is inside RAM, otherwise reporting the fault would
     * fault again. */
    if (esp <= GUEST_RAM_SIZE - 4 * 32) {
        unsigned i;
        fprintf(stderr, "guest: guest stack at esp=%08x:", esp);
        for (i = 0; i < 32; i++) fprintf(stderr, " %08x", mem_read32(esp + 4 * i));
        fprintf(stderr, "\n");
    }
}

void bad_call(uint32_t offset)
{
    uint32_t esp = R32(0x010);
    uint32_t ret = (esp <= GUEST_RAM_SIZE - 4) ? mem_read32(esp) : 0;
    fprintf(stderr, "guest: call to 0x%08x, which is not inside any translated function"
            " (esp=%08x ret=%08x prev=%08x in_isr=%d, cs=%04x)\n",
            offset, esp, ret, g_prev_entry, g_in_isr, R16(0x102));
    trace_print();
    END_RUN("fault", 6);
}

void bad_entry(uint32_t offset)
{
    fprintf(stderr, "guest: re-entry at 0x%08x, which is not an instruction of the function"
            " call_near() selected\n", offset);
    trace_print();
    exit(7);
}

/* ---- the virtual clock --------------------------------------------------------- */
/* There is no real-time source in this machine, so the harness is the clock: every
 * host_poll() advances a virtual time by VIRTUAL_US_PER_POLL microseconds, and the models
 * that need a *duration* derive it from that at their real rates - the 8253 counter at
 * 1.193182 MHz, the VGA raster at 70.09 Hz.  (The OPL2 timers still count polls; they are
 * only structural until a run starts one.)  The first version gave the PIT and the raster
 * one tick per *poll*, which conflates a loop iteration with a duration: the guest
 * calibrates its own tick rate by measuring a blanking pulse against the counter, so the
 * ratio has to be real for that measurement to mean anything.
 *
 * 1 us per poll keeps the machine at a period-plausible 10-100 MHz: the poll sites are
 * backward branches and a translated body between two of them is a handful of guest
 * instructions.  This matters because an interrupt handler's *duty cycle* depends on it -
 * at 10 us per poll a 1 kHz tick fired every ~100 polls while the handler's own loops
 * polled about as often, so the guest never got back to its frame loop. */
#define VIRTUAL_US_PER_POLL 1ull
static unsigned long long g_vt_us;

unsigned long long host_polls(void) { return g_polls; }
unsigned long long host_virtual_us(void) { return g_vt_us; }

/* A fixture restores the clock with the rest of the machine: every model derives its
 * rate from these two numbers, so a replay that started them at zero would run the
 * devices at a different phase than the run it was recorded from. */
void host_set_clock(unsigned long long polls, unsigned long long vt_us)
{
    g_polls = polls;
    g_vt_us = vt_us;
}

/* defined with the snapshot/tape blocks below; host_poll() is above them */
static void simstate_tick(void);
static void tape_tick(void);

void host_poll(void)
{
    g_polls++;
    if (g_poll_hook && (g_polls % POLL_HOOK_STRIDE) == 0) g_poll_hook();
    if (g_dump_every && g_dumps_n && (g_polls % g_dump_every) == 0) dump_sequence();
    /* SLIP_TRACE_POLL=lo:hi prints the poll-site address of every poll in that range: the
     * two builds must visit the same sites in the same order, and a delivery that lands on
     * a different site at the same poll number is how a drift shows itself. */
    if (g_trace_poll_hi && g_polls >= g_trace_poll_lo && g_polls <= g_trace_poll_hi)
        fprintf(stderr, "poll %llu at %08x (isr=%d from %p)\n", g_polls, g_pc_hint, g_in_isr,
                _ReturnAddress());
    g_vt_us += VIRTUAL_US_PER_POLL;
    opl_tick((uint32_t)g_polls);
    vga_tick(g_vt_us);
    sb16_tick(g_vt_us);
    int ticked = pit_tick(g_vt_us);
    if (ticked) g_timer_ticks++;

    /* The timer is delivered as DOS/4GW delivers it, not through the PIC: the extender
     * keeps the 8259 masked (the guest never unmasks IRQ0 - the SOS driver reads 0xFF from
     * 0x21 and leaves it), hooks the real-mode tick itself and reflects it to the
     * protected-mode vector 08h the client installed.  That is exactly the state this run
     * shows: vector 08h -> 0x289d7, IMR 0xFF.
     *
     * Everything else still comes through the PIC, and only where the guest is not inside a
     * handler and has interrupts enabled.  host_poll() runs at the loop heads the emitter
     * identified, which is where the original spends its time. */
    if (g_iflag && !g_in_isr && !g_no_irq) {
        if (ticked) { g_timer_delivered++; deliver_vector(0x08, -1); }
        else { int irq = intr_ack(); if (irq >= 0) deliver_vector((uint8_t)(0x08 + irq), irq); }
    }
    press_tick();
    poke_tick();
    mouse_tick();
    auto_tick();
    ai_tick();
    slots_tick();
    simstate_tick();
    tape_tick();
    /* DOS termination never returns: the emitted code keeps running after the INT, which
     * on real DOS cannot happen.  Stop at the next poll so the run ends where the program
     * ends instead of executing whatever follows the INT. */
    if (dos32_exited()) {
        fprintf(stderr, "guest: stopping at the DOS termination (INT 21h 4Ch)\n");
        END_RUN("dos", 0);
    }
    if (g_hash_on && g_hash_every && g_polls % g_hash_every == 0) hash_report("poll");
    if (g_max_polls && g_polls >= g_max_polls) {
        fprintf(stderr, "guest: stopping after %llu polls (--polls) at 0x%08x\n",
                g_polls, g_pc_hint);
        trace_ring_print();
        oracle_replay_end("budget");
        END_RUN("budget", 0);                   /* the harness prints its summary at exit */
    }
}

/* --- the interrupt gates, for a host that has to know why the guest's clock is not moving ---
 *
 * The 70 Hz retrace tick is delivered only with IF set, outside a handler and with the A/B
 * switch off (host_poll above), and the guest's clock [0x12e54] only advances in that tick
 * (docs/formats/clock.md).  `ticks` counts what the PIT model reported, `delivered` what the
 * guest was actually given: ticks without deliveries means a gate is shut, and no ticks at all
 * means the model is not running at the programmed divisor.  The plugin exports this because a
 * host that sees the clock stall cannot tell those two cases apart from guest memory. */
int runtime_irq_state(int *out)
{
    if (!out) return 0;
    out[0] = g_iflag;
    out[1] = g_in_isr;
    out[2] = g_no_irq;
    out[3] = (int)g_timer_ticks;
    out[4] = (int)g_timer_delivered;
    out[5] = (int)pit_divisor_now();
    out[6] = (int)pit_wrap_count();
    out[7] = (int)MEM32(0x12e54u);
    return 8;
}

/* Interrupts are enabled at a parked frame boundary by construction: the guest is waiting for
 * the retrace with the program's own loops running.  A host that enters a body directly (the
 * fixture boot) starts from a stack it built, so a POPFD/IRETD early in that body can restore
 * flags from whatever is there and clear IF - after which no tick is ever delivered and the
 * race's clock never advances.  Measured 2026-12-12: such a boot ran 60 frames a second with
 * [0x12e54] frozen at the fixture's own value. */
void runtime_irq_reset(void)
{
    g_iflag = 1;
    g_in_isr = 0;
}

/* --- the sound module's one-shot voices, captured where the machine reads them --------------- */

/* Called from guest_entry() when the race loop's play pass is about to run (see g_snd_voices). */
static uint32_t snd_rd32(const uint8_t *p)
{
    return (uint32_t)p[0] | ((uint32_t)p[1] << 8) | ((uint32_t)p[2] << 16) | ((uint32_t)p[3] << 24);
}

static void sound_snapshot(void)
{
    /* SLIP_SOUNDLOG=1: print what the pass is about to play.  This is the oracle side of
     * RaceAudio: the same table, the same ids, and the listener the pass resolves its
     * distances against, so the port's own reading can be compared with the original's. */
    static int log_on;
    if (log_on == 0) {
        const char *e = getenv("SLIP_SOUNDLOG");
        log_on = (e && *e && *e != '0') ? 1 : -1;
    }

    memcpy(g_snd_voices, g_mem + 0x4b0f0u, sizeof g_snd_voices);
    memcpy(g_snd_listener, g_mem + 0x4b644u, sizeof g_snd_listener);
    g_snd_passes++;

    if (log_on > 0) {
        int i;
        const uint8_t *l = g_mem + 0x4b644u;
        fprintf(stderr, "sfxlistener: pass=%u polls=%llu mode=%d obj1=%04x obj2=%04x\n",
                g_snd_passes, g_polls, (int)snd_rd32(l),
                (unsigned)(l[0x10] | (l[0x11] << 8)), (unsigned)(l[0x12] | (l[0x13] << 8)));
        for (i = 0; i < 20; i++) {
            const uint8_t *v = g_mem + 0x4b0f0u + i * 0x14u;
            uint32_t id;
            memcpy(&id, v, 4);
            if (!id) continue;
            fprintf(stderr,
                    "sfx: pass=%u polls=%llu slot=%d id=%u mode=%u obj=%04x pos=%d,%d,%d\n",
                    g_snd_passes, g_polls, i, (unsigned)id,
                    (unsigned)(v[4] | (v[5] << 8)), (unsigned)(v[6] | (v[7] << 8)),
                    (int)snd_rd32(v + 8), (int)snd_rd32(v + 0x0c), (int)snd_rd32(v + 0x10));
        }
    }
}

/* The last captured voices + listener (RUNTIME_SOUND_STATE_BYTES); 0 when the play pass has
 * not run yet, so a host can fall back to the live table. */
int runtime_sound_state(void *dst, int len)
{
    if (!dst || len < RUNTIME_SOUND_STATE_BYTES || g_snd_passes == 0) return 0;
    memcpy(dst, g_snd_voices, sizeof g_snd_voices);
    memcpy((uint8_t *)dst + sizeof g_snd_voices, g_snd_listener, sizeof g_snd_listener);
    return RUNTIME_SOUND_STATE_BYTES;
}

static int trace_entry(void)
{
    static int n = -1;
    if (n < 0) {
        const char *e = getenv("SLIP_TRACE_ENTRY");
        n = (e && !strchr(e, ':')) ? atoi(e) : 0;
    }
    return n;
}

/* ---- REP string instructions --------------------------------------------------- */
/* `rep movsb` (and the other string forms) is ONE instruction on a real CPU: the element
 * loop is inside it, so there is no backward branch for the poll model to charge and no
 * interrupt can be taken until it finishes.  The callback-per-access model therefore
 * charged it wrong in exactly one place - a poll per element - and that is what the guest
 * noticed: the 64 KiB background blit of the vehicle screen cost 64 000 polls (64 ms of
 * guest time, seven retraces), so the game measured its own frame at 100 ms and its
 * 100 ms-granularity fade loop (0x4719c) never terminated.
 *
 * The rate: on a 486 `rep movsb` runs at about 3 cycles a byte, i.e. ~11 bytes per
 * microsecond at 33 MHz, and a poll is one guest backward branch (~15-25 instructions,
 * 20-40 cycles).  8 bytes per poll is that hardware rate inside the harness's own budget
 * and it keeps the copy's cost visible to the models (the ticks, retrace and mouse still
 * run, one per charged poll). */
#define REP_BYTES_PER_POLL 8u

void host_rep_charge(uint32_t elements, unsigned element_bytes)
{
    unsigned long long bytes = (unsigned long long)elements * element_bytes;
    unsigned long long polls = (bytes + REP_BYTES_PER_POLL - 1) / REP_BYTES_PER_POLL;
    /* A charge takes many polls, and every poll can deliver an interrupt, whose handler
     * runs elsewhere and leaves its own address in the pc hint.  The guest is still inside
     * the string instruction all that time, so the hint is put back: measured, the frame the
     * next timer tick pushed carried the handler's last instruction in one build and a
     * stale address in the other, and the two builds' stacks differed from then on
     * (ram 0007a648). */
    uint32_t hint = g_pc_hint;
    static int rep_trace = -1;
    if (rep_trace < 0) { const char *e = getenv("SLIP_TRACE_REP"); rep_trace = e != NULL; }
    if (rep_trace)
        fprintf(stderr, "rep: %u element(s) x %u = %llu bytes -> %llu poll(s) at %08x polls=%llu"
                " ecx=%08x edi=%08x es=%04x\n",
                elements, element_bytes, bytes, polls, g_pc_hint, g_polls,
                R32(0x004), R32(0x01c), R16(0x100));
    while (polls--) { g_pc_hint = hint; host_poll(); }
    g_pc_hint = hint;
}

/* A guest CALL has to come back with the stack pointer where it was: the emitted CALL site
 * pushes the guest return address and the callee's RET pops it, so a callee that ends with
 * the wrong number of pops (or a body whose RET the analysis cut short) leaves the
 * difference behind and every later return address is read from the wrong slot.  It looks
 * like a corrupt pointer, not like a stack problem - a mouse click on the vehicle screen
 * put a code address into ESI that way.  SLIP_TRACE_STACK=lo:hi[,lo:hi...] reports the
 * first unbalanced calls to the targets in those ranges (a bare value is a single target).
 * A callee that cleans up
 * its own arguments (`ret n`) shows a positive drift of the argument bytes and is correct;
 * what matters is a drift no argument count explains. */
void host_call_check(uint32_t target, uint32_t esp_in)
{
    static int reported, on = -1, nrange;
    static uint32_t lo[8], hi[8];
    if (!g_diag) return;
    if (on < 0) {
        const char *e = getenv("SLIP_TRACE_STACK");
        on = e != NULL;
        while (e && *e && nrange < 8) {
            char *end;
            uint32_t a = (uint32_t)strtoul(e, &end, 16);
            uint32_t b = a + 1;
            if (*end == ':') b = (uint32_t)strtoul(end + 1, &end, 16);
            lo[nrange] = a; hi[nrange] = b; nrange++;
            e = (*end == ',') ? end + 1 : NULL;
        }
    }
    if (!on) return;
    {
        int i, hit = 0;
        for (i = 0; i < nrange; i++) if (target >= lo[i] && target < hi[i]) hit = 1;
        if (!hit) return;
    }
    if (R32(0x010) == esp_in + 4) return;
    {
        int d = (int)(R32(0x010) - esp_in - 4);
        /* +8 is the interrupt delivery's IRETD (twelve bytes for a four-byte call frame) and
         * a positive drift is a `ret n` cleaning up arguments; a callee that comes back
         * *below* where it started has lost the caller's frame, which nothing explains. */
        if (d >= 0) return;
    }
    if (reported++ >= 400) return;
    fprintf(stderr, "stack: call %06x from %06x returned with esp=%06x (entered %06x, %+d)"
            " at entry %llu\n",
            target, MEM32(esp_in), R32(0x010), esp_in, (int)(R32(0x010) - esp_in - 4),
            (unsigned long long)g_entries);
}

/* A body whose end has no instruction and no body to continue in returns to its caller
 * here.  Most of those ends are in data (a string or a table the analysis decoded as code)
 * and the program never runs into them; the ones it does run into are translation holes,
 * and the run names them the way it names a call into an untranslated address.  One line
 * per address, so a single run lists every hole it walked into. */
void host_fell_off(uint32_t addr)
{
    static uint32_t seen[64];
    static int n;
    int i;
    for (i = 0; i < n; i++) if (seen[i] == addr) return;
    if (n < (int)(sizeof seen / sizeof seen[0])) seen[n++] = addr;
    fprintf(stderr, "guest: body fell off the end at 0x%08x (polls=%llu entries=%llu pc=%08x)\n",
            addr, (unsigned long long)g_polls, (unsigned long long)g_entries, g_pc_hint);
}

/* A window into the entry stream: SLIP_TRACE_ENTRY=<count> prints the first <count>
 * entries, SLIP_TRACE_ENTRY=<from>:<count> prints <count> entries starting at entry
 * <from>.  A fault names the entry it happened at, so the entries that led to it are
 * printed by asking for the window that ends there - the ring only keeps 32. */
static int entry_in_window(unsigned long long index)
{
    static long long from = -1, count = 0;
    if (from < 0) {
        const char *e = getenv("SLIP_TRACE_ENTRY");
        const char *c = e ? strchr(e, ':') : NULL;
        if (c) { from = atoll(e); count = atoll(c + 1); }
        else   { from = 0;         count = e ? atoll(e) : 0; }
        if (from < 0 || count < 0) { from = 0; count = 0; }
    }
    if (count == 0) return 0;
    return index >= (unsigned long long)from &&
           index < (unsigned long long)from + (unsigned long long)count;
}

/* SLIP_TRACE_REGS=1: the entry trace and the interpreter's instruction trace also print
 * the whole register file - the thread you pull when the two implementations disagree. */
static int g_trace_regs;

/* SLIP_COUNT=addr[,addr...]: how many times each of those body starts is entered, printed
 * with the run summary.  The entry trace is a *window* over the entry stream, so it cannot
 * answer "was this function ever called" - this can, in one run and in both builds. */
#define COUNT_MAX 16
static struct { uint32_t a; unsigned long long n; } g_count[COUNT_MAX];
static int g_countn;

/* SLIP_ENTRY_SET=<path>: write the *set* of body starts the run entered, one per line,
 * ascending.  That is the coverage question the per-function counters cannot answer for
 * 3 833 bodies: which of the translated bodies an execution never touched.  A bitmap over
 * the image's address space (1 MiB, one bit an address) is cheap enough to mark on every
 * entry, and the file is written once at exit so several runs can be unioned. */
#define ENTRY_SET_BITS (1u << 20)
static uint8_t  g_entry_set[ENTRY_SET_BITS / 8];
static int      g_entry_set_on;
static unsigned g_entry_set_n;

static void entry_set_init(void)
{
    const char *p = getenv("SLIP_ENTRY_SET");
    g_entry_set_on = (p && *p) ? 1 : 0;
}

static inline void entry_set_mark(uint32_t addr)
{
    if (addr >= ENTRY_SET_BITS) return;
    uint8_t *b = &g_entry_set[addr >> 3];
    uint8_t bit = (uint8_t)(1u << (addr & 7));
    if (!(*b & bit)) { *b |= bit; g_entry_set_n++; }
}

static void entry_set_write(void)
{
    const char *p = getenv("SLIP_ENTRY_SET");
    FILE *f;
    if (!g_entry_set_on || !p || !*p) return;
    f = fopen(p, "wb");
    if (!f) { fprintf(stderr, "entry-set: cannot write %s\n", p); return; }
    for (uint32_t a = 0; a < ENTRY_SET_BITS; a++)
        if (g_entry_set[a >> 3] & (1u << (a & 7))) fprintf(f, "%08x\n", a);
    fclose(f);
    fprintf(stderr, "entry-set: %u body start(s) entered -> %s\n", g_entry_set_n, p);
}

/* ---- the simulation-state snapshot (SLIP_SIM_SNAPSHOT, docs/sim-contract.md) ----------
 * One versioned, self-describing record per capture: the step index, the harness clock and pc
 * (context only - a C# build cannot reproduce those), the game's own clock, the race phase
 * words, the stick axes, the ten driver records and the twenty entity records.  The field
 * table goes into the file's header, so simdiff (and the C# writer) report differences by
 * name instead of by offset.
 *
 *   SLIP_SIM_SNAPSHOT=<path>[:<every N polls>]     (default cadence: 0x10000 polls, a frame)
 */
static const sim_field g_sim_fields[] = {
    { SIM_U32,   1,                  SIM_OFF_STEP,        SIM_F_CONTEXT,    "step" },
    { SIM_U64,   1,                  SIM_OFF_POLLS,       SIM_F_CONTEXT,    "polls" },
    { SIM_U32,   1,                  SIM_OFF_PC,          SIM_F_CONTEXT,    "pc" },
    { SIM_U64,   1,                  SIM_OFF_GAME_CLOCK,  0,                "game_clock" },
    { SIM_U32,   1,                  SIM_OFF_PHASE,       0,                "phase" },
    { SIM_U16,   1,                  SIM_OFF_TRACK,       0,                "track" },
    { SIM_U16,   1,                  SIM_OFF_LAPS,        0,                "laps" },
    { SIM_U16,   1,                  SIM_OFF_COUNTDOWN,   0,                "countdown" },
    { SIM_U16,   1,                  SIM_OFF_DRIVERS,     0,                "drivers" },
    { SIM_U16,   1,                  SIM_OFF_OPPONENTS,   0,                "opponents" },
    { SIM_U16,   1,                  SIM_OFF_AI_PLAYER,   0,                "ai_player" },
    { SIM_I32,   1,                  SIM_OFF_AXIS_YAW,    0,                "axis_yaw" },
    { SIM_I32,   1,                  SIM_OFF_AXIS_PITCH,  0,                "axis_pitch" },
    { SIM_I32,   1,                  SIM_OFF_AXIS_ROLL,   0,                "axis_roll" },
    { SIM_BYTES, SIM_DRIVER_BYTES,   SIM_OFF_DRIVERS_RAW, 0,                "driver_records" },
    { SIM_BYTES, SIM_ENTITY_BYTES,   SIM_OFF_ENTITIES_RAW, 0,               "entity_records" },
    { SIM_U32,   1,                  SIM_OFF_FRAME_DELTA,  0,                "frame_delta" },
    { SIM_U32,   1,                  SIM_OFF_DELTA_SCALE,  0,                "delta_scale" },
    { SIM_U32,   1,                  SIM_OFF_INVERSE_DELTA,0,                "inverse_delta" },
    { SIM_U16,   1,                  SIM_OFF_RNG_A,        0,                "rng_a" },
    { SIM_U16,   1,                  SIM_OFF_RNG_B,        0,                "rng_b" },
    { SIM_U16,   1,                  SIM_OFF_RNG_C,        0,                "rng_c" },
};
#define SIM_FIELD_COUNT ((int)(sizeof g_sim_fields / sizeof g_sim_fields[0]))

static FILE    *g_sim_fp;
static uint32_t g_sim_every = 0x10000;
static unsigned long long g_sim_next, g_sim_step;
static int      g_sim_frame_mode;       /* SLIP_SIM_FRAME: one record per retrace edge */

static void sim_w32(uint8_t *p, uint32_t v) { memcpy(p, &v, 4); }
static void sim_w64(uint8_t *p, uint64_t v) { memcpy(p, &v, 8); }

static void simstate_init(void)
{
    char path[512];
    const char *spec = getenv("SLIP_SIM_SNAPSHOT");
    size_t n;
    uint32_t hdr[SIM_HDR_SIZE / 4];
    if (!spec || !*spec) return;
    snprintf(path, sizeof path, "%s", spec);
    {   /* the cadence is the optional ":N" suffix; a drive letter's colon is never last */
        char *c = strrchr(path, ':');
        if (c && c[1]) {
            char *end;
            unsigned long v = strtoul(c + 1, &end, 0);
            if (end && !*end && v) { g_sim_every = (uint32_t)v; *c = 0; }
        }
    }
    g_sim_fp = fopen(path, "wb");
    if (!g_sim_fp) { fprintf(stderr, "sim: cannot write %s\n", path); return; }
    g_sim_frame_mode = getenv("SLIP_SIM_FRAME") != 0;
    memset(hdr, 0, sizeof hdr);
    memcpy(hdr, SIM_MAGIC, SIM_MAGIC_LEN);
    hdr[2] = SIM_VERSION;
    hdr[3] = SIM_RECORD_SIZE;
    hdr[4] = (uint32_t)SIM_FIELD_COUNT;
    fwrite(hdr, 1, sizeof hdr, g_sim_fp);
    for (int i = 0; i < SIM_FIELD_COUNT; i++) {
        uint8_t d[12];
        uint16_t name_len = (uint16_t)strlen(g_sim_fields[i].name);
        sim_w32(d + 0, (uint32_t)g_sim_fields[i].kind | ((uint32_t)g_sim_fields[i].count << 16));
        sim_w32(d + 4, g_sim_fields[i].off);
        sim_w32(d + 8, (uint32_t)name_len | ((uint32_t)g_sim_fields[i].flags << 16));
        fwrite(d, 1, sizeof d, g_sim_fp);
        fwrite(g_sim_fields[i].name, 1, name_len, g_sim_fp);
        n = name_len & 3;
        if (n) { uint8_t pad[3] = {0, 0, 0}; fwrite(pad, 1, 4 - n, g_sim_fp); }
    }
    g_sim_next = g_polls + g_sim_every;
    fprintf(stderr, "sim: %s, every %u polls, %d field(s), record %u bytes\n",
            path, g_sim_every, SIM_FIELD_COUNT, (unsigned)SIM_RECORD_SIZE);
}

/* Fills one record (recomp32.h).  The snapshot writer and a plugin host both want the
 * same bytes, so the layout lives here once. */
void simstate_build(uint8_t *rec)
{
    uint32_t ents;
    memset(rec, 0, SIM_RECORD_SIZE);
    sim_w32(rec + SIM_OFF_STEP, (uint32_t)g_sim_step++);
    sim_w64(rec + SIM_OFF_POLLS, (uint64_t)g_polls);
    sim_w32(rec + SIM_OFF_PC, g_pc_hint);
    /* v2: the accumulator the ISR at 0x12E3A advances, not the ISR's own bytes. */
    sim_w64(rec + SIM_OFF_GAME_CLOCK, ((uint64_t)gm32(0x12e54) << 32) | (uint64_t)gm32(0x12e58));
    sim_w32(rec + SIM_OFF_PHASE, gm32(0x543f0));
    memcpy(rec + SIM_OFF_TRACK, g_mem + 0x543fc, 2);
    memcpy(rec + SIM_OFF_LAPS, g_mem + 0x5440e, 2);
    memcpy(rec + SIM_OFF_COUNTDOWN, g_mem + 0x54408, 2);
    /* [0x592D0] is the race loop's current driver-record table: 0x54444 on a race's first
     * run, and 0x54A68 during the original's Replay, which copies the saved snapshot there
     * (0x58746).  The game reads the records through it, so the contract does too; before
     * the setup's entry (a fixture, the config writes) it is still 0 and the fixture's own
     * table at 0x54444 is the one. */
    {
        uint32_t drivers = gm32(0x592d0);
        if (drivers < 0x10000u || (uint64_t)drivers + 2u + SIM_DRIVER_BYTES > GUEST_RAM_SIZE)
            drivers = 0x54444u;
        memcpy(rec + SIM_OFF_DRIVERS, g_mem + drivers, 2);
        memcpy(rec + SIM_OFF_DRIVERS_RAW, g_mem + drivers + 2u, SIM_DRIVER_BYTES);
    }
    memcpy(rec + SIM_OFF_OPPONENTS, g_mem + 0x54440, 2);
    memcpy(rec + SIM_OFF_AI_PLAYER, g_mem + 0x50254, 2);
    memcpy(rec + SIM_OFF_AXIS_YAW, g_mem + 0x54420, 4);
    memcpy(rec + SIM_OFF_AXIS_PITCH, g_mem + 0x54422, 4);
    memcpy(rec + SIM_OFF_AXIS_ROLL, g_mem + 0x54424, 4);
    ents = gm32(0x26628);
    /* the pool is a fixed array of word[0x26630] slots (100) and every freed slot's live word is
     * zeroed, so the copy is simply the first SIM_ENTITY_COUNT of them */
    if (ents >= 0x10000 && (uint64_t)ents + SIM_ENTITY_BYTES <= GUEST_RAM_SIZE)
        memcpy(rec + SIM_OFF_ENTITIES_RAW, g_mem + ents, SIM_ENTITY_BYTES);
    sim_w32(rec + SIM_OFF_FRAME_DELTA, gm32(0x12d6c));
    sim_w32(rec + SIM_OFF_DELTA_SCALE, gm32(0x12d70));
    sim_w32(rec + SIM_OFF_INVERSE_DELTA, gm32(0x12d68));
    memcpy(rec + SIM_OFF_RNG_A, g_mem + 0x24254, 2);
    memcpy(rec + SIM_OFF_RNG_B, g_mem + 0x24256, 2);
    memcpy(rec + SIM_OFF_RNG_C, g_mem + 0x24258, 2);
}

static void simstate_record(void)
{
    static uint8_t rec[SIM_RECORD_SIZE];
    simstate_build(rec);
    fwrite(rec, 1, sizeof rec, g_sim_fp);
}

static void simstate_tick(void)
{
    if (!g_sim_fp || g_sim_frame_mode || g_polls < g_sim_next) return;
    g_sim_next = g_polls + g_sim_every;
    simstate_record();
}


static void simstate_close(void)
{
    if (!g_sim_fp) return;
    fclose(g_sim_fp);
    g_sim_fp = NULL;
    fprintf(stderr, "sim: %llu record(s) written\n", g_sim_step);
}

/* ---- the input/time tape (SLIP_TAPE, tape.h) -----------------------------------------
 * The snapshot says what the machine held; the tape says what it was fed.  Both are
 * captured at the same cadence, so record k of the tape belongs to record k of the
 * snapshot.  The event list holds the scan codes and mouse events delivered in that step;
 * the key table and the mouse state are the sampled result, kept for diagnosis. */
static FILE    *g_tape_fp;
static uint32_t g_tape_every = 0x10000;
static unsigned long long g_tape_next, g_tape_step;
static struct { uint8_t kind, code; int16_t x, y; uint16_t buttons; } g_tape_ev[TAPE_MAX_EVENTS];
static unsigned g_tape_ev_n;
static unsigned long long g_tape_dropped;

static void tape_event(uint8_t kind, uint8_t code, int16_t x, int16_t y, uint16_t buttons)
{
    if (!g_tape_fp) return;
    if (g_tape_ev_n >= TAPE_MAX_EVENTS) { g_tape_dropped++; return; }
    g_tape_ev[g_tape_ev_n].kind = kind;
    g_tape_ev[g_tape_ev_n].code = code;
    g_tape_ev[g_tape_ev_n].x = x;
    g_tape_ev[g_tape_ev_n].y = y;
    g_tape_ev[g_tape_ev_n].buttons = buttons;
    g_tape_ev_n++;
}

static void tape_init(void)
{
    char path[512];
    const char *spec = getenv("SLIP_TAPE");
    uint32_t hdr[TAPE_HDR_SIZE / 4];
    if (!spec || !*spec) return;
    snprintf(path, sizeof path, "%s", spec);
    g_tape_every = g_sim_fp ? g_sim_every : 0x10000;
    {   /* the optional ":N" cadence; a drive letter's colon is never last */
        char *c = strrchr(path, ':');
        if (c && c[1]) {
            char *end;
            unsigned long v = strtoul(c + 1, &end, 0);
            if (end && !*end && v) { g_tape_every = (uint32_t)v; *c = 0; }
        }
    }
    g_tape_fp = fopen(path, "wb");
    if (!g_tape_fp) { fprintf(stderr, "tape: cannot write %s\n", path); return; }
    memset(hdr, 0, sizeof hdr);
    memcpy(hdr, TAPE_MAGIC, TAPE_MAGIC_LEN);
    hdr[2] = TAPE_VERSION;
    hdr[3] = TAPE_RECORD_SIZE;
    hdr[4] = TAPE_KEY_BYTES;
    hdr[5] = TAPE_MAX_EVENTS;
    fwrite(hdr, 1, sizeof hdr, g_tape_fp);
    g_tape_next = g_polls + g_tape_every;
    fprintf(stderr, "tape: %s, every %u polls, record %u bytes\n",
            path, g_tape_every, (unsigned)TAPE_RECORD_SIZE);
}

static void tape_record(void)
{
    static uint8_t rec[TAPE_RECORD_SIZE];
    uint32_t kt;
    int mb = 0, mx = 0, my = 0;
    uint16_t mb16, ec;
    int16_t x16, y16;
    unsigned i;
    memset(rec, 0, sizeof rec);
    sim_w32(rec + TAPE_OFF_STEP, (uint32_t)g_tape_step++);
    sim_w32(rec + TAPE_OFF_POLLS, (uint32_t)g_polls);
    sim_w32(rec + TAPE_OFF_DELTA, gm32(0x12d6c));
    sim_w32(rec + TAPE_OFF_DELTA_SCALE, gm32(0x12d70));
    sim_w32(rec + TAPE_OFF_INVERSE_DELTA, gm32(0x12d68));
    dos32_mouse_state(&mb, &mx, &my);
    mb16 = (uint16_t)mb; x16 = (int16_t)mx; y16 = (int16_t)my;
    memcpy(rec + TAPE_OFF_MOUSE_BUTTONS, &mb16, 2);
    memcpy(rec + TAPE_OFF_MOUSE_X, &x16, 2);
    memcpy(rec + TAPE_OFF_MOUSE_Y, &y16, 2);
    ec = (uint16_t)g_tape_ev_n;
    memcpy(rec + TAPE_OFF_EVENT_COUNT, &ec, 2);
    for (i = 0; i < g_tape_ev_n; i++) {
        uint8_t *e = rec + TAPE_OFF_EVENTS + i * TAPE_EVENT_SIZE;
        e[0] = g_tape_ev[i].kind;
        e[1] = g_tape_ev[i].code;
        memcpy(e + 2, &g_tape_ev[i].x, 2);
        memcpy(e + 4, &g_tape_ev[i].y, 2);
        memcpy(e + 6, &g_tape_ev[i].buttons, 2);
    }
    kt = gm32(0x1fc0c);
    if (kt >= 0x10000 && (uint64_t)kt + TAPE_KEY_BYTES <= GUEST_RAM_SIZE)
        memcpy(rec + TAPE_OFF_KEY_TABLE, g_mem + kt, TAPE_KEY_BYTES);
    fwrite(rec, 1, sizeof rec, g_tape_fp);
    g_tape_ev_n = 0;
}

static void tape_tick(void)
{
    if (!g_tape_fp || g_sim_frame_mode || g_polls < g_tape_next) return;
    g_tape_next = g_polls + g_tape_every;
    tape_record();
}

static void tape_close(void)
{
    if (!g_tape_fp) return;
    if (g_tape_dropped)
        fprintf(stderr, "tape: %llu event(s) dropped (max %d per step)\n",
                g_tape_dropped, TAPE_MAX_EVENTS);
    fclose(g_tape_fp);
    g_tape_fp = NULL;
    fprintf(stderr, "tape: %llu record(s) written\n", g_tape_step);
}

static void count_init(void)
{
    const char *s = getenv("SLIP_COUNT");
    g_countn = 0;
    if (!s) return;
    while (*s && g_countn < COUNT_MAX) {
        char *end;
        unsigned long v = strtoul(s, &end, 16);
        if (end == s) break;
        g_count[g_countn].a = (uint32_t)v;
        g_count[g_countn].n = 0;
        g_countn++;
        s = end;
        while (*s == ',' || *s == ' ') s++;
    }
}

void guest_entry(uint32_t addr)
{
    g_entries++;
    if (g_diag) {
        if (g_entry_set_on) entry_set_mark(addr);
        for (int i = 0; i < g_countn; i++)
            if (g_count[i].a == addr) g_count[i].n++;
    }
    g_pc_hint = addr;
    if (addr == 0x4b4dbu) sound_snapshot();
    if (!g_diag) return;
    oracle_state_at(addr, g_entries);
    oracle_state_entry(addr);
    g_trace[g_trace_n % TRACE_RING] = addr;
    g_trace_n++;
    if (g_entries <= (unsigned long long)trace_entry() || entry_in_window(g_entries)) {
        fprintf(stderr, "guest: entry %08x esp=%08x eax=%08x", addr, R32(0x010), R32(0x000));
        if (g_entry) fprintf(stderr, " re-enter=%08x", g_entry);
        fprintf(stderr, "\n");
        if (g_trace_regs)
            fprintf(stderr, "     ebx=%08x ecx=%08x edx=%08x esi=%08x edi=%08x ebp=%08x"
                    " cf=%u zf=%u sf=%u of=%u\n", R32(0x00c), R32(0x004), R32(0x008),
                    R32(0x018), R32(0x01c), R32(0x014), R8(0x200), R8(0x206), R8(0x207),
                    R8(0x20b));
    }
    if (g_dumps_n && g_dump_at && g_entries >= g_dump_at) {
        dump_now("entry");
        g_dump_at = 0;
    }
    if (g_max_entries && g_entries >= g_max_entries) {
        fprintf(stderr, "guest: stopping after %llu function entries (--max-entries) at 0x%08x\n",
                g_entries, addr);
        END_RUN("budget", 0);
    }
}

uint64_t guest_div_zero(void)
{
    fprintf(stderr, "guest: divide by zero at 0x%08x (#DE)\n", g_pc_hint);
    END_RUN("fault", 8);
}

void guest_pc(uint32_t linear) { g_pc_hint = linear; }

uint32_t seg_base(uint16_t selector) { return dos32_seg_base(selector); }

/* ---- x87 --------------------------------------------------------------------- *//* The x87 stack registers are plain storage here: Ghidra expands the stack rotation
 * into COPY ops, so only the arithmetic has to be provided.  FRNDINT uses the default
 * round-to-nearest control word; FNINIT/FSTCW/FLDCW writes are kept in g_regs but do
 * not change the rounding here yet (documented in tools/README.md). */
#if defined(_MSC_VER)
#  define FPU_SQRT  sqrt
#  define FPU_ROUND nearbyint
#  define FPU_SCALE ldexp
#  define FPU_CEIL  ceil
#  define FPU_FLOOR floor
#  define FPU_LOG2  log2
#  define FPU_EXP2  exp2
#  define FPU_ATAN2 atan2
#  define FPU_SIN   sin
#  define FPU_COS   cos
#  define FPU_TAN   tan
#  define FPU_FMOD  fmod
#else
#  define FPU_SQRT  sqrtl
#  define FPU_ROUND roundl
#  define FPU_SCALE ldexpl
#  define FPU_CEIL  ceill
#  define FPU_FLOOR floorl
#  define FPU_LOG2  log2l
#  define FPU_EXP2  exp2l
#  define FPU_ATAN2 atan2l
#  define FPU_SIN   sinl
#  define FPU_COS   cosl
#  define FPU_TAN   tanl
#  define FPU_FMOD  fmodl
#endif

fpu_t fpu_from_i32(int32_t v)   { return (fpu_t)v; }
fpu_t fpu_from_i64(int64_t v)   { return (fpu_t)v; }
fpu_t fpu_from_f32(uint32_t b)  { return (fpu_t)bits_f32(b); }
fpu_t fpu_from_f64(uint64_t b)  { return (fpu_t)bits_f64(b); }

int32_t fpu_to_i32(fpu_t v)
{
    if (v != v) return (int32_t)0x80000000;
    if (v >= 2147483648.0) return (int32_t)0x7fffffff;
    if (v <= -2147483649.0) return (int32_t)0x80000000;
    return (int32_t)v;
}

int64_t fpu_to_i64(fpu_t v)
{
    if (v != v) return (int64_t)0x8000000000000000ll;
    if (v >= 9223372036854775808.0) return (int64_t)0x7fffffffffffffffll;
    if (v <= -9223372036854775809.0) return (int64_t)0x8000000000000000ll;
    return (int64_t)v;
}

fpu_t fpu_sqrt(fpu_t v)  { return (fpu_t)FPU_SQRT((double)v); }
fpu_t fpu_round(fpu_t v) { return (fpu_t)FPU_ROUND((double)v); }
fpu_t fpu_abs(fpu_t v)   { return v < 0 ? -v : v; }
fpu_t fpu_ceil(fpu_t v)  { return (fpu_t)FPU_CEIL((double)v); }
fpu_t fpu_floor(fpu_t v) { return (fpu_t)FPU_FLOOR((double)v); }
int   fpu_isnan(fpu_t v) { return v != v; }

fpu_t fpu_scale(fpu_t v, fpu_t st1)
{
    return (fpu_t)FPU_SCALE((double)v, (int)st1);
}

/* The transcendentals, computed with the host's own library so that the interpreter and
 * any translated copy of the same instruction produce the same bits.  They are the
 * operations Watcom's floating-point library needs: PLAYGDV's log (FUN_00012438) is
 * FLDLG2/FLD1/FLDLN2 + FYL2X, i.e. log2(x) = log2(e) * ln(x). */
fpu_t fpu_log2(fpu_t v)     { return (fpu_t)FPU_LOG2((double)v); }
fpu_t fpu_exp2m1(fpu_t v)   { return (fpu_t)(FPU_EXP2((double)v) - 1.0); }
fpu_t fpu_atan2(fpu_t y, fpu_t x) { return (fpu_t)FPU_ATAN2((double)y, (double)x); }
fpu_t fpu_sin(fpu_t v)      { return (fpu_t)FPU_SIN((double)v); }
fpu_t fpu_cos(fpu_t v)      { return (fpu_t)FPU_COS((double)v); }
fpu_t fpu_tan(fpu_t v)      { return (fpu_t)FPU_TAN((double)v); }
fpu_t fpu_fmod(fpu_t a, fpu_t b) { return (fpu_t)FPU_FMOD((double)a, (double)b); }

void fpu_free(void)
{
    /* FFREE only marks the tag word; the value stays until the next push covers it */
    R16(0x10a4) = (uint16_t)0xffff;
}

void fpu_store80(fpu_t v, uint32_t a)
{
    /* 80-bit storage as the compiler's own floating type: only FNSAVE/FXSAVE read it */
    memcpy(g_mem + a, &v, sizeof v);
}

fpu_t fpu_load80(uint32_t a)
{
    fpu_t v;
    memcpy(&v, g_mem + a, sizeof v);
    return v;
}

/* ---- boot -------------------------------------------------------------------- */
static int load_image(const char *path)
{
    FILE *f = fopen(path, "rb");
    if (!f) { fprintf(stderr, "cannot open image %s\n", path); return 0; }
    size_t n = fread(g_mem, 1, GUEST_RAM_SIZE, f);
    fclose(f);
    fprintf(stderr, "image %s: %u bytes into flat ram\n", path, (unsigned)n);
    return n > 0;
}

static void report(void)
{
    /* the interpreter keeps EIP and the condition codes in its own variables between
     * instructions: put them back before anything hashes or writes the state */
    oracle_flush_state();
    fprintf(stderr, "run: %llu polls, %llu function entries, ports in/out %llu/%llu\n",
            g_polls, g_entries, g_io_in, g_io_out);
    for (int i = 0; i < g_countn; i++)
        fprintf(stderr, "     count %08x: %llu entries\n", g_count[i].a, g_count[i].n);
    if (g_tick_chain)
        fprintf(stderr, "     timer ticks completed by the BIOS handler (chained): %llu\n",
                g_tick_chain);
    if (g_keys_served)
        fprintf(stderr, "     scan codes delivered to INT 15h/AH=4F: %llu\n", g_keys_served);
    if (g_mouse_served)
        fprintf(stderr, "     mouse events delivered to the 000Ch handler: %llu\n", g_mouse_served);
    for (int v = 0; v < 256; v++)
        if (g_int_calls[v])
            fprintf(stderr, "     INT %02xh: %llu\n", v, g_int_calls[v]);
    if (g_port_report) {
        unsigned best[12] = { 0 }, port[12] = { 0 }, lowest;
        for (unsigned p = 0; p < 0x10000; p++) {
            unsigned c = g_port_hits[p];
            if (!c) continue;
            lowest = 0;
            for (unsigned k = 1; k < 12; k++) if (best[k] < best[lowest]) lowest = k;
            if (c > best[lowest]) { best[lowest] = c; port[lowest] = p; }
        }
        for (unsigned k = 0; k < 12; k++)
            if (best[k])
                fprintf(stderr, "     port %03xh: %u access(es)\n", port[k], best[k]);
        intr_report();
        fprintf(stderr, "     pit divisor %u\n", pit_divisor_value());
    }
    if (g_dump_fb) vga_dump_framebuffer(g_dump_fb);
    if (g_dump_regs) {
        FILE *f = fopen(g_dump_regs, "wb");
        if (f) { fwrite(g_regs, 1, 0x1200, f); fwrite(g_st, 1, sizeof g_st, f); fclose(f); }
        else fprintf(stderr, "dump: cannot write %s\n", g_dump_regs);
    }
    if (g_hash_on) hash_report("exit");
    oracle_body_report();
    entry_set_write();
    simstate_close();
    tape_close();
    if (g_dumps_n) dump_now("exit");
}

/* --dump-mem start:len:path (hex start and length, repeatable) */
static int parse_dump(const char *s)
{
    unsigned long lo = 0, len = 0;
    char path[512];
    int n = 0;
    if (g_dumps_n >= MAX_DUMPS) return 0;
    if (sscanf(s, "%lx:%lx:%511s", &lo, &len, path) != 3 || !len) {
        fprintf(stderr, "--dump-mem wants start:len:path (hex), got \"%s\"\n", s);
        return 0;
    }
    if (lo > GUEST_RAM_SIZE || len > GUEST_RAM_SIZE - lo) {
        fprintf(stderr, "--dump-mem %08lx+%lx is outside ram (0..%x), got \"%s\"\n",
                lo, len, GUEST_RAM_SIZE, s);
        return 0;
    }
    g_dumps[g_dumps_n].lo = (uint32_t)lo;
    g_dumps[g_dumps_n].len = (uint32_t)len;
    snprintf(g_dumps[g_dumps_n].path, sizeof g_dumps[g_dumps_n].path, "%s", path);
    g_dumps_n++;
    return 1;
}

/* --hash-range lo:hi (hex) narrows the RAM the hash covers, for a fast periodic hash */
static void parse_hash_range(const char *s)
{
    unsigned long lo = 0, hi = 0;
    if (sscanf(s, "%lx:%lx", &lo, &hi) == 2 && hi > lo && hi <= GUEST_RAM_SIZE) {
        g_hash_lo = (uint32_t)lo;
        g_hash_hi = (uint32_t)hi;
    } else {
        fprintf(stderr, "--hash-range wants lo:hi (hex, hi <= 0x%x), got \"%s\"\n",
                GUEST_RAM_SIZE, s);
    }
}

/* SLIP_SIM_FRAME: one record per original frame instead of per N polls.  The frame is the
 * guest's own retrace edge (recomp32.h), which is the instant a host that steps the machine
 * frame by frame sees - so a reference capture and the Unity plugin's state are taken at
 * the same point and can be compared record by record. */
static void simstate_frame_hook(void)
{
    if (g_sim_fp) simstate_record();
    if (g_tape_fp) tape_record();
}

/* Decides whether this machine runs with the full diagnostic bookkeeping.  Any trace,
 * watch, fixture/simulation capture, scripted input or debug option sets it; a plain
 * run (the plugin booting a race) does not and takes the fast paths in guest_entry,
 * the memory accessors and host_call_check instead. */
static void diag_compute(void)
{
    static const char *const env_names[] = {
        "GUEST_WATCH", "GUEST_WATCH_READ", "SLIP_WATCH_VALUE", "SLIP_WATCH_MAX",
        "SLIP_PRESS", "SLIP_POKE", "SLIP_MOUSE", "SLIP_DUMP_LOG", "SLIP_DUMP_SLOTS",
        "SLIP_COUNT", "SLIP_ENTRY_SET", "SLIP_SIM_FRAME", "SLIP_SIM_SNAPSHOT",
        "SLIP_TAPE", "SLIP_SOUNDLOG", "SLIP_FILL_LOG", "SLIP_FILL_MAX", "SLIP_OPLLOG",
        "SLIP_AI_LOG", "SLIP_AI_EVERY", "SLIP_AI_ENTS",
        "SLIP_AUTO_PATH", "SLIP_AUTO_SLOTS", "SLIP_AUTO_EVERY", "SLIP_AUTO_AT",
        "SLIP_AUTO_NEAR", "SLIP_AUTO_LOOK", "SLIP_AUTO_LOG",
        "SLIP_DMA_CAPTURE", "SLIP_DMA_MAX", "SLIP_ORACLE", "SLIP_RUN_AT", "SLIP_CPU_STEPS",
        "SLIP_TRACE_CPU", "SLIP_TRACE_CPU_AT", "SLIP_TRACE_ENTRY", "SLIP_TRACE_REGS",
        "SLIP_TRACE_STACK", "SLIP_TRACE_VEC", "SLIP_TRACE_KEY", "SLIP_TRACE_POKE",
        "SLIP_TRACE_MOUSE", "SLIP_TRACE_DOS", "SLIP_TRACE_REP", "SLIP_TRACE_FAR",
        "SLIP_TRACE_INT", "SLIP_TRACE_POLL", "SLIP_TRACE_JUMP", "SLIP_TRACE_PORT",
        "SLIP_TRACE_DMA", "SLIP_TRACE_DPMI", "SLIP_TRACE_SB16", "SLIP_TRACE_SEG",
        "SLIP_TRACE_ENTER"
    };
    int on = oracle_diag_active() || g_port_trace || g_trace_regs || g_dump_verbose ||
             g_max_entries || g_hash_on || g_dumps_n || g_dump_at || g_dump_every ||
             g_dump_fb || g_dump_regs || g_port_report ||
             g_watch_w || g_watch_r || g_watch_v || g_fill_on || g_trace_poll_hi ||
             g_jump_hi || g_presses || g_pokes || g_mouse_ev_n || g_auto_on ||
             g_auto_log || g_sim_fp != NULL || g_tape_fp != NULL || g_sim_frame_mode ||
             g_countn || g_entry_set_on;
    for (size_t i = 0; !on && i < sizeof env_names / sizeof env_names[0]; i++)
        if (getenv(env_names[i])) on = 1;
    g_diag = on;
}

/* The boot sequence: registers, the device models, the resource root.  The image is
 * already in g_mem (load_image for the harness, le32.c for the plugin).  main() and
 * plugin32.c both call this so the two hosts start the machine identically. */
int machine_prepare(const char *res_root)
{
    /* DOS/4GW hands the program a flat address space and a stack; ESP comes from the
     * LE header (e32_esp = obj3:0xA6A0 -> linear 0x7A6A0).  Segments are 0.
     * SLIP_ESP / SLIP_ENTRY override both so that another LE image built by
     * tools/ghidra/le-image.ps1 (e.g. PLAYGDV.EXE of the .GDV cutscenes) runs on the
     * same machine: its layout file names the entry and the top of the stack. */
    { const char *e = getenv("SLIP_ESP");
      R32(0x010) = (e && *e) ? (uint32_t)strtoul(e, 0, 0) : 0x7A6A0u; }
    R16(0x102) = 0;   /* CS */
    R16(0x106) = 0;   /* DS */
    R16(0x104) = 0;   /* SS */
    R8(0x200) = 0;    /* CF */
    g_iflag = 1;
    /* A frame boundary is a *rising* edge, so a machine that started with the edge already up
     * would miss the first one - and a host that steps frame by frame would then wait for a
     * boundary that never comes.  The edge belongs to the session, not to the process. */
    g_retrace_up = 0;

    { const char *r = res_root && *res_root ? res_root : getenv("SLIP_RES");
      if (r && *r) dos32_set_root(r); }
    { const char *t = getenv("SLIP_TRACE_PORT"); g_port_trace = t ? atol(t) : 0; }
    g_trace_regs = getenv("SLIP_TRACE_REGS") != 0;
    g_dump_verbose = getenv("SLIP_DUMP_LOG") != 0;
    g_no_irq = getenv("SLIP_NO_IRQ") != 0;   /* A/B: the same build without interrupts */
    press_init();                            /* SLIP_PRESS: scheduled key presses */
    poke_init();                             /* SLIP_POKE: scheduled guest-memory writes */
    count_init();                            /* SLIP_COUNT: per-address entry counters */
    entry_set_init();                        /* SLIP_ENTRY_SET: the coverage bitmap */
    simstate_init();                         /* SLIP_SIM_SNAPSHOT: the state contract */
    tape_init();                             /* SLIP_TAPE: the input/time tape */
    mouse_init();                            /* SLIP_MOUSE: scheduled mouse events */
    auto_init();                             /* SLIP_AUTO: the closed-loop keyboard driver */
    {
        const char *j = getenv("SLIP_TRACE_JUMP");
        if (j) {
            unsigned lo = 0, hi = 0;
            if (sscanf(j, "%x:%x", &lo, &hi) == 2) { g_jump_lo = lo; g_jump_hi = hi; }
        }
        j = getenv("SLIP_TRACE_POLL");
        if (j) {
            unsigned long long lo = 0, hi = 0;
            if (sscanf(j, "%llu:%llu", &lo, &hi) == 2) { g_trace_poll_lo = lo; g_trace_poll_hi = hi; }
        }
    }
    sb16_init();
    dma_init();
    intr_init();
    pit_init();                              /* the counter's phase is per machine, not per process */
    watch_init();
    fill_probe_init();
    dos32_init();
    vga_boot();                              /* SLIP_VGA_MODE: the display the run starts in */

    /* The program's own far pointers are `(CS, linear offset)` - `MOV EBX,0x10F08; MOV
     * ECX,CS` at 0x10FE1 and `MOV EAX,0x672BB; MOV EDX,CS` at 0x61D29 both register a
     * *linear* address under CS - so the client's code selector is flat, as DOS/4GW's flat
     * model makes it: base 0, and every absolute address in the image is already linear.
     * (It used to be a selector over real-mode segment 0x1000, base 0x10000, so that the
     * mouse handler registration `CS:0xFED6` could resolve to 0x1FED6; that code path is
     * only reached when a mouse driver answers, and with a flat CS the pair it stores is
     * 0xFED6 - the program's own arithmetic, which the machine now reproduces instead of
     * correcting.  INT 33h reports no driver unless SLIP_MOUSE asks for one.) */
    R16(0x102) = dos32_flat_selector();
    diag_compute();
    if (g_sim_frame_mode) g_frame_hook = simstate_frame_hook;
    return 1;
}

#ifndef SLIP_PLUGIN_NO_MAIN
int main(int argc, char **argv)
{
    const char *image = "re/import/slipstrm.img";
    int oracle = 0;

    oracle_option(argc, argv);      /* --state-dir/--state/--state-out/--call/--diff-state */
    if (getenv("SLIP_ORACLE") && *getenv("SLIP_ORACLE")) oracle = 1;
    for (int i = 1; i < argc; i++) {
        if (!strcmp(argv[i], "--polls") && i + 1 < argc) g_max_polls = strtoull(argv[++i], 0, 0);
        else if (!strcmp(argv[i], "--max-entries") && i + 1 < argc) g_max_entries = strtoull(argv[++i], 0, 0);
        else if (!strcmp(argv[i], "--oracle")) oracle = 1;
        else if (!strcmp(argv[i], "--mem-hash")) {
            g_hash_on = 1;
            /* a bare --mem-hash hashes at exit only */
            if (i + 1 < argc && argv[i + 1][0] != '-') g_hash_every = strtoull(argv[++i], 0, 0);
        }
        else if (!strcmp(argv[i], "--hash-range") && i + 1 < argc) parse_hash_range(argv[++i]);
        else if (!strcmp(argv[i], "--dump-mem") && i + 1 < argc) parse_dump(argv[++i]);
        else if (!strcmp(argv[i], "--dump-at") && i + 1 < argc) g_dump_at = strtoull(argv[++i], 0, 0);
        else if (!strcmp(argv[i], "--dump-every") && i + 1 < argc) g_dump_every = strtoull(argv[++i], 0, 0);
        else if (!strcmp(argv[i], "--port-report")) g_port_report = 1;
        else if (!strcmp(argv[i], "--dump-fb") && i + 1 < argc) g_dump_fb = argv[++i];
        else if (!strcmp(argv[i], "--dump-regs") && i + 1 < argc) g_dump_regs = argv[++i];
        else if (!strcmp(argv[i], "--state-dir") || !strcmp(argv[i], "--state")
              || !strcmp(argv[i], "--state-out") || !strcmp(argv[i], "--state-at")
              || !strcmp(argv[i], "--state-entry")
              || !strcmp(argv[i], "--call")
              || !strcmp(argv[i], "--diff-state")) i++;   /* parsed by oracle_option() */
        else if (!strcmp(argv[i], "--bodies-report")) ;      /* parsed by oracle_option() */
        else image = argv[i];
    }
    if (oracle_diff_requested()) return oracle_diff_and_exit();
    if (!load_image(image)) return 2;
    if (!machine_prepare(NULL)) return 3;

    atexit(report);

    /* SLIP_RUN_AT=<addr>: run that region of the guest's own bytes in the interpreter
     * instead of the translated entry.  The second implementation of the ISA, on the same
     * RAM - "does this region terminate, and what does it leave behind?" answered without
     * the translation. */
    { const char *p = getenv("SLIP_RUN_AT");
      if (p && *p) {
          int ok = i386_probe((uint32_t)strtoul(p, 0, 0));
          fprintf(stderr, "probe: %s\n", ok ? "returned" : "did not return");
          return ok ? 0 : 1;
      } }

    /* --state FILE: a replay starts from the recorded machine state, not from the boot */
    if (oracle_want_replay()) {
        uint32_t target = (uint32_t)oracle_replay_begin();
        if (oracle) {
            oracle_set_active(1);
            i386_enter(target);
        } else {
            call_near(target);
        }
        oracle_replay_end("ret");
        return 0;
    }

    oracle_set_active(oracle);
    { const char *e = getenv("SLIP_ENTRY");
      uint32_t entry = (e && *e) ? (uint32_t)strtoul(e, 0, 0) : (uint32_t)RECOMP_ENTRY_ADDR;
      if (oracle) {
          /* SLIP_ENTRY naming another address means another image (the .GDV player): no body
           * table covers it, so it runs on the same machine without the entry tracking. */
          if (e && *e && entry != (uint32_t)RECOMP_ENTRY_ADDR) i386_run_foreign(entry);
          else i386_run_program(entry);
          return 0;
      }
      call_near(entry);
      fprintf(stderr, "guest: the entry function returned\n");
      return 0;
    }
}
#endif /* SLIP_PLUGIN_NO_MAIN */
