/*
 * runtime32.c - the headless machine the generated 32-bit translation runs on.
 *
 * This is the compile target for EmitC32's output and the seed of the real runtime:
 * flat guest memory, the register file, port I/O, DOS/DPMI service entry points and
 * the x87 helpers.  Nothing here is a model of a device yet - the point of this file
 * is that the whole translation links and starts, so the next step (the VGA/VESA,
 * PIT/PIC, DOS 21h and DPMI 31h models) has a program to run.
 *
 * Usage:  slipstrm32 [image] [--polls N] [--max-entries N]
 *         image defaults to ../import/slipstrm.img relative to the working directory.
 *
 * Everything the guest observably changes lives in g_mem / g_regs / g_st, so the
 * state-parity harness of the 16-bit project (--mem-hash, --dump-mem) applies
 * unchanged once the device models exist.
 */
#include "recomp32.h"
#include "dos32.h"
#include "i386.h"
#include "opl.h"
#include "vga.h"
#include "pit.h"
#include "intr.h"
#include "sb16.h"
#include "slipstrm_recomp.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <math.h>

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
static unsigned long long g_int_calls[256];
static unsigned long long g_io_in, g_io_out;
/* Which ports the guest actually touches: the machine work is driven by this table, and a
 * port that is polled but never modelled shows up here before it shows up as a hang. */
static unsigned g_port_hits[0x10000];
static int      g_in_isr;                       /* inside a delivered interrupt handler */
static int      g_no_irq;                       /* SLIP_NO_IRQ=1: deliver nothing (for A/B) */
/* The last few places an interrupt interrupted the guest, so a fault that shows up after a
 * handler returned still names the body that was running (the entry ring cannot: the
 * handler's own entries overwrite it). */
static uint32_t g_irq_from[8];
static int      g_irq_from_n;
static uint32_t g_pc_hint;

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
static unsigned long long g_hash_every;          /* polls between hashes; 0 = at exit only */
static unsigned long long g_hash_n;
static uint32_t         g_hash_lo, g_hash_hi = GUEST_RAM_SIZE;

#define MAX_DUMPS 8
static struct { uint32_t lo, len; char path[512]; } g_dumps[MAX_DUMPS];
static int              g_dumps_n;
static unsigned long long g_dump_at;             /* --dump-at N: dump when entry N is reached */

/* GUEST_WATCH=a:len reports writes, GUEST_WATCH_READ=a:len reads, in the 16-bit
 * project's format: the address, the value and the function that did it. */
static int      g_watch_w, g_watch_r;
static uint32_t g_watch_w_lo, g_watch_w_hi, g_watch_r_lo, g_watch_r_hi;
static unsigned long long g_watch_n;

/* SLIP_WATCH_VALUE=lo:hi (hex): report every store of a value in that range.  For a
 * pointer that ends up wild, the write that produced it is what has to be named, and a
 * watchpoint on the *address* cannot see it because the address is only known afterwards. */
static uint32_t g_watch_v_lo, g_watch_v_hi;
static int      g_watch_v;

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
    watch_value_init();
}

static void watch_hit(int write, uint32_t a, unsigned n, uint64_t v)
{
    fprintf(stderr, "watch: #%llu %s %08x (%u) %s %08llx at pc=%08x esp=%08x ds=%04x es=%04x"
            " gs=%04x fs=%04x\n",
            g_watch_n++, write ? "write" : "read ", a, n, write ? "<-" : "->",
            (unsigned long long)v, g_pc_hint, R32(0x010),
            R16(0x106), R16(0x100), R16(0x10a), R16(0x108));
}

static inline void watch_mem(int write, uint32_t a, unsigned n, uint64_t v)
{
    if (write ? (g_watch_w && a >= g_watch_w_lo && a < g_watch_w_hi)
              : (g_watch_r && a >= g_watch_r_lo && a < g_watch_r_hi))
        watch_hit(write, a, n, v);
}


/* The watchpoints have to see every store, not only the translated code's: the 386
 * interpreter the sound drivers run in and the DOS read service both write g_mem
 * directly, and a store that bypasses the watch is exactly the one a corruption hunt
 * cannot find. */
void guest_store(uint32_t a, unsigned n, uint64_t v)
{
    watch_mem(1, a, n, v);
    watch_value(a, v);
}

void guest_touch(uint32_t a, unsigned n)      /* a bulk write whose values are unknown */
{
    watch_mem(1, a, n, 0);
}

void guest_load(uint32_t a, unsigned n, uint64_t v)
{
    watch_mem(0, a, n, v);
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
    h = fnv(h, g_regs, 0x1200);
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

/* ---- memory ------------------------------------------------------------------ */
/* The last few memory accesses, so a wild pointer shows the stride and where the walk
 * started, not just where it ended. */
#define ACCESS_RING 64
static struct { uint32_t a; uint8_t n; uint8_t write; } g_access[ACCESS_RING];
static unsigned g_access_n;

static void trace_print(void);

static void guest_bad_mem(uint32_t a, unsigned n)
{
    fprintf(stderr, "guest: memory access out of range: 0x%08x + %u (ram is 0x%x)"
            " polls=%llu entries=%llu in_isr=%d esp=%08x pc=%08x\n",
            a, n, GUEST_RAM_SIZE, g_polls, g_entries, g_in_isr, R32(0x010), g_pc_hint);
    fprintf(stderr, "guest: eax=%08x ebx=%08x ecx=%08x edx=%08x esi=%08x edi=%08x ebp=%08x\n",
            R32(0x000), R32(0x00c), R32(0x004), R32(0x008), R32(0x018), R32(0x01c), R32(0x014));
    fprintf(stderr, "guest: last accesses:");
    for (int i = 0; i < ACCESS_RING; i++) {
        unsigned k = (g_access_n + i) % ACCESS_RING;
        if (!g_access[k].a) continue;
        fprintf(stderr, " %s%x/%u", g_access[k].write ? "w" : "r", g_access[k].a, g_access[k].n);
    }
    fprintf(stderr, "\n");
    fprintf(stderr, "guest: interrupted at:");
    for (int i = 0; i < 8; i++) fprintf(stderr, " %08x", g_irq_from[(g_irq_from_n + i) & 7]);
    fprintf(stderr, "\n");
    trace_print();
    exit(4);
}

static inline void mem_check(uint32_t a, unsigned n)
{
    g_access[g_access_n++ % ACCESS_RING].a = a;
    g_access[(g_access_n - 1) % ACCESS_RING].n = (uint8_t)n;
    g_access[(g_access_n - 1) % ACCESS_RING].write = 0;
    if (a > GUEST_RAM_SIZE - n) guest_bad_mem(a, n);
}

uint8_t  mem_read8(uint32_t a)             { uint8_t v; mem_check(a, 1); v = g_mem[a]; watch_mem(0, a, 1, v); return v; }
uint16_t mem_read16(uint32_t a)            { uint16_t v; mem_check(a, 2); memcpy(&v, g_mem + a, 2); watch_mem(0, a, 2, v); return v; }
uint32_t mem_read32(uint32_t a)            { uint32_t v; mem_check(a, 4); memcpy(&v, g_mem + a, 4); watch_mem(0, a, 4, v); return v; }
uint64_t mem_read64(uint32_t a)            { uint64_t v; mem_check(a, 8); memcpy(&v, g_mem + a, 8); watch_mem(0, a, 8, v); return v; }
void mem_write8(uint32_t a, uint8_t v)     { mem_check(a, 1); watch_mem(1, a, 1, v); g_mem[a] = v; }
void mem_write16(uint32_t a, uint16_t v)   { mem_check(a, 2); watch_mem(1, a, 2, v); memcpy(g_mem + a, &v, 2); }
void mem_write32(uint32_t a, uint32_t v)   { mem_check(a, 4); watch_mem(1, a, 4, v); watch_value(a, v); memcpy(g_mem + a, &v, 4); }
void mem_write64(uint32_t a, uint64_t v)   { mem_check(a, 8); watch_mem(1, a, 8, v); memcpy(g_mem + a, &v, 8); }

uint64_t mem_read_n(uint32_t a, unsigned n)
{
    uint64_t v = 0;
    mem_check(a, n);
    for (unsigned i = 0; i < n && i < 8; i++) v |= (uint64_t)g_mem[a + i] << (8 * i);
    watch_mem(0, a, n, v);
    return v;
}

void mem_write_n(uint32_t a, unsigned n, uint64_t v)
{
    mem_check(a, n);
    watch_mem(1, a, n, v);
    for (unsigned i = 0; i < n && i < 8; i++) g_mem[a + i] = (uint8_t)(v >> (8 * i));
}

/* ---- ports ------------------------------------------------------------------- */
/* SLIP_TRACE_PORT=n prints the first n port accesses with the value and the address of
 * the instruction that made them: the sound driver's dialogue with the card is the
 * evidence a card model has to answer. */
static long g_port_trace;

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
    else if (vga_has_port(port)) v = vga_in(port);  /* 0x3DA retrace, 0x3C7..0x3C9 DAC */
    else if (pit_has_port(port)) v = pit_in(port);  /* 0x40: the delay counter */
    else if (intr_has_port(port)) v = intr_in(port); /* 0x20/0x21, 0xA0/0xA1: the PICs */
    else if (port == 0x201) v = 0xf0;               /* gameport: axes timed out, no buttons */
    port_trace_hit(0, port, v);
    return v;
}

void port_out(uint16_t port, uint8_t value)
{
    g_io_out++;
    g_port_hits[port & 0xffff]++;
    if (port == 0x388 || port == 0x389) opl_out(port, value);
    else if (sb16_has_port(port)) sb16_out(port, value);
    else if (vga_has_port(port)) vga_out(port, value);
    else if (pit_has_port(port)) pit_out(port, value);
    else if (intr_has_port(port)) intr_out(port, value);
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
static uint32_t guest_flags(void)
{
    return 0x2u
         | (R8(0x200) ? 0x0001u : 0)     /* CF */
         | (R8(0x202) ? 0x0004u : 0)     /* PF */
         | (R8(0x204) ? 0x0010u : 0)     /* AF */
         | (R8(0x206) ? 0x0040u : 0)     /* ZF */
         | (R8(0x207) ? 0x0080u : 0)     /* SF */
         | (g_iflag   ? 0x0200u : 0)     /* IF */
         | (R8(0x20a) ? 0x0400u : 0)     /* DF */
         | (R8(0x20b) ? 0x0800u : 0);    /* OF */
}

/* The IRETD at the end of a handler pops EFLAGS into the flag *register*; the translated
 * code keeps its condition codes in R8(0x200..0x20b), which the handler's own instructions
 * will have overwritten - so the interrupted flags come back from the frame we pushed. */
static void set_guest_flags(uint32_t f)
{
    R8(0x200) = (f & 0x0001u) ? 1 : 0;
    R8(0x202) = (f & 0x0004u) ? 1 : 0;
    R8(0x204) = (f & 0x0010u) ? 1 : 0;
    R8(0x206) = (f & 0x0040u) ? 1 : 0;
    R8(0x207) = (f & 0x0080u) ? 1 : 0;
    R8(0x20a) = (f & 0x0400u) ? 1 : 0;
    R8(0x20b) = (f & 0x0800u) ? 1 : 0;
    g_iflag   = (f & 0x0200u) ? 1 : 0;
}

static void deliver_vector(uint8_t vec, int irq)
{
    uint32_t handler = dos32_vector(vec);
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
    call_near(handler);
    g_in_isr--;
    set_guest_flags(saved_flags);                   /* the IRETD's restore */
    if (irq >= 0 && intr_in_service(irq)) {
        static int logged[16];
        if (!logged[irq & 15])
            fprintf(stderr, "intr: IRQ%d handler returned without an EOI\n", irq);
        logged[irq & 15] = 1;
        intr_eoi(irq);
    }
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
        exit(0);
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

    fprintf(stderr, "guest: CALL FAR %08x:%04x (slot %08x) -> linear %08x",
            off, sel, pointer_address, lin);
    if (lin + 8 <= GUEST_RAM_SIZE)
        fprintf(stderr, ", bytes %02x %02x %02x %02x %02x %02x %02x %02x\n",
                g_mem[lin], g_mem[lin + 1], g_mem[lin + 2], g_mem[lin + 3],
                g_mem[lin + 4], g_mem[lin + 5], g_mem[lin + 6], g_mem[lin + 7]);
    else
        fprintf(stderr, "\n");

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
            exit(10);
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
    exit(5);
}

/* ---- control transfer -------------------------------------------------------- */
#define TRACE_RING 16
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
    /* the emitted CALL pushes its return address on the guest stack - but only read it
     * when ESP is inside RAM, otherwise reporting the fault would fault again */
    if (esp <= GUEST_RAM_SIZE - 24) {
        unsigned i;
        fprintf(stderr, "guest: guest stack at esp=%08x:", esp);
        for (i = 0; i < 6; i++) fprintf(stderr, " %08x", mem_read32(esp + 4 * i));
        fprintf(stderr, "\n");
    }
}

void bad_call(uint32_t offset)
{
    fprintf(stderr, "guest: call to 0x%08x, which is not inside any translated function\n", offset);
    trace_print();
    exit(6);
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

void host_poll(void)
{
    g_polls++;
    g_vt_us += VIRTUAL_US_PER_POLL;
    opl_tick((uint32_t)g_polls);
    vga_tick(g_vt_us);
    int ticked = pit_tick(g_vt_us);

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
        if (ticked) deliver_vector(0x08, -1);
        else { int irq = intr_ack(); if (irq >= 0) deliver_vector((uint8_t)(0x08 + irq), irq); }
    }
    /* DOS termination never returns: the emitted code keeps running after the INT, which
     * on real DOS cannot happen.  Stop at the next poll so the run ends where the program
     * ends instead of executing whatever follows the INT. */
    if (dos32_exited()) {
        fprintf(stderr, "guest: stopping at the DOS termination (INT 21h 4Ch)\n");
        exit(0);
    }
    if (g_hash_on && g_hash_every && g_polls % g_hash_every == 0) hash_report("poll");
    if (g_max_polls && g_polls >= g_max_polls) {
        fprintf(stderr, "guest: stopping after %llu polls (--polls) at 0x%08x\n",
                g_polls, g_pc_hint);
        exit(0);
    }
}

static int trace_entry(void)
{
    static int n = -1;
    if (n < 0) { const char *e = getenv("SLIP_TRACE_ENTRY"); n = e ? atoi(e) : 0; }
    return n;
}

/* SLIP_TRACE_REGS=1: the entry trace and the interpreter's instruction trace also print
 * the whole register file - the thread you pull when the two implementations disagree. */
static int g_trace_regs;

void guest_entry(uint32_t addr)
{
    g_entries++;
    g_pc_hint = addr;
    g_trace[g_trace_n % TRACE_RING] = addr;
    g_trace_n++;
    if (g_entries <= (unsigned long long)trace_entry()) {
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
        exit(0);
    }
}

uint64_t guest_div_zero(void)
{
    fprintf(stderr, "guest: divide by zero at 0x%08x (#DE)\n", g_pc_hint);
    exit(8);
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
#else
#  define FPU_SQRT  sqrtl
#  define FPU_ROUND roundl
#  define FPU_SCALE ldexpl
#  define FPU_CEIL  ceill
#  define FPU_FLOOR floorl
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
    fprintf(stderr, "run: %llu polls, %llu function entries, ports in/out %llu/%llu\n",
            g_polls, g_entries, g_io_in, g_io_out);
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
    if (g_hash_on) hash_report("exit");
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

int main(int argc, char **argv)
{
    const char *image = "re/import/slipstrm.img";
    for (int i = 1; i < argc; i++) {
        if (!strcmp(argv[i], "--polls") && i + 1 < argc) g_max_polls = strtoull(argv[++i], 0, 0);
        else if (!strcmp(argv[i], "--max-entries") && i + 1 < argc) g_max_entries = strtoull(argv[++i], 0, 0);
        else if (!strcmp(argv[i], "--mem-hash")) {
            g_hash_on = 1;
            /* a bare --mem-hash hashes at exit only */
            if (i + 1 < argc && argv[i + 1][0] != '-') g_hash_every = strtoull(argv[++i], 0, 0);
        }
        else if (!strcmp(argv[i], "--hash-range") && i + 1 < argc) parse_hash_range(argv[++i]);
        else if (!strcmp(argv[i], "--dump-mem") && i + 1 < argc) parse_dump(argv[++i]);
        else if (!strcmp(argv[i], "--dump-at") && i + 1 < argc) g_dump_at = strtoull(argv[++i], 0, 0);
        else if (!strcmp(argv[i], "--port-report")) g_port_report = 1;
        else if (!strcmp(argv[i], "--dump-fb") && i + 1 < argc) g_dump_fb = argv[++i];
        else image = argv[i];
    }
    if (!load_image(image)) return 2;

    /* DOS/4GW hands the program a flat address space and a stack; ESP comes from the
     * LE header (e32_esp = obj3:0xA6A0 -> linear 0x7A6A0).  Segments are 0. */
    R32(0x010) = 0x7A6A0u;
    R16(0x102) = 0;   /* CS */
    R16(0x106) = 0;   /* DS */
    R16(0x104) = 0;   /* SS */
    R8(0x200) = 0;    /* CF */
    g_iflag = 1;

    { const char *r = getenv("SLIP_RES"); if (r && *r) dos32_set_root(r); }
    { const char *t = getenv("SLIP_TRACE_PORT"); g_port_trace = t ? atol(t) : 0; }
    g_trace_regs = getenv("SLIP_TRACE_REGS") != 0;
    g_no_irq = getenv("SLIP_NO_IRQ") != 0;   /* A/B: the same build without interrupts */
    sb16_init();
    intr_init();
    watch_init();
    dos32_init();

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

    call_near(RECOMP_ENTRY_ADDR);
    fprintf(stderr, "guest: the entry function returned\n");
    return 0;
}
