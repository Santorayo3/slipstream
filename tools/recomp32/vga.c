/*
 * vga.c - the VGA's *status* registers, as far as the program reads them.
 *
 * Why this and not a framebuffer yet: the first thing the guest does with the video
 * hardware is wait for it.  FUN_0002CB82 is the classic vertical-retrace wait
 *
 *     MOV DX,0x3DA / IN AL,DX / AND AL,8 / JNZ $-3     (wait until retrace ends)
 *     MOV DX,0x3DA / IN AL,DX / AND AL,8 / JZ  $-3     (wait until retrace starts)
 *
 * so with port 0x3DA unmodelled (open bus, 0xFF) the program spins in it forever: the
 * state hash froze at polls=800000 pc=0002cb82 with 1.49 M port reads and no memory
 * byte changing.  That is not a divergence in the translation - the guest is waiting for
 * the CRT, which is what the machine must provide.
 *
 * The model is a raster: Input Status Register 1 (0x3DA) reports bit 3 = vertical
 * retrace and bit 0 = display enable (its complement), and the beam's position advances
 * with the harness's poll clock - the same time base the OPL2 timers use, because the
 * PIT is not modelled yet.  One frame is VGA_POLLS_PER_FRAME polls, the last
 * VGA_RETRACE_POLLS of which are vertical retrace.  The numbers are a plausible 70 Hz
 * frame (14.3 ms) with a ~1.2 ms retrace; what matters for parity now is that both
 * phases occur, so the wait loops terminate deterministically.
 *
 * Not modelled yet: the rest of 0x3C0..0x3DF (sequencer, DAC, CRTC registers answer as
 * open bus), and mode set through INT 10h - the guest has not asked for a mode on this
 * path yet.
 */
#include "recomp32.h"
#include "vga.h"

#define VGA_POLLS_PER_FRAME 32u
#define VGA_RETRACE_POLLS   3u

static unsigned long long g_vga_clock;      /* the poll counter, as of the last tick */

void vga_tick(unsigned long long polls)
{
    g_vga_clock = polls;
}

/* Input Status Register 1, port 0x3DA (monochrome: 0x3BA).  Bit 3 (VRETRACE) is set
 * while the beam is off the visible field; bit 0 (display enable) is its opposite.  The
 * unwritten bits read as 0 with colour emulation off, which is what a real card does in
 * the modes this program uses. */
uint8_t vga_status(void)
{
    unsigned phase = (unsigned)(g_vga_clock % VGA_POLLS_PER_FRAME);
    int retrace = phase >= (VGA_POLLS_PER_FRAME - VGA_RETRACE_POLLS);
    return (uint8_t)((retrace ? 0x08u : 0x00u) | (retrace ? 0x00u : 0x01u));
}

int vga_has_port(uint16_t port)
{
    return port == 0x3da || port == 0x3ba;
}

uint8_t vga_in(uint16_t port)
{
    (void)port;
    return vga_status();
}
