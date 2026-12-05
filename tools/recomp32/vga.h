/*
 * vga.h - the VGA status registers (port 0x3DA), for the program's retrace waits.
 * See vga.c for what is modelled and why.
 */
#ifndef SLIPSTREAM_VGA_H
#define SLIPSTREAM_VGA_H

#include <stdint.h>

/* The beam's position advances with the harness's poll clock (no PIT yet). */
void    vga_tick(unsigned long long polls);

/* Input Status Register 1: bit 3 = vertical retrace, bit 0 = display enable. */
uint8_t vga_status(void);

int     vga_has_port(uint16_t port);
uint8_t vga_in(uint16_t port);

#endif /* SLIPSTREAM_VGA_H */
