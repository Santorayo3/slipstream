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

#include <stdio.h>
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
void vga_set_mode(uint8_t mode)
{
    g_vga_mode = mode;
    g_dac_phase = 0;
    g_dac_write_index = 0;
    g_dac_read_index = 0;
    /* the BIOS clears the visible page on a mode set; for mode 13h that is 0xA0000.. */
    if (mode == 0x13) memset(g_mem + VGA_FB_BASE, 0, VGA_FB_WIDTH * VGA_FB_HEIGHT);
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