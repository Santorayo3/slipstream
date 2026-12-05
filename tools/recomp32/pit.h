/*
 * pit.h - the 8253 channel 0 as the guest's delay loops use it.  See pit.c.
 */
#ifndef SLIPSTREAM_PIT_H
#define SLIPSTREAM_PIT_H

#include <stdint.h>

/* The counter advances with the harness's poll clock (no real-time source yet).  Returns 1
 * when the channel-0 counter wrapped, which is IRQ0. */
int      pit_tick(unsigned long long polls);

int      pit_has_port(uint16_t port);
uint8_t  pit_in(uint16_t port);
void     pit_out(uint16_t port, uint8_t value);

/* The reload value the guest last programmed (0x10000 when it wrote 0). */
uint32_t pit_divisor_value(void);

#endif /* SLIPSTREAM_PIT_H */
