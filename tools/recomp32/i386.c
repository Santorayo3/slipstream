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
#define F_USER (F_CF | F_PF | F_AF | F_ZF | F_SF | F_TF | F_IF | F_DF | F_OF | 0x2u)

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
} cpu;

static int          g_trace;     /* SLIP_TRACE_CPU=n: print n instructions */
static int          g_trace_regs;/* SLIP_TRACE_REGS=1: ... with the register file */
static uint32_t     g_trace_lo, g_trace_hi; /* SLIP_TRACE_CPU_AT=lo:hi: only this range */
static int          g_trace_at;  /* 1 when the range filter is armed */
static long         g_budget;    /* SLIP_CPU_STEPS=n */
static unsigned long g_steps;

#define CPU_RING 16
static struct { uint16_t cs; uint32_t eip; uint8_t b[4]; } g_ring[CPU_RING];
static unsigned g_ring_n;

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
            if (g_trace <= 0) g_trace = 200;    /* the filter is the budget */
        }
    }
    e = getenv("SLIP_CPU_STEPS");
    g_budget = e ? atol(e) : 20000000L;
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
         | (R8(0x209) ? F_IF : 0) | (R8(0x20a) ? F_DF : 0) | (R8(0x20b) ? F_OF : 0) | 0x2u;
    c->eip = offset;
    c->os = 4;
    c->as = 4;
    c->seg = -1;
    c->depth = 1;
    c->caller_cs = R16(0x102);
}

static void cpu_store(cpu *c)
{
    R32(0x000) = c->r[EAX]; R32(0x004) = c->r[ECX];
    R32(0x008) = c->r[EDX]; R32(0x00c) = c->r[EBX];
    R32(0x010) = c->r[ESP]; R32(0x014) = c->r[EBP];
    R32(0x018) = c->r[ESI]; R32(0x01c) = c->r[EDI];
    R16(0x100) = c->s[S_ES]; R16(0x102) = c->s[S_CS]; R16(0x104) = c->s[S_SS];
    R16(0x106) = c->s[S_DS]; R16(0x108) = c->s[S_FS]; R16(0x10a) = c->s[S_GS];
    R8(0x200) = (c->f & F_CF) ? 1 : 0;
    R8(0x202) = (c->f & F_PF) ? 1 : 0;
    R8(0x204) = (c->f & F_AF) ? 1 : 0;
    R8(0x206) = (c->f & F_ZF) ? 1 : 0;
    R8(0x207) = (c->f & F_SF) ? 1 : 0;
    R8(0x208) = (c->f & F_TF) ? 1 : 0;
    R8(0x209) = (c->f & F_IF) ? 1 : 0;
    R8(0x20a) = (c->f & F_DF) ? 1 : 0;
    R8(0x20b) = (c->f & F_OF) ? 1 : 0;
    R32(0x280) = c->f;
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
        case 1: r = a | b; c->f &= ~(F_CF | F_OF | F_AF); break;
        case 4: r = a & b; c->f &= ~(F_CF | F_OF | F_AF); break;
        case 6: r = a ^ b; c->f &= ~(F_CF | F_OF | F_AF); break;
        case 0: case 2: {
            uint32_t b2 = (b + (op == 2 ? cin : 0u)) & m;
            uint64_t full = (uint64_t)a + (uint64_t)b2;
            r = (uint32_t)full & m;
            c->f &= ~(F_CF | F_OF | F_AF);
            if (full > (uint64_t)m) c->f |= F_CF;
            if ((a ^ r) & (b2 ^ r) & rsign(size)) c->f |= F_OF;
            if ((a ^ b2 ^ r) & 0x10u) c->f |= F_AF;
            break;
        }
        default: {
            uint32_t b2 = (b + (op == 3 ? cin : 0u)) & m;
            r = (a - b2) & m;
            c->f &= ~(F_CF | F_OF | F_AF);
            if ((uint64_t)a < (uint64_t)b2) c->f |= F_CF;
            if ((a ^ b2) & (a ^ r) & rsign(size)) c->f |= F_OF;
            if ((a ^ b2 ^ r) & 0x10u) c->f |= F_AF;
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

    if (!c->rep) cnt = 1;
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
        if (c->rep && (op == 0xa6 || op == 0xa7)) {
            int zf = (c->f & F_ZF) != 0;
            if (c->rep == 3 && !zf) break;
            if (c->rep == 2 && zf) break;
        }
        if (!c->rep) break;
    }
    if (c->rep) {
        if (c->as == 2) c->r[ECX] = (c->r[ECX] & 0xffff0000u) | (cnt & 0xffffu);
        else c->r[ECX] = cnt;
    }
}

/* A DOS/BIOS service runs on the register file the translation uses: sync, call the
 * service, take the results back.  The module's CS/SS/DS do not move. */
static void do_int(cpu *c, uint8_t vector)
{
    uint16_t cs = c->s[S_CS], ss = c->s[S_SS], ds = c->s[S_DS];
    cpu_store(c);
    R16(0x102) = cs; R16(0x104) = ss; R16(0x106) = ds;
    dos_int(vector);
    c->r[EAX] = R32(0x000); c->r[ECX] = R32(0x004);
    c->r[EDX] = R32(0x008); c->r[EBX] = R32(0x00c);
    c->r[ESP] = R32(0x010); c->r[EBP] = R32(0x014);
    c->r[ESI] = R32(0x018); c->r[EDI] = R32(0x01c);
    c->f = (R32(0x280) & F_USER) | 0x2u;
    c->s[S_CS] = cs; c->s[S_SS] = ss; c->s[S_DS] = ds;
}

/* ---- one instruction ---------------------------------------------------------- */
static int step(cpu *c)
{
    uint32_t start_eip = c->eip;
    int os_pref = 0, as_pref = 0;
    uint8_t op;

    g_steps++;
    c->os = 4;
    c->as = 4;
    c->rep = 0;
    c->seg = -1;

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
    int traced = g_trace > 0;
    if (g_trace_at && start_eip >= g_trace_lo && start_eip <= g_trace_hi) traced = 1;
    if (traced) {
        unsigned k = (g_ring_n - 1) % CPU_RING;
        if (g_trace > 0) g_trace--;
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
        case 0x27: case 0x2f: case 0x37: case 0x3f:
            cpu_stop(c, "BCD adjust instruction");
            return 0;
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
            modrm m = dec_modrm(c);
            uint32_t sel = c->s[m.reg & 7];
            if (m.mem) wr(c, m.seg, m.off, 2, sel);
            else set_reg(c, m.rm, 2, sel);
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
        /* ---- nop / xchg eax / cbw / cwd / pushf / popf / sahf / lahf --------- */
        case 0x90: return 1;
        case 0x91: case 0x92: case 0x93: case 0x94: case 0x95: case 0x96: case 0x97: {
            int r = op & 7;
            uint32_t t = c->r[EAX];
            c->r[EAX] = c->r[r];
            c->r[r] = t;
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
        case 0x9c: push(c, c->os, c->f | 0x2u); return 1;
        case 0x9d: c->f = (pop(c, c->os) & F_USER) | 0x2u; return 1;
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
            c->eip = (c->os == 2) ? (pop(c, 2) & 0xffffu) : pop(c, 4);
            c->r[ESP] += extra;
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
            c->s[S_CS] = ncs;
            c->eip = (c->os == 2) ? (nip & 0xffffu) : nip;
            if (ncs == c->caller_cs || --c->depth <= 0) return 0;
            return 1;
        }
        case 0xcc: do_int(c, 3); return 1;
        case 0xcd: do_int(c, (uint8_t)fetch8(c)); return 1;
        case 0xce: if (c->f & F_OF) do_int(c, 4); return 1;
        case 0xcf: {            /* iret */
            uint32_t nip = (c->os == 2) ? pop(c, 2) : pop(c, 4);
            uint16_t ncs = (uint16_t)pop(c, c->os);
            uint32_t nf = (c->os == 2) ? pop(c, 2) : pop(c, 4);
            c->eip = nip;
            c->f = (nf & F_USER) | 0x2u;
            c->s[S_CS] = ncs;
            if (ncs == c->caller_cs || --c->depth <= 0) return 0;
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
            if (take) c->eip = (uint32_t)((int32_t)c->eip + rel);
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
            return 1;
        }
        case 0xeb: {
            int8_t rel = (int8_t)fetch8(c);
            c->eip = (uint32_t)((int32_t)c->eip + rel);
            if (c->os == 2) c->eip &= 0xffffu;
            return 1;
        }
        case 0x9a: {
            uint32_t off = fetch_n(c, c->os);
            uint16_t sel = (uint16_t)fetch_n(c, 2);
            push(c, c->os, c->s[S_CS]);
            push(c, c->os, c->eip);
            c->s[S_CS] = sel;
            c->eip = (c->os == 2) ? (off & 0xffffu) : off;
            c->depth++;
            return 1;
        }
        case 0xea: {
            uint32_t off = fetch_n(c, c->os);
            uint16_t sel = (uint16_t)fetch_n(c, 2);
            c->s[S_CS] = sel;
            c->eip = (c->os == 2) ? (off & 0xffffu) : off;
            return 1;
        }
        /* ---- flags ----------------------------------------------------------- */
        case 0xf5: c->f ^= F_CF; return 1;
        case 0xf8: c->f &= ~F_CF; return 1;
        case 0xf9: c->f |= F_CF; return 1;
        case 0xfa: c->f &= ~F_IF; return 1;
        case 0xfb: c->f |= F_IF; return 1;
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
                        uint32_t n = ((c->r[EDX] & 0xffffu) << 16) | (c->r[EAX] & 0xffffu);
                        uint32_t d = v & 0xffffu;
                        set_reg(c, EAX, 2, n % d);
                        set_reg(c, EDX, 2, n / d);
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
                        set_reg(c, EAX, 2, (uint32_t)(n % d));
                        set_reg(c, EDX, 2, (uint32_t)(n / d));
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
                    return 1;
                }
                case 3: {
                    uint32_t off = rd(c, m.seg, m.off, c->os);
                    uint16_t sel = (uint16_t)rd(c, m.seg, m.off + (uint32_t)c->os, 2);
                    push(c, c->os, c->s[S_CS]);
                    push(c, c->os, c->eip);
                    c->s[S_CS] = sel;
                    c->eip = (c->os == 2) ? (off & 0xffffu) : off;
                    c->depth++;
                    return 1;
                }
                case 4: {
                    uint32_t t = rm_get(c, m, c->os);
                    c->eip = (c->os == 2) ? (t & 0xffffu) : t;
                    return 1;
                }
                case 5: {
                    uint32_t off = rd(c, m.seg, m.off, c->os);
                    uint16_t sel = (uint16_t)rd(c, m.seg, m.off + (uint32_t)c->os, 2);
                    c->s[S_CS] = sel;
                    c->eip = (c->os == 2) ? (off & 0xffffu) : off;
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
                }
                return 1;
            }
            if (op2 >= 0x90 && op2 <= 0x9f) {
                modrm m = dec_modrm(c);
                rm_set(c, m, 1, cond(c, op2 & 0xf) ? 1u : 0u);
                return 1;
            }
            switch (op2) {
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
                case 0xb2: case 0xb3: case 0xb4: case 0xb5: {   /* lss/lds/lfs/lgs */
                    modrm m = dec_modrm(c);
                    uint32_t off = rd(c, m.seg, m.off, c->os);
                    uint16_t sel = (uint16_t)rd(c, m.seg, m.off + (uint32_t)c->os, 2);
                    set_reg(c, m.reg, c->os, off);
                    c->s[(op2 == 0xb2) ? S_SS : (op2 == 0xb3) ? S_DS
                         : (op2 == 0xb4) ? S_FS : S_GS] = sel;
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
                    char buf[48];
                    snprintf(buf, sizeof buf, "opcode 0f %02x", op2);
                    cpu_stop(c, buf);
                    return 0;
                }
            }
        }
        default: {
            char buf[48];
            snprintf(buf, sizeof buf, "opcode %02x", op);
            cpu_stop(c, buf);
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
    fprintf(stderr, "cpu: enter %04x:%08x eax=%08x ebx=%08x ecx=%08x edx=%08x esi=%08x"
            " edi=%08x esp=%08x ds=%04x fs=%04x%s\n", selector, (unsigned)offset, c.r[EAX],
            c.r[EBX], c.r[ECX], c.r[EDX], c.r[ESI], c.r[EDI], c.r[ESP], c.s[S_DS], c.s[S_FS],
            opsize == 2 ? " (16-bit)" : "");
    while (step(&c)) {
        if ((long)g_steps >= g_budget) cpu_stop(&c, "step budget exhausted");
    }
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

/* Real-mode code: a 16-bit code segment (the input module the program copies into a DOS
 * block is a real-mode INT 15h hook, so its default operand and address size are 2). */
int i386_call_far16(uint32_t offset, uint16_t selector)
{
    return run_cpu(offset, selector, 2);
}
