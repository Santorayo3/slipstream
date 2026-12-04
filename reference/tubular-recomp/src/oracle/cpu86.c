/*
 * cpu86.c - real-mode 8086/186 interpreter: the ground truth for the recompiled code.
 *
 * The game is a small-model 16-bit program: one code segment, all offsets 16 bit, no
 * protected mode, no 32-bit operand.  The interpreter therefore only implements what
 * the disassembly of PART1/PART2 actually contains and fails loudly on anything else;
 * a silent approximation would make the differential worthless.
 *
 * Two deliberate differences from a real PC, both to match the recompiled model:
 *
 *  * An interrupt delivered by the runtime (int 8 / int 9) does not push FLAGS:CS:IP.
 *    machine.c calls the handler like a near function and the handler's IRET returns,
 *    so the guest-visible stack effect is the same as on hardware.
 *  * POPF updates the IF flag byte but not g_iflag, exactly like the generated code
 *    (EmitC only turns g_iflag into an explicit CLI/STI statement).
 *
 * AF (the auxiliary carry) is implemented for real.  Ghidra's x86 language does not
 * compute it ("# AF not implemented" in ia.sinc), so this is where the oracle earns its
 * keep: AAA/AAS/DAA/DAS and PUSHF read a flag the recompiler currently never writes.
 */
#include "cpu16.h"
#include "cpu86.h"
#include "cheat.h"
#include <stdio.h>
#include <stdlib.h>
#include <stdarg.h>
#include <string.h>
#include <setjmp.h>

extern jmp_buf g_exit_jmp;
extern int g_exit_code;

/* Debug aids for bringing the interpreter up and for pinning a divergence:
 *   CPU86_TRACE=N     trace the first N instructions to stderr
 *   CPU86_MAXINS=N    longjmp out (with a machine state dump) after N instructions
 * Both are read at cpu86_set_entry(), so they cannot disturb a normal run. */
static unsigned long trace_end;
static unsigned long trace_from;
static unsigned long max_insns;
/* ORACLE_CHEAT_HOOKS=1 makes the interpreter apply the port's level-select hooks at
 * the same two instructions the generated build patches (docs/oracle.md).  The hooks
 * themselves are inert unless the overlay asked for a level, which it only does when
 * cheat_available() is 1 - so a normal oracle run is unchanged. */
static int cheat_hooks;
static uint32_t dump_at = 0xffffffffu;
static uint32_t dump_addr;
static int dump_len;
static int dumped;

/* CPU86_DUMP_AT=65 CPU86_DUMP_MEM=5580:0:32 prints guest memory at the first arrival
 * at that code offset; CPU86_DUMP_AT is a code offset (hex). */
static void debug_dump(uint16_t insn_start)
{
    if (dumped || dump_at == 0xffffffffu || insn_start != dump_at) return;
    dumped = 1;
    fprintf(stderr, "dump at %04x: ", (unsigned)insn_start);
    for (int i = 0; i < dump_len; i++)
        fprintf(stderr, "%02x", mem_read8(dump_addr + (uint32_t)i));
    fprintf(stderr, "\n");
}

/* ------------------------------------------------------------- registers --- */
/* same layout as cpu16.h / Ghidra: AX CX DX BX SP BP SI DI, then the segments */
#define AL  R8(0x000)
#define AH  R8(0x001)
#define AX  R16(0x000)
#define CX  R16(0x004)
#define DX  R16(0x008)
#define BX  R16(0x00c)
#define SP  R16(0x010)
#define BP  R16(0x014)
#define SI  R16(0x018)
#define DI  R16(0x01c)

#define ESv R16(0x100)
#define CSv R16(0x102)
#define SSv R16(0x104)
#define DSv R16(0x106)

#define CF  R8(0x200)
#define PF  R8(0x202)
#define AF  R8(0x204)
#define ZF  R8(0x206)
#define SF  R8(0x207)
#define TF  R8(0x208)
#define IFv R8(0x209)
#define DF  R8(0x20a)
#define OF  R8(0x20b)
#define NT  R8(0x20d)
#define FLS R16(0x280)   /* the packed FLAGS register Ghidra uses for PUSHF/POPF */

uint16_t cpu86_ip;
unsigned long cpu86_insns;

static const unsigned char *poll_map;
static int inject_level;
/* state of a per-function replay (cpu86_replay): see there */
static int replay_active;
static int replay_depth;
static int replay_stop;

static void replay_note_call(void)
{
    if (replay_active && inject_level == 0) replay_depth++;
}

/* the replay is over when this RET/IRET returns from the function itself */
static void replay_note_ret(int is_iret)
{
    if (!replay_active || inject_level != 0) return;
    if (!is_iret && replay_depth > 0) { replay_depth--; return; }
    replay_stop = 1;
}
static uint16_t cur_fn = 0xffff;      /* the function whose entry we are in */
static char errbuf[160];

static int at_poll_site(uint16_t off);
static int at_func_entry(uint16_t off);

const char *cpu86_error(void) { return errbuf; }

static int fail(const char *fmt, ...)
{
    va_list ap;
    va_start(ap, fmt);
    vsnprintf(errbuf, sizeof errbuf, fmt, ap);
    va_end(ap);
    return -1;
}

/* ------------------------------------------------------------------ fetch --- */
static uint32_t lin(uint16_t seg, uint16_t off)
{
    return ((uint32_t)seg << 4) + off;
}

static uint8_t fetch8(void)
{
    uint8_t v = mem_read8(lin(CSv, cpu86_ip));
    cpu86_ip++;
    return v;
}

static uint16_t fetch16(void)
{
    uint16_t lo = fetch8();
    return (uint16_t)(lo | ((uint16_t)fetch8() << 8));
}

/* ------------------------------------------------------------- registers --- */
static uint16_t reg16(int i) { return R16(0x000 + 4 * i); }
static void set_reg16(int i, uint16_t v) { R16(0x000 + 4 * i) = v; }
static uint8_t reg8(int i) { return R8(i < 4 ? 4 * i : 4 * (i - 4) + 1); }
static void set_reg8(int i, uint8_t v) { R8(i < 4 ? 4 * i : 4 * (i - 4) + 1) = v; }
static uint16_t get_seg(int i) { return R16(0x100 + 2 * i); }
static void set_seg(int i, uint16_t v) { R16(0x100 + 2 * i) = v; }

static void push16(uint16_t v)
{
    uint16_t sp = (uint16_t)(SP - 2);
    SP = sp;
    mem_write16(lin(SSv, sp), v);
}

static uint16_t pop16(void)
{
    uint16_t sp = SP;
    uint16_t v = mem_read16(lin(SSv, sp));
    SP = (uint16_t)(sp + 2);
    return v;
}

/* ---------------------------------------------------------------- flags --- */
static uint8_t parity8(uint8_t v)
{
    v ^= (uint8_t)(v >> 4);
    v ^= (uint8_t)(v >> 2);
    v ^= (uint8_t)(v >> 1);
    return (uint8_t)((~v) & 1);
}

static void szp8(uint8_t v)
{
    ZF = (uint8_t)(v == 0);
    SF = (uint8_t)((v & 0x80) != 0);
    PF = parity8(v);
}

static void szp16(uint16_t v)
{
    ZF = (uint8_t)(v == 0);
    SF = (uint8_t)((v & 0x8000) != 0);
    PF = parity8((uint8_t)v);
}

static uint16_t pack_flags(void)
{
    uint16_t v = (uint16_t)((NT ? 0x4000 : 0) | (OF ? 0x0800 : 0) | (DF ? 0x0400 : 0)
                          | (IFv ? 0x0200 : 0) | (TF ? 0x0100 : 0) | (SF ? 0x0080 : 0)
                          | (ZF ? 0x0040 : 0) | (AF ? 0x0010 : 0) | (PF ? 0x0004 : 0)
                          | (CF ? 0x0001 : 0));
    FLS = v;
    return v;
}

static void unpack_flags(uint16_t v)
{
    FLS = v;
    NT = (uint8_t)((v & 0x4000) != 0);
    OF = (uint8_t)((v & 0x0800) != 0);
    DF = (uint8_t)((v & 0x0400) != 0);
    IFv = (uint8_t)((v & 0x0200) != 0);
    TF = (uint8_t)((v & 0x0100) != 0);
    SF = (uint8_t)((v & 0x0080) != 0);
    ZF = (uint8_t)((v & 0x0040) != 0);
    AF = (uint8_t)((v & 0x0010) != 0);
    PF = (uint8_t)((v & 0x0004) != 0);
    CF = (uint8_t)((v & 0x0001) != 0);
}

/* ------------------------------------------------------------------- ALU --- */
/* kind: 0 ADD, 1 OR, 2 ADC, 3 SBB, 4 AND, 5 SUB, 6 XOR, 7 CMP */
static uint8_t alu8(int kind, uint8_t a, uint8_t b)
{
    unsigned r;
    switch (kind) {
    case 0:
        r = (unsigned)a + b;
        CF = (uint8_t)(r > 0xff);
        OF = (uint8_t)(((a ^ r) & (b ^ r) & 0x80) != 0);
        AF = (uint8_t)(((a ^ b ^ r) & 0x10) != 0);
        break;
    case 2:
        r = (unsigned)a + b + CF;
        CF = (uint8_t)(r > 0xff);
        OF = (uint8_t)(((a ^ r) & (b ^ r) & 0x80) != 0);
        AF = (uint8_t)(((a ^ b ^ r) & 0x10) != 0);
        break;
    case 1:
    case 4:
    case 6:
        r = kind == 1 ? (unsigned)(a | b) : kind == 4 ? (unsigned)(a & b) : (unsigned)(a ^ b);
        CF = 0;
        OF = 0;
        break;
    default: {
        int s = (int)a - (int)b - (kind == 3 ? (int)CF : 0);
        CF = (uint8_t)(s < 0);
        OF = (uint8_t)(((a ^ b) & (a ^ (uint8_t)s) & 0x80) != 0);
        AF = (uint8_t)(((a ^ b ^ s) & 0x10) != 0);
        r = (unsigned)s;
        break;
    }
    }
    szp8((uint8_t)r);
    return (uint8_t)r;
}

static uint16_t alu16(int kind, uint16_t a, uint16_t b)
{
    unsigned r;
    switch (kind) {
    case 0:
        r = (unsigned)a + b;
        CF = (uint8_t)(r > 0xffff);
        OF = (uint8_t)(((a ^ r) & (b ^ r) & 0x8000) != 0);
        AF = (uint8_t)(((a ^ b ^ r) & 0x10) != 0);
        break;
    case 2:
        r = (unsigned)a + b + CF;
        CF = (uint8_t)(r > 0xffff);
        OF = (uint8_t)(((a ^ r) & (b ^ r) & 0x8000) != 0);
        AF = (uint8_t)(((a ^ b ^ r) & 0x10) != 0);
        break;
    case 1:
    case 4:
    case 6:
        r = kind == 1 ? (unsigned)(a | b) : kind == 4 ? (unsigned)(a & b) : (unsigned)(a ^ b);
        CF = 0;
        OF = 0;
        break;
    default: {
        int s = (int)a - (int)b - (kind == 3 ? (int)CF : 0);
        CF = (uint8_t)(s < 0);
        OF = (uint8_t)(((a ^ b) & (a ^ (uint16_t)s) & 0x8000) != 0);
        AF = (uint8_t)(((a ^ b ^ s) & 0x10) != 0);
        r = (unsigned)s;
        break;
    }
    }
    szp16((uint16_t)r);
    return (uint16_t)r;
}

static uint8_t incdec8(uint8_t v, int dec)
{
    uint8_t cf = CF;
    uint8_t r = alu8(dec ? 5 : 0, v, 1);
    CF = cf;
    return r;
}

static uint16_t incdec16(uint16_t v, int dec)
{
    uint8_t cf = CF;
    uint16_t r = alu16(dec ? 5 : 0, v, 1);
    CF = cf;
    return r;
}

/* ---------------------------------------------------------------- shifts --- */
static uint8_t rol8(uint8_t v, unsigned n)
{
    n &= 7;
    if (!n) return v;
    uint8_t r = (uint8_t)((v << n) | (v >> (8 - n)));
    CF = (uint8_t)(r & 1);
    if (n == 1) OF = (uint8_t)(((r >> 7) & 1) ^ CF);
    return r;
}

static uint8_t ror8(uint8_t v, unsigned n)
{
    n &= 7;
    if (!n) return v;
    uint8_t r = (uint8_t)((v >> n) | (v << (8 - n)));
    CF = (uint8_t)((r >> 7) & 1);
    if (n == 1) OF = (uint8_t)(((r >> 7) & 1) ^ ((r >> 6) & 1));
    return r;
}

static uint8_t shl8(uint8_t v, unsigned n)
{
    n &= 0x1f;
    if (!n) return v;
    uint8_t cf = 0;
    uint8_t r = 0;
    if (n <= 8) {
        unsigned w = (unsigned)v << n;
        cf = (uint8_t)((w >> 8) & 1);
        r = (uint8_t)w;
    }
    if (n == 1) OF = (uint8_t)(((r >> 7) & 1) ^ cf);
    CF = cf;
    szp8(r);
    return r;
}

static uint8_t shr8(uint8_t v, unsigned n)
{
    n &= 0x1f;
    if (!n) return v;
    uint8_t cf = n <= 8 ? (uint8_t)((v >> (n - 1)) & 1) : 0;
    uint8_t r = n >= 8 ? 0 : (uint8_t)(v >> n);
    if (n == 1) OF = (uint8_t)((v >> 7) & 1);
    CF = cf;
    szp8(r);
    return r;
}

static uint8_t sar8(uint8_t v, unsigned n)
{
    n &= 0x1f;
    if (!n) return v;
    uint8_t cf = n <= 8 ? (uint8_t)((v >> (n - 1)) & 1) : (uint8_t)((v >> 7) & 1);
    int r = ((int)(int8_t)v) >> (n > 7 ? 7 : (int)n);
    if (n == 1) OF = 0;
    CF = cf;
    szp8((uint8_t)r);
    return (uint8_t)r;
}

static uint16_t rol16(uint16_t v, unsigned n)
{
    n &= 15;
    if (!n) return v;
    uint16_t r = (uint16_t)((v << n) | (v >> (16 - n)));
    CF = (uint8_t)(r & 1);
    if (n == 1) OF = (uint8_t)(((r >> 15) & 1) ^ CF);
    return r;
}

static uint16_t ror16(uint16_t v, unsigned n)
{
    n &= 15;
    if (!n) return v;
    uint16_t r = (uint16_t)((v >> n) | (v << (16 - n)));
    CF = (uint8_t)((r >> 15) & 1);
    if (n == 1) OF = (uint8_t)(((r >> 15) & 1) ^ ((r >> 14) & 1));
    return r;
}

static uint16_t shl16(uint16_t v, unsigned n)
{
    n &= 0x1f;
    if (!n) return v;
    uint16_t cf = 0;
    uint16_t r = 0;
    if (n <= 16) {
        uint32_t w = (uint32_t)v << n;
        cf = (uint16_t)((w >> 16) & 1);
        r = (uint16_t)w;
    }
    if (n == 1) OF = (uint8_t)(((r >> 15) & 1) ^ cf);
    CF = (uint8_t)cf;
    szp16(r);
    return r;
}

static uint16_t shr16(uint16_t v, unsigned n)
{
    n &= 0x1f;
    if (!n) return v;
    uint8_t cf = n <= 16 ? (uint8_t)((v >> (n - 1)) & 1) : 0;
    uint16_t r = n >= 16 ? 0 : (uint16_t)(v >> n);
    if (n == 1) OF = (uint8_t)((v >> 15) & 1);
    CF = cf;
    szp16(r);
    return r;
}

static uint16_t sar16(uint16_t v, unsigned n)
{
    n &= 0x1f;
    if (!n) return v;
    uint8_t cf = n <= 16 ? (uint8_t)((v >> (n - 1)) & 1) : (uint8_t)((v >> 15) & 1);
    int r = ((int)(int16_t)v) >> (n > 15 ? 15 : (int)n);
    if (n == 1) OF = 0;
    CF = cf;
    szp16((uint16_t)r);
    return (uint16_t)r;
}

/* ------------------------------------------------------------ addressing --- */
typedef struct {
    int is_reg;
    int reg;
    uint16_t seg;
    uint16_t off;
} EA;

/* seg_ovr: -1, or the index of the overriding segment register (0 ES 1 CS 2 SS 3 DS) */
static void decode_ea(uint8_t modrm, int *regf, EA *ea, int seg_ovr)
{
    int mod = (modrm >> 6) & 3;
    int rm = modrm & 7;
    *regf = (modrm >> 3) & 7;
    ea->is_reg = 0;
    if (mod == 3) {
        ea->is_reg = 1;
        ea->reg = rm;
        return;
    }
    uint16_t base = 0;
    int dseg = 3;                       /* DS */
    switch (rm) {
    case 0: base = (uint16_t)(BX + SI); break;
    case 1: base = (uint16_t)(BX + DI); break;
    case 2: base = (uint16_t)(BP + SI); dseg = 2; break;
    case 3: base = (uint16_t)(BP + DI); dseg = 2; break;
    case 4: base = SI; break;
    case 5: base = DI; break;
    case 6:
        if (mod == 0) base = fetch16();
        else { base = BP; dseg = 2; }
        break;
    case 7: base = BX; break;
    }
    if (mod == 1) base = (uint16_t)(base + (uint16_t)(int8_t)fetch8());
    else if (mod == 2) base = (uint16_t)(base + fetch16());
    ea->off = base;
    ea->seg = get_seg(seg_ovr >= 0 ? seg_ovr : dseg);
}

static uint8_t ea_rd8(EA *ea)
{
    return ea->is_reg ? reg8(ea->reg) : mem_read8(lin(ea->seg, ea->off));
}

static uint16_t ea_rd16(EA *ea)
{
    return ea->is_reg ? reg16(ea->reg) : mem_read16(lin(ea->seg, ea->off));
}

static void ea_wr8(EA *ea, uint8_t v)
{
    if (ea->is_reg) set_reg8(ea->reg, v);
    else mem_write8(lin(ea->seg, ea->off), v);
}

static void ea_wr16(EA *ea, uint16_t v)
{
    if (ea->is_reg) set_reg16(ea->reg, v);
    else mem_write16(lin(ea->seg, ea->off), v);
}

/* CMP (kind 7) sets the flags and stores nothing. */
static void alu_ea8(EA *ea, int kind, uint8_t a, uint8_t b)
{
    uint8_t r = alu8(kind, a, b);
    if (kind != 7) ea_wr8(ea, r);
}

static void alu_ea16(EA *ea, int kind, uint16_t a, uint16_t b)
{
    uint16_t r = alu16(kind, a, b);
    if (kind != 7) ea_wr16(ea, r);
}

/* ------------------------------------------------------------ conditions --- */
static int jcc_taken(int cc)
{
    switch (cc & 0x0f) {
    case 0x0: return OF;
    case 0x1: return !OF;
    case 0x2: return CF;
    case 0x3: return !CF;
    case 0x4: return ZF;
    case 0x5: return !ZF;
    case 0x6: return CF || ZF;
    case 0x7: return !CF && !ZF;
    case 0x8: return SF;
    case 0x9: return !SF;
    case 0xa: return PF;
    case 0xb: return !PF;
    case 0xc: return SF != OF;
    case 0xd: return SF == OF;
    case 0xe: return ZF || (SF != OF);
    default:  return !ZF && (SF == OF);
    }
}

/* --------------------------------------------------------------- strings --- */
/* op: 0 MOVS, 1 LODS, 2 STOS, 3 CMPS, 4 SCAS, 5 INS, 6 OUTS
 *
 * EmitC lowers a REP string instruction to a C loop whose head is the instruction
 * itself, so the generated code calls host_poll() once per element (and once more for
 * the final CX == 0 test).  The interpreter must spend exactly the same virtual time:
 * without this the VRAM clear at 0000:050c finished "instantly" and every later frame
 * boundary was shifted. */
static void string_op(int op, int w, int rep, uint16_t insn_addr)
{
    int dir = DF ? -1 : 1;
    unsigned n = rep ? CX : 1;
    int poll = rep && at_poll_site(insn_addr);
    if (rep && n == 0) return;
    for (unsigned i = 0; i < n; i++) {
        if (poll && i > 0) host_poll();
        uint16_t srcseg = get_seg(3);
        switch (op) {
        case 0: {
            uint16_t v = w ? mem_read16(lin(srcseg, SI)) : mem_read8(lin(srcseg, SI));
            if (w) mem_write16(lin(ESv, DI), v); else mem_write8(lin(ESv, DI), (uint8_t)v);
            SI = (uint16_t)(SI + dir * (w ? 2 : 1));
            DI = (uint16_t)(DI + dir * (w ? 2 : 1));
            break;
        }
        case 1: {
            uint16_t v = w ? mem_read16(lin(srcseg, SI)) : mem_read8(lin(srcseg, SI));
            if (w) AX = v; else { AL = (uint8_t)v; }
            SI = (uint16_t)(SI + dir * (w ? 2 : 1));
            break;
        }
        case 2: {
            if (w) mem_write16(lin(ESv, DI), AX); else mem_write8(lin(ESv, DI), AL);
            DI = (uint16_t)(DI + dir * (w ? 2 : 1));
            break;
        }
        case 3: {
            uint16_t a = w ? mem_read16(lin(srcseg, SI)) : mem_read8(lin(srcseg, SI));
            uint16_t b = w ? mem_read16(lin(ESv, DI)) : mem_read8(lin(ESv, DI));
            if (w) alu16(7, a, b); else alu8(7, (uint8_t)a, (uint8_t)b);
            SI = (uint16_t)(SI + dir * (w ? 2 : 1));
            DI = (uint16_t)(DI + dir * (w ? 2 : 1));
            break;
        }
        case 4: {
            uint16_t a = w ? AX : AL;
            uint16_t b = w ? mem_read16(lin(ESv, DI)) : mem_read8(lin(ESv, DI));
            if (w) alu16(7, a, b); else alu8(7, (uint8_t)a, (uint8_t)b);
            DI = (uint16_t)(DI + dir * (w ? 2 : 1));
            break;
        }
        case 5: {
            if (w) {
                uint16_t lo = port_in(DX), hi = port_in((uint16_t)(DX + 1));
                mem_write16(lin(ESv, DI), (uint16_t)(lo | (hi << 8)));
            }
            else mem_write8(lin(ESv, DI), port_in(DX));
            DI = (uint16_t)(DI + dir * (w ? 2 : 1));
            break;
        }
        default: {
            if (w) {
                uint16_t v = mem_read16(lin(srcseg, SI));
                port_out(DX, (uint8_t)v);
                port_out((uint16_t)(DX + 1), (uint8_t)(v >> 8));
            }
            else port_out(DX, mem_read8(lin(srcseg, SI)));
            SI = (uint16_t)(SI + dir * (w ? 2 : 1));
            break;
        }
        }
        if (rep) CX--;
        if (rep && (op == 3 || op == 4)) {
            int z = ZF != 0;
            if (rep == 0xf3 && !z) break;    /* REPE: stop when ZF = 0 */
            if (rep == 0xf2 && z) break;     /* REPNE: stop when ZF = 1 */
        }
    }
    /* the generated loop polls once more when it finds CX == 0 */
    if (poll && op != 3 && op != 4) host_poll();
}

/* -------------------------------------------------------------- decoding --- */
static int exec_one(void)
{
    int seg_ovr = -1;
    int rep = 0;
    uint8_t opcode;
    uint16_t insn_start = cpu86_ip;

    debug_dump(insn_start);

    for (;;) {
        opcode = fetch8();
        if (opcode == 0x26) { seg_ovr = 0; continue; }
        if (opcode == 0x2e) { seg_ovr = 1; continue; }
        if (opcode == 0x36) { seg_ovr = 2; continue; }
        if (opcode == 0x3e) { seg_ovr = 3; continue; }
        if (opcode == 0xf0) continue;                     /* LOCK */
        if (opcode == 0xf2 || opcode == 0xf3) { rep = opcode; continue; }
        if (opcode == 0x66 || opcode == 0x67)
            return fail("32-bit prefix %02x at %04x:%04x", opcode, CSv, (uint16_t)(cpu86_ip - 1));
        break;
    }

    /* ALU family 00..3f (the low three bits select the shape) */
    if (opcode < 0x40) {
        int kind = opcode >> 3;
        int shape = opcode & 7;
        if (shape == 6 || shape == 7) {
            switch (opcode) {
            case 0x06: push16(ESv); return 0;
            case 0x07: ESv = pop16(); return 0;
            case 0x0e: push16(CSv); return 0;
            case 0x16: push16(SSv); return 0;
            case 0x17: SSv = pop16(); return 0;
            case 0x1e: push16(DSv); return 0;
            case 0x1f: DSv = pop16(); return 0;
            case 0x27: { /* DAA */
                uint8_t old = AL, oldcf = CF, add = 0;
                if ((old & 0x0f) > 9 || AF) { add = 6; AF = 1; } else AF = 0;
                if (old > 0x99 || oldcf) { add += 0x60; CF = 1; } else CF = 0;
                AL = (uint8_t)(old + add);
                szp8(AL);
                return 0;
            }
            case 0x2f: { /* DAS */
                uint8_t old = AL, oldcf = CF, sub = 0;
                if ((old & 0x0f) > 9 || AF) { sub = 6; AF = 1; } else AF = 0;
                if (old > 0x99 || oldcf) { sub += 0x60; CF = 1; } else CF = 0;
                AL = (uint8_t)(old - sub);
                szp8(AL);
                return 0;
            }
            case 0x37: { /* AAA */
                uint8_t car = (uint8_t)(((AL & 0x0f) > 9) || AF);
                AL = (uint8_t)((AL + 6 * car) & 0x0f);
                AH = (uint8_t)(AH + car);
                CF = AF = car;
                return 0;
            }
            case 0x3f: { /* AAS */
                uint8_t car = (uint8_t)(((AL & 0x0f) > 9) || AF);
                AL = (uint8_t)((AL - 6 * car) & 0x0f);
                AH = (uint8_t)(AH - car);
                CF = AF = car;
                return 0;
            }
            default:
                return fail("unsupported opcode %02x at %04x:%04x", opcode, CSv, (uint16_t)(cpu86_ip - 1));
            }
        }
        if (shape == 4 || shape == 5) {
            if (shape == 4) {
                uint8_t imm = fetch8();
                uint8_t r = alu8(kind, AL, imm);
                if (kind != 7) AL = r;
            }
            else {
                uint16_t imm = fetch16();
                uint16_t r = alu16(kind, AX, imm);
                if (kind != 7) AX = r;
            }
            return 0;
        }
        {
            uint8_t m = fetch8();
            int rf;
            EA ea;
            decode_ea(m, &rf, &ea, seg_ovr);
            if (shape == 0) {
                uint8_t v = ea_rd8(&ea);
                alu_ea8(&ea, kind, v, reg8(rf));
            }
            else if (shape == 1) {
                uint16_t v = ea_rd16(&ea);
                alu_ea16(&ea, kind, v, reg16(rf));
            }
            else if (shape == 2) {
                uint8_t v = reg8(rf);
                uint8_t r = alu8(kind, v, ea_rd8(&ea));
                if (kind != 7) set_reg8(rf, r);
            }
            else {
                uint16_t v = reg16(rf);
                uint16_t r = alu16(kind, v, ea_rd16(&ea));
                if (kind != 7) set_reg16(rf, r);
            }
            return 0;
        }
    }

    switch (opcode) {
    case 0x40: case 0x41: case 0x42: case 0x43:
    case 0x44: case 0x45: case 0x46: case 0x47:
        set_reg16(opcode & 7, incdec16(reg16(opcode & 7), 0));
        return 0;
    case 0x48: case 0x49: case 0x4a: case 0x4b:
    case 0x4c: case 0x4d: case 0x4e: case 0x4f:
        set_reg16(opcode & 7, incdec16(reg16(opcode & 7), 1));
        return 0;

    case 0x50: case 0x51: case 0x52: case 0x53:
    case 0x54: case 0x55: case 0x56: case 0x57:
        push16(reg16(opcode & 7));
        return 0;
    case 0x58: case 0x59: case 0x5a: case 0x5b:
    case 0x5c: case 0x5d: case 0x5e: case 0x5f:
        set_reg16(opcode & 7, pop16());
        return 0;

    case 0x60: { /* PUSHA */
        uint16_t sp0 = SP;
        push16(AX); push16(CX); push16(DX); push16(BX);
        push16(sp0); push16(BP); push16(SI); push16(DI);
        return 0;
    }
    case 0x61: { /* POPA */
        DI = pop16(); SI = pop16(); BP = pop16(); (void)pop16();
        BX = pop16(); DX = pop16(); CX = pop16(); AX = pop16();
        return 0;
    }

    case 0x68: { uint16_t v = fetch16(); push16(v); return 0; }
    case 0x6a: { uint16_t v = (uint16_t)(int16_t)(int8_t)fetch8(); push16(v); return 0; }
    case 0x69: case 0x6b: {
        uint8_t m = fetch8();
        int rf;
        EA ea;
        decode_ea(m, &rf, &ea, seg_ovr);
        int32_t imm = (opcode == 0x69) ? (int32_t)(int16_t)fetch16() : (int32_t)(int8_t)fetch8();
        int32_t p = (int32_t)(int16_t)ea_rd16(&ea) * imm;
        set_reg16(rf, (uint16_t)p);
        CF = OF = (uint8_t)(p != (int32_t)(int16_t)p);
        return 0;
    }
    case 0x6c: string_op(5, 0, rep, insn_start); return 0;
    case 0x6d: string_op(5, 1, rep, insn_start); return 0;
    case 0x6e: string_op(6, 0, rep, insn_start); return 0;
    case 0x6f: string_op(6, 1, rep, insn_start); return 0;

    case 0x70: case 0x71: case 0x72: case 0x73:
    case 0x74: case 0x75: case 0x76: case 0x77:
    case 0x78: case 0x79: case 0x7a: case 0x7b:
    case 0x7c: case 0x7d: case 0x7e: case 0x7f: {
        int8_t d = (int8_t)fetch8();
        if (jcc_taken(opcode & 0x0f)) cpu86_ip = (uint16_t)(cpu86_ip + d);
        return 0;
    }

    case 0x80: case 0x81: case 0x82: case 0x83: {
        uint8_t m = fetch8();
        int rf;
        EA ea;
        decode_ea(m, &rf, &ea, seg_ovr);
        int kind = rf;
        if (opcode == 0x81) {
            uint16_t imm = fetch16();
            uint16_t v = ea_rd16(&ea);
            alu_ea16(&ea, kind, v, imm);
        }
        else if (opcode == 0x83) {
            uint16_t imm = (uint16_t)(int16_t)(int8_t)fetch8();
            uint16_t v = ea_rd16(&ea);
            alu_ea16(&ea, kind, v, imm);
        }
        else {
            uint8_t imm = fetch8();
            uint8_t v = ea_rd8(&ea);
            alu_ea8(&ea, kind, v, imm);
        }
        return 0;
    }

    case 0x84: case 0x85: {
        uint8_t m = fetch8();
        int rf;
        EA ea;
        decode_ea(m, &rf, &ea, seg_ovr);
        if (opcode == 0x84) alu8(4, ea_rd8(&ea), reg8(rf));
        else alu16(4, ea_rd16(&ea), reg16(rf));
        return 0;
    }
    case 0x86: case 0x87: {
        uint8_t m = fetch8();
        int rf;
        EA ea;
        decode_ea(m, &rf, &ea, seg_ovr);
        if (opcode == 0x86) {
            uint8_t a = ea_rd8(&ea), b = reg8(rf);
            ea_wr8(&ea, b);
            set_reg8(rf, a);
        }
        else {
            uint16_t a = ea_rd16(&ea), b = reg16(rf);
            ea_wr16(&ea, b);
            set_reg16(rf, a);
        }
        return 0;
    }

    case 0x88: case 0x89: case 0x8a: case 0x8b: {
        uint8_t m = fetch8();
        int rf;
        EA ea;
        decode_ea(m, &rf, &ea, seg_ovr);
        if (opcode == 0x88) ea_wr8(&ea, reg8(rf));
        else if (opcode == 0x89) ea_wr16(&ea, reg16(rf));
        else if (opcode == 0x8a) set_reg8(rf, ea_rd8(&ea));
        else set_reg16(rf, ea_rd16(&ea));
        return 0;
    }
    case 0x8c: case 0x8e: {
        uint8_t m = fetch8();
        int rf;
        EA ea;
        decode_ea(m, &rf, &ea, seg_ovr);
        if (opcode == 0x8c) ea_wr16(&ea, get_seg(rf));
        else set_seg(rf, ea_rd16(&ea));
        return 0;
    }
    case 0x8d: {
        uint8_t m = fetch8();
        int rf;
        EA ea;
        decode_ea(m, &rf, &ea, seg_ovr);
        if (ea.is_reg) return fail("LEA with a register operand");
        set_reg16(rf, ea.off);
        return 0;
    }
    case 0x8f: {
        uint8_t m = fetch8();
        int rf;
        EA ea;
        decode_ea(m, &rf, &ea, seg_ovr);
        if (rf != 0) return fail("POP /%d", rf);
        ea_wr16(&ea, pop16());
        return 0;
    }

    case 0x90: return 0;
    case 0x91: case 0x92: case 0x93: case 0x94: case 0x95: case 0x96: case 0x97: {
        uint16_t a = AX, b = reg16(opcode & 7);
        AX = b;
        set_reg16(opcode & 7, a);
        return 0;
    }
    case 0x98: AX = (uint16_t)(int16_t)(int8_t)(AL); return 0;
    case 0x99: DX = (uint16_t)((AX & 0x8000) ? 0xffff : 0x0000); return 0;
    case 0x9a: { uint16_t ip = fetch16(); uint16_t cs = fetch16(); push16(CSv); push16(cpu86_ip); CSv = cs; cpu86_ip = ip; replay_note_call(); return 0; }
    case 0x9b: return 0;                          /* WAIT */
    case 0x9c: push16(pack_flags()); return 0;
    case 0x9d: unpack_flags(pop16()); return 0;
    case 0x9e: { /* SAHF */
        uint8_t ah = AH;
        CF = (uint8_t)(ah & 1);
        PF = (uint8_t)((ah >> 2) & 1);
        AF = (uint8_t)((ah >> 4) & 1);
        ZF = (uint8_t)((ah >> 6) & 1);
        SF = (uint8_t)((ah >> 7) & 1);
        return 0;
    }
    case 0x9f: /* LAHF */
        AH = (uint8_t)((SF << 7) | (ZF << 6) | (AF << 4) | (PF << 2) | 2 | CF);
        return 0;

    case 0xa0: { uint16_t o = fetch16(); AL = mem_read8(lin(get_seg(seg_ovr >= 0 ? seg_ovr : 3), o)); return 0; }
    case 0xa1: { uint16_t o = fetch16(); AX = mem_read16(lin(get_seg(seg_ovr >= 0 ? seg_ovr : 3), o)); return 0; }
    /* A2/A3 are DS-relative like A0/A1; only the string stores use ES. */
    case 0xa2: { uint16_t o = fetch16(); mem_write8(lin(get_seg(seg_ovr >= 0 ? seg_ovr : 3), o), AL); return 0; }
    case 0xa3: { uint16_t o = fetch16(); mem_write16(lin(get_seg(seg_ovr >= 0 ? seg_ovr : 3), o), AX); return 0; }

    case 0xa8: { uint8_t imm = fetch8(); alu8(4, AL, imm); return 0; }
    case 0xa9: { uint16_t imm = fetch16(); alu16(4, AX, imm); return 0; }

    case 0xa4: string_op(0, 0, rep, insn_start); return 0;
    case 0xa5: string_op(0, 1, rep, insn_start); return 0;
    case 0xa6: string_op(3, 0, rep, insn_start); return 0;
    case 0xa7: string_op(3, 1, rep, insn_start); return 0;
    case 0xaa: string_op(2, 0, rep, insn_start); return 0;
    case 0xab: string_op(2, 1, rep, insn_start); return 0;
    case 0xac: string_op(1, 0, rep, insn_start); return 0;
    case 0xad: string_op(1, 1, rep, insn_start); return 0;
    case 0xae: string_op(4, 0, rep, insn_start); return 0;
    case 0xaf: string_op(4, 1, rep, insn_start); return 0;

    case 0xb0: case 0xb1: case 0xb2: case 0xb3:
    case 0xb4: case 0xb5: case 0xb6: case 0xb7:
        set_reg8(opcode & 7, fetch8());
        return 0;
    case 0xb8: case 0xb9: case 0xba: case 0xbb:
    case 0xbc: case 0xbd: case 0xbe: case 0xbf:
        set_reg16(opcode & 7, fetch16());
        return 0;

    case 0xc0: case 0xc1: case 0xd0: case 0xd1: case 0xd2: case 0xd3: {
        uint8_t m = fetch8();
        int rf;
        EA ea;
        decode_ea(m, &rf, &ea, seg_ovr);
        unsigned n;
        if (opcode == 0xc0 || opcode == 0xc1) n = fetch8();
        else if (opcode == 0xd0 || opcode == 0xd1) n = 1;
        else n = CX & 0xff;
        if (opcode == 0xc0 || opcode == 0xd0 || opcode == 0xd2) {
            uint8_t v = ea_rd8(&ea), r = v;
            switch (rf & 7) {
            case 0: r = rol8(v, n); break;
            case 1: r = ror8(v, n); break;
            case 4: case 6: r = shl8(v, n); break;
            case 5: r = shr8(v, n); break;
            case 7: r = sar8(v, n); break;
            default: return fail("RCL/RCR not implemented");
            }
            ea_wr8(&ea, r);
        }
        else {
            uint16_t v = ea_rd16(&ea), r = v;
            switch (rf & 7) {
            case 0: r = rol16(v, n); break;
            case 1: r = ror16(v, n); break;
            case 4: case 6: r = shl16(v, n); break;
            case 5: r = shr16(v, n); break;
            case 7: r = sar16(v, n); break;
            default: return fail("RCL/RCR not implemented");
            }
            ea_wr16(&ea, r);
        }
        return 0;
    }

    case 0xc2: { uint16_t n = fetch16(); cpu86_ip = pop16(); SP = (uint16_t)(SP + n); replay_note_ret(0); return 0; }
    case 0xc3: cpu86_ip = pop16(); replay_note_ret(0); return 0;
    case 0xc6: case 0xc7: {
        uint8_t m = fetch8();
        int rf;
        EA ea;
        decode_ea(m, &rf, &ea, seg_ovr);
        if (opcode == 0xc6) ea_wr8(&ea, fetch8());
        else ea_wr16(&ea, fetch16());
        return 0;
    }
    case 0xc9: { /* LEAVE */
        SP = BP;
        BP = pop16();
        return 0;
    }
    case 0xca: { uint16_t n = fetch16(); cpu86_ip = pop16(); CSv = pop16(); SP = (uint16_t)(SP + n); replay_note_ret(0); return 0; }
    case 0xcb: cpu86_ip = pop16(); CSv = pop16(); replay_note_ret(0); return 0;
    case 0xcc: dos_int(3); return 0;
    case 0xcd: { uint8_t v = fetch8(); dos_int(v); return 0; }
    case 0xce: if (OF) dos_int(4); return 0;
    case 0xcf:
        /* only injected hardware handlers IRET here; the runtime delivers int 8/9
         * without a stack frame, so the guest stack is already balanced */
        if (inject_level > 0) { inject_level--; return 0; }
        /* a replayed function that ends in IRET: the generated code turns the IRET
         * into a plain return (the runtime never pushed an interrupt frame) */
        if (replay_active) { replay_note_ret(1); return 0; }
        return fail("IRET outside an injected handler at %04x:%04x", CSv, (uint16_t)(cpu86_ip - 1));

    case 0xd4: { uint8_t b = fetch8(); if (!b) return fail("AAM 0"); AH = (uint8_t)(AL / b); AL = (uint8_t)(AL % b); szp8(AL); return 0; }
    case 0xd5: { uint8_t b = fetch8(); AL = (uint8_t)(AL + AH * b); AH = 0; szp8(AL); return 0; }
    case 0xd7: AL = mem_read8(lin(get_seg(seg_ovr >= 0 ? seg_ovr : 3), (uint16_t)(BX + AL))); return 0;

    case 0xe0: { int8_t d = (int8_t)fetch8(); CX--; if (CX && !ZF) cpu86_ip = (uint16_t)(cpu86_ip + d); return 0; }
    case 0xe1: { int8_t d = (int8_t)fetch8(); CX--; if (CX && ZF) cpu86_ip = (uint16_t)(cpu86_ip + d); return 0; }
    case 0xe2: { int8_t d = (int8_t)fetch8(); CX--; if (CX) cpu86_ip = (uint16_t)(cpu86_ip + d); return 0; }
    case 0xe3: { int8_t d = (int8_t)fetch8(); if (!CX) cpu86_ip = (uint16_t)(cpu86_ip + d); return 0; }

    case 0xe4: { uint8_t p = fetch8(); AL = port_in(p); return 0; }
    case 0xe5: { uint8_t p = fetch8(); uint8_t lo = port_in(p), hi = port_in((uint16_t)(p + 1)); AX = (uint16_t)(lo | (hi << 8)); return 0; }
    case 0xe6: { uint8_t p = fetch8(); port_out(p, AL); return 0; }
    case 0xe7: { uint8_t p = fetch8(); port_out(p, AL); port_out((uint16_t)(p + 1), AH); return 0; }
    case 0xec: AL = port_in(DX); return 0;
    case 0xed: { uint8_t lo = port_in(DX), hi = port_in((uint16_t)(DX + 1)); AX = (uint16_t)(lo | (hi << 8)); return 0; }
    case 0xee: port_out(DX, AL); return 0;
    case 0xef: port_out(DX, AL); port_out((uint16_t)(DX + 1), AH); return 0;

    case 0xe8: { int16_t d = (int16_t)fetch16(); uint16_t t = (uint16_t)(cpu86_ip + d); push16(cpu86_ip); cpu86_ip = t; replay_note_call(); return 0; }
    case 0xe9: { int16_t d = (int16_t)fetch16(); cpu86_ip = (uint16_t)(cpu86_ip + d); return 0; }
    case 0xea: { uint16_t ip = fetch16(); uint16_t cs = fetch16(); CSv = cs; cpu86_ip = ip; return 0; }
    case 0xeb: { int8_t d = (int8_t)fetch8(); cpu86_ip = (uint16_t)(cpu86_ip + d); return 0; }

    case 0xf4: return fail("HLT");
    case 0xf5: CF = (uint8_t)!CF; return 0;
    case 0xf8: CF = 0; return 0;
    case 0xf9: CF = 1; return 0;
    case 0xfa: g_iflag = 0; IFv = 0; return 0;
    case 0xfb: g_iflag = 1; IFv = 1; return 0;
    case 0xfc: DF = 0; return 0;
    case 0xfd: DF = 1; return 0;

    case 0xf6: case 0xf7: {
        int w = opcode & 1;
        uint8_t m = fetch8();
        int rf;
        EA ea;
        decode_ea(m, &rf, &ea, seg_ovr);
        switch (rf) {
        case 0: case 1:
            if (w) { uint16_t imm = fetch16(); alu16(4, ea_rd16(&ea), imm); }
            else { uint8_t imm = fetch8(); alu8(4, ea_rd8(&ea), imm); }
            return 0;
        case 2:
            if (w) ea_wr16(&ea, (uint16_t)~ea_rd16(&ea));
            else ea_wr8(&ea, (uint8_t)~ea_rd8(&ea));
            return 0;
        case 3:
            if (w) ea_wr16(&ea, alu16(5, 0, ea_rd16(&ea)));
            else ea_wr8(&ea, alu8(5, 0, ea_rd8(&ea)));
            return 0;
        case 4: /* MUL */
            if (w) {
                uint16_t s = ea_rd16(&ea);
                uint32_t p = (uint32_t)AX * s;
                AX = (uint16_t)p;
                DX = (uint16_t)(p >> 16);
                CF = OF = (uint8_t)(DX != 0);
            }
            else {
                uint8_t s = ea_rd8(&ea);
                uint16_t p = (uint16_t)((unsigned)AL * s);
                AX = p;
                CF = OF = (uint8_t)(p > 0xff);
            }
            return 0;
        case 5: /* IMUL */
            if (w) {
                int32_t p = (int32_t)(int16_t)AX * (int32_t)(int16_t)ea_rd16(&ea);
                AX = (uint16_t)p;
                DX = (uint16_t)((uint32_t)p >> 16);
                CF = OF = (uint8_t)(p != (int32_t)(int16_t)p);
            }
            else {
                int16_t p = (int16_t)((int16_t)(int8_t)AL * (int16_t)(int8_t)ea_rd8(&ea));
                AX = (uint16_t)p;
                CF = OF = (uint8_t)(p != (int16_t)(int8_t)(p & 0xff));
            }
            return 0;
        case 6: /* DIV */
            if (w) {
                uint16_t s = ea_rd16(&ea);
                uint32_t n = ((uint32_t)DX << 16) | AX;
                if (!s) s = 1;                       /* div_guard() in the runtime */
                AX = (uint16_t)(n / s);
                DX = (uint16_t)(n % s);
            }
            else {
                uint8_t s = ea_rd8(&ea);
                if (!s) s = 1;
                uint16_t n = AX;
                AL = (uint8_t)(n / s);
                AH = (uint8_t)(n % s);
            }
            return 0;
        default: /* IDIV */
            if (w) {
                int16_t s = (int16_t)ea_rd16(&ea);
                int32_t n = (int32_t)(((uint32_t)DX << 16) | AX);
                if (!s) s = 1;
                AX = (uint16_t)(n / s);
                DX = (uint16_t)(n % s);
            }
            else {
                int8_t s = (int8_t)ea_rd8(&ea);
                if (!s) s = 1;
                int16_t n = (int16_t)AX;
                AL = (uint8_t)(n / s);
                AH = (uint8_t)(n % s);
            }
            return 0;
        }
    }

    case 0xfe: {
        uint8_t m = fetch8();
        int rf;
        EA ea;
        decode_ea(m, &rf, &ea, seg_ovr);
        if (rf == 0) ea_wr8(&ea, incdec8(ea_rd8(&ea), 0));
        else if (rf == 1) ea_wr8(&ea, incdec8(ea_rd8(&ea), 1));
        else return fail("FE /%d", rf);
        return 0;
    }
    case 0xff: {
        uint8_t m = fetch8();
        int rf;
        EA ea;
        decode_ea(m, &rf, &ea, seg_ovr);
        switch (rf) {
        case 0: ea_wr16(&ea, incdec16(ea_rd16(&ea), 0)); return 0;
        case 1: ea_wr16(&ea, incdec16(ea_rd16(&ea), 1)); return 0;
        case 2: { uint16_t t = ea_rd16(&ea); push16(cpu86_ip); cpu86_ip = t; replay_note_call(); return 0; }
        case 4: cpu86_ip = ea_rd16(&ea); return 0;
        case 6: push16(ea_rd16(&ea)); return 0;
        default: return fail("FF /%d", rf);
        }
    }

    default:
        return fail("unsupported opcode %02x at %04x:%04x", opcode, CSv, (uint16_t)(cpu86_ip - 1));
    }
}

int cpu86_step(void)
{
    if (trace_end && cpu86_insns < trace_end && cpu86_insns >= trace_from) {        uint32_t a = lin(CSv, cpu86_ip);
        fprintf(stderr, "%8lu %04x:%04x %02x%02x%02x  ax=%04x bx=%04x cx=%04x dx=%04x si=%04x di=%04x bp=%04x sp=%04x ds=%04x es=%04x "
                        "CF=%d ZF=%d SF=%d OF=%d AF=%d DF=%d\n",
                cpu86_insns, CSv, cpu86_ip,
                mem_read8(a), mem_read8(a + 1), mem_read8(a + 2),
                AX, BX, CX, DX, SI, DI, BP, SP, DSv, ESv,
                CF, ZF, SF, OF, AF, DF);
    }
    if (max_insns && cpu86_insns >= max_insns) {
        fprintf(stderr, "cpu86: instruction budget %lu reached at %04x:%04x\n", max_insns, CSv, cpu86_ip);
        g_exit_code = 97;
        longjmp(g_exit_jmp, 1);
    }
    cpu86_insns++;
    g_fun = cpu86_ip;
    /* Report the same call trace as the generated ENTRY() calls: a function entry
     * counts only when control arrives from outside, not when the body jumps back to
     * its own first instruction (the generated code uses goto there). */
    if (at_func_entry(cpu86_ip) && cpu86_ip != cur_fn) {
        cur_fn = cpu86_ip;
        recomp_enter(cpu86_ip);
    }
    if (cheat_hooks) {
        if (cpu86_ip == 0x102f) cheat_level_loop();
        else if (cpu86_ip == 0x106e) cheat_level_begin();
    }
    return exec_one();
}

static int at_poll_site(uint16_t off)
{
    return poll_map && (poll_map[off >> 3] & (1u << (off & 7)));
}

static int at_func_entry(uint16_t off)
{
    return guest_func_sites[off >> 3] & (1u << (off & 7));
}

static int step_polled(void)
{
    if (at_poll_site(cpu86_ip)) host_poll();
    return cpu86_step();
}

static void die(const char *why)
{
    fprintf(stderr, "cpu86: %s (ip=%04x:%04x, insn %lu)\n", why, CSv, cpu86_ip, cpu86_insns);
    fflush(stderr);
    g_exit_code = 98;
    longjmp(g_exit_jmp, 1);
}

void cpu86_run(void)
{
    for (;;) {
        if (step_polled() != 0) die(errbuf);
    }
}

void cpu86_inject_call(uint16_t offset)
{
    uint16_t saved_ip = cpu86_ip;
    uint16_t saved_fn = cur_fn;
    cpu86_ip = offset;
    inject_level++;
    while (inject_level > 0) {
        if (step_polled() != 0) die(errbuf);
    }
    cpu86_ip = saved_ip;
    cur_fn = saved_fn;
}

/* Run one function alone, from the state a fixture restored.
 *
 * "One function" has to mean exactly what the generated C does, or the two builds
 * cannot be compared: a generated function returns at the first RET or IRET of its
 * own body (a RET becomes "SP += 2; return;", an IRET just "return" - the runtime
 * never pushes an interrupt frame).  So the replay stops at the first RET/IRET that
 * is executed at the level the function was entered at: CALLs inside the body
 * increase the nesting, their RETs decrease it again, and the RETs of an injected
 * hardware handler (inject_level > 0) are ignored because the runtime handles those
 * on its own.  Without the nesting, a tail entry like `POPA; RET` at 0x1525 or the
 * shared blitter tail at 0x2e8c stopped at the wrong instruction and produced
 * differences that were artefacts of the harness. */
void cpu86_replay(uint16_t offset)
{
    replay_active = 1;
    replay_depth = 0;
    replay_stop = 0;
    cpu86_ip = offset;
    while (!replay_stop) {
        if (step_polled() != 0) {
            replay_active = 0;
            die(errbuf);
        }
    }
    replay_active = 0;
}

void cpu86_set_poll_map(const unsigned char *map) { poll_map = map; }

void cpu86_set_entry(uint16_t ip)
{
    cpu86_ip = ip;
    cpu86_insns = 0;
    inject_level = 0;
    cur_fn = 0xffff;
    cheat_hooks = getenv("ORACLE_CHEAT_HOOKS") != NULL;
    if (at_func_entry(ip)) { cur_fn = ip; recomp_enter(ip); }
    const char *t = getenv("CPU86_TRACE");
    const char *m = getenv("CPU86_MAXINS");
    trace_end = t ? strtoul(t, NULL, 0) : 0;
    { const char *tf = getenv("CPU86_TRACE_FROM"); trace_from = tf ? strtoul(tf, NULL, 0) : 0; }
    max_insns = m ? strtoul(m, NULL, 0) : 0;
    const char *da = getenv("CPU86_DUMP_AT");
    const char *dm = getenv("CPU86_DUMP_MEM");
    dump_at = da ? (uint32_t)strtoul(da, NULL, 16) : 0xffffffffu;
    dumped = 0;
    dump_len = 0;
    if (dm) {
        unsigned sg = 0, of = 0, ln = 0;
        if (sscanf(dm, "%x:%x:%x", &sg, &of, &ln) == 3) {
            dump_addr = ((uint32_t)sg << 4) + of;
            dump_len = (int)ln;
        }
    }
}
