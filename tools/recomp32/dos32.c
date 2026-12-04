/*
 * dos32.c - DOS, DPMI and BIOS service models for the recompiled program.
 *
 * The guest is a DOS/4GW program, so "DOS" here means what the extender presents: a flat
 * 32-bit address space, a PSP with a memory block big enough for the heap, and DOS file
 * calls whose names point into real-mode memory.  Everything is a function of g_regs /
 * g_mem, so the same object can be used by the C harness and, later, by the Unity port.
 *
 * What is modelled (each with the exact register contract DOS or DPMI documents):
 *
 *   INT 21h  30 version (+'DX' extender signature), 25/35 vectors, 09/02/40 output,
 *            3C/3D/3E/3F/42/43/44 file I/O, 47 cwd, 48/49/4A memory, 4C exit, 4E/56/57,
 *            19/1A/2A/2C/33/36/51/62 misc, ED (DOS/4GW "no extended block").
 *   INT 21h  FF00 with BX='PHAR': the Phar Lap/DOS-4GW API entry - returns the PSP
 *            segment in ES and AL=0xFF (extender present).
 *   INT 2Fh  1600 (Windows multiplex): AL=0, "not running under Windows".
 *   INT 31h  0006/0007/0008/0009 descriptor queries, 0100/0101 DOS memory, 0200/0201
 *            real-mode vectors, 0300 simulate real-mode interrupt, 0500/0501/0502/0503
 *            the memory-block allocator the Watcom runtime's heap uses.
 *
 * File names arrive as real-mode DS:DX pointers into the "transfer buffer" the runtime
 * keeps; they are resolved against res/game (override with SLIP_RES).
 */
#include "dos32.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <ctype.h>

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

/* DOS calls take DS:DX.  The runtime's DS selector is based at the automatic data
 * object (0x70000): the message it prints at the pointer 0x70680 arrives as DX=0x680,
 * and the config file name at 0x70164 as DX=0x164. */
#define DOS_DATA_BASE 0x70000u

static uint32_t g_psp_selector = PSP_SEG;
static uint32_t g_ivt[256];               /* vectors the guest installed */
static char     g_root[512] = "res/game";
static int      g_exited;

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

static void set_cf(int on)  { R8(0x200) = on ? 1 : 0; }
static void set_zf(int on)  { R8(0x206) = on ? 1 : 0; }
/* A DOS pointer: the runtime keeps DS based at the data object */
static uint32_t dos_ptr(uint16_t off) { return DOS_DATA_BASE + off; }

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

static int alloc_handle(FILE *f)
{
    for (int i = 5; i < MAX_FILES; i++)          /* 0..4 are DOS's standard handles */
        if (!g_files[i]) { g_files[i] = f; g_files_used[i] = 1; return i; }
    fclose(f);
    return -1;
}

static FILE *get_handle(int h)
{
    if (h < 0 || h >= MAX_FILES) return NULL;
    return g_files[h];
}

/* DOS name -> host path.  The game asks for names like "SLIPSTRM.RES" or "5000"; both
 * live in the game directory. */
static void host_path(const char *dos_name, char *out, size_t n)
{
    const char *base = dos_name;
    char upper[256];
    size_t i;
    for (i = 0; i + 1 < sizeof upper && dos_name[i]; i++) upper[i] = (char)toupper((unsigned char)dos_name[i]);
    upper[i] = 0;
    if (!upper[0]) { out[0] = 0; return; }
    snprintf(out, n, "%s/%s", g_root, upper);
    (void)base;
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
    if (dpmi_next + size > GUEST_RAM_SIZE) return 0;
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
    uint32_t free_bytes = GUEST_RAM_SIZE - dpmi_next;
    mem_write32(at + 0, free_bytes);
    mem_write32(at + 4, free_bytes / 4096u);
}

/* ---- the PSP ------------------------------------------------------------------- */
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

    /* command tail, the way DOS lays it out: length byte + text + CR */
    mem_write8(p + 0x80, 5);
    memcpy(g_mem + p + 0x81, " 5000", 5);
    mem_write8(p + 0x86, 0x0d);

    /* empty environment: one zero word */
    mem_write16((uint32_t)ENV_SEG * 16, 0);
}

void dos32_set_root(const char *dir)
{
    if (dir && *dir) snprintf(g_root, sizeof g_root, "%s", dir);
}

void dos32_init(void)
{
    build_psp();
    for (int i = 0; i < 256; i++) g_ivt[i] = 0;
    memset(g_files, 0, sizeof g_files);
    memset(g_files_used, 0, sizeof g_files_used);
    memset(g_blocks, 0, sizeof g_blocks);
    dpmi_next = DPMI_HEAP;
    g_exited = 0;
}

int dos32_exited(void) { return g_exited; }

/* ---- INT 21h ------------------------------------------------------------------- */
static int int21(void)
{
    char name[256], path[600];
    FILE *f;
    int h = BX() & 0xff;

    switch (AX() & 0xff00) {
        case 0x0900: {                      /* print string DS:DX up to '$' */
            char buf[512];
            uint32_t at = dos_ptr(DX());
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
            g_ivt[AX() & 0xff] = dos_ptr(DX());
            set_cf(0);
            return 1;
        case 0x3500:                        /* get interrupt vector -> ES:BX */
            ES() = 0;
            BX() = (uint16_t)(g_ivt[AX() & 0xff] & 0xffff);
            set_cf(0);
            return 1;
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
        case 0x2c00:                        /* get time */
            CX() = 0x0000; DX() = 0x0000;
            return 1;
        case 0x3600:                        /* free disk space: plenty */
            AX() = 8; BX() = 0xffff; CX() = 512; DX() = 0xffff;
            set_cf(0);
            return 1;
        case 0x4700:                        /* get current directory */
            mem_write8(dos_ptr(SI()), 0);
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
            guest_str(dos_ptr(DX()), name, sizeof name);
            host_path(name, path, sizeof path);
            f = create ? fopen(path, "wb") : fopen(path, (AX() & 3) ? "r+b" : "rb");
            if (getenv("SLIP_TRACE_DOS"))
                fprintf(stderr, "guest: DOS %s DX=%04x -> \"%s\" -> %s%s\n",
                        create ? "create" : "open  ", DX(), name, path,
                        f ? "" : "  (not found)");
            if (!f) { R32(0x000) = 2; set_cf(1); return 1; }     /* file not found */
            h = alloc_handle(f);
            if (h < 0) { R32(0x000) = 4; set_cf(1); return 1; }  /* too many open files */
            /* DOS/4GW returns a full EAX; the runtime copies it into ECX without masking,
             * so every 16-bit result is zero-extended */
            R32(0x000) = (uint32_t)h;
            set_cf(0);
            return 1;
        }
        case 0x3e00:                        /* close */
            f = get_handle(h);
            if (!f) { R32(0x000) = 6; set_cf(1); return 1; }
            fclose(f);
            g_files[h] = NULL;
            g_files_used[h] = 0;
            R32(0x000) = 0;
            set_cf(0);
            return 1;
        case 0x3f00: {                      /* read CX bytes into DS:DX */
            uint32_t at = dos_ptr(DX());
            uint32_t n;
            f = get_handle(h);
            if (!f) { R32(0x000) = 6; set_cf(1); return 1; }
            n = (uint32_t)fread(g_mem + at, 1, CX(), f);
            R32(0x000) = n;
            set_cf(0);
            return 1;
        }
        case 0x4000: {                      /* write CX bytes from DS:DX */
            uint32_t at = dos_ptr(DX());
            if (h == 2 || h == 1) {         /* the runtime prints its errors to "handle 2",
                                             * which is the DOS error code for "not found" */
                fwrite(g_mem + at, 1, CX(), h == 1 ? stdout : stderr);
                R32(0x000) = CX();
                set_cf(0);
                return 1;
            }
            f = get_handle(h);
            if (!f) { R32(0x000) = 6; set_cf(1); return 1; }
            R32(0x000) = (uint32_t)fwrite(g_mem + at, 1, CX(), f);
            set_cf(0);
            return 1;
        }
        case 0x4200: {                      /* lseek: CX:DX = signed offset, AL = whence */
            long off, pos;
            f = get_handle(h);
            if (!f) { AX() = 6; set_cf(1); return 1; }
            off = (long)(int32_t)(((uint32_t)CX() << 16) | DX());   /* signed! */
            if (fseek(f, off, (AX() & 0xff) == 0 ? SEEK_SET : (AX() & 0xff) == 1 ? SEEK_CUR : SEEK_END)) {
                AX() = 1; set_cf(1); return 1;
            }
            pos = ftell(f);
            DX() = (uint16_t)((uint32_t)pos >> 16);
            AX() = (uint16_t)pos;
            set_cf(0);
            return 1;
        }
        case 0x4300:                        /* get/set file attributes */
            if ((AX() & 0xff) == 0) { CX() = 0; set_cf(0); }
            else set_cf(0);
            return 1;
        case 0x4400:                        /* IOCTL: report a disk file */
            if ((AX() & 0xff) == 0) { DX() = 0; set_cf(0); }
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
        case 0x0000:                        /* allocate LDT descriptors: CX of them */
            DX() = 0x0100;                  /* a throwaway selector base */
            set_cf(0);
            return 1;
        case 0x0001:                        /* free descriptor */
            set_cf(0);
            return 1;
        case 0x0006:                        /* get segment base: BX = selector */
        case 0x0600:                        /* DOS/4GW's own form of the same query */
            CX() = 0; DX() = 0;             /* every selector in this model has base 0 */
            set_cf(0);
            return 1;
        case 0x0007:                        /* set segment base */
        case 0x0008:                        /* set segment limit */
        case 0x0009:                        /* set access rights */
        case 0x0601:                        /* DOS/4GW's own form of the same calls */
        case 0x0602:
        case 0x0603:
            set_cf(0);
            return 1;
        case 0x0100:                        /* allocate DOS memory: BX = paragraphs */
            AX() = 0x1000;                  /* the block, as a real-mode segment */
            DX() = 0x0100;                  /* and as a selector */
            set_cf(0);
            return 1;
        case 0x0101:                        /* free DOS memory: DX = selector */
            set_cf(0);
            return 1;
        case 0x0200:                        /* get real-mode vector: BL = number */
            CX() = 0; DX() = (uint16_t)(g_ivt[BX() & 0xff] & 0xffff);
            set_cf(0);
            return 1;
        case 0x0201:                        /* set real-mode vector */
            g_ivt[BX() & 0xff] = ((uint32_t)CX() << 4) + DX();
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
        case 0x0501:                        /* allocate memory block: BX:CX size */
            size = ((uint32_t)BX() << 16) | CX();
            base = dpmi_alloc(size);
            if (!base) { AX() = 0x8012; set_cf(1); return 1; }   /* out of memory */
            BX() = (uint16_t)(base >> 16);
            CX() = (uint16_t)base;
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
        default:
            return 0;
    }
}

static int int16(void)
{
    /* No key has been pressed yet; the input model arrives with the PIT/PIC work. */
    switch (AX() & 0xff00) {
        case 0x0100: case 0x1100:           /* key available? */
            AX() = 0;                       /* no */
            set_zf(1);
            return 1;
        case 0x0000: case 0x1000:           /* wait for a key: nothing to give */
            AX() = 0;
            return 1;
        case 0x0200:                        /* shift state */
            AX() = 0;
            return 1;
        default:
            return 0;
    }
}

static int int10(void)
{
    switch (AX() & 0xff00) {
        case 0x1a00:                        /* get display combination code: VGA present */
            AX() = 0x1a1a; BX() = 0x0008;
            return 1;
        case 0x0f00:                        /* get video mode: 03h, 80x25 colour */
            AX() = (AX() & 0xff00) | 0x03; BX() = 0x0000;
            return 1;
        case 0x1200:                        /* EGA/VGA: return "not EGA BIOS" */
            BX() = 0xff10;
            return 1;
        default:
            return 0;
    }
}

/* ---- entry point ----------------------------------------------------------------- */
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
        default:   return 0;
    }
}
