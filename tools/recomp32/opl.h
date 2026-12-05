/*
 * opl.h - the YM3812 (OPL2) as the machine presents it at ports 0x388/0x389.
 *
 * The AdLib module of HMIMDRV.386 (SOS record id 0xA002) addresses the chip through
 * the two standard ports: a write to 0x388 latches a register number, a write to 0x389
 * stores the data byte, and a read of 0x388 returns the status register.  The register
 * file is machine state - the guest can read it back through a debugger and the
 * synthesiser is driven from it - so it lives here rather than inside a player.
 */
#ifndef SLIPSTREAM_OPL_H
#define SLIPSTREAM_OPL_H

#include <stdint.h>

/* The 256-byte register image, as last written (index 0x00..0xff). */
extern uint8_t opl_reg[256];

/* Port model.  `port` is 0x388 (index/status) or 0x389 (data). */
uint8_t opl_in(uint16_t port);
void    opl_out(uint16_t port, uint8_t value);

/* The chip's timers count in wall time, and the only clock the harness has until the
 * PIT exists is the poll counter: host_poll() advances it.  Nothing in the current run
 * starts a timer (no write to register 0x04 appears in the port trace), so the flags
 * this drives are the part of the model that is not yet exercised. */
void opl_tick(uint32_t polls);

#endif /* SLIPSTREAM_OPL_H */
