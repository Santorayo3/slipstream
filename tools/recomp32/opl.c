/*
 * opl.c - the YM3812 (OPL2) register file, status register and timers.
 *
 * What the machine has to provide, and where that comes from:
 *
 *   - 0x388 is the address port: a write latches the register number the next 0x389
 *     write goes to.  The AdLib module of HMIMDRV.386 does exactly that - `out 388 <- 01`
 *     then `out 389 <- 20` (waveform select), then 0xB0..0xB8 <- 00 (key off every
 *     channel) and 0xBD <- 0xC0 (tremolo/vibrato depth, rhythm off).  That is the whole
 *     register stream of the run so far; see the SLIP_TRACE_PORT log.
 *   - Reads of 0x388 return the status register: bit 7 is set while either timer flag
 *     (bit 6 = timer 1, bit 5 = timer 2) is set, and a flag only sets when its mask bit
 *     in register 4 is clear.
 *   - 0x389 is write-only on the chip; a read returns open bus (0xff).
 *
 * The timers are the documented ones: register 2 is timer 1's preset (counted in 80 us
 * steps), register 3 timer 2's (320 us steps, i.e. four timer-1 ticks).  A write to
 * register 4 with bit 7 set clears the flags and latches the masks (bit 6 masks timer 2,
 * bit 5 timer 1); the start bits (1 = timer 1, 2 = timer 2) act on their rising edge and
 * load the counter from the preset.
 *
 * The time base is the harness's clock, which until the PIT exists is the poll counter
 * (host_poll()).  No run so far starts a timer - register 4 is never written - so this
 * part of the model has no measurement behind it yet: the *structure* is the chip's, but
 * one poll is assumed to be one 80 us tick until the PIT supplies real time.  DOSBox-X
 * is the state reference to check it against when the music path reaches a timer start.
 */
#include "opl.h"
#include "state32.h"

uint8_t opl_reg[256];

static uint8_t  opl_index;
static uint8_t  opl_flags;                  /* bits 6/5 as they appear on 0x388 */
static uint8_t  opl_t1_mask, opl_t2_mask;
static uint8_t  opl_t1_run, opl_t2_run;
static uint32_t opl_t1_period, opl_t2_period;   /* in poll ticks */
static uint32_t opl_t1_epoch, opl_t2_epoch;
static uint32_t opl_now;                    /* poll ticks since boot */

static void opl_start(uint8_t value, uint8_t old)
{
    if (value & 0x80) {                     /* IRQ reset: clear the flags, latch masks */
        opl_flags = 0;
        opl_t1_mask = (uint8_t)((value >> 5) & 1);
        opl_t2_mask = (uint8_t)((value >> 6) & 1);
    }
    if (value & 1) {
        if (!(old & 1)) {                   /* the start bit acts on its rising edge */
            opl_t1_run = 1;
            opl_t1_period = (uint32_t)(256u - opl_reg[2]);
            opl_t1_epoch = opl_now;
        }
    }
    else opl_t1_run = 0;
    if (value & 2) {
        if (!(old & 2)) {
            opl_t2_run = 1;
            opl_t2_period = (uint32_t)(256u - opl_reg[3]) * 4u;
            opl_t2_epoch = opl_now;
        }
    }
    else opl_t2_run = 0;
}

static void opl_eval(void)
{
    if (opl_t1_run && opl_now - opl_t1_epoch >= opl_t1_period) {
        opl_t1_run = 0;
        if (!opl_t1_mask) opl_flags |= 0x40;
    }
    if (opl_t2_run && opl_now - opl_t2_epoch >= opl_t2_period) {
        opl_t2_run = 0;
        if (!opl_t2_mask) opl_flags |= 0x20;
    }
}

void opl_tick(uint32_t polls)
{
    opl_now = polls;
}

uint8_t opl_in(uint16_t port)
{
    if (port == 0x388) {
        opl_eval();
        return (uint8_t)(opl_flags ? (opl_flags | 0x80) : 0x00);
    }
    return 0xff;                            /* 0x389: the data port is write-only */
}

void opl_out(uint16_t port, uint8_t value)
{
    if (port == 0x388) { opl_index = value; return; }
    if (port != 0x389) return;
    {
        uint8_t old = opl_reg[opl_index];
        opl_reg[opl_index] = value;
        if (opl_index == 0x04) opl_start(value, old);
    }
}

/* ---- state fixture ------------------------------------------------------------- */
struct opl_state {
    uint8_t  reg[256];
    uint8_t  index, flags, t1_mask, t2_mask, t1_run, t2_run;
    uint32_t t1_period, t2_period, t1_epoch, t2_epoch, now;
};

size_t opl_state_size(void) { return sizeof(struct opl_state); }

void opl_state_save(void *p)
{
    struct opl_state *s = (struct opl_state *)p;
    memcpy(s->reg, opl_reg, sizeof s->reg);
    s->index = opl_index; s->flags = opl_flags;
    s->t1_mask = opl_t1_mask; s->t2_mask = opl_t2_mask;
    s->t1_run = opl_t1_run; s->t2_run = opl_t2_run;
    s->t1_period = opl_t1_period; s->t2_period = opl_t2_period;
    s->t1_epoch = opl_t1_epoch; s->t2_epoch = opl_t2_epoch;
    s->now = opl_now;
}

void opl_state_load(const void *p)
{
    const struct opl_state *s = (const struct opl_state *)p;
    memcpy(opl_reg, s->reg, sizeof opl_reg);
    opl_index = s->index; opl_flags = s->flags;
    opl_t1_mask = s->t1_mask; opl_t2_mask = s->t2_mask;
    opl_t1_run = s->t1_run; opl_t2_run = s->t2_run;
    opl_t1_period = s->t1_period; opl_t2_period = s->t2_period;
    opl_t1_epoch = s->t1_epoch; opl_t2_epoch = s->t2_epoch;
    opl_now = s->now;
}