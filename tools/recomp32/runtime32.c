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
static uint32_t g_pc_hint;

/* ---- memory ------------------------------------------------------------------ */
static void trace_print(void);

static void guest_bad_mem(uint32_t a, unsigned n)
{
    fprintf(stderr, "guest: memory access out of range: 0x%08x + %u (ram is 0x%x)\n",
            a, n, GUEST_RAM_SIZE);
    trace_print();
    exit(4);
}

static inline void mem_check(uint32_t a, unsigned n)
{
    if (a > GUEST_RAM_SIZE - n) guest_bad_mem(a, n);
}

uint8_t  mem_read8(uint32_t a)             { mem_check(a, 1); return g_mem[a]; }
uint16_t mem_read16(uint32_t a)            { uint16_t v; mem_check(a, 2); memcpy(&v, g_mem + a, 2); return v; }
uint32_t mem_read32(uint32_t a)            { uint32_t v; mem_check(a, 4); memcpy(&v, g_mem + a, 4); return v; }
uint64_t mem_read64(uint32_t a)            { uint64_t v; mem_check(a, 8); memcpy(&v, g_mem + a, 8); return v; }
void mem_write8(uint32_t a, uint8_t v)     { mem_check(a, 1); g_mem[a] = v; }
void mem_write16(uint32_t a, uint16_t v)   { mem_check(a, 2); memcpy(g_mem + a, &v, 2); }
void mem_write32(uint32_t a, uint32_t v)   { mem_check(a, 4); memcpy(g_mem + a, &v, 4); }
void mem_write64(uint32_t a, uint64_t v)   { mem_check(a, 8); memcpy(g_mem + a, &v, 8); }

uint64_t mem_read_n(uint32_t a, unsigned n)
{
    uint64_t v = 0;
    mem_check(a, n);
    for (unsigned i = 0; i < n && i < 8; i++) v |= (uint64_t)g_mem[a + i] << (8 * i);
    return v;
}

void mem_write_n(uint32_t a, unsigned n, uint64_t v)
{
    mem_check(a, n);
    for (unsigned i = 0; i < n && i < 8; i++) g_mem[a + i] = (uint8_t)(v >> (8 * i));
}

/* ---- ports ------------------------------------------------------------------- */
uint8_t port_in(uint16_t port)
{
    g_io_in++;
    (void)port;
    return 0xff;
}

void port_out(uint16_t port, uint8_t value)
{
    g_io_out++;
    (void)port;
    (void)value;
}

/* ---- interrupts -------------------------------------------------------------- */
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
    fprintf(stderr, "guest: CALL FAR through 0x%08x (real-mode callback) - not modelled yet\n",
            pointer_address);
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

void host_poll(void)
{
    g_polls++;
    /* DOS termination never returns: the emitted code keeps running after the INT, which
     * on real DOS cannot happen.  Stop at the next poll so the run ends where the program
     * ends instead of executing whatever follows the INT. */
    if (dos32_exited()) {
        fprintf(stderr, "guest: stopping at the DOS termination (INT 21h 4Ch)\n");
        exit(0);
    }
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

void guest_entry(uint32_t addr)
{
    g_entries++;
    g_pc_hint = addr;
    g_trace[g_trace_n % TRACE_RING] = addr;
    g_trace_n++;
    if (g_entries <= (unsigned long long)trace_entry())
        fprintf(stderr, "guest: entry %08x esp=%08x eax=%08x\n", addr, R32(0x010), R32(0x000));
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

/* ---- x87 --------------------------------------------------------------------- */
/* The x87 stack registers are plain storage here: Ghidra expands the stack rotation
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
}

int main(int argc, char **argv)
{
    const char *image = "re/import/slipstrm.img";
    for (int i = 1; i < argc; i++) {
        if (!strcmp(argv[i], "--polls") && i + 1 < argc) g_max_polls = strtoull(argv[++i], 0, 0);
        else if (!strcmp(argv[i], "--max-entries") && i + 1 < argc) g_max_entries = strtoull(argv[++i], 0, 0);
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
    dos32_init();

    atexit(report);
    RECOMP_ENTRY();
    fprintf(stderr, "guest: the entry function returned\n");
    return 0;
}
