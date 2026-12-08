/*
 * vga.h - the VGA: status register (0x3DA), mode state, DAC (0x3C7..0x3C9) and the
 * mode 13h framebuffer.  See vga.c for what is modelled and why.
 */
#ifndef SLIPSTREAM_VGA_H
#define SLIPSTREAM_VGA_H

#include <stdint.h>

/* The beam's position comes from the harness's virtual clock (microseconds). */
void    vga_tick(unsigned long long micros);

/* The display the run starts in (SLIP_VGA_MODE), for a program that expects a mode to be
 * set already - see vga.c. */
void    vga_boot(void);

/* Input Status Register 1: bit 3 = vertical retrace, bit 0 = display enable. */
uint8_t vga_status(void);

/* INT 10h 00h/13h and 0Fh. */
void    vga_set_mode(uint8_t mode);
uint8_t vga_mode(void);

/* The DAC: INT 10h 10h/1012h and the ports 0x3C8/0x3C9. */
void    vga_dac_set(uint8_t index, uint8_t r, uint8_t g, uint8_t b);
void    vga_dac_get(uint8_t index, uint8_t *r, uint8_t *g, uint8_t *b);

int     vga_has_port(uint16_t port);
uint8_t vga_in(uint16_t port);
void    vga_out(uint16_t port, uint8_t value);

/* INT 10h AX=4Fxx: the VESA BIOS (VBE 1.2) - see vga.c.  Reads and writes the guest
 * register file itself; returns 1 when the subfunction was handled. */
int     vga_vesa(void);

/* Write the mode 13h framebuffer through the DAC as a binary PPM (orientation only). */
int     vga_dump_framebuffer(const char *path);

#endif /* SLIPSTREAM_VGA_H */
