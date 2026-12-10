/*
 * pit.h - the 8253 channel 0 as the guest's delay loops use it.  See pit.c.
 */
#ifndef SLIPSTREAM_PIT_H
#define SLIPSTREAM_PIT_H

#include <stdint.h>

/* The counter runs at its real 1.193182 MHz off the harness's virtual clock (microseconds).
 * Returns 1 when the channel-0 counter wrapped, which is IRQ0. */
int      pit_tick(unsigned long long micros);

/* A machine that boots afresh starts with the counter's phase cleared (pit.c). */
void     pit_init(void);

int      pit_has_port(uint16_t port);
uint8_t  pit_in(uint16_t port);
void     pit_out(uint16_t port, uint8_t value);

/* The reload value the guest last programmed (0x10000 when it wrote 0). */
uint32_t pit_divisor_value(void);

#endif /* SLIPSTREAM_PIT_H */
