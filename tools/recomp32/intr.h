/*
 * intr.h - the 8259A pair (mask/request/in-service registers, EOI) behind the modelled
 * interrupts.  See intr.c.
 */
#ifndef SLIPSTREAM_INTR_H
#define SLIPSTREAM_INTR_H

#include <stdint.h>

void    intr_init(void);

/* Request an IRQ (the PIT raises 0, the SB16's DMA completion will raise 5). */
void    intr_raise(int irq);

/* The lowest unmasked request, moved into the in-service register; -1 if none. */
int     intr_ack(void);
int     intr_in_service(int irq);
void    intr_eoi(int irq);

int     intr_has_port(uint16_t port);
uint8_t intr_in(uint16_t port);
void    intr_out(uint16_t port, uint8_t value);

/* Report the first delivery of each IRQ once. */
void    intr_note_delivery(int irq, uint32_t handler);

/* The PICs' and the vector table's state at exit. */
void    intr_report(void);

#endif /* SLIPSTREAM_INTR_H */
