/*
 * i386.c - the 386 interpreter that runs the driver modules the program loads.
 *
 * Why an interpreter and not a translation: a loaded SOS driver body (HMIDRV.386's
 * per-card blob) is flat 32-bit code that addresses itself *segment-relative* - its
 * service table at +0x100 holds 32-bit offsets, the dispatcher does `CALL EBX` into it,
 * and a data reference like `MOV [0xBA],DS` means "offset 0xBA in DS".  The translated
 * image cannot express that: its code carries absolute addresses, because every selector
 * the loader built for the program itself has base 0.  Here the segment bases are part of
 * the state, so the module runs unmodified on the same RAM as the translation.
 *
 * Scope: the 386 integer instruction set with the 66/67 prefixes, real segment bases
 * through the DPMI descriptor table, the guest stack, port I/O through
 * port_in()/port_out(), and DOS/BIOS services through dos_int().  An opcode the
 * interpreter does not implement stops the run with the address, the bytes and the last
 * instructions executed, so a gap is measured rather than guessed.
 *
 * Ground truth is state: the interpreter shares g_mem, the descriptor table and the port
 * hooks with the translation, so --mem-hash, --dump-mem and GUEST_WATCH apply to a run
 * that goes through it.
 */
#include "recomp32.h"
#include "dos32.h"
#include "i386.h"
#include "oracle32.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

/* ---- cpu state ---------------------------------------------------------------- */
enum { EAX, ECX, EDX, EBX, ESP, EBP, ESI, EDI };
enum { S_ES, S_CS, S_SS, S_DS, S_FS, S_GS };

#define F_CF 0x0001u
#define F_PF 0x0004u
#define F_AF 0x0010u
#define F_ZF 0x0040u
#define F_SF 0x0080u
#define F_TF 0x0100u
#define F_IF 0x0200u
#define F_DF 0x0400u
#define F_OF 0x0800u
/* the bits Ghidra's eflags register carries beyond the ones the program uses: they are
 * part of g_regs (and therefore of the hash), so the interpreter keeps them too */
#define F_NT  0x004000u
#define F_0X211 0x040000u
#define F_0X212 0x080000u
#define F_0X213 0x100000u
#define F_0X214 0x200000u
#define F_USER (F_CF | F_PF | F_AF | F_ZF | F_SF | F_TF | F_IF | F_DF | F_OF | 0x2u)

/* ---- control register ---------------------------------------------------------- */
/* CR0 is carried, not interpreted: this machine has no paging and no task switching.  Its low
 * half is what SMSW reports and what LMSW/MOV CR0 rewrite, and the Watcom x87 run-time of the
 * .GDV player reads exactly that (MSW bits 1..2 = MP/EM) to decide whether it needs an FPU
 * emulator.  ET|PE describes the flat protected-mode client: the FPU is present and nothing
 * needs emulating, so MP and EM stay clear, as they are on the machine SLIPSTRM runs on. */
static uint32_t g_cr0 = 0x00000011u;      /* ET | PE */
#define F_ALL  (F_USER | F_NT | F_0X211 | F_0X212 | F_0X213 | F_0X214)

/* The transfer the last step made, so the runner can tell a call from a jump from a
 * return - the translation's body entry, tail transfer and return are exactly those. */
enum { TR_NONE, TR_CALL, TR_JUMP, TR_RET };

typedef struct {
    uint32_t r[8];
    uint16_t s[6];
    uint32_t eip;
    uint32_t f;
    int      os;                 /* 2 or 4: operand size of the current instruction */
    int      as;                 /* 2 or 4: address size of the current instruction */
    int      rep;                /* 0, 2 (REPNE) or 3 (REPE) */
    int      seg;                /* -1 or the segment-override prefix */
    int      depth;              /* far call frames still open */
    int      real_mode;          /* 16-bit real-mode code: a segment is its base / 16 */
    int      def_os, def_as;     /* default operand/address size of this code segment */
    uint16_t caller_cs;
    int      program;            /* whole-program mode: RET/IRET report, they do not stop */
    int      tr;                 /* the transfer the last instruction made */
} cpu;

static int          g_trace;     /* SLIP_TRACE_CPU=n: print n instructions */
static int          g_trace_regs;/* SLIP_TRACE_REGS=1: ... with the register file */
static uint32_t     g_trace_lo, g_trace_hi; /* SLIP_TRACE_CPU_AT=lo:hi: only this range */
static int          g_trace_at;  /* 1 when the range filter is armed */
static long         g_budget;    /* SLIP_CPU_STEPS=n */
static unsigned long g_steps;

/* Environment flags checked on the interpreter's hot paths; read once. */
static int env_flag(int *cache, const char *name)
{
    if (*cache < 0) {
        const char *e = getenv(name);
        *cache = (e != NULL);
    }
    return *cache;
}
static int g_trace_rep_on = -1, g_trace_seg_on = -1, g_trace_far_on = -1;
static int g_trace_cpu_on = -1, g_trace_enter_on = -1;

#define CPU_RING 16
static struct { uint16_t cs; uint32_t eip; uint8_t b[4]; } g_ring[CPU_RING];
static unsigned g_ring_n;

static void budget_init(void)
{
    static int done;
    const char *e;
    if (done) return;
    done = 1;
    e = getenv("SLIP_CPU_STEPS");
    g_budget = e ? atol(e) : 20000000L;
    g_steps = 0;
}

static void trace_env(void)
{
    const char *e = getenv("SLIP_TRACE_CPU");
    const char *a = getenv("SLIP_TRACE_CPU_AT");

    g_trace = e ? atoi(e) : 0;
    g_trace_regs = getenv("SLIP_TRACE_REGS") != 0;
    g_trace_at = 0;
    if (a) {
        unsigned lo = 0, hi = 0;
        if (sscanf(a, "%x:%x", &lo, &hi) == 2) {
            g_trace_lo = lo;
            g_trace_hi = hi;
            g_trace_at = 1;
            /* the range is the filter; without SLIP_TRACE_CPU the budget bounds how
             * many *in-range* instructions are printed */
            if (!e) g_trace = 200;
        }
    }
    budget_init();
    g_steps = 0;
    g_ring_n = 0;
}

/* ---- diagnostics -------------------------------------------------------------- */
static void cpu_stop(cpu *c, const char *why)
{
    fprintf(stderr, "cpu: STOP %s at %04x:%08x (steps %lu)\n", why, c->s[S_CS],
            (unsigned)c->eip, g_steps);
    fprintf(stderr, "cpu: eax=%08x ebx=%08x ecx=%08x edx=%08x esi=%08x edi=%08x"
            " esp=%08x ebp=%08x\n", c->r[EAX], c->r[EBX], c->r[ECX], c->r[EDX],
            c->r[ESI], c->r[EDI], c->r[ESP], c->r[EBP]);
    fprintf(stderr, "cpu: ds=%04x es=%04x ss=%04x fs=%04x gs=%04x fl=%08x depth=%d\n",
            c->s[S_DS], c->s[S_ES], c->s[S_SS], c->s[S_FS], c->s[S_GS], c->f, c->depth);
    fprintf(stderr, "cpu: last:");
    for (unsigned i = 0; i < CPU_RING && i < g_ring_n; i++) {
        unsigned k = (g_ring_n - 1 - i) % CPU_RING;
        fprintf(stderr, " %04x:%08x", g_ring[k].cs, (unsigned)g_ring[k].eip);
        if (i >= 7) break;
    }
    fprintf(stderr, "\n");
    exit(9);
}

/* ---- state plumbing ----------------------------------------------------------- */
static void cpu_load(cpu *c, uint32_t offset, uint16_t selector)
{
    memset(c, 0, sizeof *c);
    c->r[EAX] = R32(0x000); c->r[ECX] = R32(0x004);
    c->r[EDX] = R32(0x008); c->r[EBX] = R32(0x00c);
    c->r[ESP] = R32(0x010); c->r[EBP] = R32(0x014);
    c->r[ESI] = R32(0x018); c->r[EDI] = R32(0x01c);
    c->s[S_ES] = R16(0x100); c->s[S_CS] = selector; c->s[S_SS] = R16(0x104);
    c->s[S_DS] = R16(0x106); c->s[S_FS] = R16(0x108); c->s[S_GS] = R16(0x10a);
    c->f = (R8(0x200) ? F_CF : 0) | (R8(0x202) ? F_PF : 0) | (R8(0x204) ? F_AF : 0)
         | (R8(0x206) ? F_ZF : 0) | (R8(0x207) ? F_SF : 0) | (R8(0x208) ? F_TF : 0)
         | (R8(0x209) ? F_IF : 0) | (R8(0x20a) ? F_DF : 0) | (R8(0x20b) ? F_OF : 0)
         | (R8(0x20d) ? F_NT : 0) | (R8(0x211) ? F_0X211 : 0) | (R8(0x212) ? F_0X212 : 0)
         | (R8(0x213) ? F_0X213 : 0) | (R8(0x214) ? F_0X214 : 0) | 0x2u;
    c->eip = offset;
    c->os = 4;
    c->as = 4;
    c->seg = -1;
    c->depth = 1;
    c->caller_cs = R16(0x102);
}

/* The condition-code *bytes* are what the translation maintains instruction by
 * instruction, so a sync writes exactly those and leaves the two shadow registers
 * (R32(0x280) EFLAGS and R32(0x284) EIP) alone: the translation only touches those at
 * PUSHFD/POPFD/IRET/RET, and they are part of the hashed register file. */
static void cpu_store_flags(const cpu *c)
{
    R8(0x200) = (c->f & F_CF) ? 1 : 0;
    R8(0x202) = (c->f & F_PF) ? 1 : 0;
    R8(0x204) = (c->f & F_AF) ? 1 : 0;
    R8(0x206) = (c->f & F_ZF) ? 1 : 0;
    R8(0x207) = (c->f & F_SF) ? 1 : 0;
    R8(0x208) = (c->f & F_TF) ? 1 : 0;
    R8(0x209) = (c->f & F_IF) ? 1 : 0;
    R8(0x20a) = (c->f & F_DF) ? 1 : 0;
    R8(0x20b) = (c->f & F_OF) ? 1 : 0;
    R8(0x20d) = (c->f & F_NT) ? 1 : 0;
    R8(0x211) = (c->f & F_0X211) ? 1 : 0;
    R8(0x212) = (c->f & F_0X212) ? 1 : 0;
    R8(0x213) = (c->f & F_0X213) ? 1 : 0;
    R8(0x214) = (c->f & F_0X214) ? 1 : 0;
}

static void cpu_store(cpu *c)
{
    R32(0x000) = c->r[EAX]; R32(0x004) = c->r[ECX];
    R32(0x008) = c->r[EDX]; R32(0x00c) = c->r[EBX];
    R32(0x010) = c->r[ESP]; R32(0x014) = c->r[EBP];
    R32(0x018) = c->r[ESI]; R32(0x01c) = c->r[EDI];
    R16(0x100) = c->s[S_ES]; R16(0x102) = c->s[S_CS]; R16(0x104) = c->s[S_SS];
    R16(0x106) = c->s[S_DS]; R16(0x108) = c->s[S_FS]; R16(0x10a) = c->s[S_GS];
    cpu_store_flags(c);
}

/* The other direction: the machine's own services and delivery paths have run in
 * between and may have changed the register file (an interrupt handler returns with the
 * stack and the flags it found; DOS calls return values in EAX/ECX/...). */
static void cpu_reload(cpu *c)
{
    c->r[EAX] = R32(0x000); c->r[ECX] = R32(0x004);
    c->r[EDX] = R32(0x008); c->r[EBX] = R32(0x00c);
    c->r[ESP] = R32(0x010); c->r[EBP] = R32(0x014);
    c->r[ESI] = R32(0x018); c->r[EDI] = R32(0x01c);
    c->s[S_ES] = R16(0x100); c->s[S_CS] = R16(0x102); c->s[S_SS] = R16(0x104);
    c->s[S_DS] = R16(0x106); c->s[S_FS] = R16(0x108); c->s[S_GS] = R16(0x10a);
    c->f = (R8(0x200) ? F_CF : 0) | (R8(0x202) ? F_PF : 0) | (R8(0x204) ? F_AF : 0)
         | (R8(0x206) ? F_ZF : 0) | (R8(0x207) ? F_SF : 0) | (R8(0x208) ? F_TF : 0)
         | (R8(0x209) ? F_IF : 0) | (R8(0x20a) ? F_DF : 0) | (R8(0x20b) ? F_OF : 0)
         | (R8(0x20d) ? F_NT : 0) | (R8(0x211) ? F_0X211 : 0) | (R8(0x212) ? F_0X212 : 0)
         | (R8(0x213) ? F_0X213 : 0) | (R8(0x214) ? F_0X214 : 0) | 0x2u;
}

/* ---- memory ------------------------------------------------------------------- */
static uint32_t sbase(cpu *c, int seg)
{
    uint16_t sel = c->s[seg];
    uint32_t b = dos32_seg_base(sel);   /* an LDT descriptor the machine handed out */
    if (b || !c->real_mode || !sel) return b;
    return (uint32_t)sel * 16;          /* real mode: a segment *is* its base / 16 */
}

static uint8_t *mp(cpu *c, int seg, uint32_t off, unsigned n)
{
    uint32_t a = sbase(c, seg) + off;
    if (a > GUEST_RAM_SIZE - n) cpu_stop(c, "memory access outside guest RAM");
    return g_mem + a;
}

static uint32_t rd(cpu *c, int seg, uint32_t off, int size)
{
    uint8_t *p = mp(c, seg, off, (unsigned)size);
    uint32_t v;
    if (size == 1) v = *p;
    else if (size == 2) { uint16_t w; memcpy(&w, p, 2); v = w; }
    else { memcpy(&v, p, 4); }
    guest_load((uint32_t)(p - g_mem), (unsigned)size, v);
    return v;
}

static void wr(cpu *c, int seg, uint32_t off, int size, uint32_t v)
{
    uint8_t *p = mp(c, seg, off, (unsigned)size);
    guest_store((uint32_t)(p - g_mem), (unsigned)size, v);
    if (size == 1) { *p = (uint8_t)v; return; }
    if (size == 2) { uint16_t w = (uint16_t)v; memcpy(p, &w, 2); return; }
    memcpy(p, &v, 4);
}

static uint32_t rmask(int size) { return size == 1 ? 0xffu : size == 2 ? 0xffffu : 0xffffffffu; }
static uint32_t rsign(int size) { return size == 1 ? 0x80u : size == 2 ? 0x8000u : 0x80000000u; }

/* 8-bit register numbers 4..7 are AH/CH/DH/BH */
static uint32_t get_r8(cpu *c, int n) { return n < 4 ? (c->r[n] & 0xffu) : ((c->r[n - 4] >> 8) & 0xffu); }
static void set_r8(cpu *c, int n, uint32_t v)
{
    if (n < 4) c->r[n] = (c->r[n] & ~0xffu) | (v & 0xffu);
    else c->r[n - 4] = (c->r[n - 4] & ~0xff00u) | ((v & 0xffu) << 8);
}

static uint32_t get_reg(cpu *c, int n, int size)
{
    if (size == 1) return get_r8(c, n);
    if (size == 2) return c->r[n] & 0xffffu;
    return c->r[n];
}

static void set_reg(cpu *c, int n, int size, uint32_t v)
{
    if (size == 1) { set_r8(c, n, v); return; }
    if (size == 2) { c->r[n] = (c->r[n] & 0xffff0000u) | (v & 0xffffu); return; }
    c->r[n] = v;
}

/* ---- fetch -------------------------------------------------------------------- */
static uint8_t fetch8(cpu *c)
{
    uint32_t a = sbase(c, S_CS) + c->eip;
    if (a > GUEST_RAM_SIZE - 1) cpu_stop(c, "instruction fetch outside guest RAM");
    c->eip += 1;
    return g_mem[a];
}

static uint32_t fetch_n(cpu *c, int n)
{
    uint32_t v = 0;
    for (int i = 0; i < n; i++) v |= (uint32_t)fetch8(c) << (8 * i);
    return v;
}

/* ---- flags -------------------------------------------------------------------- */
static int parity8(uint32_t v)
{
    v ^= v >> 4; v ^= v >> 2; v ^= v >> 1;
    return (v & 1u) ? 0 : 1;
}

static void set_szp(cpu *c, uint32_t res, int size)
{
    res &= rmask(size);
    c->f &= ~(F_ZF | F_SF | F_PF);
    if (!res) c->f |= F_ZF;
    if (res & rsign(size)) c->f |= F_SF;
    if (parity8(res & 0xffu)) c->f |= F_PF;
}

/* op: 0 add, 1 or, 2 adc, 3 sbb, 4 and, 5 sub, 6 xor, 7 cmp */
static uint32_t alu(cpu *c, int op, uint32_t a, uint32_t b, int size)
{
    uint32_t m = rmask(size), r;
    uint32_t cin = (c->f & F_CF) ? 1u : 0u;
    a &= m; b &= m;

    switch (op) {
        /* The logical ops clear CF and OF and leave AF alone - AF is architecturally
         * undefined for them and the translation leaves the byte untouched, so touching
         * it here would be a difference of its own (the per-function diff named it:
         * `af 01 != 00` after `AND AH,0xf8`). */
        case 1: r = a | b; c->f &= ~(F_CF | F_OF); break;
        case 4: r = a & b; c->f &= ~(F_CF | F_OF); break;
        case 6: r = a ^ b; c->f &= ~(F_CF | F_OF); break;
        /* ADC/SBB chain the carry as a *second* operation.  Folding it into the operand
         * (b2 = b + cf, then the flags of a + b2 / a - b2) is not the same thing: b + cf
         * can carry out of bit 3 or into the sign bit, and then AF/OF/CF come out wrong.
         * Measured against this machine's own SBB/ADC over every 16-bit operand pair and
         * both carries (33 554 432 cases) the folded form is wrong in 1 048 576 of them,
         * while the two-step form below is wrong in none - it is the decomposition the
         * emitted C uses (`add1 ^ add2`), so the two builds agree by construction. */
        case 0: case 2: {
            uint64_t full = (uint64_t)a + (uint64_t)b;
            uint32_t s1 = (uint32_t)full & m;
            int cf1 = full > (uint64_t)m;
            int of1 = ((a ^ s1) & (b ^ s1) & rsign(size)) != 0;
            int af1 = ((a ^ b ^ s1) & 0x10u) != 0;
            int cf2 = 0, of2 = 0, af2 = 0;
            r = s1;
            if (op == 2 && cin) {
                uint64_t f2 = (uint64_t)s1 + 1u;
                uint32_t s2 = (uint32_t)f2 & m;
                cf2 = f2 > (uint64_t)m;
                of2 = ((s1 ^ s2) & (1u ^ s2) & rsign(size)) != 0;
                af2 = ((s1 ^ 1u ^ s2) & 0x10u) != 0;
                r = s2;
            }
            c->f &= ~(F_CF | F_OF | F_AF);
            if (cf1 || cf2) c->f |= F_CF;
            if (of1 != of2) c->f |= F_OF;
            if (af1 != af2) c->f |= F_AF;
            break;
        }
        default: {
            uint32_t s1 = (a - b) & m;
            int cf1 = a < b;
            int of1 = ((a ^ b) & (a ^ s1) & rsign(size)) != 0;
            int af1 = ((a ^ b ^ s1) & 0x10u) != 0;
            int cf2 = 0, of2 = 0, af2 = 0;
            r = s1;
            if (op == 3 && cin) {
                uint32_t s2 = (s1 - 1u) & m;
                cf2 = s1 < 1u;
                of2 = ((s1 ^ 1u) & (s1 ^ s2) & rsign(size)) != 0;
                af2 = ((s1 ^ 1u ^ s2) & 0x10u) != 0;
                r = s2;
            }
            c->f &= ~(F_CF | F_OF | F_AF);
            if (cf1 || cf2) c->f |= F_CF;
            if (of1 != of2) c->f |= F_OF;
            if (af1 != af2) c->f |= F_AF;
            break;
        }
    }
    set_szp(c, r, size);
    return r & m;
}

/* ---- modrm -------------------------------------------------------------------- */
typedef struct { int mod, reg, rm, mem, seg; uint32_t off; } modrm;

static modrm dec_modrm(cpu *c)
{
    modrm m;
    uint8_t b = fetch8(c);
    m.mod = b >> 6;
    m.reg = (b >> 3) & 7;
    m.rm = b & 7;
    m.mem = m.mod != 3;
    m.seg = S_DS;
    m.off = 0;
    if (!m.mem) return m;

    if (c->as == 4) {
        int use_ss = 0;
        if (m.rm == 4) {                       /* SIB */
            uint8_t sib = fetch8(c);
            int scale = sib >> 6, idx = (sib >> 3) & 7, base = sib & 7;
            uint32_t off = 0;
            if (idx != 4) off += c->r[idx] << scale;
            if (base == 5 && m.mod == 0) off += fetch_n(c, 4);
            else {
                off += c->r[base];
                if (base == 4 || base == 5) use_ss = 1;
            }
            m.off = off;
        } else if (m.rm == 5 && m.mod == 0) {
            m.off = fetch_n(c, 4);             /* disp32, no base */
        } else {
            m.off = c->r[m.rm];
            if (m.rm == 4 || m.rm == 5) use_ss = 1;
        }
        if (m.mod == 1) m.off += (uint32_t)(int32_t)(int8_t)fetch8(c);
        else if (m.mod == 2) m.off += fetch_n(c, 4);
        if (use_ss) m.seg = S_SS;
    } else {
        uint32_t off;
        switch (m.rm) {
            case 0: off = (c->r[EBX] + c->r[ESI]) & 0xffffu; break;
            case 1: off = (c->r[EBX] + c->r[EDI]) & 0xffffu; break;
            case 2: off = (c->r[EBP] + c->r[ESI]) & 0xffffu; m.seg = S_SS; break;
            case 3: off = (c->r[EBP] + c->r[EDI]) & 0xffffu; m.seg = S_SS; break;
            case 4: off = c->r[ESI] & 0xffffu; break;
            case 5: off = c->r[EDI] & 0xffffu; break;
            case 6: if (m.mod == 0) { off = fetch_n(c, 2); m.seg = S_DS; }
                    else { off = c->r[EBP] & 0xffffu; m.seg = S_SS; }
                    break;
            default: off = c->r[EBX] & 0xffffu; break;
        }
        if (m.mod == 1) off = (off + (uint32_t)(int32_t)(int8_t)fetch8(c)) & 0xffffu;
        else if (m.mod == 2) off = (off + fetch_n(c, 2)) & 0xffffu;
        m.off = off;
    }
    if (c->seg >= 0 && m.seg == S_DS) m.seg = c->seg;
    return m;
}

static uint32_t rm_get(cpu *c, modrm m, int size)
{
    if (!m.mem) return get_reg(c, m.rm, size);
    return rd(c, m.seg, m.off, size);
}

static void rm_set(cpu *c, modrm m, int size, uint32_t v)
{
    if (!m.mem) { set_reg(c, m.rm, size, v); return; }
    wr(c, m.seg, m.off, size, v);
}

/* ---- stack -------------------------------------------------------------------- */
static void push(cpu *c, int size, uint32_t v)
{
    c->r[ESP] -= (uint32_t)size;
    if (c->as == 2) c->r[ESP] &= 0xffffu;
    wr(c, S_SS, c->r[ESP], size, v);
}

static uint32_t pop(cpu *c, int size)
{
    uint32_t v = rd(c, S_SS, c->r[ESP], size);
    c->r[ESP] += (uint32_t)size;
    if (c->as == 2) c->r[ESP] &= 0xffffu;
    return v;
}

/* ---- helpers ------------------------------------------------------------------ */
static int cond(cpu *c, int cc)
{
    int r;
    switch (cc >> 1) {
        case 0: r = (c->f & F_OF) != 0; break;
        case 1: r = (c->f & F_CF) != 0; break;
        case 2: r = (c->f & F_ZF) != 0; break;
        case 3: r = (c->f & (F_CF | F_ZF)) != 0; break;
        case 4: r = (c->f & F_SF) != 0; break;
        case 5: r = (c->f & F_PF) != 0; break;
        case 6: r = ((c->f & F_SF) != 0) != ((c->f & F_OF) != 0); break;
        default: r = (c->f & F_ZF) != 0 || ((c->f & F_SF) != 0) != ((c->f & F_OF) != 0); break;
    }
    return (cc & 1) ? !r : r;
}

static uint32_t shift_op(cpu *c, int kind, uint32_t v, uint32_t count, int size)
{
    uint32_t m = rmask(size), res = v & m;
    int bits = size * 8;
    count &= 0x1fu;
    if (!count) return res;

    switch (kind) {
        case 0:                                     /* rol */
            for (uint32_t i = 0; i < count; i++) {
                uint32_t hi = (res & rsign(size)) ? 1u : 0u;
                res = ((res << 1) | hi) & m;
            }
            c->f = (c->f & ~(F_CF | F_OF)) | ((res & 1u) ? F_CF : 0);
            break;
        case 1:                                     /* ror */
            for (uint32_t i = 0; i < count; i++) {
                uint32_t lo = res & 1u;
                res = ((res >> 1) | (lo ? rsign(size) : 0u)) & m;
            }
            c->f = (c->f & ~(F_CF | F_OF)) | ((res & rsign(size)) ? F_CF : 0);
            break;
        case 2:                                     /* rcl */
            for (uint32_t i = 0; i < count; i++) {
                uint32_t cf = (c->f & F_CF) ? 1u : 0u;
                uint32_t hi = (res & rsign(size)) ? 1u : 0u;
                res = ((res << 1) | cf) & m;
                c->f = (c->f & ~F_CF) | (hi ? F_CF : 0);
            }
            break;
        case 3:                                     /* rcr */
            for (uint32_t i = 0; i < count; i++) {
                uint32_t cf = (c->f & F_CF) ? rsign(size) : 0u;
                uint32_t lo = res & 1u;
                res = ((res >> 1) | cf) & m;
                c->f = (c->f & ~F_CF) | (lo ? F_CF : 0);
            }
            break;
        case 4:                                     /* shl */
            c->f &= ~(F_CF | F_OF);
            if (res & rsign(size)) c->f |= F_CF;
            res = (res << count) & m;
            if (count == 1 && ((res & rsign(size)) != 0) != ((c->f & F_CF) != 0)) c->f |= F_OF;
            set_szp(c, res, size);
            break;
        case 5:                                     /* shr */
            c->f &= ~(F_CF | F_OF);
            if (count <= (uint32_t)bits && ((res >> (count - 1)) & 1u)) c->f |= F_CF;
            if (count == 1 && (res & rsign(size))) c->f |= F_OF;
            res = (count >= (uint32_t)bits) ? 0 : ((res >> count) & m);
            set_szp(c, res, size);
            break;
        default:                                    /* sar */
            c->f &= ~(F_CF | F_OF);
            if (count <= (uint32_t)bits) {
                uint32_t shifted = (size == 4) ? (uint32_t)((int32_t)res >> (count - 1))
                                               : (uint32_t)((int32_t)(int16_t)res >> (count - 1));
                if (shifted & 1u) c->f |= F_CF;
            }
            if (size == 4) res = (uint32_t)((int32_t)res >> count);
            else res = (uint32_t)((int32_t)(int16_t)res >> count) & m;
            set_szp(c, res, size);
            break;
    }
    return res;
}

static void do_string(cpu *c, uint8_t op, int src_seg)
{
    int size = (op & 1) ? c->os : 1;
    int32_t delta = (c->f & F_DF) ? -size : size;
    unsigned cnt = (c->as == 2) ? (c->r[ECX] & 0xffffu) : c->r[ECX];
    unsigned start_cnt;

    if (!c->rep) cnt = 1;
    start_cnt = cnt;
    while (cnt) {
        switch (op) {
            case 0xa4: case 0xa5: {
                uint32_t v = rd(c, src_seg, c->r[ESI], size);
                wr(c, S_ES, c->r[EDI], size, v);
                c->r[ESI] += (uint32_t)delta;
                c->r[EDI] += (uint32_t)delta;
                break;
            }
            case 0xa6: case 0xa7: {
                uint32_t a = rd(c, src_seg, c->r[ESI], size);
                uint32_t b = rd(c, S_ES, c->r[EDI], size);
                alu(c, 7, a, b, size);
                c->r[ESI] += (uint32_t)delta;
                c->r[EDI] += (uint32_t)delta;
                break;
            }
            case 0xaa: case 0xab:
                wr(c, S_ES, c->r[EDI], size, get_reg(c, EAX, size));
                c->r[EDI] += (uint32_t)delta;
                break;
            case 0xac: case 0xad:
                set_reg(c, EAX, size, rd(c, src_seg, c->r[ESI], size));
                c->r[ESI] += (uint32_t)delta;
                break;
            default:
                alu(c, 7, get_reg(c, EAX, size), rd(c, S_ES, c->r[EDI], size), size);
                c->r[EDI] += (uint32_t)delta;
                break;
        }
        if (c->as == 2) { c->r[ESI] &= 0xffffu; c->r[EDI] &= 0xffffu; }
        cnt--;
        if (c->rep && (op == 0xa6 || op == 0xa7 || op == 0xae || op == 0xaf)) {
            int zf = (c->f & F_ZF) != 0;
            if (c->rep == 3 && !zf) break;
            if (c->rep == 2 && zf) break;
        }
        if (!c->rep) break;
    }
    if (c->rep) {
        if (c->as == 2) c->r[ECX] = (c->r[ECX] & 0xffff0000u) | (cnt & 0xffffu);
        else c->r[ECX] = cnt;
        /* One instruction on the CPU, so the translation charges its hardware time once,
         * after the loop, for the elements it actually consumed (host_rep_charge).  The
         * interpreter has to spend the same guest time - but only in the program's own
         * code: a loaded driver module has no poll sites in the translation's world, and
         * charging there would advance the clock (and deliver interrupts) inside a nested
         * run whose registers are not the machine's. */
        if (c->program && start_cnt > cnt) {
            /* the charge delivers interrupts: the machine has to see this CPU */
            if (env_flag(&g_trace_rep_on, "SLIP_TRACE_REP"))
                fprintf(stderr, "repc: op=%02x start=%u remaining=%u edi=%08x es=%04x al=%02x"
                        " esi=%08x ds=%04x (ds base %08x)\n",
                        op, start_cnt, cnt, c->r[EDI], c->s[S_ES], c->r[EAX] & 0xffu,
                        c->r[ESI], c->s[S_DS], sbase(c, S_DS));
            cpu_store(c);
            host_rep_charge(start_cnt - cnt, (unsigned)size);
            cpu_reload(c);
        }
    }
}

/* A DOS/BIOS service runs on the register file the translation uses: sync, call the
 * service (the runtime's dos_int, so the INT counts and termination behave exactly as
 * in the translation), take the results back.  The module's CS/SS/DS do not move. */
static void do_int(cpu *c, uint8_t vector)
{
    uint16_t cs = c->s[S_CS], ss = c->s[S_SS], ds = c->s[S_DS];
    cpu_store(c);
    R16(0x102) = cs; R16(0x104) = ss; R16(0x106) = ds;
    dos_int(vector);
    cpu_reload(c);
    c->s[S_CS] = cs; c->s[S_SS] = ss; c->s[S_DS] = ds;
}

/* ---- helpers the additions need ------------------------------------------------ */
static uint32_t compose_flags(const cpu *c)
{
    uint32_t v = 0;
    if (c->f & F_CF) v |= 0x0001u;
    if (c->f & F_PF) v |= 0x0004u;
    if (c->f & F_AF) v |= 0x0010u;
    if (c->f & F_ZF) v |= 0x0040u;
    if (c->f & F_SF) v |= 0x0080u;
    if (c->f & F_TF) v |= 0x0100u;
    if (c->f & F_IF) v |= 0x0200u;
    if (c->f & F_DF) v |= 0x0400u;
    if (c->f & F_OF) v |= 0x0800u;
    if (c->f & F_NT) v |= 0x4000u;
    if (c->f & F_0X211) v |= 0x40000u;
    if (c->f & F_0X212) v |= 0x80000u;
    if (c->f & F_0X213) v |= 0x100000u;
    if (c->f & F_0X214) v |= 0x200000u;
    return v;
}

/* SHLD/SHRD: a double-width shift through the carry, flags exactly as the CPU sets them
 * (ZF/SF/PF from the result, CF the last bit out).
 *
 * OF: the ISA defines it for a count of 1 only (msb(dst) ^ msb(result)); for any other
 * count it is undefined, and real CPUs do not agree on what they leave there (measured:
 * this machine computes a value for some operand pairs, which is a fact about its
 * microcode, not about the 386 the program ran on).  What the two builds may not do is
 * disagree, so OF is pinned to the expression Ghidra's SLEIGH lifts and the emitted C
 * therefore computes: the xor for every count but 1, and zero for a count of 1.  That
 * inversion of the architecturally *defined* case is a p-code defect, not ours to fix
 * from the interpreter, and the program never shifts by one (its 529 SHLD/SHRD opcodes
 * all carry immediates 2..0x1e), so no defined flag value is affected. */
static uint32_t double_shift(cpu *c, int left, uint32_t dst, uint32_t src, uint32_t count, int size)
{
    int bits = size * 8;
    uint32_t m = rmask(size), res;
    dst &= m; src &= m;
    count &= (uint32_t)(bits - 1);
    if (!count) return dst;
    if (left) {
        res = (uint32_t)(((uint64_t)dst << count) | ((uint64_t)src >> (bits - count))) & m;
        c->f &= ~(F_CF | F_OF);
        if (dst & (1u << (bits - count))) c->f |= F_CF;
        if (count != 1 && ((res >> (bits - 1)) & 1u) != ((dst >> (bits - 1)) & 1u)) c->f |= F_OF;
    } else {
        res = (uint32_t)(((uint64_t)src << (bits - count)) | ((uint64_t)dst >> count)) & m;
        c->f &= ~(F_CF | F_OF);
        if ((dst >> (count - 1)) & 1u) c->f |= F_CF;
        if (count != 1 && ((res >> (bits - 1)) & 1u) != ((dst >> (bits - 1)) & 1u)) c->f |= F_OF;
    }
    set_szp(c, res, size);
    return res;
}

/* ---- x87 --------------------------------------------------------------------- *
 * ST0..ST7 live in g_st[] with ST0 at g_st[0]: Ghidra expands the stack rotation into
 * copies, so a push shifts the array and a pop shifts it back, and the arithmetic goes
 * through the same fpu_* helpers and the same fpu_t the translation uses.  A different
 * width here would show up as a difference in the last bits of the square root and read
 * as a translation bug, which is why the two implementations share these helpers.
 *
 * The status word's condition codes are the four bytes R8(0x1090..0x1093) = C0..C3,
 * which are part of the hashed register file. */
static void fpu_push(fpu_t v)
{
    for (int i = 7; i > 0; i--) g_st[i] = g_st[i - 1];
    g_st[0] = v;
}

static fpu_t fpu_pop(void)
{
    fpu_t v = g_st[0];
    for (int i = 0; i < 7; i++) g_st[i] = g_st[i + 1];
    return v;
}

static void fpu_set_cc(int c3, int c2, int c1, int c0)
{
    R8(0x1090) = c0 ? 1 : 0;
    R8(0x1091) = c1 ? 1 : 0;
    R8(0x1092) = c2 ? 1 : 0;
    R8(0x1093) = c3 ? 1 : 0;
}

/* FCOM/FCOMP: ZF/PF/CF into C3/C2/C0, C1 = 0; unordered sets all three */
static void fpu_compare(fpu_t a, fpu_t b)
{
    if (fpu_isnan(a) || fpu_isnan(b)) fpu_set_cc(1, 1, 0, 1);
    else if (a > b) fpu_set_cc(0, 0, 0, 0);
    else if (a < b) fpu_set_cc(0, 0, 0, 1);
    else fpu_set_cc(1, 0, 0, 0);
}

/* The x87 instruction at a linear address.  Returns 1, or 0 after reporting an opcode
 * this interpreter does not implement (never a silent misbehaviour). */
static int x87(cpu *c, uint8_t op, uint32_t linear)
{
    modrm m;
    int reg;

    R32(0x10ac) = linear;               /* Ghidra's x87 instruction pointer */
    m = dec_modrm(c);
    reg = m.reg;

    switch (op) {
        case 0xd8:                      /* fadd/fmul/fcom/fcomp/fsub/fsubr/fdiv/fdivr m32fp */
            if (m.mem) {
                fpu_t b = fpu_from_f32(rd(c, m.seg, m.off, 4));
                switch (reg) {
                    case 0: g_st[0] = (fpu_t)(g_st[0] + b); break;
                    case 1: g_st[0] = (fpu_t)(g_st[0] * b); break;
                    case 2: fpu_compare(g_st[0], b); break;
                    case 3: fpu_compare(g_st[0], b); (void)fpu_pop(); break;
                    case 4: g_st[0] = (fpu_t)(g_st[0] - b); break;
                    case 5: g_st[0] = (fpu_t)(b - g_st[0]); break;
                    case 6: g_st[0] = (fpu_t)(g_st[0] / b); break;
                    default: g_st[0] = (fpu_t)(b / g_st[0]); break;
                }
                return 1;
            }
            {   fpu_t b = g_st[m.rm];
                switch (reg) {
                    case 0: g_st[0] = (fpu_t)(g_st[0] + b); break;
                    case 1: g_st[0] = (fpu_t)(g_st[0] * b); break;
                    case 2: fpu_compare(g_st[0], b); break;
                    case 3: fpu_compare(g_st[0], b); (void)fpu_pop(); break;
                    case 4: g_st[0] = (fpu_t)(g_st[0] - b); break;
                    case 5: g_st[0] = (fpu_t)(b - g_st[0]); break;
                    case 6: g_st[0] = (fpu_t)(g_st[0] / b); break;
                    default: g_st[0] = (fpu_t)(b / g_st[0]); break;
                }
            }
            return 1;
        case 0xd9:
            if (!m.mem) {
                unsigned b = 0xc0u | ((unsigned)reg << 3) | (unsigned)m.rm;
                if (b >= 0xd8u && b <= 0xdfu) {        /* fstp st(i) */
                    g_st[m.rm] = g_st[0];
                    (void)fpu_pop();
                    return 1;
                }
                if (b >= 0xd0u && b <= 0xd7u) return 1;            /* fnop */
                if (b >= 0xc8u && b <= 0xcfu) {                    /* fxch st(i) */
                    fpu_t t = g_st[0];
                    g_st[0] = g_st[m.rm];
                    g_st[m.rm] = t;
                    return 1;
                }
                if (b >= 0xc0u && b <= 0xc7u) { fpu_push(g_st[m.rm]); return 1; }  /* fld st(i) */
                switch (b) {
                    case 0xe0: g_st[0] = (fpu_t)(-g_st[0]); return 1;      /* fchs */
                    case 0xe1: g_st[0] = fpu_abs(g_st[0]); return 1;       /* fabs */
                    case 0xe3:                                             /* fninit */
                        R16(0x10a0) = 0x037fu;
                        R16(0x10a2) = 0;
                        R16(0x10a4) = 0xffffu;
                        R16(0x10a6) = 0;
                        R32(0x10a8) = 0;
                        R32(0x10ac) = 0;
                        fpu_set_cc(0, 0, 0, 0);
                        return 1;
                    case 0xe4: fpu_compare(g_st[0], (fpu_t)0.0); return 1; /* ftst */
                    case 0xe8: fpu_push((fpu_t)1.0); return 1;             /* fld1 */
                    case 0xe9: fpu_push((fpu_t)3.32192809488736234787); return 1; /* fldl2t */
                    case 0xea: fpu_push((fpu_t)1.44269504088896340736); return 1; /* fldl2e */
                    case 0xeb: fpu_push((fpu_t)3.14159265358979323846); return 1; /* fldpi */
                    case 0xec: fpu_push((fpu_t)0.30102999566398119521); return 1; /* fldlg2 */
                    case 0xed: fpu_push((fpu_t)0.69314718055994530942); return 1; /* fldln2 */
                    case 0xee: fpu_push((fpu_t)0.0); return 1;             /* fldz */
                    case 0xf6: (void)fpu_pop(); return 1;                  /* fdecstp */
                    case 0xf7: fpu_push(g_st[0]); (void)fpu_pop(); return 1; /* fincstp */
                    case 0xfa: g_st[0] = fpu_sqrt(g_st[0]); return 1;      /* fsqrt */
                    case 0xfc: g_st[0] = fpu_round(g_st[0]); return 1;     /* frndint */
                    case 0xfd: g_st[0] = fpu_scale(g_st[0], g_st[1]); return 1; /* fscale */
                    /* the transcendentals: Watcom's floating-point library is built out of
                     * FYL2X (its log), F2XM1/FPATAN (exp and the inverse functions) and
                     * FSIN/FCOS/FPTAN, so a program that logs a number needs the first one
                     * before it can print anything. */
                    case 0xf0: g_st[0] = fpu_exp2m1(g_st[0]); return 1;    /* f2xm1 */
                    case 0xf1:                                             /* fyl2x */
                        g_st[1] = (fpu_t)(g_st[1] * fpu_log2(g_st[0]));
                        (void)fpu_pop();
                        return 1;
                    case 0xf2:                                             /* fptan: st0 = tan, push 1 */
                        g_st[0] = fpu_tan(g_st[0]);
                        fpu_push((fpu_t)1.0);
                        return 1;
                    case 0xf3:                                             /* fpatan */
                        g_st[1] = fpu_atan2(g_st[1], g_st[0]);
                        (void)fpu_pop();
                        return 1;
                    case 0xf8:                                             /* fprem */
                    case 0xf5: {                                           /* fprem1 */
                        fpu_t q = fpu_fmod(g_st[0], g_st[1]);
                        g_st[0] = q;
                        fpu_set_cc(0, 0, (q < 0) ? 1 : 0, 0);
                        return 1;
                    }
                    case 0xf9:                                             /* fyl2xp1 */
                        g_st[1] = (fpu_t)(g_st[1] * fpu_log2((fpu_t)(g_st[0] + 1.0)));
                        (void)fpu_pop();
                        return 1;
                    case 0xfe: g_st[0] = fpu_sin(g_st[0]); return 1;       /* fsin */
                    case 0xff: g_st[0] = fpu_cos(g_st[0]); return 1;       /* fcos */
                    case 0xfb: {                                           /* fsincos: push sin, cos */
                        fpu_t s = fpu_sin(g_st[0]), c = fpu_cos(g_st[0]);
                        g_st[0] = s;
                        fpu_push(c);
                        return 1;
                    }
                    default: break;
                }
                cpu_stop(c, "x87 d9 register form"); return 0;
            }
            switch (reg) {
                case 0: fpu_push(fpu_from_f32(rd(c, m.seg, m.off, 4))); return 1;   /* fld m32fp */
                case 2: { fpu_t v = g_st[0]; wr(c, m.seg, m.off, 4, f32_bits((float)v)); return 1; }
                case 3: { fpu_t v = fpu_pop(); wr(c, m.seg, m.off, 4, f32_bits((float)v)); return 1; }
                case 5: R16(0x10a0) = MEM16(sbase(c, m.seg) + m.off); return 1;   /* fldcw */
                case 7: MEMW16(sbase(c, m.seg) + m.off, R16(0x10a0)); return 1;   /* fstcw */
                default: break;
            }
            cpu_stop(c, "x87 d9 memory form"); return 0;
        case 0xda:                      /* fiadd/fimul/ficom/ficomp/fisub/fisubr/fidiv/fidivr m32int */
            if (!m.mem) {               /* fcmovb..fcmovnbe, fucompp: unused */
                cpu_stop(c, "x87 da register form"); return 0;
            }
            {
                fpu_t b = fpu_from_i32((int32_t)rd(c, m.seg, m.off, 4));
                switch (reg) {
                    case 0: g_st[0] = (fpu_t)(g_st[0] + b); break;
                    case 1: g_st[0] = (fpu_t)(g_st[0] * b); break;
                    case 2: fpu_compare(g_st[0], b); break;
                    case 3: fpu_compare(g_st[0], b); (void)fpu_pop(); break;
                    case 4: g_st[0] = (fpu_t)(g_st[0] - b); break;
                    case 5: g_st[0] = (fpu_t)(b - g_st[0]); break;
                    case 6: g_st[0] = (fpu_t)(g_st[0] / b); break;
                    default: g_st[0] = (fpu_t)(b / g_st[0]); break;
                }
            }
            return 1;
        case 0xdb:
            if (m.mem) {
                switch (reg) {
                    case 0: fpu_push(fpu_from_i32((int32_t)rd(c, m.seg, m.off, 4))); return 1;  /* fild m32int */
                    case 2: { fpu_t v = g_st[0]; wr(c, m.seg, m.off, 4, (uint32_t)fpu_to_i32(fpu_round(v))); return 1; }
                    case 3: { fpu_t v = fpu_pop(); wr(c, m.seg, m.off, 4, (uint32_t)fpu_to_i32(fpu_round(v))); return 1; }
                    case 5: fpu_push(fpu_load80(sbase(c, m.seg) + m.off)); return 1;   /* fld m80fp */
                    case 7: { fpu_t v = fpu_pop(); fpu_store80(v, sbase(c, m.seg) + m.off); return 1; }
                    default: break;
                }
            }
            if (reg == 4 && m.rm == 3) {           /* fnclex: clears the exception bits */
                R16(0x10a2) = (uint16_t)(R16(0x10a2) & 0x7f00u);
                return 1;
            }
            cpu_stop(c, "x87 db form"); return 0;
        case 0xdc:                      /* fadd..fdivr m64fp */
            if (!m.mem) {
                /* fadd/fmul/fcom/fcomp/fsub/fsubr/fdiv/fdivr st(i),st0 - the pop forms */
                cpu_stop(c, "x87 dc register form"); return 0;
            }
            {
                fpu_t b = fpu_from_f64(rd(c, m.seg, m.off, 4) | ((uint64_t)rd(c, m.seg, m.off + 4, 4) << 32));
                switch (reg) {
                    case 0: g_st[0] = (fpu_t)(g_st[0] + b); break;
                    case 1: g_st[0] = (fpu_t)(g_st[0] * b); break;
                    case 2: fpu_compare(g_st[0], b); break;
                    case 3: fpu_compare(g_st[0], b); (void)fpu_pop(); break;
                    case 4: g_st[0] = (fpu_t)(g_st[0] - b); break;
                    case 5: g_st[0] = (fpu_t)(b - g_st[0]); break;
                    case 6: g_st[0] = (fpu_t)(g_st[0] / b); break;
                    default: g_st[0] = (fpu_t)(b / g_st[0]); break;
                }
            }
            return 1;
        case 0xdd:
            if (m.mem) {
                switch (reg) {
                    case 0: {                                        /* fld m64fp */
                        uint64_t bits = rd(c, m.seg, m.off, 4) | ((uint64_t)rd(c, m.seg, m.off + 4, 4) << 32);
                        fpu_push(fpu_from_f64(bits));
                        return 1;
                    }
                    case 2: {                                        /* fst m64fp */
                        fpu_t v = g_st[0];
                        uint64_t bits = f64_bits((double)v);
                        wr(c, m.seg, m.off, 4, (uint32_t)bits);
                        wr(c, m.seg, m.off + 4, 4, (uint32_t)(bits >> 32));
                        return 1;
                    }
                    case 3: {                                        /* fstp m64fp */
                        fpu_t v = fpu_pop();
                        uint64_t bits = f64_bits((double)v);
                        wr(c, m.seg, m.off, 4, (uint32_t)bits);
                        wr(c, m.seg, m.off + 4, 4, (uint32_t)(bits >> 32));
                        return 1;
                    }
                    case 6: {                                        /* fnsave m */
                        uint32_t base = sbase(c, m.seg) + m.off;
                        MEMW16(base + 0, R16(0x10a0));
                        MEMW16(base + 4, R16(0x10a4));
                        for (int i = 0; i < 8; i++) fpu_store80(g_st[i], base + 28 + (uint32_t)i * 10);
                        R16(0x10a2) = 0;
                        R16(0x10a4) = 0xffff;
                        return 1;
                    }
                    case 7:                                          /* fnstsw m16 */
                        MEMW16(sbase(c, m.seg) + m.off, R16(0x10a2));
                        return 1;
                    default: break;
                }
            } else {
                if (reg == 0) { fpu_push(g_st[m.rm]); return 1; }    /* fld st(i) */
                if (reg == 2) { g_st[m.rm] = g_st[0]; return 1; }    /* fst st(i) */
                if (reg == 3) { g_st[m.rm] = fpu_pop(); return 1; }  /* fstp st(i) */
                if (reg == 4) {                                      /* fucom st(i) */
                    fpu_compare(g_st[0], g_st[m.rm]); return 1;
                }
                if (reg == 5) {                                      /* fucomp st(i) */
                    fpu_compare(g_st[0], g_st[m.rm]); (void)fpu_pop(); return 1;
                }
            }
            cpu_stop(c, "x87 dd form"); return 0;
        case 0xde:
            if (m.mem) {                    /* fiadd..fidivr m16int */
                fpu_t b = fpu_from_i32((int32_t)(int16_t)rd(c, m.seg, m.off, 2));
                switch (reg) {
                    case 0: g_st[0] = (fpu_t)(g_st[0] + b); break;
                    case 1: g_st[0] = (fpu_t)(g_st[0] * b); break;
                    case 2: fpu_compare(g_st[0], b); break;
                    case 3: fpu_compare(g_st[0], b); (void)fpu_pop(); break;
                    case 4: g_st[0] = (fpu_t)(g_st[0] - b); break;
                    case 5: g_st[0] = (fpu_t)(b - g_st[0]); break;
                    case 6: g_st[0] = (fpu_t)(g_st[0] / b); break;
                    default: g_st[0] = (fpu_t)(b / g_st[0]); break;
                }
                return 1;
            }
            if (reg == 3 && m.rm == 1) { fpu_compare(g_st[0], g_st[1]); (void)fpu_pop(); (void)fpu_pop(); return 1; } /* fcompp */
            if (reg == 0 && m.rm != 0) { g_st[m.rm] = (fpu_t)(g_st[m.rm] + g_st[0]); (void)fpu_pop(); return 1; } /* faddp */
            if (reg == 4 && m.rm != 0) { g_st[m.rm] = (fpu_t)(g_st[m.rm] - g_st[0]); (void)fpu_pop(); return 1; } /* fsubp */
            if (reg == 6 && m.rm != 0) { g_st[m.rm] = (fpu_t)(g_st[m.rm] / g_st[0]); (void)fpu_pop(); return 1; } /* fdivp */
            cpu_stop(c, "x87 de form"); return 0;
        case 0xdf:
            if (m.mem) {
                switch (reg) {
                    case 0: fpu_push(fpu_from_i32((int32_t)(int16_t)rd(c, m.seg, m.off, 2))); return 1;  /* fild m16int */
                    case 3: {                                        /* fistp m16int */
                        fpu_t v = fpu_pop();
                        wr(c, m.seg, m.off, 2, (uint32_t)fpu_to_i32(fpu_round(v)));
                        return 1;
                    }
                    case 5: {                                        /* fild m64int */
                        uint64_t bits = rd(c, m.seg, m.off, 4) | ((uint64_t)rd(c, m.seg, m.off + 4, 4) << 32);
                        fpu_push(fpu_from_i64((int64_t)bits));
                        return 1;
                    }
                    case 7: {                                        /* fistp m64int */
                        fpu_t v = fpu_pop();
                        uint64_t bits = (uint64_t)fpu_to_i64(fpu_round(v));
                        wr(c, m.seg, m.off, 4, (uint32_t)bits);
                        wr(c, m.seg, m.off + 4, 4, (uint32_t)(bits >> 32));
                        return 1;
                    }
                    case 6: MEMW16(sbase(c, m.seg) + m.off, R16(0x10a2)); return 1;  /* fnstsw m16 */
                    default: break;
                }
            } else if (reg == 4 && m.rm == 0) {                            /* fnstsw ax */
                R16(0x000) = R16(0x10a2);
                return 1;
            }
            cpu_stop(c, "x87 df form"); return 0;
        default:
            break;
    }
    cpu_stop(c, "x87 opcode");
    return 0;
}

/* A far call into a loaded module: a driver body the program read out of HMIDRV.386 has
 * a descriptor with a base of its own, so it is not translated code - it runs in this
 * interpreter from its own selector, exactly as the emitted CALLF path runs it through
 * call_far().  The caller's frame is already on the guest stack and the module's RETF
 * pops it; this returns with `c` at the instruction after the CALLF.
 *
 * No DS-relative pointer conversion here: call_far() adds the module's base to the
 * record pointer the module returns because the *translation* addresses memory
 * absolutely (seg_base() is only consulted for FS/GS there).  This interpreter resolves
 * DS through the descriptor itself, so the same pointer is already a segment offset -
 * adding the base here too would double it (measured: the record copy at 0x64e42 read
 * 0x10000E0 instead of 0x8000E0). */
static void module_call(cpu *c, uint32_t off, uint16_t sel, uint32_t resume, uint32_t base)
{
    uint32_t ret_eip = c->eip;
    uint16_t ret_cs = c->s[S_CS];
    (void)resume;
    (void)base;
    cpu_store(c);
    if (!i386_call_far(off, sel)) {
        fprintf(stderr, "guest: the loaded module stopped without returning\n");
        exit(10);
    }
    cpu_reload(c);
    c->eip = ret_eip;
    c->s[S_CS] = ret_cs;
}

/* ---- one instruction ---------------------------------------------------------- */
static int step(cpu *c)
{
    uint32_t start_eip = c->eip;
    uint32_t start_lin = sbase(c, S_CS) + start_eip;
    int os_pref = 0, as_pref = 0;
    uint8_t op;

    g_steps++;
    c->os = 4;
    c->as = 4;
    c->rep = 0;
    c->seg = -1;
    c->tr = TR_NONE;

    for (;;) {
        op = fetch8(c);
        if (op == 0x66) { os_pref = 1; continue; }
        if (op == 0x67) { as_pref = 1; continue; }
        if (op == 0xf2) { c->rep = 2; continue; }
        if (op == 0xf3) { c->rep = 3; continue; }
        if (op == 0xf0) continue;
        if (op == 0x26) { c->seg = S_ES; continue; }
        if (op == 0x2e) { c->seg = S_CS; continue; }
        if (op == 0x36) { c->seg = S_SS; continue; }
        if (op == 0x3e) { c->seg = S_DS; continue; }
        if (op == 0x64) { c->seg = S_FS; continue; }
        if (op == 0x65) { c->seg = S_GS; continue; }
        break;                          /* EIP now points past the opcode */
    }
    c->os = os_pref ? (c->def_os == 2 ? 4 : 2) : c->def_os;
    c->as = as_pref ? (c->def_as == 2 ? 4 : 2) : c->def_as;

    g_ring[g_ring_n % CPU_RING].cs = c->s[S_CS];
    g_ring[g_ring_n % CPU_RING].eip = start_eip;
    for (int i = 0; i < 4; i++) {
        uint32_t a = sbase(c, S_CS) + start_eip + (uint32_t)i;
        g_ring[g_ring_n % CPU_RING].b[i] = a < GUEST_RAM_SIZE ? g_mem[a] : 0;
    }
    g_ring_n++;
    guest_pc(sbase(c, S_CS) + start_eip);
    int traced = g_trace_at ? (start_eip >= g_trace_lo && start_eip <= g_trace_hi)
                            : (g_trace > 0);
    if (traced) {
        unsigned k = (g_ring_n - 1) % CPU_RING;
        if (g_trace > 0) g_trace--;
        if (env_flag(&g_trace_seg_on, "SLIP_TRACE_SEG"))
            fprintf(stderr, "seg: cs=%04x base=%08x ds=%04x dsbase=%08x real=%d lin=%08x bytes=%02x %02x %02x %02x\n",
                    (unsigned)c->s[S_CS], sbase(c, S_CS), (unsigned)c->s[S_DS],
                    sbase(c, S_DS), c->real_mode, sbase(c, S_CS) + start_eip,
                    g_mem[sbase(c, S_CS) + start_eip], g_mem[sbase(c, S_CS) + start_eip + 1],
                    g_mem[sbase(c, S_CS) + start_eip + 2], g_mem[sbase(c, S_CS) + start_eip + 3]);
        fprintf(stderr, "cpu: %04x:%08x  %02x %02x %02x %02x  os=%d as=%d\n", c->s[S_CS],
                (unsigned)start_eip, g_ring[k].b[0], g_ring[k].b[1], g_ring[k].b[2],
                g_ring[k].b[3], c->os, c->as);
        if (g_trace_regs)
            fprintf(stderr, "     eax=%08x ebx=%08x ecx=%08x edx=%08x esi=%08x edi=%08x"
                    " ebp=%08x esp=%08x cf=%d zf=%d sf=%d of=%d\n", c->r[EAX], c->r[EBX],
                    c->r[ECX], c->r[EDX], c->r[ESI], c->r[EDI], c->r[EBP], c->r[ESP],
                    (c->f & F_CF) ? 1 : 0, (c->f & F_ZF) ? 1 : 0, (c->f & F_SF) ? 1 : 0,
                    (c->f & F_OF) ? 1 : 0);
    }

    switch (op) {
        /* ---- x87 ----------------------------------------------------------------- */
        case 0xd8: case 0xd9: case 0xda: case 0xdb:
        case 0xdc: case 0xdd: case 0xde: case 0xdf:
            return x87(c, op, start_lin);
        /* ---- bound / arpl / bcd / salc -------------------------------------------- */
        case 0x62: {            /* bound r32, r/m32 pair (the pair is (lower, upper)) */
            int size = c->os;
            modrm m = dec_modrm(c);
            uint32_t v = get_reg(c, m.reg, size);
            uint32_t lo = rd(c, m.seg, m.off, size);
            uint32_t hi = rd(c, m.seg, m.off + (uint32_t)size, size);
            int bad = (size == 2)
                ? ((int32_t)(int16_t)v < (int32_t)(int16_t)lo
                   || (int32_t)(int16_t)v > (int32_t)(int16_t)hi)
                : ((int32_t)v < (int32_t)lo || (int32_t)v > (int32_t)hi);
            if (bad) do_int(c, 5);              /* #BR: INT 5, as the CPU raises it */
            return 1;
        }
        case 0x63: {            /* arpl r/m16, r16 */
            modrm m = dec_modrm(c);
            uint32_t dst = rm_get(c, m, 2);
            uint32_t src = get_reg(c, m.reg, 2);
            if ((dst & 3u) < (src & 3u)) {
                rm_set(c, m, 2, (dst & ~3u) | (src & 3u));
                c->f |= F_ZF;
            } else {
                c->f &= ~F_ZF;
            }
            return 1;
        }
        case 0x27: {            /* daa */
            uint32_t al = c->r[EAX] & 0xffu, old = al;
            uint32_t oldcf = (c->f & F_CF) ? 1u : 0u;
            uint32_t t, c2;
            c->f &= ~F_CF;
            t = ((al & 0x0fu) > 9u || (c->f & F_AF)) ? 1u : 0u;
            al = (al + 6u * t) & 0xffu;
            if (t) c->f |= F_AF; else c->f &= ~F_AF;
            c2 = (old > 0x99u || oldcf) ? 1u : 0u;
            al = (al + 0x60u * c2) & 0xffu;
            if (c2) c->f |= F_CF;
            set_reg(c, EAX, 1, al);
            set_szp(c, al, 1);
            return 1;
        }
        case 0x2f: {            /* das */
            uint32_t al = c->r[EAX] & 0xffu, old = al;
            uint32_t oldcf = (c->f & F_CF) ? 1u : 0u;
            uint32_t t, c2;
            c->f &= ~F_CF;
            t = ((al & 0x0fu) > 9u || (c->f & F_AF)) ? 1u : 0u;
            if (oldcf || al < 6u) c->f |= F_CF;
            al = (al - 6u * t) & 0xffu;
            if (t) c->f |= F_AF; else c->f &= ~F_AF;
            c2 = (old > 0x99u || oldcf) ? 1u : 0u;
            al = (al - 0x60u * c2) & 0xffu;
            if (c2) c->f |= F_CF; else c->f &= ~F_CF;
            set_reg(c, EAX, 1, al);
            set_szp(c, al, 1);
            return 1;
        }
        case 0x37: {            /* aaa */
            uint32_t al = c->r[EAX] & 0xffu;
            uint32_t t = ((al & 0x0fu) > 9u || (c->f & F_AF)) ? 1u : 0u;
            set_reg(c, EAX, 1, ((al & 0x0fu) + 6u * t) & 0x0fu);
            set_r8(c, 4, (((c->r[EAX] >> 8) & 0xffu) + t) & 0xffu);
            c->f = (c->f & ~(F_CF | F_AF)) | (t ? (F_CF | F_AF) : 0);
            return 1;
        }
        case 0x3f: {            /* aas */
            uint32_t al = c->r[EAX] & 0xffu;
            uint32_t t = ((al & 0x0fu) > 9u || (c->f & F_AF)) ? 1u : 0u;
            set_reg(c, EAX, 1, ((al & 0x0fu) - 6u * t) & 0x0fu);
            set_r8(c, 4, (((c->r[EAX] >> 8) & 0xffu) - t) & 0xffu);
            c->f = (c->f & ~(F_CF | F_AF)) | (t ? (F_CF | F_AF) : 0);
            return 1;
        }
        case 0xd6:              /* salc: AL = CF ? 0xff : 0 */
            set_reg(c, EAX, 1, (c->f & F_CF) ? 0xffu : 0x00u);
            return 1;
        /* ---- ALU, both directions ------------------------------------------- */
        case 0x00: case 0x01: case 0x02: case 0x03:
        case 0x08: case 0x09: case 0x0a: case 0x0b:
        case 0x10: case 0x11: case 0x12: case 0x13:
        case 0x18: case 0x19: case 0x1a: case 0x1b:
        case 0x20: case 0x21: case 0x22: case 0x23:
        case 0x28: case 0x29: case 0x2a: case 0x2b:
        case 0x30: case 0x31: case 0x32: case 0x33:
        case 0x38: case 0x39: case 0x3a: case 0x3b: {
            int kind = op >> 3;
            int size = (op & 1) ? c->os : 1;
            modrm m = dec_modrm(c);
            int r = m.reg;              /* the register is always the modrm reg field: the
                                         * opcode's low bits say only the direction/size */
            if (op & 2) {                       /* r, r/m */
                uint32_t res = alu(c, kind, get_reg(c, r, size), rm_get(c, m, size), size);
                if (kind != 7) set_reg(c, r, size, res);
            } else {                            /* r/m, r */
                uint32_t res = alu(c, kind, rm_get(c, m, size), get_reg(c, r, size), size);
                if (kind != 7) rm_set(c, m, size, res);
            }
            return 1;
        }
        case 0x04: case 0x05: case 0x0c: case 0x0d: case 0x14: case 0x15:
        case 0x1c: case 0x1d: case 0x24: case 0x25: case 0x2c: case 0x2d:
        case 0x34: case 0x35: case 0x3c: case 0x3d: {
            int kind = op >> 3;
            int size = (op & 1) ? c->os : 1;
            uint32_t res = alu(c, kind, get_reg(c, EAX, size), fetch_n(c, size), size);
            if (kind != 7) set_reg(c, EAX, size, res);
            return 1;
        }
        /* ---- segment push/pop ---------------------------------------------- */
        case 0x06: push(c, c->os, c->s[S_ES]); return 1;
        case 0x0e: push(c, c->os, c->s[S_CS]); return 1;
        case 0x16: push(c, c->os, c->s[S_SS]); return 1;
        case 0x1e: push(c, c->os, c->s[S_DS]); return 1;
        case 0x07: c->s[S_ES] = (uint16_t)pop(c, c->os); return 1;
        case 0x17: c->s[S_SS] = (uint16_t)pop(c, c->os); return 1;
        case 0x1f: c->s[S_DS] = (uint16_t)pop(c, c->os); return 1;
        /* ---- inc/dec register ----------------------------------------------- */
        case 0x40: case 0x41: case 0x42: case 0x43:
        case 0x44: case 0x45: case 0x46: case 0x47:
        case 0x48: case 0x49: case 0x4a: case 0x4b:
        case 0x4c: case 0x4d: case 0x4e: case 0x4f: {
            int r = op & 7;
            uint32_t cf = c->f & F_CF;
            uint32_t v = get_reg(c, r, c->os);
            v = (op < 0x48) ? alu(c, 0, v, 1, c->os) : alu(c, 5, v, 1, c->os);
            set_reg(c, r, c->os, v);
            c->f = (c->f & ~F_CF) | cf;
            return 1;
        }
        /* ---- push/pop registers --------------------------------------------- */
        case 0x50: case 0x51: case 0x52: case 0x53:
        case 0x54: case 0x55: case 0x56: case 0x57:
            push(c, c->os, get_reg(c, op & 7, c->os));
            return 1;
        case 0x58: case 0x59: case 0x5a: case 0x5b:
        case 0x5c: case 0x5d: case 0x5e: case 0x5f:
            set_reg(c, op & 7, c->os, pop(c, c->os));
            return 1;
        case 0x60: {            /* pusha */
            uint32_t sp = c->r[ESP];
            push(c, c->os, get_reg(c, EAX, c->os));
            push(c, c->os, get_reg(c, ECX, c->os));
            push(c, c->os, get_reg(c, EDX, c->os));
            push(c, c->os, get_reg(c, EBX, c->os));
            push(c, c->os, sp);
            push(c, c->os, get_reg(c, EBP, c->os));
            push(c, c->os, get_reg(c, ESI, c->os));
            push(c, c->os, get_reg(c, EDI, c->os));
            return 1;
        }
        case 0x61: {            /* popa */
            set_reg(c, EDI, c->os, pop(c, c->os));
            set_reg(c, ESI, c->os, pop(c, c->os));
            set_reg(c, EBP, c->os, pop(c, c->os));
            (void)pop(c, c->os);
            set_reg(c, EBX, c->os, pop(c, c->os));
            set_reg(c, EDX, c->os, pop(c, c->os));
            set_reg(c, ECX, c->os, pop(c, c->os));
            set_reg(c, EAX, c->os, pop(c, c->os));
            return 1;
        }
        case 0x68: push(c, c->os, fetch_n(c, c->os)); return 1;
        case 0x6a: push(c, c->os, (uint32_t)(int32_t)(int8_t)fetch8(c)); return 1;
        case 0x69: case 0x6b: { /* imul r, r/m, imm */
            modrm m = dec_modrm(c);
            int32_t a = (int32_t)rm_get(c, m, c->os);
            int32_t b = (op == 0x69) ? (int32_t)fetch_n(c, c->os) : (int32_t)(int8_t)fetch8(c);
            int64_t p = (c->os == 2) ? (int64_t)(int16_t)a * (int64_t)(int16_t)b
                                     : (int64_t)a * (int64_t)b;
            int32_t trunc = (c->os == 2) ? (int32_t)(int16_t)(uint32_t)p : (int32_t)(uint32_t)p;
            set_reg(c, m.reg, c->os, (uint32_t)p);
            c->f = (c->f & ~(F_CF | F_OF)) | (((int64_t)trunc != p) ? (F_CF | F_OF) : 0);
            return 1;
        }
        /* ---- jcc rel8 ------------------------------------------------------- */
        case 0x70: case 0x71: case 0x72: case 0x73: case 0x74: case 0x75: case 0x76: case 0x77:
        case 0x78: case 0x79: case 0x7a: case 0x7b: case 0x7c: case 0x7d: case 0x7e: case 0x7f: {
            int8_t rel = (int8_t)fetch8(c);
            if (cond(c, op & 0xf)) {
                c->eip = (uint32_t)((int32_t)c->eip + rel);
                if (c->os == 2) c->eip &= 0xffffu;
                c->tr = TR_JUMP;
            }
            return 1;
        }
        /* ---- group 1 -------------------------------------------------------- */
        case 0x80: case 0x81: case 0x82: case 0x83: {
            int size = (op == 0x81 || op == 0x83) ? c->os : 1;
            modrm m = dec_modrm(c);
            uint32_t imm = (op == 0x83) ? (uint32_t)(int32_t)(int8_t)fetch8(c)
                                        : fetch_n(c, size);
            uint32_t res = alu(c, m.reg, rm_get(c, m, size), imm, size);
            if (m.reg != 7) rm_set(c, m, size, res);
            return 1;
        }
        /* ---- test / xchg / mov ---------------------------------------------- */
        case 0x84: case 0x85: {
            int size = (op & 1) ? c->os : 1;
            modrm m = dec_modrm(c);
            alu(c, 4, rm_get(c, m, size), get_reg(c, m.reg, size), size);
            return 1;
        }
        case 0x86: case 0x87: {
            int size = (op & 1) ? c->os : 1;
            modrm m = dec_modrm(c);
            uint32_t a = rm_get(c, m, size), b = get_reg(c, m.reg, size);
            rm_set(c, m, size, b);
            set_reg(c, m.reg, size, a);
            return 1;
        }
        case 0x88: case 0x89: case 0x8a: case 0x8b: {
            int size = (op & 1) ? c->os : 1;
            modrm m = dec_modrm(c);
            if (op & 2) set_reg(c, m.reg, size, rm_get(c, m, size));
            else rm_set(c, m, size, get_reg(c, m.reg, size));
            return 1;
        }
        case 0x8c: {            /* mov r/m16, Sreg */
            /* With a 32-bit operand size a *register* destination gets the selector
             * zero-extended into all 32 bits: on a machine the upper half is written as
             * zero and the emitted code says exactly that (`MOV EBX,DS` at 0x5F887 is
             * `R32(0xc) = 0`).  Writing only the low half left the old bits 16..23 behind -
             * measured: EBX came out as 0x00070000 instead of 0 and was pushed on the
             * stack, the single differing byte at poll 1715 (ram 0007a562 00 != 07).
             * A *memory* destination stays 16 bits whatever the operand size: the store at
             * 0x20ABF is `MOV [0x209D6],ES` and 0x209D8 is a word of program data it must
             * not touch (measured: a 4-byte store zeroed it, ram 000209d8 01 != 00). */
            modrm m = dec_modrm(c);
            uint32_t sel = c->s[m.reg & 7];
            if (m.mem) wr(c, m.seg, m.off, 2, sel);
            else set_reg(c, m.rm, c->os == 2 ? 2 : 4, sel);
            return 1;
        }
        case 0x8e: {            /* mov Sreg, r/m16 */
            modrm m = dec_modrm(c);
            uint16_t sel = (uint16_t)rm_get(c, m, 2);
            if (m.reg < 6) c->s[m.reg] = sel;
            return 1;
        }
        case 0x8d: {            /* lea */
            modrm m = dec_modrm(c);
            if (!m.mem) { cpu_stop(c, "LEA with a register operand"); return 0; }
            set_reg(c, m.reg, c->os, m.off);
            return 1;
        }
        case 0x8f: {
            modrm m = dec_modrm(c);
            if (m.reg != 0) { cpu_stop(c, "POP with /r != 0"); return 0; }
            rm_set(c, m, c->os, pop(c, c->os));
            return 1;
        }
        /* ---- nop / xchg eax / cbw / cwd / fwait / pushf / popf / sahf / lahf ----- */
        case 0x90: return 1;
        case 0x9b: return 1;    /* fwait: the host FPU has already retired the instruction */
        case 0x91: case 0x92: case 0x93: case 0x94: case 0x95: case 0x96: case 0x97: {
            int r = op & 7;
            /* The operand-size prefix decides the width: `66 93` is XCHG AX,BX and
             * exchanges the low halves only, leaving the upper halves alone.  It used to
             * swap the whole 32-bit registers, which is machine state the program reads:
             * FUN_0002260A does `MOV BX,CX / XCHG AX,BX / NEG BX` and then passes EAX/EBX
             * to the fixed-point transform, so the upper halves 0x0044/0x0010 ended up in
             * each other's registers - the first divergent byte of the race path
             * (0x2245E: 44 against 10, EBP at 0x2240A). */
            if (c->os == 2) {
                uint32_t a = c->r[EAX] & 0xffffu, b = c->r[r] & 0xffffu;
                set_reg(c, EAX, 2, b);
                set_reg(c, r, 2, a);
            } else {
                uint32_t t = c->r[EAX];
                c->r[EAX] = c->r[r];
                c->r[r] = t;
            }
            return 1;
        }
        case 0x98:
            if (c->os == 2) set_reg(c, EAX, 2, (uint32_t)(int32_t)(int8_t)(c->r[EAX] & 0xffu));
            else c->r[EAX] = (uint32_t)(int32_t)(int16_t)(c->r[EAX] & 0xffffu);
            return 1;
        case 0x99:
            if (c->os == 2) set_reg(c, EDX, 2, (c->r[EAX] & 0x8000u) ? 0xffffu : 0);
            else c->r[EDX] = ((int32_t)c->r[EAX] < 0) ? 0xffffffffu : 0;
            return 1;
        case 0x9c: {            /* pushf/pushfd: the dword the translation composes */
            uint32_t v = compose_flags(c);
            R32(0x280) = v;
            push(c, c->os, (c->os == 2) ? (v & 0xffffu) : v);
            return 1;
        }
        case 0x9d: {            /* popf/popfd */
            uint32_t v = pop(c, c->os);
            if (c->os == 2) v = (v & 0xffffu) | (R32(0x280) & 0xffff0000u);
            R32(0x280) = v;
            c->f = (v & F_ALL) | 0x2u;
            g_iflag = (v & F_IF) ? 1 : 0;
            return 1;
        }
        case 0x9e: {
            uint32_t ah = get_r8(c, 4);
            c->f &= ~(F_CF | F_PF | F_AF | F_ZF | F_SF);
            if (ah & 0x01u) c->f |= F_CF;
            if (ah & 0x04u) c->f |= F_PF;
            if (ah & 0x10u) c->f |= F_AF;
            if (ah & 0x40u) c->f |= F_ZF;
            if (ah & 0x80u) c->f |= F_SF;
            return 1;
        }
        case 0x9f: {
            uint32_t ah = ((c->f & F_CF) ? 0x01u : 0) | 0x02u
                        | ((c->f & F_PF) ? 0x04u : 0) | ((c->f & F_AF) ? 0x10u : 0)
                        | ((c->f & F_ZF) ? 0x40u : 0) | ((c->f & F_SF) ? 0x80u : 0);
            set_r8(c, 4, ah);
            return 1;
        }
        /* ---- moffs ---------------------------------------------------------- */
        case 0xa0: case 0xa1: case 0xa2: case 0xa3: {
            int size = (op & 1) ? c->os : 1;
            uint32_t off = (c->as == 2) ? fetch_n(c, 2) : fetch_n(c, 4);
            int seg = (c->seg >= 0) ? c->seg : S_DS;
            if (!(op & 2)) set_reg(c, EAX, size, rd(c, seg, off, size));
            else wr(c, seg, off, size, get_reg(c, EAX, size));
            return 1;
        }
        /* ---- string ops ----------------------------------------------------- */
        case 0xa4: case 0xa5: case 0xa6: case 0xa7:
        case 0xaa: case 0xab: case 0xac: case 0xad: case 0xae: case 0xaf:
            do_string(c, op, (c->seg >= 0) ? c->seg : S_DS);
            return 1;
        case 0xa8: case 0xa9: {
            int size = (op & 1) ? c->os : 1;
            alu(c, 4, get_reg(c, EAX, size), fetch_n(c, size), size);
            return 1;
        }
        /* ---- mov reg, imm --------------------------------------------------- */
        case 0xb0: case 0xb1: case 0xb2: case 0xb3:
        case 0xb4: case 0xb5: case 0xb6: case 0xb7:
            set_r8(c, op & 7, fetch8(c));
            return 1;
        case 0xb8: case 0xb9: case 0xba: case 0xbb:
        case 0xbc: case 0xbd: case 0xbe: case 0xbf:
            set_reg(c, op & 7, c->os, fetch_n(c, c->os));
            return 1;
        /* ---- shifts --------------------------------------------------------- */
        case 0xc0: case 0xc1: case 0xd0: case 0xd1: case 0xd2: case 0xd3: {
            int size = (op & 1) ? c->os : 1;
            modrm m = dec_modrm(c);
            uint32_t cnt;
            if (op == 0xc0 || op == 0xc1) cnt = fetch8(c);
            else if (op == 0xd0 || op == 0xd1) cnt = 1;
            else cnt = c->r[ECX] & 0xffu;
            rm_set(c, m, size, shift_op(c, m.reg, rm_get(c, m, size), cnt, size));
            return 1;
        }
        /* ---- ret / far loads / mov imm / enter / leave ---------------------- */
        case 0xc2: case 0xc3: {
            uint32_t extra = (op == 0xc2) ? fetch_n(c, 2) : 0;
            uint32_t nip = (c->os == 2) ? (pop(c, 2) & 0xffffu) : pop(c, 4);
            R32(0x284) = nip;               /* the translation's RET leaves it there */
            c->eip = nip;
            c->r[ESP] += extra;
            c->tr = TR_RET;
            return 1;
        }
        case 0xc4: case 0xc5: {
            modrm m = dec_modrm(c);
            uint32_t off = rd(c, m.seg, m.off, c->os);
            uint16_t sel = (uint16_t)rd(c, m.seg, m.off + (uint32_t)c->os, 2);
            set_reg(c, m.reg, c->os, off);
            c->s[(op == 0xc4) ? S_ES : S_DS] = sel;
            return 1;
        }
        case 0xc6: case 0xc7: {
            int size = (op & 1) ? c->os : 1;
            modrm m = dec_modrm(c);
            if (m.reg != 0) { cpu_stop(c, "MOV with /r != 0"); return 0; }
            rm_set(c, m, size, fetch_n(c, size));
            return 1;
        }
        case 0xc8: {            /* enter */
            uint32_t frame_size = fetch_n(c, 2), level = fetch8(c) & 0x1fu;
            push(c, c->os, get_reg(c, EBP, c->os));
            {
                uint32_t frame = c->r[ESP];
                for (uint32_t i = 1; i < level; i++) {
                    c->r[EBP] -= (uint32_t)c->os;
                    push(c, c->os, rd(c, S_SS, c->r[EBP], c->os));
                }
                if (level) push(c, c->os, frame);
                c->r[EBP] = frame;
            }
            c->r[ESP] -= frame_size;
            return 1;
        }
        case 0xc9:
            c->r[ESP] = c->r[EBP];
            set_reg(c, EBP, c->os, pop(c, c->os));
            return 1;
        case 0xca: case 0xcb: { /* retf: the frame is operand-sized, CS included */
            uint32_t extra = (op == 0xca) ? fetch_n(c, 2) : 0;
            uint32_t nip = (c->os == 2) ? pop(c, 2) : pop(c, 4);
            uint16_t ncs = (uint16_t)pop(c, c->os);
            c->r[ESP] += extra;
            if (c->os == 2) nip &= 0xffffu;
            R32(0x284) = nip;
            c->s[S_CS] = ncs;
            c->eip = nip;
            c->tr = TR_RET;
            if (!c->program && (ncs == c->caller_cs || --c->depth <= 0)) return 0;
            return 1;
        }
        case 0xcc: do_int(c, 3); return 1;
        case 0xcd: do_int(c, (uint8_t)fetch8(c)); return 1;
        case 0xce: if (c->f & F_OF) do_int(c, 4); return 1;
        case 0xcf: {            /* iret/iretd */
            uint32_t nip = (c->os == 2) ? pop(c, 2) : pop(c, 4);
            uint16_t ncs = (uint16_t)pop(c, c->os);
            uint32_t nf = (c->os == 2) ? pop(c, 2) : pop(c, 4);
            if (c->os == 2) nip &= 0xffffu;
            R32(0x284) = nip;               /* the translation pops into these */
            R32(0x280) = nf;
            c->eip = nip;
            c->f = (nf & F_ALL) | 0x2u;
            g_iflag = (nf & F_IF) ? 1 : 0;
            c->s[S_CS] = ncs;
            c->tr = TR_RET;
            if (!c->program && (ncs == c->caller_cs || --c->depth <= 0)) return 0;
            return 1;
        }
        case 0xd7:              /* xlat */
            set_reg(c, EAX, 1, rd(c, (c->seg >= 0) ? c->seg : S_DS,
                                  c->r[EBX] + (c->r[EAX] & 0xffu), 1));
            return 1;
        case 0x6c: case 0x6d: case 0x6e: case 0x6f: {   /* ins / outs */
            int size = (op & 1) ? c->os : 1;
            uint16_t port = (uint16_t)c->r[EDX];
            unsigned cnt = c->rep ? ((c->as == 2) ? (c->r[ECX] & 0xffffu) : c->r[ECX]) : 1;
            for (unsigned i = 0; i < cnt; i++) {
                if (op == 0x6c || op == 0x6d) {
                    uint32_t v = 0;
                    for (int b = 0; b < size; b++)
                        v |= (uint32_t)port_in((uint16_t)(port + b)) << (8 * b);
                    wr(c, S_ES, c->r[EDI], size, v);
                    c->r[EDI] += (c->f & F_DF) ? (uint32_t)-size : (uint32_t)size;
                } else {
                    uint32_t v = rd(c, (c->seg >= 0) ? c->seg : S_DS, c->r[ESI], size);
                    for (int b = 0; b < size; b++)
                        port_out((uint16_t)(port + b), (uint8_t)(v >> (8 * b)));
                    c->r[ESI] += (c->f & F_DF) ? (uint32_t)-size : (uint32_t)size;
                }
            }
            if (c->rep) c->r[ECX] = 0;
            if (c->program && c->rep && cnt) {
                cpu_store(c);
                host_rep_charge(cnt, (unsigned)size);
                cpu_reload(c);
            }
            return 1;
        }
        /* ---- loop / jcxz ---------------------------------------------------- */
        case 0xe0: case 0xe1: case 0xe2: case 0xe3: {
            int8_t rel = (int8_t)fetch8(c);
            uint32_t cnt = (c->as == 2) ? (c->r[ECX] & 0xffffu) : c->r[ECX];
            int take;
            if (op == 0xe3) {
                take = cnt == 0;
            } else {
                cnt = (c->as == 2) ? ((cnt - 1) & 0xffffu) : (cnt - 1);
                if (c->as == 2) c->r[ECX] = (c->r[ECX] & 0xffff0000u) | cnt;
                else c->r[ECX] = cnt;
                take = cnt != 0;
                if (op == 0xe0 && (c->f & F_ZF)) take = 0;
                if (op == 0xe1 && !(c->f & F_ZF)) take = 0;
            }
            if (take) {
                c->eip = (uint32_t)((int32_t)c->eip + rel);
                c->tr = TR_JUMP;
            }
            return 1;
        }
        /* ---- in / out -------------------------------------------------------- */
        case 0xe4: case 0xe5: case 0xe6: case 0xe7: {
            uint16_t port = (uint16_t)fetch8(c);
            int size = (op & 1) ? c->os : 1;
            if (!(op & 2)) {
                uint32_t v = 0;
                for (int b = 0; b < size; b++) v |= (uint32_t)port_in((uint16_t)(port + b)) << (8 * b);
                set_reg(c, EAX, size, v);
            } else {
                uint32_t v = get_reg(c, EAX, size);
                for (int b = 0; b < size; b++) port_out((uint16_t)(port + b), (uint8_t)(v >> (8 * b)));
            }
            return 1;
        }
        case 0xec: case 0xed: case 0xee: case 0xef: {
            uint16_t port = (uint16_t)c->r[EDX];
            int size = (op & 1) ? c->os : 1;
            if (!(op & 2)) {
                uint32_t v = 0;
                for (int b = 0; b < size; b++) v |= (uint32_t)port_in((uint16_t)(port + b)) << (8 * b);
                set_reg(c, EAX, size, v);
            } else {
                uint32_t v = get_reg(c, EAX, size);
                for (int b = 0; b < size; b++) port_out((uint16_t)(port + b), (uint8_t)(v >> (8 * b)));
            }
            return 1;
        }
        /* ---- call / jmp ------------------------------------------------------ */
        case 0xe8: {
            int32_t rel = (int32_t)fetch_n(c, c->os);
            if (c->os == 2) rel = (int16_t)rel;
            push(c, c->os, c->eip);
            c->eip = (uint32_t)((int32_t)c->eip + rel);
            if (c->os == 2) c->eip &= 0xffffu;
            c->tr = TR_CALL;
            return 1;
        }
        case 0xe9: {
            int32_t rel = (int32_t)fetch_n(c, c->os);
            if (c->os == 2) rel = (int16_t)rel;
            if (g_trace) fprintf(stderr, "cpu: jmp eip=%08x rel=%08x -> %08x\n",
                                 (unsigned)c->eip, (unsigned)rel,
                                 (unsigned)(c->eip + (uint32_t)rel));
            c->eip = (uint32_t)((int32_t)c->eip + rel);
            if (c->os == 2) c->eip &= 0xffffu;
            c->tr = TR_JUMP;
            return 1;
        }
        case 0xeb: {
            int8_t rel = (int8_t)fetch8(c);
            c->eip = (uint32_t)((int32_t)c->eip + rel);
            if (c->os == 2) c->eip &= 0xffffu;
            c->tr = TR_JUMP;
            return 1;
        }
        case 0x9a: {
            uint32_t off = fetch_n(c, c->os);
            uint16_t sel = (uint16_t)fetch_n(c, 2);
            push(c, c->os, c->s[S_CS]);
            push(c, c->os, c->eip);
            if (c->program && dos32_seg_base(sel) != 0) {
                module_call(c, off, sel, c->eip, dos32_seg_base(sel));
                return 1;
            }
            c->s[S_CS] = sel;
            c->eip = (c->os == 2) ? (off & 0xffffu) : off;
            c->depth++;
            c->tr = TR_CALL;
            return 1;
        }
        case 0xea: {
            uint32_t off = fetch_n(c, c->os);
            uint16_t sel = (uint16_t)fetch_n(c, 2);
            if (env_flag(&g_trace_far_on, "SLIP_TRACE_FAR"))
                fprintf(stderr, "far: jmp %04x:%08x -> linear %08x (esp=%08x)\n",
                        sel, (unsigned)off, (unsigned)(dos32_seg_base(sel) + off),
                        (unsigned)c->r[ESP]);
            c->s[S_CS] = sel;
            c->eip = (c->os == 2) ? (off & 0xffffu) : off;
            c->tr = TR_JUMP;
            return 1;
        }
        /* ---- flags ----------------------------------------------------------- */
        case 0xf5: c->f ^= F_CF; return 1;
        case 0xf8: c->f &= ~F_CF; return 1;
        case 0xf9: c->f |= F_CF; return 1;
        case 0xfa: c->f &= ~F_IF; g_iflag = 0; return 1;
        case 0xfb: c->f |= F_IF; g_iflag = 1; return 1;
        case 0xfc: c->f &= ~F_DF; return 1;
        case 0xfd: c->f |= F_DF; return 1;
        case 0xf4: cpu_stop(c, "HLT"); return 0;
        case 0xf1: return 1;
        /* ---- group 3 / 4 / 5 ------------------------------------------------- */
        case 0xf6: case 0xf7: {
            int size = (op & 1) ? c->os : 1;
            modrm m = dec_modrm(c);
            uint32_t v = rm_get(c, m, size);
            switch (m.reg) {
                case 0: case 1:
                    alu(c, 4, v, fetch_n(c, size), size);
                    break;
                case 2:
                    rm_set(c, m, size, ~v);
                    break;
                case 3:
                    rm_set(c, m, size, alu(c, 5, 0, v, size));
                    break;
                case 4: {       /* mul */
                    uint64_t p;
                    if (size == 1) {
                        p = (uint64_t)(c->r[EAX] & 0xffu) * (uint64_t)(v & 0xffu);
                        set_reg(c, EAX, 2, (uint32_t)p);
                        c->f = (c->f & ~(F_CF | F_OF)) | (((p >> 8) != 0) ? (F_CF | F_OF) : 0);
                    } else if (size == 2) {
                        p = (uint64_t)(c->r[EAX] & 0xffffu) * (uint64_t)(v & 0xffffu);
                        set_reg(c, EAX, 2, (uint32_t)p);
                        set_reg(c, EDX, 2, (uint32_t)(p >> 16));
                        c->f = (c->f & ~(F_CF | F_OF)) | (((p >> 16) != 0) ? (F_CF | F_OF) : 0);
                    } else {
                        p = (uint64_t)c->r[EAX] * (uint64_t)v;
                        c->r[EAX] = (uint32_t)p;
                        c->r[EDX] = (uint32_t)(p >> 32);
                        c->f = (c->f & ~(F_CF | F_OF)) | (((p >> 32) != 0) ? (F_CF | F_OF) : 0);
                    }
                    break;
                }
                case 5: {       /* imul */
                    int64_t p;
                    if (size == 1) {
                        p = (int64_t)(int8_t)(c->r[EAX] & 0xffu) * (int64_t)(int8_t)(v & 0xffu);
                        set_reg(c, EAX, 2, (uint32_t)p);
                        c->f = (c->f & ~(F_CF | F_OF)) |
                               ((p != (int64_t)(int8_t)(uint32_t)p) ? (F_CF | F_OF) : 0);
                    } else if (size == 2) {
                        p = (int64_t)(int16_t)(c->r[EAX] & 0xffffu) * (int64_t)(int16_t)(v & 0xffffu);
                        set_reg(c, EAX, 2, (uint32_t)p);
                        set_reg(c, EDX, 2, (uint32_t)(p >> 16));
                        c->f = (c->f & ~(F_CF | F_OF)) |
                               ((p != (int64_t)(int16_t)(uint32_t)p) ? (F_CF | F_OF) : 0);
                    } else {
                        p = (int64_t)(int32_t)c->r[EAX] * (int64_t)(int32_t)v;
                        c->r[EAX] = (uint32_t)p;
                        c->r[EDX] = (uint32_t)(p >> 32);
                        c->f = (c->f & ~(F_CF | F_OF)) |
                               ((p != (int64_t)(int32_t)(uint32_t)p) ? (F_CF | F_OF) : 0);
                    }
                    break;
                }
                case 6: {       /* div */
                    if (!v) { cpu_stop(c, "divide by zero"); return 0; }
                    if (size == 1) {
                        uint32_t n = c->r[EAX] & 0xffffu, d = v & 0xffu;
                        c->r[EAX] = (c->r[EAX] & 0xffff0000u) | ((n % d) << 8) | (n / d);
                    } else if (size == 2) {
                        /* AX gets the quotient and DX the remainder - the 32-bit form below
                         * always did, the 16-bit form had them swapped, and a fixed-point
                         * slope routine caught it: `IDIV CX` at 0x336E9 left the remainder
                         * (11006) where the quotient (11585, the correct value of
                         * 16384*cos 45) belongs, so every direction table the game builds
                         * was ~5 % off in the oracle only. */
                        uint32_t n = ((c->r[EDX] & 0xffffu) << 16) | (c->r[EAX] & 0xffffu);
                        uint32_t d = v & 0xffffu;
                        set_reg(c, EAX, 2, n / d);
                        set_reg(c, EDX, 2, n % d);
                    } else {
                        uint64_t n = ((uint64_t)c->r[EDX] << 32) | c->r[EAX];
                        c->r[EAX] = (uint32_t)(n / v);
                        c->r[EDX] = (uint32_t)(n % v);
                    }
                    break;
                }
                default: {      /* idiv */
                    if (!v) { cpu_stop(c, "divide by zero"); return 0; }
                    if (size == 1) {
                        int32_t n = (int16_t)(c->r[EAX] & 0xffffu);
                        int32_t d = (int8_t)(v & 0xffu);
                        c->r[EAX] = (c->r[EAX] & 0xffff0000u)
                                  | (((uint32_t)(n % d) & 0xffu) << 8) | ((uint32_t)(n / d) & 0xffu);
                    } else if (size == 2) {
                        int32_t n = (int32_t)(((c->r[EDX] & 0xffffu) << 16) | (c->r[EAX] & 0xffffu));
                        int32_t d = (int16_t)(v & 0xffffu);
                        set_reg(c, EAX, 2, (uint32_t)(n / d));
                        set_reg(c, EDX, 2, (uint32_t)(n % d));
                    } else {
                        int64_t n = (int64_t)(((uint64_t)c->r[EDX] << 32) | c->r[EAX]);
                        int64_t d = (int32_t)v;
                        c->r[EAX] = (uint32_t)(n / d);
                        c->r[EDX] = (uint32_t)(n % d);
                    }
                    break;
                }
            }
            return 1;
        }
        case 0xfe: {
            modrm m = dec_modrm(c);
            uint32_t cf = c->f & F_CF;
            uint32_t v = rm_get(c, m, 1);
            v = (m.reg == 0) ? alu(c, 0, v, 1, 1) : alu(c, 5, v, 1, 1);
            c->f = (c->f & ~F_CF) | cf;
            rm_set(c, m, 1, v);
            return 1;
        }
        case 0xff: {
            modrm m = dec_modrm(c);
            switch (m.reg) {
                case 0: case 1: {
                    uint32_t cf = c->f & F_CF;
                    uint32_t v = rm_get(c, m, c->os);
                    v = (m.reg == 0) ? alu(c, 0, v, 1, c->os) : alu(c, 5, v, 1, c->os);
                    c->f = (c->f & ~F_CF) | cf;
                    rm_set(c, m, c->os, v);
                    return 1;
                }
                case 2: {
                    uint32_t t = rm_get(c, m, c->os);
                    push(c, c->os, c->eip);
                    c->eip = (c->os == 2) ? (t & 0xffffu) : t;
                    c->tr = TR_CALL;
                    return 1;
                }
                case 3: {
                    uint32_t off = rd(c, m.seg, m.off, c->os);
                    uint16_t sel = (uint16_t)rd(c, m.seg, m.off + (uint32_t)c->os, 2);
                    push(c, c->os, c->s[S_CS]);
                    push(c, c->os, c->eip);
                    if (c->program && dos32_seg_base(sel) != 0) {
                        module_call(c, off, sel, c->eip, dos32_seg_base(sel));
                        return 1;
                    }
                    c->s[S_CS] = sel;
                    c->eip = (c->os == 2) ? (off & 0xffffu) : off;
                    c->depth++;
                    c->tr = TR_CALL;
                    return 1;
                }
                case 4: {
                    uint32_t t = rm_get(c, m, c->os);
                    c->eip = (c->os == 2) ? (t & 0xffffu) : t;
                    c->tr = TR_JUMP;
                    return 1;
                }
                case 5: {
                    uint32_t off = rd(c, m.seg, m.off, c->os);
                    uint16_t sel = (uint16_t)rd(c, m.seg, m.off + (uint32_t)c->os, 2);
                    c->s[S_CS] = sel;
                    c->eip = (c->os == 2) ? (off & 0xffffu) : off;
                    c->tr = TR_JUMP;
                    return 1;
                }
                default:
                    push(c, c->os, rm_get(c, m, c->os));
                    return 1;
            }
        }
        /* ---- two-byte opcodes ------------------------------------------------ */
        case 0x0f: {
            uint8_t op2 = fetch8(c);
            if (op2 >= 0x80 && op2 <= 0x8f) {
                int32_t rel = (int32_t)fetch_n(c, c->os);
                if (c->os == 2) rel = (int16_t)rel;
                if (cond(c, op2 & 0xf)) {
                    c->eip = (uint32_t)((int32_t)c->eip + rel);
                    if (c->os == 2) c->eip &= 0xffffu;
                    c->tr = TR_JUMP;
                }
                return 1;
            }
            if (op2 >= 0x90 && op2 <= 0x9f) {
                modrm m = dec_modrm(c);
                rm_set(c, m, 1, cond(c, op2 & 0xf) ? 1u : 0u);
                return 1;
            }
            switch (op2) {
                case 0x00: {    /* sldt/str/lldt/ltr */
                    modrm m = dec_modrm(c);
                    switch (m.reg) {
                        case 0: rm_set(c, m, 2, 0); return 1;        /* sldt: no LDT */
                        case 1: rm_set(c, m, 2, 0); return 1;        /* str: no task */
                        case 2: return 1;                            /* lldt: no-op */
                        default: return 1;                           /* ltr: no-op */
                    }
                }
                case 0x01: {    /* the system group: sgdt/sidt/lgdt/lidt/smsw/lmsw/invlpg */
                    /* The .GDV player is a Watcom program whose x87 start-up reads the MSW
                     * and, only when MP/EM say the FPU must be emulated, patches vector 7
                     * of the IDT it just asked for.  This machine has no descriptor tables
                     * (interrupts are services, not table entries) and a working FPU, so the
                     * SMSW answer is the model's CR0 and the IDT record is written as
                     * base 0 / limit 0 rather than invented; the patch path is then never
                     * taken.  LGDT/LIDT are no-ops for the same reason, INVLPG has no page
                     * tables to touch. */
                    modrm m = dec_modrm(c);
                    switch (m.reg) {
                        case 0: case 1:                      /* sgdt / sidt */
                            if (!m.mem) return 1;
                            wr(c, m.seg, m.off, 2, 0);
                            wr(c, m.seg, m.off + 2, 4, 0);
                            return 1;
                        case 2: case 3: return 1;            /* lgdt / lidt */
                        case 4: rm_set(c, m, 2, g_cr0 & 0xffffu); return 1;     /* smsw */
                        case 6: {                                           /* lmsw */
                            uint32_t v = rm_get(c, m, 2) & 0x000fu;
                            g_cr0 = (g_cr0 & ~0x000fu) | v;
                            return 1;
                        }
                        default: return 1;                   /* invlpg */
                    }
                }
                case 0x06:                                                  /* clts */
                    g_cr0 &= ~0x0008u;
                    return 1;
                case 0x20: case 0x22: {     /* mov r32, CRn / mov CRn, r32 */
                    modrm m = dec_modrm(c);
                    if (m.mod != 3) return 1;
                    if (op2 == 0x20) {
                        if (m.reg == 0) set_reg(c, m.rm, 4, g_cr0);
                        else set_reg(c, m.rm, 4, 0);        /* CR2/CR3/CR4: nothing to report */
                    } else if (m.reg == 0) {
                        g_cr0 = get_reg(c, m.rm, 4);
                    }
                    return 1;
                }
                case 0x02: case 0x03: {     /* lar / lsl */
                    /* The descriptor "table" of the flat model is the model itself: Ghidra
                     * lifts LAR as `rm & 0xffff00` with ZF=1 and LSL through SegmentLimit
                     * (0xffffffff), and the translation reproduces that.  Nothing in this
                     * program depends on either value (nine sites in the Watcom runtime, a
                     * selector-validity probe), so the interpreter mirrors the translation
                     * instead of inventing a descriptor read the model does not have. */
                    modrm m = dec_modrm(c);
                    uint32_t v = rm_get(c, m, 2);
                    if (op2 == 0x02) set_reg(c, m.reg, c->os, v & 0xffff00u);
                    else set_reg(c, m.reg, c->os, 0xffffffffu);
                    c->f |= F_ZF;
                    return 1;
                }
                case 0x1f: {    /* multi-byte nop */
                    (void)dec_modrm(c);
                    return 1;
                }
                case 0xa3: case 0xab: case 0xb3: case 0xbb: {   /* bt/bts/btr/btc r/m, r */
                    int size = c->os;
                    modrm m = dec_modrm(c);
                    uint32_t bit = get_reg(c, m.reg, size);
                    uint32_t v = rm_get(c, m, size);
                    int idx = (int)(bit & (uint32_t)(size * 8 - 1));
                    c->f &= ~F_CF;
                    if ((v >> idx) & 1u) c->f |= F_CF;
                    if (op2 == 0xab) rm_set(c, m, size, v | (1u << idx));        /* bts */
                    else if (op2 == 0xb3) rm_set(c, m, size, v & ~(1u << idx));  /* btr */
                    else if (op2 == 0xbb) rm_set(c, m, size, v ^ (1u << idx));   /* btc */
                    return 1;
                }
                case 0xa4: case 0xa5: {     /* shld r/m, r, imm8/cl */
                    int size = c->os;
                    modrm m = dec_modrm(c);
                    uint32_t count = (op2 == 0xa4) ? fetch8(c) : (c->r[ECX] & 0xffu);
                    uint32_t v = rm_get(c, m, size);
                    rm_set(c, m, size, double_shift(c, 1, v, get_reg(c, m.reg, size), count, size));
                    return 1;
                }
                case 0xac: case 0xad: {     /* shrd r/m, r, imm8/cl */
                    int size = c->os;
                    modrm m = dec_modrm(c);
                    uint32_t count = (op2 == 0xac) ? fetch8(c) : (c->r[ECX] & 0xffu);
                    uint32_t v = rm_get(c, m, size);
                    rm_set(c, m, size, double_shift(c, 0, v, get_reg(c, m.reg, size), count, size));
                    return 1;
                }
                case 0xba: {    /* bt/bts/btr/btc r/m, imm8 */
                    int size = c->os;
                    modrm m = dec_modrm(c);
                    uint32_t raw = fetch8(c);
                    int idx = (int)(raw & (uint32_t)(size * 8 - 1));
                    uint32_t v = rm_get(c, m, size);
                    c->f &= ~F_CF;
                    if ((v >> idx) & 1u) c->f |= F_CF;
                    if (m.reg == 5) rm_set(c, m, size, v | (1u << idx));        /* bts */
                    else if (m.reg == 6) rm_set(c, m, size, v & ~(1u << idx));  /* btr */
                    else if (m.reg == 7) rm_set(c, m, size, v ^ (1u << idx));   /* btc */
                    return 1;
                }
                case 0xbc: case 0xbd: {     /* bsf / bsr */
                    int size = c->os;
                    modrm m = dec_modrm(c);
                    uint32_t v = rm_get(c, m, size);
                    uint32_t r = 0;
                    if (!v) {
                        c->f |= F_ZF;
                    } else {
                        int bits = size * 8;
                        if (op2 == 0xbc) {
                            while (r < (uint32_t)bits && !((v >> r) & 1u)) r++;
                        } else {
                            r = (uint32_t)bits - 1;
                            while (!((v >> r) & 1u)) r--;
                        }
                        c->f &= ~F_ZF;
                    }
                    if (v) set_reg(c, m.reg, size, r);
                    return 1;
                }
                case 0xaf: {    /* imul r, r/m */
                    modrm m = dec_modrm(c);
                    int32_t a = (int32_t)rm_get(c, m, c->os);
                    int32_t b = (int32_t)get_reg(c, m.reg, c->os);
                    int64_t p = (c->os == 2) ? (int64_t)(int16_t)a * (int64_t)(int16_t)b
                                             : (int64_t)a * (int64_t)b;
                    int32_t trunc = (c->os == 2) ? (int32_t)(int16_t)(uint32_t)p
                                                 : (int32_t)(uint32_t)p;
                    set_reg(c, m.reg, c->os, (uint32_t)p);
                    c->f = (c->f & ~(F_CF | F_OF)) | (((int64_t)trunc != p) ? (F_CF | F_OF) : 0);
                    return 1;
                }
                case 0xb2: case 0xb4: case 0xb5: {   /* lss/lds/lfs/lgs (0fb3 is btr) */
                    modrm m = dec_modrm(c);
                    uint32_t off = rd(c, m.seg, m.off, c->os);
                    uint16_t sel = (uint16_t)rd(c, m.seg, m.off + (uint32_t)c->os, 2);
                    set_reg(c, m.reg, c->os, off);
                    c->s[(op2 == 0xb2) ? S_SS : (op2 == 0xb4) ? S_FS : S_GS] = sel;
                    return 1;
                }
                case 0xb6: case 0xb7: {     /* movzx */
                    int size = (op2 == 0xb6) ? 1 : 2;
                    modrm m = dec_modrm(c);
                    set_reg(c, m.reg, c->os, rm_get(c, m, size));
                    return 1;
                }
                case 0xbe: case 0xbf: {     /* movsx */
                    int size = (op2 == 0xbe) ? 1 : 2;
                    modrm m = dec_modrm(c);
                    uint32_t v = rm_get(c, m, size);
                    if (size == 1) v = (uint32_t)(int32_t)(int8_t)v;
                    else v = (uint32_t)(int32_t)(int16_t)v;
                    set_reg(c, m.reg, c->os, v);
                    return 1;
                }
                case 0xa0: case 0xa1: case 0xa8: case 0xa9:   /* push/pop fs/gs */
                    if (op2 == 0xa0) push(c, c->os, c->s[S_FS]);
                    else if (op2 == 0xa8) push(c, c->os, c->s[S_GS]);
                    else if (op2 == 0xa1) c->s[S_FS] = (uint16_t)pop(c, c->os);
                    else c->s[S_GS] = (uint16_t)pop(c, c->os);
                    return 1;
                default: {
                    fprintf(stderr, "unsupported opcode 0x0f 0x%02x at 0x%08x\n", op2, start_lin);
                    cpu_stop(c, "unsupported opcode");
                    return 0;
                }
            }
        }
        default: {
            fprintf(stderr, "unsupported opcode 0x%02x at 0x%08x\n", op, start_lin);
            cpu_stop(c, "unsupported opcode");
            return 0;
        }
    }
}

/* ---- single-region probe -------------------------------------------------------
 * Run the guest's *own* bytes at a linear address with the interpreter, from a clean
 * register file, and report the state it ends in.  This is the independent second
 * implementation of the ISA: the program's code is executed by the translator in one run
 * and by this core in another, from the same RAM, so "does this region terminate?" and
 * "what does it compute?" have two answers that can be compared byte for byte.
 * SLIP_RUN_AT=0x5bb6e selects it; the caller is simulated by a sentinel return address
 * so that the function's RET ends the probe instead of jumping into nothing. */
#define PROBE_SENTINEL 0xC0DE0000u

int i386_probe(uint32_t offset)
{
    cpu c;

    trace_env();

    /* the program's own selectors all have base 0, and nothing here needs its caller's
     * registers: the region sets up EAX/EBX/ECX itself.  ESP gets the real stack top with
     * the sentinel as the return address. */
    cpu_load(&c, offset, 0);
    c.s[S_DS] = c.s[S_ES] = c.s[S_SS] = 0;
    c.r[ESP] -= 4;
    wr(&c, S_SS, c.r[ESP], 4, PROBE_SENTINEL);

    fprintf(stderr, "probe: enter %08x eax=%08x ebx=%08x ecx=%08x edx=%08x esp=%08x\n",
            (unsigned)offset, c.r[EAX], c.r[EBX], c.r[ECX], c.r[EDX], c.r[ESP]);
    while (c.eip != PROBE_SENTINEL) {
        if ((long)g_steps >= g_budget) { cpu_stop(&c, "probe step budget exhausted"); return 0; }
        if (!step(&c)) return 0;
        /* a RET into the sentinel is the only intended exit; anything else that leaves the
         * program's own address range would be a far transfer the probe cannot follow */
        if (c.eip < 0x10000u || c.eip > 0x7a69fu) {
            cpu_stop(&c, "left the program's address range");
            return 0;
        }
    }
    fprintf(stderr, "probe: returned after %lu steps  eax=%08x ebx=%08x ecx=%08x"
            " edx=%08x edi=%08x esp=%08x fl=%08x\n", g_steps, c.r[EAX], c.r[EBX], c.r[ECX],
            c.r[EDX], c.r[EDI], c.r[ESP], c.f);
    cpu_store(&c);
    return 1;
}

/* ---- entry point -------------------------------------------------------------- */
static int g_cpu_quiet;                 /* a handler delivery: no entry/return banner */

static int run_cpu(uint32_t offset, uint16_t selector, int opsize)
{
    cpu c;

    trace_env();

    cpu_load(&c, offset, selector);
    c.def_os = c.def_as = opsize;
    c.os = c.as = opsize;
    c.real_mode = (opsize == 2);
    /* The call is not allowed to change the caller's CS: on a real far call the CPU
     * restores CS from the return frame, and the program relies on it (`PUSH CS; POP ES`
     * hands the *program's* code selector to INT 33h 000Ch, not the last module's). */
    uint16_t saved_cs = R16(0x102);
    if (!g_cpu_quiet && env_flag(&g_trace_cpu_on, "SLIP_TRACE_CPU"))
        fprintf(stderr, "cpu: enter %04x:%08x eax=%08x ebx=%08x ecx=%08x edx=%08x esi=%08x"
                " edi=%08x esp=%08x ds=%04x fs=%04x%s\n", selector, (unsigned)offset, c.r[EAX],
                c.r[EBX], c.r[ECX], c.r[EDX], c.r[ESI], c.r[EDI], c.r[ESP], c.s[S_DS], c.s[S_FS],
                opsize == 2 ? " (16-bit)" : "");
    while (step(&c)) {
        if ((long)g_steps >= g_budget) cpu_stop(&c, "step budget exhausted");
    }
    if (!g_cpu_quiet && env_flag(&g_trace_cpu_on, "SLIP_TRACE_CPU"))
        fprintf(stderr, "cpu: return to caller eax=%08x edx=%08x ebx=%08x ecx=%08x esp=%08x"
                " (steps %lu)\n", c.r[EAX], c.r[EDX], c.r[EBX], c.r[ECX], c.r[ESP], g_steps);
    cpu_store(&c);
    R16(0x102) = saved_cs;
    return 1;
}

int i386_call_far(uint32_t offset, uint16_t selector)
{
    return run_cpu(offset, selector, 4);
}

/* A hardware interrupt whose handler is module code: the frame the deliverer pushed is
 * the handler's own return frame (IRETD pops EFLAGS/CS/EIP and the run ends when the
 * returned CS is the interrupted one), and no banner is printed - a sound driver's
 * terminal-count IRQ fires thousands of times in a run.
 *
 * `linear` is the address the vector resolved to; the interpreter enters the module at the
 * selector-relative offset (the descriptor adds the base itself). */
int i386_call_handler(uint32_t linear, uint16_t selector)
{
    int saved = g_cpu_quiet, ok;
    g_cpu_quiet = 1;
    ok = run_cpu(linear - dos32_seg_base(selector), selector, 4);
    g_cpu_quiet = saved;
    return ok;
}

/* Real-mode code: a 16-bit code segment (the input module the program copies into a DOS
 * block is a real-mode INT 15h hook, so its default operand and address size are 2). */
int i386_call_far16(uint32_t offset, uint16_t selector)
{
    return run_cpu(offset, selector, 2);
}

/* ---- the whole-program run -------------------------------------------------------
 * The translation is a set of C bodies: entering one logs ENTRY(body start), a call is
 * call_near(), a transfer out of the body is a tail transfer (g_tail) and a RET returns
 * from the C function.  This runs the same program from the same bytes, so it has to
 * reproduce those four facts - which body is executing, when a transfer enters another
 * one, and when the top-level body returns - because that is what the entry trace and
 * the per-function harness compare.
 *
 * Guest time passes at the emitter's poll sites (a host_poll() at a loop-head label),
 * no more and no less: a poll anywhere else moves the tick stream and every hash would
 * then differ for a model reason instead of a translation bug.
 */
#define BODY_STACK 256

typedef struct {
    int      replay;                 /* stop at the first return at depth 0 */
    int      depth;
    uint32_t start[BODY_STACK], end[BODY_STACK];
} runctx;

static cpu *g_active_cpu;           /* the run in progress, for oracle_flush_state() */
static uint8_t *g_body_seen;        /* --state-dir: a fixture per body, at its first entry */

void oracle_flush_state(void)
{
    if (g_active_cpu) cpu_store(g_active_cpu);
}

/* Enter the body that contains `target`: log the entry the way ENTRY() does (the body's
 * start, with g_entry naming a mid-body target) and record a fixture for it if asked. */
static void body_enter(cpu *c, runctx *r, uint32_t target, int is_call)
{
    const oracle_body *b = oracle_body_for(target);
    if (is_call) {
        if (r->depth + 1 >= BODY_STACK) {
            fprintf(stderr, "oracle: body nesting deeper than %d at %08x\n", BODY_STACK, target);
            exit(9);
        }
        r->depth++;
    }
    if (!b) {
        /* the translation reports exactly this (bad_call) and stops: an address no
         * emitted body covers is a divergence, not something to run on */
        unsigned k;
        fprintf(stderr, "oracle: entry %08x is not a body (call=%d tr=%d cs=%04x eip=%08x"
                " target-cs=%04x)\n", target, is_call, (int)c->tr,
                (unsigned)c->s[S_CS], (unsigned)c->eip, (unsigned)c->s[S_CS]);
        for (k = 0; k < 6 && k < g_ring_n; k++) {
            unsigned j = (g_ring_n - 1 - k) % CPU_RING;
            fprintf(stderr, "oracle:   %04x:%08x  %02x %02x %02x %02x\n", g_ring[j].cs,
                    (unsigned)g_ring[j].eip, g_ring[j].b[0], g_ring[j].b[1],
                    g_ring[j].b[2], g_ring[j].b[3]);
        }
        bad_call(target);
        return;
    }
    r->start[r->depth] = b->start;
    r->end[r->depth] = b->end;
    cpu_store(c);                   /* the entry trace and any fixture see the CPU */
    g_entry = (target != b->start) ? target : 0;
    guest_entry(b->start);
    g_entry = 0;
    if (!g_body_seen) {
        g_body_seen = (uint8_t *)calloc(g_oracle_body_count ? g_oracle_body_count : 1, 1);
    }
    {
        ptrdiff_t i = b - g_oracle_bodies;
        if (g_body_seen && i >= 0 && (size_t)i < g_oracle_body_count && !g_body_seen[i]) {
            g_body_seen[i] = 1;
            g_body_seen_n++;
            oracle_record_entry(b->start);
        }
    }
}

/* The loop.  Returns when the top-level body returns (1) or the interpreter stopped (0). */
static int run_loop(cpu *c, runctx *r)
{
    for (;;) {
        uint32_t lin = sbase(c, S_CS) + c->eip;

        /* The one address the machine owns: the BIOS tick vector 08h chains into.  The
         * stand-in advances the tick, delivers INT 1Ch, sends the EOI and performs the
         * IRET the BIOS would - i.e. it writes the *machine* registers, so the interpreter
         * has to take them back before it returns: measured, an IRET emulated that way was
         * undone by the cpu_store() at the end of the run and every chained tick handed the
         * interrupted code a stack pointer twelve bytes short. */
        if (lin == MACHINE_BIOS_TICK) {
            cpu_store(c);                   /* the stand-in reads the machine's registers */
            guest_machine_handler(lin);
            cpu_reload(c);
            return 1;
        }
        if (oracle_is_poll_site(lin)) {
            guest_pc(lin);              /* what a delivered interrupt pushes as its EIP */
            cpu_store(c);               /* the models read and write g_regs */
            host_poll();
            cpu_reload(c);
        }
        if (!step(c)) return 0;

        switch (c->tr) {
            case TR_CALL:
                body_enter(c, r, sbase(c, S_CS) + c->eip, 1);
                break;
            case TR_JUMP: {
                uint32_t t = sbase(c, S_CS) + c->eip;
                if (t == MACHINE_BIOS_TICK) break;                            /* handled above */
                /* A jump inside the body this frame is running is a goto; a jump to the
                 * start of *another* body is a tail transfer and an entry, even when that
                 * address happens to lie inside this body's range.  The ranges come from
                 * the emitter's g_fns[], and a body it had to *cut short* stays "one body"
                 * for the emitted C but hands over with call_near() - so the range alone
                 * swallows the hand-over: measured, the entry sequences parted at
                 * 0x29C58 -> 0x29C67 (translation, where fn_00029C67 is its own body)
                 * against 0x29C58 -> 0x29C9E (the oracle, which ran the hand-over as a
                 * goto and only logged the jump out of the loop). */
                const oracle_body *tb = oracle_body_for(t);
                if (tb && tb->start == r->start[r->depth]) break;              /* a goto */
                body_enter(c, r, t, 0);
                break;
            }
            case TR_RET:
                if (r->depth <= 0) return 1;
                r->depth--;
                break;
            default:
                break;
        }
        /* A body the emitter had to cut short hands the rest over with a tail transfer
         * (`g_tail = X; return;`), so in the translation a *fall-through* into the start of
         * another body still begins an entry there.  The bytes do not change, so the
         * interpreter has to look at the boundary itself: measured at 0x29C58, where the
         * cut body ends at 0x29C67 - the translation logs an entry, the guest keeps
         * executing, and every occurrence cost four entries of drift. */
        if (c->tr == TR_NONE) {
            uint32_t t = sbase(c, S_CS) + c->eip;
            const oracle_body *tb = oracle_body_for(t);
            if (tb && tb->start == t && t != r->start[r->depth]) body_enter(c, r, t, 0);
        }
        if ((long)g_steps >= g_budget) {
            cpu_stop(c, "step budget exhausted");
            return 0;
        }
    }
}

static void run_begin(cpu *c, uint32_t target, uint16_t selector, runctx *r)
{
    memset(r, 0, sizeof *r);
    r->replay = 1;
    budget_init();
    g_steps = 0;
    cpu_load(c, target, selector);
    c->program = 1;
    c->def_os = c->def_as = 4;
    g_active_cpu = c;
    body_enter(c, r, target, 0);
}

/* The whole program, booted the way the translation boots it (flat CS, ESP from the LE
 * header, the entry thunk at 0x63978).  Never returns: the program ends through
 * INT 21h 4Ch like any DOS process. */
int i386_run_program(uint32_t entry)
{
    cpu c;
    runctx r;

    trace_env();
    run_begin(&c, entry, R16(0x102), &r);
    r.replay = 0;
    fprintf(stderr, "oracle: entry %08x esp=%08x cs=%04x (the interpreted program)\n",
            entry, c.r[ESP], (unsigned)c.s[S_CS]);
    run_loop(&c, &r);
    cpu_store(&c);
    g_active_cpu = 0;
    fprintf(stderr, "oracle: the entry body returned at %08x:%08x\n",
            (unsigned)c.s[S_CS], (unsigned)c.eip);
    return 1;
}

/* A second LE image running on the same machine (PLAYGDV.EXE, the .GDV cutscene player).
 * There is no translation of it and no body table, so none of the entry tracking above
 * applies: the point is the state the program produces (the mode 13h page it decodes a
 * frame into), not a body-by-body comparison.  Two things still have to be true for it to
 * run: the machine's services are delivered (host_poll() does that) and guest time moves -
 * the player paces its frames by reading the DOS clock until the hundredths change, so a
 * frozen clock is an endless spin.  The emitter's poll sites are SLIPSTRM's, so a backward
 * branch stands in for the loop head it would have marked. */
int i386_run_foreign(uint32_t entry)
{
    cpu c;

    trace_env();
    budget_init();
    g_steps = 0;
    cpu_load(&c, entry, R16(0x102));
    c.program = 1;
    c.def_os = c.def_as = 4;
    g_active_cpu = &c;
    fprintf(stderr, "oracle: entry %08x esp=%08x cs=%04x (an image the translation does not know)\n",
            entry, c.r[ESP], (unsigned)c.s[S_CS]);

    for (;;) {
        uint32_t lin = sbase(&c, S_CS) + c.eip;
        if (lin == MACHINE_BIOS_TICK) {
            cpu_store(&c);
            guest_machine_handler(lin);
            cpu_reload(&c);
        } else if (!step(&c)) {
            break;
        } else if ((sbase(&c, S_CS) + c.eip) < lin) {
            guest_pc(lin);
            cpu_store(&c);
            host_poll();
            cpu_reload(&c);
        }
        if ((long)g_steps >= g_budget) {
            cpu_stop(&c, "step budget exhausted");
            break;
        }
    }
    cpu_store(&c);
    g_active_cpu = 0;
    return 1;
}

/* One function (or one interrupt handler) from the current machine state: run until the
 * body it was entered at returns - the translation's call_near() returning.  Returns 1
 * when it returned, 0 when the interpreter stopped first.
 *
 * The generated enter() asks guest_machine_handler() before it looks for a body, so an
 * interrupt the machine owns (vector 08h's chained BIOS tick, 0xFFEA5) is answered by the
 * stand-in instead of being run: measured, the oracle used to stop here with "call to
 * 0x000ffea5, which is not inside any translated function" as soon as the first timer
 * tick was delivered. */
int i386_enter(uint32_t entry)
{
    return i386_enter_seg(entry, R16(0x102));
}

/* Enter a handler with the selector its gate names.  A hardware interrupt enters the
 * handler's *own* code selector while the frame on the stack carries the interrupted one;
 * a driver module installed its handler through INT 31h 0205h with its own selector, so
 * delivery has to pass it here or the module's code runs under the flat client CS. */
int i386_enter_seg(uint32_t entry, uint16_t selector)
{
    cpu c;
    runctx r;
    int ok;

    if (guest_machine_handler(entry)) return 1;
    run_begin(&c, entry, selector, &r);
    ok = run_loop(&c, &r);
    cpu_store(&c);
    g_active_cpu = 0;
    if (env_flag(&g_trace_enter_on, "SLIP_TRACE_ENTER"))
        fprintf(stderr, "enter: %08x ended at %04x:%08x esp=%08x (ok=%d depth=%d)\n",
                entry, (unsigned)c.s[S_CS], (unsigned)c.eip, (unsigned)c.r[ESP], ok, r.depth);
    return ok;
}

