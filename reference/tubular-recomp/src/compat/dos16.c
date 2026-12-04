/*
 * dos16.c - the runtime side of the Tubular Worlds execution model.
 *
 * This is the smallest possible implementation: it only exists so the decompiled
 * program links and can be started.  The real recompilation runtime has to
 * implement the interrupts (DOS file I/O and memory, BIOS video/keyboard, timer),
 * the VGA framebuffer and the AdLib/speaker sound the game talks to.
 */
#include "dos16.h"

uint8_t dos_mem[DOS_MEM_SIZE];

void *swi(int vector)
{
    (void)vector;
    return 0;
}

uint8_t in(uint16_t port)
{
    (void)port;
    return 0xff;
}

void out(uint16_t port, uint8_t value)
{
    (void)port;
    (void)value;
}

void halt_baddata(void)
{
    for (;;) {
    }
}
