/*
 * dos32.c - DOS, DPMI and BIOS service models for the recompiled program.
 *
 * The guest is a DOS/4GW program, so "DOS" here means what the extender presents: a flat
 * 32-bit address space, a PSP with a memory block big enough for the heap, and DOS calls
 * whose pointers are linear addresses resolved against the DS selector.  Everything is a
 * function of g_regs / g_mem, so the same object can be used by the C harness and, later,
 * by the Unity port.
 *
 * What is modelled (each with the exact register contract DOS or DPMI documents):
 *
 *   INT 21h  30 version (+'DX' extender signature), 25/35 vectors, 09/02/40 output,
 *            3C/3D/3E/3F/42/43/44 file I/O (handles 0/1/2 are the console), 47 cwd,
 *            48/49/4A memory, 4C exit, 4E/56/57, 19/1A/2A/2C/33/36/51/62 misc, ED.
 *   INT 21h  FF00 with BX='PHAR': the Phar Lap/DOS-4GW API entry - returns the PSP
 *            segment in ES and AL=0xFF (extender present).
 *   INT 2Fh  1600 (Windows multiplex): AL=0, "not running under Windows".
 *   INT 31h  0000/0001 descriptor allocation, 0006/0007/0008/0009 base/limit/rights,
 *            0600/0601 lock/unlock linear region, 0100/0101 DOS memory (a pool with a
 *            real size), 0200/0201 real-mode vectors, 0300 simulate real-mode interrupt,
 *            and 0500/0501/0502/0503 the memory-block allocator the Watcom runtime's heap
 *            and the SOS driver loader use.
 *
 * File names arrive as flat pointers, resolved against res/game (override with SLIP_RES).
 */
#include "dos32.h"
#include "vga.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <ctype.h>

#include "state32.h"

/* runtime32.c: the virtual clock the model devices run on (1 us per poll).  Only the DOS
 * clock services read it - INT 21h AH=2Ch is how the .GDV player paces its frames. */
unsigned long long host_virtual_us(void);

/* ---- guest memory layout ------------------------------------------------------ */
/* The PSP sits at linear 0: Ghidra folds an ES: override to base 0 in the p-code (there
 * is exactly one `segment` userop in the whole program, on FS), so the fields _cstart
 * reads - the environment at 0x2c, the memory size at 0x5c, the command tail at 0x80 -
 * have to be at those linear addresses.  The value 0x24 is what the startup stores as
 * the PSP "segment"; nothing computes with it. */
#define PSP_SEG      0x24
#define PSP_LINEAR   0u
#define ENV_SEG      0x2f                 /* environment block (empty) */
#define DOS_TOP      0x00600000u          /* the heap ceiling the PSP reports */
#define DPMI_HEAP    0x00800000u          /* DPMI blocks are handed out from here */
/* What the machine keeps back from the largest free block it reports: the guest sizes its
 * resource buffer from INT 31h 0500h ("all free memory, minus a page") and then a walker
 * writes 0x1014 bytes past the end of it, so a machine that reports *every* byte of RAM
 * leaves it nothing to overrun into (the run then ended at exactly RAM+0x14).  A real
 * extender holds memory back for its own use, so this is what the guest would have seen. */
#define DPMI_RESERVE 0x00010000u
#define DOS_MEM_BASE 0x0100u              /* first paragraph the DOS pool hands out */
#define DOS_MEM_END  0x8100u              /* ... and its end: 512 KiB, as DOS leaves it */

static uint32_t g_psp_selector = PSP_SEG;
static uint32_t g_ivt[256];               /* vectors the guest installed */
static uint16_t g_ivt_sel[256];           /* the code selector each far pointer named */
static char     g_root[512] = "res/game";
static int      g_exited;
static uint32_t g_dos_next = DOS_MEM_BASE, g_dos_end = DOS_MEM_END;

/* SLIP_TRACE_DPMI=1: every descriptor and block the guest builds, so the selector a
 * pointer resolves through is visible in the log. */
static int trace_dpmi(void)
{
    static int on = -1;
    if (on < 0) { const char *e = getenv("SLIP_TRACE_DPMI"); on = (e && *e && *e != '0'); }
    return on;
}

/* SLIP_TRACE_DOS: file-service trace.  Cached once; a loader opens and reads thousands of
 * files, and the trace check sits on that path. */
static int trace_dos(void)
{
    static int on = -1;
    if (on < 0) { const char *e = getenv("SLIP_TRACE_DOS"); on = e != NULL; }
    return on;
}

/* ---- register helpers --------------------------------------------------------- */
#define AX() R16(0x000)
#define BX() R16(0x00c)
#define CX() R16(0x004)
#define DX() R16(0x008)
#define SI() R16(0x018)
#define DI() R16(0x01c)
#define ES() R16(0x100)
#define DS() R16(0x106)
#define DL() R8(0x008)
#define DH() R8(0x009)
#define CH() R8(0x005)
#define CL() R8(0x004)

static void set_cf(int on)  { R8(0x200) = on ? 1 : 0; }
static void set_zf(int on)  { R8(0x206) = on ? 1 : 0; }

/* ---- descriptors -------------------------------------------------------------- */
/* DOS/4GW runs the program on flat selectors (base 0, limit 4 GiB) and lets it build
 * its own for memory it allocates: the SOS driver loader does that with INT 31h 0000h
 * (allocate a descriptor), 0501h (allocate the block) and 0006h/0007h (report and point
 * the descriptor at the block).  The base is part of the machine state - the same 32-bit
 * pointer means different bytes depending on it - so a selector whose base was set has
 * to be resolved, and a flat DOS pointer is `base(DS) + the full 32-bit register` (the
 * Watcom runtime passes a linear pointer in EDX and DOS/4GW resolves it at the INT).
 *
 * Selectors the guest did not allocate (CS/DS/SS from the image, 0, 6, 7, ...) keep
 * base 0: the program's own data references are absolute linear addresses
 * (obj3 is loaded at 0x70000 and `MOV EAX,[0x71978]` means exactly that address). */
#define MAX_DESC 256
static struct { uint16_t sel; uint32_t base, limit, rights; int used; } g_desc[MAX_DESC];

/* Only a selector this model handed out resolves to a base: matching the exact value
 * keeps the program's own selectors (0xD2A0 for DS, 6/7 for the extender's scratch
 * descriptors - all GDT selectors) from ever aliasing one of our LDT entries. */
static int desc_index(uint16_t sel)
{
    unsigned i;
    if (!(sel & 4)) return -1;                /* ours are LDT selectors: TI = 1 */
    i = (unsigned)sel >> 3;
    if (i >= MAX_DESC) return -1;
    return (g_desc[i].used && g_desc[i].sel == sel) ? (int)i : -1;
}

static uint32_t dos32_desc_base(uint16_t sel)
{
    int i = desc_index(sel);
    return i < 0 ? 0 : g_desc[i].base;
}

static uint16_t alloc_desc(void)
{
    /* The selectors this model hands out must not collide with the ones DOS/4GW gave the
     * client for its own segments: the program's CS is 0x8F and its FS has been 0x5F, both
     * LDT selectors of the extender's own table, and a model selector with the same number
     * would make `seg_base()` return a base for a segment that has none (the mouse handler
     * at CS:0xFED6 resolved to 0xFFED6, outside any body, the first time it happened).
     * So ours are allocated from the top of the range the extender's low selectors leave
     * free: index 0x80..0xFF, selectors 0x407..0x7FF. */
    for (int i = 0x80; i < MAX_DESC; i++) {   /* 0..0x7F stay unused: the extender's own */
        if (!g_desc[i].used) {
            g_desc[i].used = 1;
            g_desc[i].sel = (uint16_t)((i << 3) | 0x7);   /* LDT, RPL 3 */
            g_desc[i].base = 0;
            g_desc[i].limit = 0xffff;
            g_desc[i].rights = 0x00f3;
            return g_desc[i].sel;
        }
    }
    return 0;
}

/* A DOS pointer: the guest hands DOS a 32-bit offset in EDX (or SI) and DOS/4GW
 * resolves it against the DS selector at the INT. */
static uint32_t dos_ptr32(void) { return dos32_desc_base(DS()) + R32(0x008); }
static uint32_t dos_ptrsi(void) { return dos32_desc_base(DS()) + R32(0x018); }

/* ---- the vectors the machine owns --------------------------------------------- */
/* The only handler the machine owns is the BIOS tick on vector 08h (MACHINE_BIOS_TICK),
 * and a real-mode program reaches it as the far pointer F000:FEA5.  So the machine
 * answers that vector with a *selector over real-mode segment F000* rather than with a
 * flat one: the SOS timer handler saves whatever it is given, writes it into the operand
 * of its own `JMPF` and chains to it when its count has not expired, so what it needs is
 * a selector:offset pair whose sum is the handler.  A client's own handler stays flat
 * (selector 0 plus the linear address), which is what DOS/4GW gives the program's
 * selectors. */
#define BIOS_TICK_SEG  0xF000u
#define BIOS_TICK_OFF  0xFEA5u
#define BIOS_INT15_SEG 0xF000u
#define BIOS_INT15_OFF 0xF84Du

/* The linear base of the client's code object: the window a 16-bit offset under the
 * client's own code selector means (see dos32_mouse_handler). */
#define DOS32_CODE_WINDOW 0x10000u

/* Real-mode segment -> selector aliases.  This cache is *machine* state, not process state:
 * the descriptors it names are renumbered by dos32_init() on every boot, so a cache that
 * survived a session would hand the next one a selector whose base is no longer that
 * segment.  Measured: the second machine in one process resolved the timer chain's
 * F000:FEA5 with a stale alias, whose base is now 0, and the call landed on 0x0000FEA5 -
 * "not inside any translated function" - the first time the guest chained a tick. */
static struct { uint16_t seg, sel; } rm_alias_cache[8];
static int rm_alias_n;

static uint16_t rm_alias(uint16_t seg)
{
    for (int i = 0; i < rm_alias_n; i++) if (rm_alias_cache[i].seg == seg) return rm_alias_cache[i].sel;
    uint16_t sel = alloc_desc();
    if (!sel) return 0;
    g_desc[desc_index(sel)].base = (uint32_t)seg * 16u;
    g_desc[desc_index(sel)].limit = 0xffff;
    if (rm_alias_n < 8) { rm_alias_cache[rm_alias_n].seg = seg; rm_alias_cache[rm_alias_n].sel = sel; rm_alias_n++; }
    return sel;
}

/* A flat selector (base 0, 4 GiB): DOS/4GW's flat model puts the client's code, data and
 * stack in one address space, so the program's own `(CS, linear)` far pointers resolve
 * without adding an object base. */
/* Is this one of the selectors this model allocated?  A far pointer whose selector is ours
 * and whose base is 0 is the program's own `(CS, linear)` pair, not a real-mode callback. */
int dos32_is_our_selector(uint16_t sel)
{
    int i = desc_index(sel);
    return i >= 0 && g_desc[i].used;
}

uint16_t dos32_flat_selector(void)
{
    uint16_t s = alloc_desc();
    if (s) {
        int i = desc_index(s);
        if (i >= 0) { g_desc[i].base = 0; g_desc[i].limit = 0xFFFFF; }  /* 4 KiB gran: 4 GiB */
    }
    return s;
}

uint16_t dos32_rm_alias(uint16_t seg) { return rm_alias(seg); }

/* ---- the real-mode vector table ------------------------------------------------ */
/* INT 31h 0200h/0201h are the real-mode vectors and a real-mode handler is a
 * segment:offset pair, so they live in their own table.  (DOS/4GW extends INT 21h
 * 25h/35h to the *protected-mode* table, which is why those stay in g_ivt: the SOS timer
 * driver installs vector 08h with them and expects the reflected tick to reach it.) */
static uint32_t g_rm_ivt[256];

uint32_t dos32_rm_vector(uint8_t n) { return g_rm_ivt[n]; }
void     dos32_set_rm_vector(uint8_t n, uint16_t seg, uint16_t off)
{
    g_rm_ivt[n] = ((uint32_t)seg << 16) | off;
}

/* ---- the BIOS keyboard buffer -------------------------------------------------- */
/* 0040:001A is the head, 001C the tail, both *offsets* in the BIOS data segment (linear
 * 0x400 here - the same base the tick counter at 0040:006C lives at), and the ring is 16
 * scan/ascii pairs at 001E..003D. */
#define BDA          0x400u
#define KBD_HEAD_OFF 0x1Au
#define KBD_TAIL_OFF 0x1Cu
#define KBD_BUF_OFF  0x1Eu
#define KBD_END_OFF  0x3Eu

static uint16_t kbd_next(uint16_t p) { p = (uint16_t)(p + 2u); return p >= KBD_END_OFF ? KBD_BUF_OFF : p; }

void dos32_kbd_flush(void)
{
    mem_write16(BDA + KBD_TAIL_OFF, mem_read16(BDA + KBD_HEAD_OFF));
}

int dos32_kbd_empty(void)
{
    return mem_read16(BDA + KBD_HEAD_OFF) == mem_read16(BDA + KBD_TAIL_OFF);
}

int dos32_kbd_push(uint8_t scan, uint8_t ascii)
{
    uint16_t tail = mem_read16(BDA + KBD_TAIL_OFF);
    uint16_t next = kbd_next(tail);
    if (next == mem_read16(BDA + KBD_HEAD_OFF)) return 0;    /* full: the BIOS beeps */
    mem_write8(BDA + tail, ascii);
    mem_write8(BDA + tail + 1u, scan);
    mem_write16(BDA + KBD_TAIL_OFF, next);
    return 1;
}

int dos32_kbd_peek(uint8_t *scan, uint8_t *ascii)
{
    uint16_t head = mem_read16(BDA + KBD_HEAD_OFF);
    if (head == mem_read16(BDA + KBD_TAIL_OFF)) return 0;
    *ascii = mem_read8(BDA + head);
    *scan  = mem_read8(BDA + head + 1u);
    return 1;
}

void dos32_kbd_pop(void)
{
    uint16_t head = mem_read16(BDA + KBD_HEAD_OFF);
    if (head != mem_read16(BDA + KBD_TAIL_OFF)) mem_write16(BDA + KBD_HEAD_OFF, kbd_next(head));
}

/* How the machine reports vector n as a far pointer. */
static void vector_far(uint8_t n, uint16_t *sel, uint32_t *off)
{
    if (g_ivt[n] == MACHINE_BIOS_TICK) { *sel = rm_alias(BIOS_TICK_SEG); *off = BIOS_TICK_OFF; }
    else { *sel = g_ivt_sel[n]; *off = g_ivt[n] - dos32_seg_base(g_ivt_sel[n]); }
}

/* SLIP_TRACE_VEC=1: every interrupt-vector write, with the base the model believed the
 * caller's selector had.  A vector is a far pointer, so "the guest restored the BIOS tick"
 * and "the guest installed a flat address" differ only in the base of the selector it
 * passed - and if that base is wrong the handler lands at a different linear address. */
static int trace_vec(void)
{
    static int on = -1;
    if (on < 0) on = getenv("SLIP_TRACE_VEC") != NULL;
    return on;
}

static void vec_note(const char *how, uint8_t n, uint32_t edx, uint16_t sel)
{
    if (!trace_vec()) return;
    fprintf(stderr, "vec: %-14s %02x <- %04x:%08x (base %08x) -> %08x (was %08x)\n", how, n,
            sel, edx, dos32_seg_base(sel), dos32_seg_base(sel) + edx, g_ivt[n]);
}

/* The length of an INT 21h 3Fh/40h transfer is DOS/4GW's, not DOS's: the extender's
 * protected-mode INT 21h handler takes the *full* 32-bit ECX (and loops internally), so
 * one call moves more than 64 KiB.  Both callers in this program rely on that contract:
 *
 *   - the game's own helpers FUN_0001EF2A (read) and FUN_0001EEB5 (write) take a 32-bit
 *     size, load it into ECX, and then require "bytes transferred == ECX" with CF clear;
 *   - the Watcom runtime's _read/_write (0x6C014 / 0x6C536: `MOV ECX,[ESP+4]`,
 *     `MOV AH,3Fh/40h`, `INT 21h`) do the same, and 0x6C551 raises a runtime error when
 *     EAX != the requested count.
 *
 * The first transfer above 64 KiB is the resource archive's entry directory: 2447
 * entries x 0x1C bytes = 0x10BA4 bytes at SLIPSTRM.RES+0x37F38D0.  Masking that to CX
 * read 0xBA4 bytes, the short-read test at 0x1EF4C set CF, FUN_0001F01A stored error 3
 * ("read error") at 0x209D8 and the program called exit(1). */
static uint32_t xfer_count(void) { return R32(0x004); }

static char *guest_str(uint32_t addr, char *buf, size_t n)
{
    size_t i;
    for (i = 0; i + 1 < n; i++) {
        char c = (char)mem_read8(addr + (uint32_t)i);
        buf[i] = c;
        if (!c) break;
    }
    buf[n - 1] = 0;
    return buf;
}

/* ---- file handles ------------------------------------------------------------- */
#define MAX_FILES 32
static FILE *g_files[MAX_FILES];
static int   g_files_used[MAX_FILES];
static char  g_files_name[MAX_FILES][128];      /* the DOS name, so a state replay reopens it */

static int alloc_handle(FILE *f, const char *dos_name)
{
    for (int i = 5; i < MAX_FILES; i++)          /* 0..4 are DOS's standard handles */
        if (!g_files[i]) {
            g_files[i] = f;
            g_files_used[i] = 1;
            snprintf(g_files_name[i], sizeof g_files_name[i], "%s", dos_name ? dos_name : "");
            return i;
        }
    fclose(f);
    return -1;
}

static FILE *get_handle(int h)
{
    if (h < 0 || h >= MAX_FILES) return NULL;
    return g_files[h];
}

/* DOS name -> host path.  The game builds absolute names (from SourcePath in CONFIG.INI
 * and from the program path in the environment), but the files all live in one
 * directory here, so a name resolves by its last component. */
static void host_path(const char *dos_name, char *out, size_t n)
{
    const char *base = dos_name;
    char upper[256];
    size_t i;
    for (i = 0; dos_name[i]; i++)
        if (dos_name[i] == ':' || dos_name[i] == '\\' || dos_name[i] == '/')
            base = dos_name + i + 1;
    for (i = 0; i + 1 < sizeof upper && base[i]; i++)
        upper[i] = (char)toupper((unsigned char)base[i]);
    upper[i] = 0;
    if (!upper[0]) { out[0] = 0; return; }
    snprintf(out, n, "%s/%s", g_root, upper);
}

/* ---- DPMI memory blocks -------------------------------------------------------- */
#define MAX_BLOCKS 64
static struct { uint32_t base, size; } g_blocks[MAX_BLOCKS];

static uint32_t dpmi_next = DPMI_HEAP;

static uint32_t dpmi_alloc(uint32_t size)
{
    uint32_t base;
    size = (size + 0xfffu) & ~0xfffu;
    if (!size) size = 0x1000;
    if (dpmi_next + size > GUEST_RAM_SIZE - DPMI_RESERVE) return 0;
    base = dpmi_next;
    dpmi_next += size;
    for (int i = 0; i < MAX_BLOCKS; i++)
        if (!g_blocks[i].size) { g_blocks[i].base = base; g_blocks[i].size = size; break; }
    return base;
}

static void dpmi_free(uint32_t base)
{
    for (int i = 0; i < MAX_BLOCKS; i++)
        if (g_blocks[i].base == base) { g_blocks[i].size = 0; return; }
}

static void dpmi_fill_free_info(void)
{
    /* ES:EDI - EDI is the full 32-bit offset (the guest passes 0x254b4, not 0x54b4) */
    uint32_t at = R32(0x01c);
    uint32_t free_bytes = GUEST_RAM_SIZE - dpmi_next - DPMI_RESERVE;
    mem_write32(at + 0, free_bytes);
    mem_write32(at + 4, free_bytes / 4096u);
    if (trace_dpmi())
        fprintf(stderr, "dpmi: 0500h free info at %08x: %u bytes, %u pages\n",
                at, free_bytes, free_bytes / 4096u);
}

/* ---- the PSP ------------------------------------------------------------------- */
/* The DOS environment block: NUL-terminated "VAR=value" strings, an empty entry, then a
 * word with the number of strings that follow and the program's own full path.  Programs
 * read that path (INT 21h AX=6200h -> PSP, PSP:2Ch -> environment, walk to the double
 * NUL, skip the count word) to find the files next to their executable - Slipstream
 * derives SLIPSTRM.RES from it by replacing the "EXE" extension. */
static void build_env(uint32_t at)
{
    static const char *vars[] = {
        "COMSPEC=C:\\COMMAND.COM", "PATH=C:\\SLIP5000"
    };
    /* SLIP_EXE_PATH: the path the program sees as its own - a second LE image (PLAYGDV.EXE of
     * the .GDV cutscenes) derives nothing from it, but it keeps the environment honest. */
    const char *exeVar = getenv("SLIP_EXE_PATH");
    const char *prog = (exeVar && *exeVar) ? exeVar : "C:\\SLIP5000\\SLIPSTRM.EXE";
    uint32_t n = 0;

    for (unsigned v = 0; v < sizeof vars / sizeof vars[0]; v++) {
        for (const char *s = vars[v]; *s; s++) mem_write8(at + n++, (uint8_t)*s);
        mem_write8(at + n++, 0);
    }
    mem_write8(at + n++, 0);                    /* end of the variable list */
    mem_write16(at + n, 1);                     /* one string follows */
    n += 2;
    for (const char *s = prog; ; s++) {
        mem_write8(at + n++, (uint8_t)*s);
        if (!*s) break;
    }
}

static void build_psp(void)
{
    uint32_t p = PSP_LINEAR;

    for (uint32_t i = 0; i < 0x100; i++) mem_write8(p + i, 0);
    mem_write8(p + 0x00, 0xcd);                 /* INT 20h */
    mem_write8(p + 0x01, 0x20);
    mem_write16(p + 0x02, (uint16_t)(DOS_TOP >> 4));   /* top of memory, paragraphs */
    mem_write16(p + 0x2c, ENV_SEG);                    /* environment segment */
    mem_write16(p + 0x5c, 0x0fff);                     /* extended memory size: 4 MiB/16 */
    mem_write32(p + 0x5c, DOS_TOP);                    /* DOS/4GW keeps a dword here */

    /* command tail, the way DOS lays it out: length byte + text + CR.
     * SLIP_CMDLINE replaces it (a cutscene player is given the .GDV name). */
    { const char *cmd = getenv("SLIP_CMDLINE");
      const char *tail = (cmd && *cmd) ? cmd : " 5000";
      int n = (int)strlen(tail);
      if (n > 0x7E) n = 0x7E;
      mem_write8(p + 0x80, (uint8_t)n);
      memcpy(g_mem + p + 0x81, tail, (size_t)n);
      mem_write8(p + 0x81 + n, 0x0d); }

    /* The program reads the environment through the selector the PSP names, so that
     * segment needs a base of its own (the descriptor table is what resolves it). */
    build_env((uint32_t)ENV_SEG * 16u);
    if (ENV_SEG >= 8 && ENV_SEG / 8 < MAX_DESC) {
        int i = ENV_SEG / 8;
        g_desc[i].used = 1;
        g_desc[i].sel = ENV_SEG;
        g_desc[i].base = (uint32_t)ENV_SEG * 16u;
        g_desc[i].limit = 0xffff;
        g_desc[i].rights = 0x00f3;
    }
}

void dos32_set_root(const char *dir)
{
    if (dir && *dir) snprintf(g_root, sizeof g_root, "%s", dir);
}

void dos32_init(void)
{
    for (int i = 0; i < 256; i++) { g_ivt[i] = 0; g_ivt_sel[i] = 0; }
    memset(g_rm_ivt, 0, sizeof g_rm_ivt);
    /* Two bytes of ROM: the BIOS INT 15h the input module's keyboard hook chains to when a
     * request is not its own.  STC (the function is not supported) then IRET - a far jump
     * there runs in the interpreter like any other real-mode code, and the IRET gives the
     * frame back. */
    g_mem[0xFF84Du] = 0xF9;
    g_mem[0xFF84Eu] = 0xCF;
    /* The BIOS keyboard buffer starts empty (head == tail). */
    mem_write16(0x400 + 0x1C, 0x1Eu);
    mem_write16(0x400 + 0x1A, 0x1Eu);
    /* The machine answers a vector it owns before the program does: vector 08h is the
     * BIOS tick handler, which is what INT 31h 0204h must report to a client that
     * chains its own handler (see MACHINE_BIOS_TICK in recomp32.h). */
    g_ivt[0x08] = MACHINE_BIOS_TICK;
    memset(g_desc, 0, sizeof g_desc);
    rm_alias_n = 0;                 /* the aliases name descriptors that no longer exist */
    memset(g_files, 0, sizeof g_files);
    memset(g_files_used, 0, sizeof g_files_used);
    memset(g_blocks, 0, sizeof g_blocks);
    dpmi_next = DPMI_HEAP;
    g_dos_next = DOS_MEM_BASE;
    g_dos_end = DOS_MEM_END;
    g_exited = 0;
    build_psp();                    /* registers the environment's descriptor */
}

int dos32_exited(void) { return g_exited; }

uint32_t dos32_seg_base(uint16_t selector) { return dos32_desc_base(selector); }

uint32_t dos32_vector(uint8_t n) { return g_ivt[n]; }
uint16_t dos32_vector_sel(uint8_t n) { return g_ivt_sel[n]; }
void     dos32_set_vector(uint8_t n, uint32_t off) { g_ivt[n] = off; g_ivt_sel[n] = 0; }

/* ---- INT 21h ------------------------------------------------------------------- */
static int int21(void)
{
    char name[256], path[600];
    FILE *f;
    int h = BX() & 0xff;

    switch (AX() & 0xff00) {
        case 0x0900: {                      /* print string DS:DX up to '$' */
            char buf[512];
            uint32_t at = dos_ptr32();
            int n = 0;
            while (n < (int)sizeof buf - 1) {
                char c = (char)mem_read8(at + (uint32_t)n);
                if (c == '$') break;
                buf[n++] = c;
            }
            buf[n] = 0;
            fputs(buf, stderr);
            return 1;
        }
        case 0x0200:                        /* putchar DL */
            fputc(DL(), stderr);
            return 1;
        case 0x0e00:                        /* teletype AL */
            fputc(AX() & 0xff, stderr);
            return 1;
        case 0x3000:                        /* get DOS version; 'DX' = extender present */
            AX() = 0x0005;                  /* DOS 5.00 */
            // the DOS/4GW signature is the *upper half of EAX* ('DX' = 0x4458), which is
            // what _cstart tests with `shr eax,16 / cmp ax,4458h` - not DX
            R16(0x002) = 0x4458;
            set_cf(0);
            return 1;
        case 0x2500:                        /* set interrupt vector (AL = number) */
            /* DOS/4GW's protected-mode 25h takes the handler as DS:EDX and resolves DS the
             * way DOS resolves a segment - through its descriptor.  Both kinds of caller in
             * this program depend on that: the SOS driver installs its own handler with the
             * extender's *flat* selector (DS = 0x407, base 0), so DS:0x289D7 is the linear
             * 0x289D7 - and its uninstall restores the BIOS tick with the selector 0204h
             * gave it back (DS = 0x457, base 0xF0000, EDX = 0xFEA5), which is 0xFFEA5, the
             * machine's tick.  Storing the bare EDX put 0xFEA5 into vector 08h and the next
             * delivery jumped into the middle of nowhere: `call to 0x0000fea5, which is not
             * inside any translated function`, 23.4 M polls into the accept path. */
            vec_note("INT 21h 25h", (uint8_t)(AX() & 0xff), R32(0x008), DS());
            g_ivt[AX() & 0xff] = dos32_seg_base(DS()) + R32(0x008);
            g_ivt_sel[AX() & 0xff] = DS();
            set_cf(0);
            return 1;
        case 0x3500: {                      /* get interrupt vector -> ES:BX */
            uint16_t sel; uint32_t off;
            vector_far((uint8_t)(AX() & 0xff), &sel, &off);
            ES() = sel;
            BX() = (uint16_t)off;
            set_cf(0);
            return 1;
        }
        case 0x3300:                        /* control-break check: off */
            DX() = 0;
            AX() = (AX() & 0xff00) | 0;
            set_cf(0);
            return 1;
        case 0x1900:                        /* current drive: C: */
            AX() = (AX() & 0xff00) | 2;
            return 1;
        case 0x1a00:                        /* set disk transfer area */
            set_cf(0);
            return 1;
        case 0x2a00:                        /* get date: 1995-01-01 */
            CX() = 1995; DX() = 0x0101;
            AX() = (AX() & 0xff00) | 0;     /* Sunday */
            return 1;
        case 0x2c00: {                      /* get time: the harness's own clock */
            /* The .GDV player paces itself by polling the DOS clock (INT 21h AH=2Ch) until the
             * hundredths change, so a frozen timestamp is an endless spin.  The clock is the
             * virtual one the models run on: 1 us per poll, which is the same time base
             * vga_tick and pit_tick advance. */
            unsigned long long cs = (host_virtual_us() / 10000ull);     /* hundredths */
            CX() = 0;                                                   /* 00:00 */
            DX() = (uint16_t)(((cs % 60ull) << 8) | (cs % 100ull));
            return 1;
        }
        case 0x3600:                        /* free disk space: plenty */
            AX() = 8; BX() = 0xffff; CX() = 512; DX() = 0xffff;
            set_cf(0);
            return 1;
        case 0x4700:                        /* get current directory */
            mem_write8(dos_ptrsi(), 0);
            set_cf(0);
            return 1;
        case 0x4800:                        /* allocate memory block: 64 KB at 0x9000 */
            BX() = 0x1000;
            set_cf(0);
            return 1;
        case 0x4900:                        /* free memory block */
            set_cf(0);
            return 1;
        case 0x4a00:                        /* resize memory block: always enough room */
            set_cf(0);
            return 1;
        case 0x4c00:                        /* terminate */
            g_exited = 1;
            fprintf(stderr, "guest: INT 21h 4Ch - the program terminated (exit code %d)\n", AX() & 0xff);
            set_cf(0);
            return 1;
        case 0x3d00:                        /* open file */
        case 0x3c00: {                      /* create file */
            int create = (AX() & 0xff00) == 0x3c00;
            guest_str(dos_ptr32(), name, sizeof name);
            host_path(name, path, sizeof path);
            f = create ? fopen(path, "wb") : fopen(path, (AX() & 3) ? "r+b" : "rb");
            if (trace_dos())
                fprintf(stderr, "guest: DOS %s %08x -> \"%s\" -> %s%s\n",
                        create ? "create" : "open  ", (unsigned)R32(0x008), name, path,
                        f ? "" : "  (not found)");
            if (!f) { R32(0x000) = 2; set_cf(1); return 1; }     /* file not found */
            h = alloc_handle(f, name);
            if (h < 0) { R32(0x000) = 4; set_cf(1); return 1; }  /* too many open files */
            /* DOS/4GW returns a full EAX; the runtime copies it into ECX without masking,
             * so every 16-bit result is zero-extended */
            R32(0x000) = (uint32_t)h;
            set_cf(0);
            return 1;
        }
        case 0x3e00:                        /* close */
            if (h >= 0 && h <= 2) { R32(0x000) = 0; set_cf(0); return 1; }  /* the console */
            f = get_handle(h);
            if (!f) { R32(0x000) = 6; set_cf(1); return 1; }
            fclose(f);
            g_files[h] = NULL;
            g_files_used[h] = 0;
            R32(0x000) = 0;
            set_cf(0);
            return 1;
        case 0x3f00: {                      /* read ECX bytes into DS:EDX */
            uint32_t at = dos_ptr32();
            uint32_t want = xfer_count();
            uint32_t n;
            if (h == 0) {                   /* the console never has input in this harness */
                R32(0x000) = 0;
                set_cf(0);
                return 1;
            }
            f = get_handle(h);
            if (!f) { R32(0x000) = 6; set_cf(1); return 1; }
            if (at >= GUEST_RAM_SIZE) { R32(0x000) = 0; set_cf(1); return 1; }
            if (want > GUEST_RAM_SIZE - at) want = GUEST_RAM_SIZE - at;
            n = (uint32_t)fread(g_mem + at, 1, want, f);
            guest_touch(at, n);
            if (trace_dos())
                fprintf(stderr, "guest: DOS read   h=%d %08x <- %u of %u bytes\n",
                        h, at, n, want);
            R32(0x000) = n;
            set_cf(0);
            return 1;
        }
        case 0x4000: {                      /* write ECX bytes from DS:EDX */
            uint32_t at = dos_ptr32();
            uint32_t want = xfer_count();
            if (h == 2 || h == 1) {         /* the runtime prints its errors to "handle 2",
                                             * which is the DOS error code for "not found" */
                fwrite(g_mem + at, 1, want, h == 1 ? stdout : stderr);
                R32(0x000) = want;
                set_cf(0);
                return 1;
            }
            f = get_handle(h);
            if (!f) { R32(0x000) = 6; set_cf(1); return 1; }
            if (at >= GUEST_RAM_SIZE) { R32(0x000) = 0; set_cf(1); return 1; }
            if (want > GUEST_RAM_SIZE - at) want = GUEST_RAM_SIZE - at;
            R32(0x000) = (uint32_t)fwrite(g_mem + at, 1, want, f);
            set_cf(0);
            return 1;
        }
        case 0x4200: {                      /* lseek: CX:DX = signed offset, AL = whence */
            long off, pos;
            if (h >= 0 && h <= 2) {         /* a character device: position 0, no seeking */
                DX() = 0; AX() = 0;
                set_cf(0);
                return 1;
            }
            f = get_handle(h);
            if (!f) { AX() = 6; set_cf(1); return 1; }
            off = (long)(int32_t)(((uint32_t)CX() << 16) | DX());   /* signed! */
            if (fseek(f, off, (AX() & 0xff) == 0 ? SEEK_SET : (AX() & 0xff) == 1 ? SEEK_CUR : SEEK_END)) {
                AX() = 1; set_cf(1); return 1;
            }
            pos = ftell(f);
            if (trace_dos())
                fprintf(stderr, "guest: DOS seek   h=%d %ld (%d) -> %ld\n", h, off,
                        AX() & 0xff, (long)pos);
            DX() = (uint16_t)((uint32_t)pos >> 16);
            AX() = (uint16_t)pos;
            set_cf(0);
            return 1;
        }
        case 0x4300:                        /* get/set file attributes */
            if ((AX() & 0xff) == 0) { CX() = 0; set_cf(0); }
            else set_cf(0);
            return 1;
        case 0x4400:                        /* IOCTL: device information */
            if ((AX() & 0xff) == 0) {
                /* 0x80: character device, 0x01/0x02: stdin/stdout, 0x04: NUL-like output,
                 * 0x20: binary mode.  The runtime only asks so that it does not try to
                 * seek a stream it cannot seek. */
                DX() = (h >= 0 && h <= 2) ? 0x80d3 : 0x0002;
                set_cf(0);
            }
            else set_cf(0);
            return 1;
        case 0x4e00: case 0x4f00:            /* find first/next: no more files */
            AX() = 18; CX() = 0; set_cf(1);
            return 1;
        case 0x5100:                        /* get PSP */
            BX() = (uint16_t)g_psp_selector;
            return 1;
        case 0x6200:                        /* get PSP (DOS 3.x) */
            BX() = (uint16_t)g_psp_selector;
            return 1;
        case 0xed00:                        /* DOS/4GW: no extended block beyond DS */
            AX() = 0;
            set_cf(0);
            return 1;
        case 0xff00:                        /* Phar Lap/DOS-4GW API entry */
            if (BX() == 0x5048 || (BX() == 0x4152)) {    /* 'PH' / low word of 'PHAR' */
                ES() = (uint16_t)g_psp_selector;
                AX() = (AX() & 0xff00) | 0xff;           /* AL = present */
                set_cf(0);
                return 1;
            }
            AX() = 0;
            set_cf(1);
            return 1;
        default:
            return 0;
    }
}

/* ---- INT 31h: DPMI -------------------------------------------------------------- */
static int int31(void)
{
    uint32_t size, base;
    switch (AX()) {
        case 0x0000: {                      /* allocate CX LDT descriptors; AX = the first */
            int n = CX() ? CX() : 1;
            uint16_t first = 0;
            for (int k = 0; k < n; k++) {
                uint16_t s = alloc_desc();
                if (!s) { AX() = 0x8011; set_cf(1); return 1; }   /* out of descriptors */
                if (!k) first = s;
            }
            DX() = 0;                        /* the whole result is in AX, as DPMI defines */
            AX() = first;
            if (trace_dpmi())
                fprintf(stderr, "dpmi: 0000h -> selector %04x\n", first);
            set_cf(0);
            return 1;
        }
        case 0x0001:                        /* free descriptor: BX = selector */
            if (desc_index(BX()) >= 0) g_desc[desc_index(BX())].used = 0;
            set_cf(0);
            return 1;
        case 0x0006:                        /* get segment base: BX = selector -> CX:DX */
            base = dos32_desc_base(BX());
            CX() = (uint16_t)(base >> 16);
            DX() = (uint16_t)base;
            if (trace_dpmi())
                fprintf(stderr, "dpmi: 0006h sel %04x base %08x\n", BX(), base);
            set_cf(0);
            return 1;
        case 0x0600:                        /* lock linear region:  BX:CX = start, SI:DI = size */
        case 0x0601:                        /* unlock linear region */
            /* DOS/4GW pages its own address space; the SOS installer locks and unlocks the
             * regions it installs into (FUN_0005E4B0 walks 17 of them) and only treats a
             * failure as fatal, so "the host may page everything it owns" is the answer
             * both services give here.  These are *not* the base/limit queries 0006h/0007h. */
            if (trace_dpmi())
                fprintf(stderr, "dpmi: %04xh %s %08x + %08x\n", AX(),
                        (AX() & 1) ? "unlock" : "lock ",
                        ((uint32_t)BX() << 16) | CX(), ((uint32_t)SI() << 16) | DI());
            set_cf(0);
            return 1;
        case 0x0007:                        /* set segment base: BX = selector, CX:DX = base */
            if (desc_index(BX()) >= 0) g_desc[desc_index(BX())].base = ((uint32_t)CX() << 16) | DX();
            if (trace_dpmi())
                fprintf(stderr, "dpmi: %04xh sel %04x base := %08x%s\n", AX(), BX(),
                        ((uint32_t)CX() << 16) | DX(),
                        desc_index(BX()) < 0 ? "  (selector not allocated here)" : "");
            set_cf(0);
            return 1;
        case 0x0008:                        /* set segment limit */
            if (desc_index(BX()) >= 0)
                g_desc[desc_index(BX())].limit = ((uint32_t)CX() << 16) | DX();
            set_cf(0);
            return 1;
        case 0x0009:                        /* set access rights: BX = selector, CX = rights */
            if (desc_index(BX()) >= 0) g_desc[desc_index(BX())].rights = CX();
            set_cf(0);
            return 1;
        case 0x0100: {                      /* allocate DOS memory: BX = paragraphs */
            /* A real machine's DOS memory pool is ~600 KiB and almost all of it is
             * taken; the resource installer probes for exactly that by asking for
             * 0xFFFF paragraphs and reporting "DOS memory damaged" if the request
             * *succeeds* (FUN_000256CA).  So the pool has to have a real size. */
            if (BX() > g_dos_end - g_dos_next) { AX() = 8; set_cf(1); return 1; }
            AX() = (uint16_t)g_dos_next;              /* the block, as a segment */
            {
                uint16_t sel = alloc_desc();
                if (sel) g_desc[desc_index(sel)].base = (uint32_t)g_dos_next * 16u;
                DX() = sel;                           /* ... and as a selector */
            }
            if (trace_dpmi())
                fprintf(stderr, "dpmi: 0100h %04x paragraphs -> seg %04x sel %04x\n",
                        BX(), AX(), DX());
            g_dos_next += BX();
            set_cf(0);
            return 1;
        }
        case 0x0101:                        /* free DOS memory: DX = selector */
            set_cf(0);
            return 1;
        case 0x0200: {                      /* get real-mode vector: BL = number */
            /* the real-mode pair is a segment:offset - and the machine owns two of these
             * handlers (the BIOS tick on 08h, and the BIOS INT 15h the keyboard hook
             * chains to when a request is not its own) */
            uint8_t n = (uint8_t)(BX() & 0xff);
            if (g_rm_ivt[n]) {
                CX() = (uint16_t)(g_rm_ivt[n] >> 16);
                DX() = (uint16_t)g_rm_ivt[n];
            } else if (n == 0x08) { CX() = BIOS_TICK_SEG; DX() = BIOS_TICK_OFF; }
            else if (n == 0x15)   { CX() = BIOS_INT15_SEG; DX() = BIOS_INT15_OFF; }
            else { CX() = 0; DX() = (uint16_t)(g_ivt[n] & 0xffff); }
            set_cf(0);
            return 1;
        }
        case 0x0201:                        /* set real-mode vector */
            dos32_set_rm_vector((uint8_t)(BX() & 0xff), CX(), DX());
            set_cf(0);
            return 1;
        case 0x0204: {                      /* get protected-mode vector: BL = number */
            uint16_t sel; uint32_t off;
            vector_far((uint8_t)(BX() & 0xff), &sel, &off);
            CX() = sel;
            R32(0x008) = off;
            set_cf(0);
            return 1;
        }
        case 0x0205:                        /* set protected-mode vector: BL, CX:EDX */
            vec_note("INT 31h 0205h", (uint8_t)(BX() & 0xff), R32(0x008), CX());
            g_ivt[BX() & 0xff] = dos32_seg_base(CX()) + R32(0x008);
            g_ivt_sel[BX() & 0xff] = CX();
            set_cf(0);
            return 1;
        case 0x0300: {                      /* simulate real-mode interrupt: BL = number */
            uint32_t at = R32(0x01c);       /* ES:EDI - full 32-bit offset */
            uint8_t vec = (uint8_t)(BX() & 0xff);
            /* the real-mode call structure, in the order DPMI defines it */
            R32(0x01c) = mem_read32(at + 0x00);   /* EDI */
            R32(0x018) = mem_read32(at + 0x04);   /* ESI */
            R32(0x014) = mem_read32(at + 0x08);   /* EBP */
            R32(0x00c) = mem_read32(at + 0x10);   /* EBX */
            R32(0x008) = mem_read32(at + 0x14);   /* EDX */
            R32(0x004) = mem_read32(at + 0x18);   /* ECX */
            R32(0x000) = mem_read32(at + 0x1c);   /* EAX */
            if (!dos32_int(vec)) {
                fprintf(stderr, "guest: INT 31h 0300h: real-mode INT %02xh not modelled\n", vec);
            }
            mem_write32(at + 0x00, R32(0x01c));
            mem_write32(at + 0x04, R32(0x018));
            mem_write32(at + 0x08, R32(0x014));
            mem_write32(at + 0x10, R32(0x00c));
            mem_write32(at + 0x14, R32(0x008));
            mem_write32(at + 0x18, R32(0x004));
            mem_write32(at + 0x1c, R32(0x000));
            mem_write32(at + 0x20, (R32(0x280) & 0xffffu) | 0x200u);
            set_cf(0);
            return 1;
        }
        case 0x0500:                        /* get free memory information */
            dpmi_fill_free_info();
            set_cf(0);
            return 1;
        case 0x0400:                        /* get DPMI version: AH = major, AL = minor */
            /* DOS/4GW implements DPMI 0.9, so the word is 0.90 (AH=0, AL=90); CL names the
             * processor (3 = 80386, the LE header's own answer) and BX the flags.  The .GDV
             * player's host probe (FUN_00015452) only requires major+minor > 0, but returning
             * a real version keeps a program that inspects it honest. */
            AX() = 0x005A;
            BX() = 0;
            CL() = 3;
            set_cf(0);
            return 1;
        case 0x0501:                        /* allocate memory block: BX:CX = size */
            /* The loader computes the descriptor base as (BX<<16)|CX from this call
             * (FUN_00064c86: MOV DX,CX / MOV CX,BX / INT 31h 0007h), so the pair it
             * wants back is the linear address split high:low, not the DPMI literal
             * "selector in BX".  Keep that; the guest's own arithmetic is the contract. */
            size = ((uint32_t)BX() << 16) | CX();
            base = dpmi_alloc(size);
            if (!base) { AX() = 0x8012; set_cf(1); return 1; }   /* out of memory */
            BX() = (uint16_t)(base >> 16);
            CX() = (uint16_t)base;
            if (trace_dpmi())
                fprintf(stderr, "dpmi: 0501h alloc %06x -> base %08x\n", size, base);
            set_cf(0);
            return 1;
        case 0x0502:                        /* resize: SI:DI = handle, BX:CX = size */
            set_cf(0);
            return 1;
        case 0x0503:                        /* free memory block: SI:DI = handle */
            dpmi_free(((uint32_t)SI() << 16) | DI());
            set_cf(0);
            return 1;
        default:
            return 0;
    }
}

/* ---- INT 2Fh, 16h, 10h, 11h ------------------------------------------------------ */
static int int2f(void)
{
    switch (AX()) {
        case 0x1600:                        /* Windows multiplex: not Windows */
            AX() = 0;
            return 1;
        case 0x1680:                        /* no Windows, no DPMI instance */
            AX() = 0;
            return 1;
        case 0x1686:                        /* a DPMI host is here: AX = 0 */
            /* The .GDV player asks this before falling back to INT 31h/0400 for the version
             * (FUN_00015452: AX = 0 means a host answered, AX != 0 means none).  This machine
             * *is* the host - it answers INT 31h - so the pair has to agree, or the player
             * takes its no-DPMI path.  The entry point some hosts return in ES:DI has no
             * meaning here (services are entered through INT 31h) and the caller ignores it. */
            AX() = 0;
            set_cf(0);
            return 1;
        default:
            return 0;
    }
}

static int int16(void)
{
    /* The key source is the machine's (runtime32.c schedules presses, delivers them the
     * way INT 9 does - through the program's INT 15h/AH=4F hook first - and leaves them
     * in the BIOS buffer when the hook does not consume them).  Here we are the BIOS. */
    uint8_t scan, ascii;
    switch (AX() & 0xff00) {
        case 0x0100: case 0x1100:           /* key available? */
            if (dos32_kbd_peek(&scan, &ascii)) {
                AX() = (uint16_t)((scan << 8) | ascii);
                set_zf(0);
            } else {
                set_zf(1);
            }
            return 1;
        case 0x0000: case 0x1000:           /* read a key */
            if (dos32_kbd_peek(&scan, &ascii)) {
                AX() = (uint16_t)((scan << 8) | ascii);
                dos32_kbd_pop();
            } else {
                AX() = 0;                   /* nothing buffered: the CPU would wait here */
            }
            return 1;
        case 0x0200: case 0x1200:           /* shift state */
            AX() = 0;
            return 1;
        case 0x0500:                        /* store a keystroke: CH = scan, CL = ascii */
            dos32_kbd_push(CH(), CL());
            AX() = 0;
            return 1;
        default:
            return 0;
    }
}

static int int10(void)
{
    switch (AX() & 0xff00) {
        case 0x0000:                        /* set video mode: AL = mode */
            vga_set_mode((uint8_t)(AX() & 0xff));
            AX() = 0;
            return 1;
        case 0x1a00:                        /* get display combination code: VGA present */
            AX() = 0x1a1a; BX() = 0x0008;
            return 1;
        case 0x0f00:                        /* get video mode: AL = mode, AH = columns */
            AX() = (uint16_t)(0x5000u | vga_mode());
            BX() = 0x0000;                  /* active page 0 */
            return 1;
        case 0x1000:                        /* palette: subfunction in AL */
            switch (AX() & 0xff) {
                case 0x10: {                /* set one DAC register: BX index, DH/CH/CL */
                    vga_dac_set((uint8_t)BX(), (uint8_t)DH(), (uint8_t)CH(), (uint8_t)CL());
                    return 1;
                }
                case 0x12: {                /* set a block: BX = first, CX = count, ES:DX */
                    uint32_t p = ((uint32_t)ES() << 4) + DX();
                    for (unsigned i = 0; i < (unsigned)CX(); i++) {
                        vga_dac_set((uint8_t)(BX() + i), g_mem[p], g_mem[p + 1], g_mem[p + 2]);
                        p += 3;
                    }
                    return 1;
                }
                case 0x15: {                /* read a block: BX = first, CX = count, ES:DX */
                    uint32_t p = ((uint32_t)ES() << 4) + DX();
                    for (unsigned i = 0; i < (unsigned)CX(); i++) {
                        uint8_t r, g, b;
                        vga_dac_get((uint8_t)(BX() + i), &r, &g, &b);
                        g_mem[p] = r; g_mem[p + 1] = g; g_mem[p + 2] = b;
                        p += 3;
                    }
                    return 1;
                }
                case 0x17: {                /* read one: BX = index */
                    uint8_t r, g, b;
                    vga_dac_get((uint8_t)BX(), &r, &g, &b);
                    DH() = r; CH() = g; CL() = b;
                    return 1;
                }
                default:
                    return 0;
            }
        case 0x1200:                        /* EGA/VGA: return "not EGA BIOS" */
            BX() = 0xff10;
            return 1;
        case 0x4f00:                        /* VESA: the subfunction is in AL */
            return vga_vesa();
        default:
            return 0;
    }
}

/* ---- entry point ----------------------------------------------------------------- */
/* ---- INT 33h: the mouse driver -------------------------------------------------- */
/* The machine this state is compared against has a mouse: the install ships a DOSBox
 * configuration with one, and the program's input module asks for it (INT 33h 0000) and
 * then polls it for motion (000Bh) instead of scanning its key table.  So the driver is
 * present and reports two buttons; what it does not have is a hand on it, so the motion
 * counters stay zero until the host (or a script) moves it.  The event handler is stored
 * so that a scripted event can be delivered the way the driver delivers it. */
static struct {
    int      x, y, buttons, shown;
    int      minx, maxx, miny, maxy;
    int      dx, dy;                    /* motion not yet read by 000Bh */
    uint16_t handler_off, handler_sel, handler_mask;
} g_mouse;

int dos32_mouse_present(void) { return 1; }

/* The event handler the program installed (INT 33h 000Ch), as a linear address.
 *
 * The program registers it as `PUSH CS; POP ES; MOV EDX,0x1FED6; INT 33h 000Ch`, i.e. a
 * 16-bit *offset* under its own code selector - a handler at linear 0x1FED6, 0xFED6 into
 * the code object.  That is exactly the address DOS/4GW's INT 33h shim has to build for a
 * protected-mode client whose mouse driver is a real-mode TSR: the extender keeps a
 * real-mode window over each of the client's objects, so `CS:0xFED6` means "0xFED6 into
 * the code object".  Our client's CS is flat (the program's own far pointers are
 * `(CS, linear)`, see runtime32.c), so the window is applied here: the object base plus the
 * 16-bit offset.  The result is the same linear address the original machine computes,
 * which is what the state has to agree on. */
uint32_t dos32_mouse_handler(uint16_t *mask)
{
    uint32_t lin;
    if (!g_mouse.handler_off) return 0;
    if (mask) *mask = g_mouse.handler_mask;
    lin = dos32_seg_base(g_mouse.handler_sel) + g_mouse.handler_off;
    if (g_mouse.handler_off <= 0xFFFFu && dos32_is_our_selector(g_mouse.handler_sel))
        lin = DOS32_CODE_WINDOW + g_mouse.handler_off;
    return lin;
}

void dos32_mouse_move(int dx, int dy)
{
    g_mouse.dx += dx; g_mouse.dy += dy;
    g_mouse.x += dx;  g_mouse.y += dy;
    if (g_mouse.x < g_mouse.minx) g_mouse.x = g_mouse.minx;
    if (g_mouse.x > g_mouse.maxx) g_mouse.x = g_mouse.maxx;
    if (g_mouse.y < g_mouse.miny) g_mouse.y = g_mouse.miny;
    if (g_mouse.y > g_mouse.maxy) g_mouse.y = g_mouse.maxy;
}

void dos32_mouse_buttons(int b) { g_mouse.buttons = b & 3; }

void dos32_mouse_state(int *bx, int *cx, int *dx)
{
    if (bx) *bx = g_mouse.buttons;
    if (cx) *cx = g_mouse.x;
    if (dx) *dx = g_mouse.y;
}

static int int33(void)
{
    /* The mouse driver a machine with a mouse has: the program asks once (INT 33h 0000h) and
     * then installs its event handler as `ES:DX` with ES = CS and DX the 16-bit offset of a
     * handler in the code object (0xFED6 for the handler at linear 0x1FED6, 0x1FD61).  The
     * handler is reached through DOS/4GW's real-mode window over that object -
     * dos32_mouse_handler() builds the linear address - so the driver has to say yes. */
    switch (AX()) {
        case 0x0000:                        /* reset: installed, two buttons, cursor centred */
            g_mouse.buttons = 0; g_mouse.shown = 1;
            g_mouse.minx = 0; g_mouse.maxx = 319; g_mouse.miny = 0; g_mouse.maxy = 199;
            g_mouse.x = 160; g_mouse.y = 100;
            g_mouse.handler_off = g_mouse.handler_sel = g_mouse.handler_mask = 0;
            AX() = 0xFFFF;
            BX() = 2;
            return 1;
        case 0x0001: g_mouse.shown = 1; return 1;          /* show cursor */
        case 0x0002: g_mouse.shown = 0; return 1;          /* hide cursor */
        case 0x0003:                        /* position and button state */
            CX() = (uint16_t)g_mouse.x;
            DX() = (uint16_t)g_mouse.y;
            BX() = (uint16_t)g_mouse.buttons;
            return 1;
        case 0x0004:                        /* set position */
            g_mouse.x = CX(); g_mouse.y = DX();
            return 1;
        case 0x0007: g_mouse.minx = CX(); g_mouse.maxx = DX(); return 1;
        case 0x0008: g_mouse.miny = CX(); g_mouse.maxy = DX(); return 1;
        case 0x000B:                        /* motion counters since the last call */
            CX() = (uint16_t)g_mouse.dx;
            DX() = (uint16_t)g_mouse.dy;
            g_mouse.dx = g_mouse.dy = 0;
            return 1;
        case 0x000C:                        /* set the event handler: mask CX, ES:DX */
            g_mouse.handler_mask = CX();
            g_mouse.handler_off = DX();
            g_mouse.handler_sel = ES();
            return 1;
        case 0x000F: AX() = 0; BX() = 0; CX() = 0; DX() = 0; return 1;
        case 0x0010: CX() = 8; DX() = 16; return 1;        /* mickeys per 8 pixels */
        case 0x0015: AX() = 0; BX() = 0; return 1;         /* save-state buffer size */
        case 0x0016: case 0x0017: return 1;                /* save / restore state */
        default: return 0;
    }
}

int dos32_int(uint8_t vector)
{
    switch (vector) {
        case 0x10: return int10();
        /* equipment word: diskette, 80x87 present, 80x25 colour - the game refuses to run
         * without a coprocessor ("Maths coprocessor required."), so bit 1 must be set */
        case 0x11: R32(0x000) = 0x0025; return 1;
        case 0x16: return int16();
        case 0x21: return int21();
        case 0x2f: return int2f();
        case 0x31: return int31();
        case 0x33: return int33();
        default:   return 0;
    }
}

/* ---- state fixture ------------------------------------------------------------- */
/* Everything the DOS/DPMI model keeps outside guest RAM: the selector table, the two
 * vector tables, the memory blocks and the mouse driver.  File handles are stored by DOS
 * name and position, so a replayed function that reads is handed the same bytes.
 */
struct dos32_state {
    uint32_t psp_selector, exited, dos_next, dos_end, dpmi_next, file_count;
    uint32_t ivt[256], rm_ivt[256], ivt_sel[256];
    struct { uint16_t sel; uint32_t base, limit, rights; int used; } desc[MAX_DESC];
    struct { uint32_t base, size; } blocks[MAX_BLOCKS];
    /* real-mode segment -> selector aliases: the selectors are in `desc`, but *which*
     * segment got which selector must replay too, or the first chained BIOS tick allocates
     * a different one and the guest's frame names a selector it never saw */
    uint32_t rm_alias_n;
    uint16_t rm_alias_seg[8], rm_alias_sel[8];
    struct {
        int x, y, buttons, shown, minx, maxx, miny, maxy, dx, dy;
        uint16_t handler_off, handler_sel, handler_mask;
    } mouse;
    struct {
        char name[128];
        uint32_t used;
        uint32_t handle;                /* the DOS handle number: the guest keeps it */
        long pos;
    } files[MAX_FILES];
};

size_t dos32_state_size(void) { return sizeof(struct dos32_state); }

void dos32_state_save(void *p)
{
    struct dos32_state *s = (struct dos32_state *)p;
    memset(s, 0, sizeof *s);
    s->psp_selector = g_psp_selector;
    s->exited = (uint32_t)(g_exited ? 1 : 0);
    s->dos_next = g_dos_next; s->dos_end = g_dos_end; s->dpmi_next = dpmi_next;
    memcpy(s->ivt, g_ivt, sizeof s->ivt);
    memcpy(s->rm_ivt, g_rm_ivt, sizeof s->rm_ivt);
    /* the selector half of each far pointer: the *offset* alone does not say whether a
     * vector is flat client code or a module body (base 0x800000), and the delivery has to
     * know exactly that (machine_enter runs module code in the interpreter) */
    for (int i = 0; i < 256; i++) s->ivt_sel[i] = g_ivt_sel[i];
    memcpy(s->desc, g_desc, sizeof s->desc);
    memcpy(s->blocks, g_blocks, sizeof s->blocks);
    s->rm_alias_n = (uint32_t)rm_alias_n;
    for (int i = 0; i < 8; i++) { s->rm_alias_seg[i] = rm_alias_cache[i].seg; s->rm_alias_sel[i] = rm_alias_cache[i].sel; }
    s->mouse.x = g_mouse.x; s->mouse.y = g_mouse.y;
    s->mouse.buttons = g_mouse.buttons; s->mouse.shown = g_mouse.shown;
    s->mouse.minx = g_mouse.minx; s->mouse.maxx = g_mouse.maxx;
    s->mouse.miny = g_mouse.miny; s->mouse.maxy = g_mouse.maxy;
    s->mouse.dx = g_mouse.dx; s->mouse.dy = g_mouse.dy;
    s->mouse.handler_off = g_mouse.handler_off;
    s->mouse.handler_sel = g_mouse.handler_sel;
    s->mouse.handler_mask = g_mouse.handler_mask;
    for (int i = 0; i < MAX_FILES; i++) {
        if (!g_files[i]) continue;
        s->files[s->file_count].used = 1;
        s->files[s->file_count].handle = (uint32_t)i;
        snprintf(s->files[s->file_count].name, sizeof s->files[s->file_count].name, "%s",
                 g_files_name[i]);
        s->files[s->file_count].pos = ftell(g_files[i]);
        s->file_count++;
    }
}

void dos32_state_load(const void *p)
{
    const struct dos32_state *s = (const struct dos32_state *)p;
    char path[512];
    g_psp_selector = s->psp_selector;
    g_exited = (int)s->exited;
    g_dos_next = s->dos_next; g_dos_end = s->dos_end; dpmi_next = s->dpmi_next;
    memcpy(g_ivt, s->ivt, sizeof g_ivt);
    memcpy(g_rm_ivt, s->rm_ivt, sizeof g_rm_ivt);
    for (int i = 0; i < 256; i++) g_ivt_sel[i] = (uint16_t)s->ivt_sel[i];
    memcpy(g_desc, s->desc, sizeof g_desc);
    memcpy(g_blocks, s->blocks, sizeof g_blocks);
    rm_alias_n = (int)(s->rm_alias_n <= 8 ? s->rm_alias_n : 0);
    for (int i = 0; i < 8; i++) { rm_alias_cache[i].seg = s->rm_alias_seg[i]; rm_alias_cache[i].sel = s->rm_alias_sel[i]; }
    g_mouse.x = s->mouse.x; g_mouse.y = s->mouse.y;
    g_mouse.buttons = s->mouse.buttons; g_mouse.shown = s->mouse.shown;
    g_mouse.minx = s->mouse.minx; g_mouse.maxx = s->mouse.maxx;
    g_mouse.miny = s->mouse.miny; g_mouse.maxy = s->mouse.maxy;
    g_mouse.dx = s->mouse.dx; g_mouse.dy = s->mouse.dy;
    g_mouse.handler_off = s->mouse.handler_off;
    g_mouse.handler_sel = s->mouse.handler_sel;
    g_mouse.handler_mask = s->mouse.handler_mask;
    for (int i = 0; i < MAX_FILES; i++) {
        if (g_files[i]) { fclose(g_files[i]); g_files[i] = NULL; g_files_name[i][0] = 0; }
    }
    for (uint32_t k = 0; k < s->file_count && k < MAX_FILES; k++) {
        unsigned h = s->files[k].handle;
        /* The guest holds the handle number in its own memory, so the replay has to
         * reopen the file at that *same* slot: compacting them shifts every handle and
         * the first seek on one reads the wrong file (or none). */
        if (h < 5 || h >= MAX_FILES) continue;
        host_path(s->files[k].name, path, sizeof path);
        g_files[h] = fopen(path, "rb");
        if (!g_files[h]) {
            fprintf(stderr, "state: cannot reopen \"%s\" (%s) for a replay\n",
                    s->files[k].name, path);
            continue;
        }
        fseek(g_files[h], s->files[k].pos, SEEK_SET);
        snprintf(g_files_name[h], sizeof g_files_name[h], "%s", s->files[k].name);
        g_files_used[h] = 1;
    }
}