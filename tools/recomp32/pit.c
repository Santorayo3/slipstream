/*
 * pit.c - the 8253/8254 programmable interval timer, channel 0 as the guest uses it.
 *
 * Why it is needed now: after the mode set the guest's port traffic is dominated by
 * 0x40/0x43 (65 536 counter reads and 32 767 mode-register writes in a 20 M-poll run) -
 * the Watcom delay loop latches the counter and reads it until enough counts have gone
 * by.  With 0x40 unmodelled (open bus, 0xFF) that loop either spins or exits at once.
 *
 * Ported from reference/tubular-recomp/src/recomp/machine.c (the 16-bit project's timer),
 * with one difference: its clock is the host's, ours is the harness's poll counter,
 * because there is no real-time source in this machine yet - the same time base the OPL2
 * timers and the VGA raster use.  One poll is one 8253 input tick (1.193182 MHz on real
 * hardware); a bare divide-by-65536 channel therefore takes 65 536 polls to wrap, which is
 * deterministic and monotonic, and is what a delay loop written against the counter needs.
 *
 * Modelled: channels 0..2 register writes (low/high byte phases), the command register's
 * latch command (SC=00 with RW=00, which is what a "read the counter" sequence issues
 * before reading the low and high byte), and the counter's live value in modes 2/3.
 * Not modelled: the gate inputs, the actual IRQ0 line into the PIC, and BCD counting.
 */
#include "recomp32.h"
#include "state32.h"
#include "pit.h"

static uint8_t  pit_low, pit_high, pit_write_phase;
static uint32_t pit_divisor = 0x10000u;

static uint32_t pit_latch;
static int      pit_latch_phase;            /* 0 = not latched, 1 = low byte read */
static unsigned long long pit_now;          /* the virtual clock, in microseconds */
static unsigned long long pit_wraps;        /* how many times the counter has reloaded */
static unsigned long long pit_epoch_ticks;  /* the 1.193182 MHz count when it was programmed */

/* The channel's phase belongs to a machine, not to the process: a host that boots the
 * program again in the same process (a Unity play session does not unload the plugin) must
 * not inherit it.  Left alone, `pit_ticks(now) - pit_epoch_ticks` underflows on the first
 * poll of the new session - the epoch is the *previous* session's virtual clock, which is
 * larger than the reset one - and the huge difference reads as a wrap, i.e. one interrupt
 * that never happened, delivered while the program is still setting itself up.  Measured:
 * the second session in one process faulted right after the mode 13h set (a call to 0xfea5,
 * a real-mode callback offset, with the stack of an interrupted REP STOSD). */
void pit_init(void)
{
    pit_low = pit_high = 0;
    pit_write_phase = 0;
    pit_divisor = 0x10000u;
    pit_latch = 0;
    pit_latch_phase = 0;
    pit_now = 0;
    pit_wraps = 0;
    pit_epoch_ticks = 0;
}

/* The 8253's input is 1.193182 MHz, so one microsecond is 1.193182 input ticks.  The first
 * version counted one tick per *poll*, which made the guest's own calibration - it measures
 * a blanking pulse by latching this counter - depend on how many loop iterations a poll
 * covers. */
static unsigned long long pit_ticks(unsigned long long micros)
{
    return micros * 1193182ull / 1000000ull;
}

int pit_tick(unsigned long long micros)
{
    pit_now = micros;
    /* a channel-0 wrap is IRQ0: mode 2/3 reload the counter at zero, so every whole
     * divisor of elapsed input ticks is one interrupt */
    unsigned long long n = (pit_ticks(pit_now) - pit_epoch_ticks) / pit_divisor;
    if (n != pit_wraps) { pit_wraps = n; return 1; }
    return 0;
}

/* Diagnostics (runtime_irq_state): the divisor the guest programmed and how many channel-0
 * reloads the model has counted. */
unsigned pit_divisor_now(void) { return pit_divisor; }
unsigned long long pit_wrap_count(void) { return pit_wraps; }

static uint32_t pit_live_count(void)
{
    unsigned long long ticks = pit_ticks(pit_now) - pit_epoch_ticks;
    return (uint32_t)((pit_divisor - (ticks % pit_divisor)) & 0xffffu);
}

uint8_t pit_in(uint16_t port)
{
    if (port != 0x40) return 0xff;          /* channels 1/2 and the command register */
    if (pit_latch_phase) {                  /* a latched read returns one instant */
        uint8_t v = (pit_latch_phase == 1) ? (uint8_t)pit_latch : (uint8_t)(pit_latch >> 8);
        pit_latch_phase = (pit_latch_phase == 1) ? 2 : 0;
        return v;
    }
    return (uint8_t)pit_live_count();       /* the low byte, as the divisor's low half */
}

void pit_out(uint16_t port, uint8_t value)
{
    switch (port) {
        case 0x40:
            if (!pit_write_phase) { pit_low = value; pit_write_phase = 1; }
            else {
                pit_high = value;
                pit_write_phase = 0;
                uint32_t d = (uint32_t)pit_low | ((uint32_t)pit_high << 8);
                pit_divisor = d ? d : 0x10000u;
                pit_epoch_ticks = pit_ticks(pit_now);   /* the counter restarts */
                pit_wraps = 0;
            }
            break;
        case 0x43:
            pit_write_phase = 0;
            pit_latch_phase = 0;
            /* SC=00 (channel 0) and RW=00 is the latch command, which a read-the-counter
             * sequence issues before reading the low and the high byte; anything else
             * (0x36/0x30/0x34/0x2x) programs a mode and clears the latch instead. */
            if ((value & 0xf0) == 0x00) {
                pit_latch = pit_live_count();
                pit_latch_phase = 1;
            }
            break;
        default:                            /* channels 1 and 2: nothing reads them */
            break;
    }
}

int pit_has_port(uint16_t port)
{
    return port >= 0x40 && port <= 0x43;
}

uint32_t pit_divisor_value(void) { return pit_divisor; }

/* ---- state fixture ------------------------------------------------------------- */
struct pit_state {
    uint8_t  low, high, phase;
    uint32_t divisor, latch, latch_phase;
    unsigned long long now, wraps, epoch_ticks;
};

size_t pit_state_size(void) { return sizeof(struct pit_state); }

void pit_state_save(void *p)
{
    struct pit_state *s = (struct pit_state *)p;
    s->low = pit_low; s->high = pit_high; s->phase = pit_write_phase;
    s->divisor = pit_divisor; s->latch = pit_latch; s->latch_phase = (uint32_t)pit_latch_phase;
    s->now = pit_now; s->wraps = pit_wraps; s->epoch_ticks = pit_epoch_ticks;
}

void pit_state_load(const void *p)
{
    const struct pit_state *s = (const struct pit_state *)p;
    pit_low = s->low; pit_high = s->high; pit_write_phase = s->phase;
    pit_divisor = s->divisor; pit_latch = s->latch; pit_latch_phase = (int)s->latch_phase;
    pit_now = s->now; pit_wraps = s->wraps; pit_epoch_ticks = s->epoch_ticks;
}