/*
 * vga.c - the VGA's status registers, the mode state, the DAC and the framebuffer.
 *
 * What the guest needs from the video hardware, in the order it asks for it:
 *
 *   1. INT 10h 0F00h  "what mode is set?"       -> 03h (80x25 text)
 *   2. INT 10h 0013h  set mode 13h, 320x200x8   -> linear framebuffer at 0xA0000
 *   3. IN 3DAh        wait for vertical retrace -> the frame loop's clock
 *   4. OUT 3C8h/3C9h  the palette               -> 256 x (r,g,b), 6 bits each
 *   5. writes to 0xA0000..0xA7CFF               -> the picture
 *
 * Nothing here is a renderer: the framebuffer is the guest's own bytes in guest RAM (the
 * translation writes them like any other store, so --mem-hash and GUEST_WATCH cover
 * them), and --dump-fb turns mode 13h into a PPM through the DAC the guest programmed.
 * The picture is for orientation only - parity is the state.
 *
 * The raster: Input Status Register 1 (0x3DA) reports bit 3 = vertical retrace and bit 0 =
 * display enable, from the harness's *virtual clock* (runtime32.c advances it
 * VIRTUAL_US_PER_POLL microseconds per poll) at a real 70.09 Hz frame with a 1.2 ms
 * vertical retrace - the 320x200 timing the BIOS sets up.  The first version advanced the
 * raster one step per *poll*, which is a loop iteration and not a duration: the guest
 * calibrates itself by measuring a blanking pulse against the 8253 counter, so a raster and
 * a counter that both use the poll count as their tick give a calibration off by whatever
 * the loop rate happens to be.
 *
 * Not modelled: the CRTC/sequencer/graphics-controller register files and planar modes
 * (only mode 13h's linear framebuffer has a meaning here), text output, and the INT 10h
 * output functions.
 */
#include "recomp32.h"
#include "state32.h"
#include "vga.h"
#include "dos32.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define VGA_FRAME_US   13968ull     /* 70.09 Hz */
#define VGA_RETRACE_US 1200ull      /* ~5.5 lines + the vertical blank */

#define VGA_FB_BASE   0xa0000u
#define VGA_FB_WIDTH  320u
#define VGA_FB_HEIGHT 200u

static unsigned long long g_vga_us;         /* the virtual clock, in microseconds */
static uint8_t g_vga_mode = 0x03;           /* BIOS default: 80x25 text */
static uint8_t g_dac[256 * 3];              /* 6 bits per component, as written */
static uint8_t g_dac_write_index;
static uint8_t g_dac_read_index;
static unsigned g_dac_phase;                /* 0=R 1=G 2=B of the current 0x3C9 access */

void vga_tick(unsigned long long micros)
{
    g_vga_us = micros;
}

/* ---- mode set ----------------------------------------------------------------- */
static void vga_mode_set(uint8_t mode, int clear)
{
    g_vga_mode = mode;
    g_dac_phase = 0;
    g_dac_write_index = 0;
    g_dac_read_index = 0;
    /* the BIOS clears the visible page on a mode set; for mode 13h that is 0xA0000.. */
    if (clear && mode == 0x13) memset(g_mem + VGA_FB_BASE, 0, VGA_FB_WIDTH * VGA_FB_HEIGHT);
    /* ... and loads the default palette: a 64-step grey ramp is what the BIOS puts in the
     * first 64 entries.  The rest of the DAC keeps whatever it had - a real card does not
     * clear it. */
    for (unsigned i = 0; i < 64u; i++) {
        g_dac[i * 3 + 0] = (uint8_t)i;
        g_dac[i * 3 + 1] = (uint8_t)i;
        g_dac[i * 3 + 2] = (uint8_t)i;
    }
    fprintf(stderr, "vga: mode %02xh set (%s)\n", mode,
            mode == 0x13 ? "320x200x8, framebuffer at 0xA0000" : "not modelled");
}

void vga_set_mode(uint8_t mode) { vga_mode_set(mode, 1); }

/* The display a run *starts* in.  PLAYGDV is the second program of SLIP.BAT and does not
 * set a mode itself: it checks that the mode it needs is already up (0x10810, the 4F03h
 * call) and refuses the cutscene otherwise, because on the machine this is copied from
 * logo.exe has just left mode 13h in place.  So a run of the player alone starts from that
 * state, named with SLIP_VGA_MODE (the same way SLIP_ENTRY/SLIP_ESP name the entry);
 * without it the model boots in the BIOS default, which is what every other run expects. */
void vga_boot(void)
{
    const char *e = getenv("SLIP_VGA_MODE");
    if (e && *e) vga_mode_set((uint8_t)strtoul(e, NULL, 0), 1);
}

uint8_t vga_mode(void) { return g_vga_mode; }

/* ---- status register ---------------------------------------------------------- */
uint8_t vga_status(void)
{
    unsigned long long phase = g_vga_us % VGA_FRAME_US;
    int retrace = phase >= (VGA_FRAME_US - VGA_RETRACE_US);
    return (uint8_t)((retrace ? 0x08u : 0x00u) | (retrace ? 0x00u : 0x01u));
}

/* ---- DAC ---------------------------------------------------------------------- */
void vga_dac_set(uint8_t index, uint8_t r, uint8_t g, uint8_t b)
{
    g_dac[index * 3 + 0] = (uint8_t)(r & 0x3f);
    g_dac[index * 3 + 1] = (uint8_t)(g & 0x3f);
    g_dac[index * 3 + 2] = (uint8_t)(b & 0x3f);
}

void vga_dac_get(uint8_t index, uint8_t *r, uint8_t *g, uint8_t *b)
{
    *r = g_dac[index * 3 + 0];
    *g = g_dac[index * 3 + 1];
    *b = g_dac[index * 3 + 2];
}

int vga_has_port(uint16_t port)
{
    return port == 0x3c7 || port == 0x3c8 || port == 0x3c9
        || port == 0x3da || port == 0x3ba;
}

uint8_t vga_in(uint16_t port)
{
    switch (port) {
        case 0x3c7:                     /* read index */
            g_dac_phase = 0;
            return g_dac_read_index;
        case 0x3c9: {                   /* DAC data: R, G, B in sequence */
            uint8_t v = g_dac[g_dac_read_index * 3 + (g_dac_phase % 3)];
            if (++g_dac_phase >= 3) { g_dac_phase = 0; g_dac_read_index++; }
            return v;
        }
        default:                        /* 0x3DA/0x3BA: the status register */
            return vga_status();
    }
}

void vga_out(uint16_t port, uint8_t value)
{
    switch (port) {
        case 0x3c8:                     /* write index: the next 3 x 0x3C9 land there */
            g_dac_write_index = value;
            g_dac_phase = 0;
            break;
        case 0x3c9:                     /* DAC data: R, G, B in sequence */
            g_dac[g_dac_write_index * 3 + (g_dac_phase % 3)] = (uint8_t)(value & 0x3f);
            if (++g_dac_phase >= 3) { g_dac_phase = 0; g_dac_write_index++; }
            break;
        default:                        /* the write-only status registers */
            break;
    }
}

/* ---- VESA BIOS (VBE 1.2) ------------------------------------------------------- */
/* The video BIOS the cutscene player talks to.  PLAYGDV asks it what a plain VGA BIOS
 * cannot answer: FUN_00010810 (0x10810) asks 4F03h "which mode is set?" and treats any
 * answer but the mode it wants as "this machine cannot show the cutscene", and the screen
 * driver in the program's own third code object sets the mode with 4F02h and selects a
 * window with 4F05h.  Those are VBE 1.2 services, so the machine this run is compared
 * against is a VGA with a VBE 1.2 BIOS - and that is exactly what is modelled: VBE 1.2,
 * one mode (13h, 320x200x8, 64 KB at 0xA0000, one bank) and nothing the hardware cannot
 * do is claimed.  A BIOS that advertised a mode whose framebuffer does not exist would
 * send the guest to memory that is not there.
 *
 * The data it hands back (the OEM string, the mode list) lives in the video ROM window at
 * 0xC000:0x1000, i.e. linear 0xC1000 - the address a real-mode client computes from the
 * segment:offset pair, so a client that translates the pointer and one that ignores it
 * land on the same bytes.  The window is filled on the first 4F00h, so a program that
 * never asks a VESA question (SLIPSTRM.EXE sets mode 13h with INT 10h 00h and never reads
 * the BIOS data) sees the memory it always saw, byte for byte. */
/* The register file, as an interrupt handler sees it.  dos32.c's AX()/BX()/... are local to
 * that file; these are the same offsets (see recomp32.h). */
#define VESA_AX() R16(0x000)
#define VESA_BX() R16(0x00c)
#define VESA_CX() R16(0x004)
#define VESA_DX() R16(0x008)
#define VESA_DI() R16(0x01c)
#define VESA_ES() R16(0x100)
#define VESA_CF() R8(0x200)
#define VESA_ROM_LIN  0xc1000u      /* 0xC000:0x1000 */
#define VESA_ROM_SEG  0xc000u
#define VESA_ROM_OFF  0x1000u
#define VESA_MODE_LIST (VESA_ROM_LIN + 0x40u)

/* The modes the hardware has, as the BIOS describes them: packed-pixel mode 13h only. */
struct vesa_mode {
    uint16_t mode, width, height, bytes_per_line;
    uint8_t  bpp, model;
};
static const struct vesa_mode g_vesa_modes[] = {
    { 0x013, 320, 200, 320, 8, 4 },
};

static uint16_t g_vesa_bank;        /* 4F05h: the window A number */
static uint16_t g_vesa_start;       /* 4F07h: display start, in bytes */
static unsigned g_vesa_calls;       /* how many VESA calls the guest has made */
static const char VESA_OEM[] = "Slipstream 5000 machine model VGA";

static void put16(uint32_t at, uint16_t v)
{
    g_mem[at] = (uint8_t)v;
    g_mem[at + 1] = (uint8_t)(v >> 8);
}

static void put32(uint32_t at, uint32_t v)
{
    put16(at, (uint16_t)v);
    put16(at + 2, (uint16_t)(v >> 16));
}

/* A far pointer the guest passed (ES:DI, ES:DX, ...) as a linear address.  The extender's
 * flat model passes a 32-bit *offset* in a selector whose base is 0, a descriptor the
 * guest allocated through INT 31h resolves through its base, and a real-mode segment is
 * the only case where `<< 4` is right. */
static uint32_t far_lin(uint16_t sel, uint32_t off)
{
    uint32_t base = dos32_seg_base(sel);
    if (base) return base + off;
    if (sel == 0 || dos32_is_our_selector(sel)) return off;
    return ((uint32_t)sel << 4) + off;
}

static const struct vesa_mode *vesa_mode_entry(uint16_t mode)
{
    for (unsigned i = 0; i < sizeof g_vesa_modes / sizeof g_vesa_modes[0]; i++)
        if (g_vesa_modes[i].mode == mode) return &g_vesa_modes[i];
    return NULL;
}

static void vesa_materialise(void)
{
    /* Written every time, not once per process: these bytes live in g_mem, and a host that
     * boots the program again (a Unity play session does not unload the plugin) rebuilds
     * that memory from scratch - a one-shot guard would leave the second session's VESA
     * query answering zeros.  It is a few dozen bytes on a call the guest makes rarely. */
    uint32_t at = VESA_ROM_LIN;
    for (unsigned i = 0; i < sizeof VESA_OEM; i++) g_mem[at + i] = (uint8_t)VESA_OEM[i];
    at = VESA_MODE_LIST;
    for (unsigned i = 0; i < sizeof g_vesa_modes / sizeof g_vesa_modes[0]; i++) {
        put16(at, g_vesa_modes[i].mode);
        at += 2;
    }
    put16(at, 0xffff);
}

/* 4F00h: the controller information block (VBE 1.2, 256 bytes at ES:DI). */
static void vesa_info(uint32_t p)
{
    const uint32_t oem = VESA_ROM_LIN;
    vesa_materialise();
    memset(g_mem + p, 0, 256);
    g_mem[p + 0] = 'V'; g_mem[p + 1] = 'E'; g_mem[p + 2] = 'S'; g_mem[p + 3] = 'A';
    put16(p + 0x04, 0x0102);                     /* VBE 1.2 */
    put16(p + 0x06, (uint16_t)oem);
    put16(p + 0x08, VESA_ROM_SEG);               /* OEM string, 0xC000:<oem> */
    put32(p + 0x0a, 0x00000001);                 /* capabilities: DAC is switchable */
    put16(p + 0x0e, VESA_MODE_LIST & 0xffff);
    put16(p + 0x10, VESA_ROM_SEG);               /* the mode list, 0xC000:<list> */
    put16(p + 0x12, 1);                          /* total memory, 64 KB blocks */
}

/* 4F01h: one mode's information block (VBE 1.2, 256 bytes at ES:DI). */
static int vesa_mode_info(uint32_t p, uint16_t mode)
{
    const struct vesa_mode *m = vesa_mode_entry(mode);
    if (!m) return 0;
    memset(g_mem + p, 0, 256);
    put16(p + 0x00, 0x0019);                     /* supported, colour, graphics */
    g_mem[p + 0x02] = 0x07;                      /* window A: exists, readable, writable */
    g_mem[p + 0x03] = 0x00;                      /* no window B */
    put16(p + 0x04, 64);                         /* window granularity, KB */
    put16(p + 0x06, 64);                         /* window size, KB */
    put16(p + 0x08, 0xa000);                     /* window A segment */
    put16(p + 0x0a, 0x0000);                     /* no window B segment */
    put32(p + 0x0c, 0x00000000);                 /* no windowing function (VBE 1.2) */
    put16(p + 0x10, m->bytes_per_line);
    put16(p + 0x12, m->width);
    put16(p + 0x14, m->height);
    g_mem[p + 0x16] = 8;                         /* character cell */
    g_mem[p + 0x17] = 16;
    g_mem[p + 0x18] = 1;                         /* planes */
    g_mem[p + 0x19] = m->bpp;
    g_mem[p + 0x1a] = 1;                         /* banks */
    g_mem[p + 0x1b] = m->model;                  /* memory model: packed pixel */
    g_mem[p + 0x1c] = 1;                         /* bank size, 64 KB units */
    g_mem[p + 0x1d] = 0;                         /* image pages */
    return 1;
}

int vga_vesa(void)
{
    uint16_t mode = (uint16_t)(VESA_BX() & 0x7fff);
    uint8_t sub = (uint8_t)(VESA_AX() & 0xff);
    uint8_t bl = (uint8_t)(VESA_BX() & 0xff);
    int ok = 0;

    switch (sub) {
        case 0x00:                               /* controller information */
            vesa_info(far_lin(VESA_ES(), VESA_DI()));
            ok = 1;
            break;
        case 0x01:                               /* mode information */
            ok = vesa_mode_info(far_lin(VESA_ES(), VESA_DI()), VESA_CX());
            break;
        case 0x02:                               /* set mode (bit 15: keep the memory) */
            if (vesa_mode_entry(mode)) {
                vga_mode_set((uint8_t)mode, (VESA_BX() & 0x8000) == 0);
                g_vesa_bank = 0;
                ok = 1;
            }
            break;
        case 0x03:                               /* current mode */
            VESA_BX() = vga_mode();
            g_vesa_bank = 0;
            ok = 1;
            break;
        case 0x05:                               /* window control: bank in DX */
            g_vesa_bank = VESA_DX();
            ok = 1;
            break;
        case 0x06:                               /* logical scan line length */
            if (bl == 0) { VESA_BX() = 320; VESA_CX() = 320; VESA_DX() = 1; }        /* get */
            else if (bl == 1) { VESA_BX() = 320; VESA_CX() = 4; VESA_DX() = 1; }     /* set, bytes */
            else if (bl == 2) { VESA_BX() = 320; VESA_CX() = 1; VESA_DX() = 1; }     /* set, pixels */
            ok = 1;
            break;
        case 0x07:                               /* display start */
            if (bl == 0) VESA_DX() = g_vesa_start;
            else g_vesa_start = VESA_DX();
            ok = 1;
            break;
        case 0x08:                               /* DAC palette width, in bits */
            if (bl == 0) VESA_BX() = (uint16_t)((VESA_BX() & 0x00ff) | (6 << 8));
            ok = 1;
            break;
        case 0x09:                               /* palette data, like INT 10h 1012h */
            if (bl == 0) {
                uint32_t p = far_lin(VESA_ES(), VESA_DI());
                for (unsigned i = 0; i < (unsigned)VESA_CX(); i++) {
                    vga_dac_set((uint8_t)(VESA_DX() + i), g_mem[p], g_mem[p + 1], g_mem[p + 2]);
                    p += 3;
                }
                ok = 1;
            }
            break;
        default:                                 /* 4F0Ah (VBE 2.0) and the rest */
            break;
    }
    if (ok) {
        VESA_AX() = 0x004f;
        VESA_CF() = 0;                           /* CF clear */
    } else {
        VESA_AX() = 0x014f;                           /* AH=1: function not supported */
        VESA_CF() = 1;
    }
    fprintf(stderr, "vga: VESA 4F%02Xh (mode %03Xh, bank %u, call #%u) -> %s\n",
            sub, mode, (unsigned)g_vesa_bank, ++g_vesa_calls, ok ? "ok" : "not supported");
    return 1;
}

/* ---- framebuffer dump ---------------------------------------------------------- */
int vga_dump_framebuffer(const char *path)
{
    FILE *f = fopen(path, "wb");
    if (!f) { fprintf(stderr, "vga: cannot write %s\n", path); return 0; }
    if (g_vga_mode != 0x13) {
        fprintf(stderr, "vga: mode %02xh is not 13h - no framebuffer to dump\n", g_vga_mode);
        fclose(f);
        return 0;
    }
    fprintf(f, "P6\n%u %u\n255\n", VGA_FB_WIDTH, VGA_FB_HEIGHT);
    for (unsigned y = 0; y < VGA_FB_HEIGHT; y++)
        for (unsigned x = 0; x < VGA_FB_WIDTH; x++) {
            uint8_t i = g_mem[VGA_FB_BASE + y * VGA_FB_WIDTH + x];
            uint8_t rgb[3];
            rgb[0] = (uint8_t)(g_dac[i * 3 + 0] << 2);   /* 6-bit DAC -> 8-bit channel */
            rgb[1] = (uint8_t)(g_dac[i * 3 + 1] << 2);
            rgb[2] = (uint8_t)(g_dac[i * 3 + 2] << 2);
            fwrite(rgb, 1, 3, f);
        }
    fclose(f);
    fprintf(stderr, "vga: mode 13h framebuffer -> %s (%ux%u through the DAC)\n",
            path, VGA_FB_WIDTH, VGA_FB_HEIGHT);
    return 1;
}

/* ---- state fixture ------------------------------------------------------------- */
struct vga_state {
    unsigned long long us;
    uint8_t  mode;
    uint8_t  dac[256 * 3];
    uint8_t  write_index, read_index;
    uint32_t phase;
};

size_t vga_state_size(void) { return sizeof(struct vga_state); }

void vga_state_save(void *p)
{
    struct vga_state *s = (struct vga_state *)p;
    s->us = g_vga_us;
    s->mode = g_vga_mode;
    memcpy(s->dac, g_dac, sizeof s->dac);
    s->write_index = g_dac_write_index;
    s->read_index = g_dac_read_index;
    s->phase = g_dac_phase;
}

void vga_state_load(const void *p)
{
    const struct vga_state *s = (const struct vga_state *)p;
    g_vga_us = s->us;
    g_vga_mode = s->mode;
    memcpy(g_dac, s->dac, sizeof g_dac);
    g_dac_write_index = s->write_index;
    g_dac_read_index = s->read_index;
    g_dac_phase = s->phase;
}