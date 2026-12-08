/*
 * dma32.h - the 8237 DMA controller (the 8-bit half the SB16 driver programs).
 *
 * The SOS driver does not ask the card to fetch anything: it writes the channel's page,
 * address and count registers itself (mode 0x0B, page 0x83, clear-flip-flop 0x0C, address
 * 0x02/0x03, count 0x03/0x02, mask 0x0A) and then sends the DSP the transfer command.  The
 * source of a transfer is therefore (page << 16) | address; dma_source() resolves it so the
 * card model can say what block it is about to play, and the harness can dump that block.
 */
#ifndef SLIPSTREAM_DMA32_H
#define SLIPSTREAM_DMA32_H

#include <stdint.h>
#include <stddef.h>

int      dma_has_port(uint16_t port);
uint8_t  dma_in(uint16_t port);
void     dma_out(uint16_t port, uint8_t value);
void     dma_init(void);

/* The 8-bit channel whose count register was written last (-1 before any programming):
 * what the driver prepared is the channel the card's command will use. */
int      dma_armed_channel(void);
/* linear address and byte count of the armed transfer; 0 when the channel is unprogrammed */
int      dma_source(int channel, uint32_t *linear, uint32_t *length);
/* The transfer ran: auto-init reloads the programmed address/count, a single cycle keeps the
 * end values (as the 8237 does). */
void     dma_complete(int channel, uint32_t bytes, int auto_init);

size_t   dma_state_size(void);
void     dma_state_save(void *p);
void     dma_state_load(const void *p);

#endif /* SLIPSTREAM_DMA32_H */
