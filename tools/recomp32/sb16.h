/*
 * sb16.h - Sound Blaster 16 (DSP + mixer) at the configured base port.
 *
 * Slipstream's sound support is a loaded SOS driver module that talks to the card
 * itself, so the machine has to answer as the card would.  The driver was written for
 * the SB16 (CONFIG.INI: SoundCard=0xE015), and the dialogue it performs is the standard
 * one: DSP reset on 0x226 -> 0xAA in the read buffer, write commands on 0x22C after
 * checking bit 7 of the write status, read the version with 0xE1, program the sample
 * rate with 0x41, the transfer with 0x14/0x24, and the mixer through 0x224/0x225.
 */
#ifndef SLIPSTREAM_SB16_H
#define SLIPSTREAM_SB16_H

#include <stdint.h>

/* Which ports the card answers (base 0x220 by default, SLIP_SB_BASE overrides). */
int      sb16_has_port(uint16_t port);
uint8_t  sb16_in(uint16_t port);
void     sb16_out(uint16_t port, uint8_t value);
/* Arms the model: called once from the boot path. */
void     sb16_init(void);
/* The IRQ line the card was told to use (CONFIG.INI: SoundIRQ), for the PIC model. */
int      sb16_irq(void);
/* Advances a running transfer against the virtual clock: a block lasts len/rate seconds of
 * guest time, and its end raises the card's IRQ (the terminal count). */
void     sb16_tick(unsigned long long vt_us);
/* How many bytes of the running transfer the card has consumed so far, so the 8237 model can
 * answer a driver that polls its count register (dma32.c).  Returns 0 when this channel is
 * not the one playing. */
int      sb16_dma_consumed(int channel, uint32_t *bytes);

#endif /* SLIPSTREAM_SB16_H */
