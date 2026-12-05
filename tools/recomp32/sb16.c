/*
 * sb16.c - the Sound Blaster 16 DSP and mixer, as far as a program can tell them apart
 * from the real card.
 *
 * The model is a register/state machine, not a synthesiser: the DSP's command port, its
 * read buffer (the reset acknowledgement and the version query live there), the two
 * status ports the card's handshake depends on, and the mixer register file.  Sound
 * output itself is not produced yet - the point of the model today is that the driver's
 * handshake succeeds exactly where it succeeds on hardware, so the guest's state after
 * initialisation is the state the original machine reaches.
 *
 * Ports (base B, 0x220 unless SLIP_SB_BASE says otherwise):
 *
 *   B+0/B+1   FM (OPL2) address/data          B+6   DSP reset (write 1, then 0)
 *   B+4/B+5   mixer address/data              B+A   DSP read data
 *   B+8/B+9   FM (SB16)                       B+C   DSP write command/data
 *                                             B+E   read-buffer / IRQ status
 *
 * The DSP takes a command byte and a fixed number of parameter bytes; the count is what
 * keeps the byte stream in step, so it is a table (the commands the driver actually
 * sends are marked, the rest are the documented lengths).
 */
#include "recomp32.h"
#include "sb16.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "state32.h"

#define SB_MAX_BASE 0x2f8

static uint16_t g_base = 0x220;
static int      g_trace;            /* SLIP_TRACE_SB16=1 */
static int      g_irq = 7;

/* ---- DSP state ---------------------------------------------------------------- */
#define SB_FIFO 4
static int      g_reset_seen;       /* the 1 of the reset pulse has been written */
static uint8_t  g_fifo[SB_FIFO];    /* bytes the DSP has queued for reading */
static int      g_fifo_n;
static uint8_t  g_cmd;              /* the command being collected */
static int      g_cmd_left;         /* parameter bytes still expected */
static uint8_t  g_param[4];
static int      g_param_n;
static int      g_irq_pending;      /* bit 0 of the status port */
static int      g_dma_running;
static uint32_t g_rate;             /* samples/second, from 0x41/0x40 */
static uint32_t g_xfer_left;        /* bytes left in the armed transfer */

/* the mixer register file (0x00..0x4F are the documented ones, the rest are echoed) */
static uint8_t  g_mixer[256];
static uint8_t  g_mixer_index;

/* FM/OPL2: the driver may poke it; nothing is synthesised yet */
static uint8_t  g_fm_addr;

/* ---- parameter counts --------------------------------------------------------- */
/* how many parameter bytes each DSP command takes */
static int dsp_params(uint8_t cmd)
{
    switch (cmd) {
        case 0x10:                      /* direct DAC */
        case 0x20:                      /* direct ADC */
        case 0x40:                      /* set time constant */
        case 0x41:                      /* set sample rate */
        case 0x48:                      /* set block size */
        case 0x80:                      /* silence */
        case 0xe0:                      /* DSP identification */
        case 0xe2:                      /* DSP copy */
        case 0xe4:                      /* test register */
        case 0xf2:                      /* force IRQ */
        case 0xd0: case 0xd1: case 0xd2: case 0xd3:
        case 0xd4: case 0xd8: case 0xd9: case 0xda:
        case 0xdc: case 0xdd: case 0xde: case 0xdf:
            return 1;
        case 0x14: case 0x1c: case 0x24: case 0x2c:   /* 8-bit DMA: length - 1 */
        case 0x16: case 0x1e: case 0x26: case 0x2e:   /* 8-bit auto-init, high speed */
            return 2;
        case 0x17: case 0x1f: case 0x27: case 0x2f:   /* 16-bit DMA families */
        case 0x74: case 0x75: case 0x76: case 0x77:
            return 2;
        case 0x38:                      /* write to ADC */
        case 0x98:                      /* sine generator (SB16) */
            return 2;
        case 0xe1:                      /* get version: no parameters, two result bytes */
        default:
            return 0;
    }
}

static void give_read(uint8_t v)
{
    if (g_fifo_n < SB_FIFO) g_fifo[g_fifo_n++] = v;
}

static void dsp_command(void)
{
    if (g_trace)
        fprintf(stderr, "sb16: dsp cmd %02x params %d\n", g_cmd, g_param_n);

    switch (g_cmd) {
        case 0xe1:                      /* get version: 4.5 = SB16, high byte first */
            give_read(4);
            give_read(5);
            break;
        case 0x40:                      /* set time constant: tc = 256 - 1e6/rate */
            if (g_param_n >= 1) {
                uint32_t tc = g_param[0];
                g_rate = tc ? (1000000u / (256u - tc)) : 0;
            }
            break;
        case 0x41:                      /* set sample rate: 65536 - 256e6/rate */
            if (g_param_n >= 2) {
                uint32_t sr = 65536u - (((uint32_t)g_param[0] << 8) | g_param[1]);
                g_rate = sr ? (256000000u / sr) : 0;
            }
            break;
        case 0x14: case 0x1c: case 0x24: case 0x2c:
        case 0x16: case 0x1e: case 0x26: case 0x2e:
            if (g_param_n >= 2) {
                g_xfer_left = ((uint32_t)g_param[1] << 8) | g_param[0];
                g_dma_running = 1;
            }
            break;
        case 0xd0: case 0xd1: case 0xd2: case 0xd3:
            g_dma_running = 0;
            break;
        case 0xd4: case 0xd8: case 0xd9: case 0xda:
            g_dma_running = 1;
            g_irq_pending = 0;
            break;
        case 0xf2:                      /* force an interrupt */
            g_irq_pending = 1;
            break;
        case 0xe0:                      /* DSP identification: the old trick */
            if (g_param_n >= 1) give_read((uint8_t)~g_param[0]);
            break;
        default:
            break;
    }
    g_cmd_left = 0;
    g_param_n = 0;
}

static void dsp_write(uint8_t v)
{
    if (g_cmd_left > 0) {
        if (g_param_n < 4) g_param[g_param_n] = v;
        g_param_n++;
        if (--g_cmd_left == 0) dsp_command();
        return;
    }
    g_cmd = v;
    g_param_n = 0;
    g_cmd_left = dsp_params(v);
    if (!g_cmd_left) dsp_command();
}

/* ---- port interface ----------------------------------------------------------- */
int sb16_has_port(uint16_t port)
{
    return port >= g_base && port <= (uint16_t)(g_base + 0x0f);
}

uint8_t sb16_in(uint16_t port)
{
    unsigned off = (unsigned)(port - g_base);
    uint8_t v = 0xff;

    switch (off) {
        case 0x0: case 0x8:                     /* FM status: timer 1/2 expired */
            v = 0x00;
            break;
        case 0x2: case 0x9:                     /* advanced FM / FM data */
            v = 0x00;
            break;
        case 0x4:                               /* mixer index is write-only */
            v = 0xff;
            break;
        case 0x5:                               /* mixer data */
            v = g_mixer[g_mixer_index];
            break;
        case 0x6:                               /* reset port reads back 0xFF */
            v = 0xff;
            break;
        case 0xa:                               /* DSP read data */
            v = g_fifo_n ? g_fifo[0] : 0xff;
            if (g_fifo_n) {
                memmove(g_fifo, g_fifo + 1, (size_t)(g_fifo_n - 1));
                g_fifo_n--;
            }
            break;
        case 0xc:                               /* write-buffer status: bit 7 = busy */
            v = 0x7f;
            break;
        case 0xe:                               /* read-buffer status / IRQ */
            v = (uint8_t)(0x7f | (g_fifo_n ? 0x80 : 0) | (g_irq_pending ? 0x01 : 0));
            break;
        case 0xf:                               /* IRQ acknowledge (8-bit) */
            g_irq_pending = 0;
            v = 0xff;
            break;
        default:
            v = 0xff;
            break;
    }
    if (g_trace) fprintf(stderr, "sb16: in  %03x -> %02x\n", port, v);
    return v;
}

void sb16_out(uint16_t port, uint8_t value)
{
    unsigned off = (unsigned)(port - g_base);
    if (g_trace) fprintf(stderr, "sb16: out %03x <- %02x\n", port, value);

    switch (off) {
        case 0x0: case 0x8:
            g_fm_addr = value;
            break;
        case 0x2: case 0x9:
            /* FM data: register writes go nowhere yet (OPL2 model is the next step) */
            break;
        case 0x4:
            g_mixer_index = value;
            break;
        case 0x5:
            g_mixer[g_mixer_index] = value;
            break;
        case 0x6:                               /* DSP reset */
            if (value & 1) {
                g_reset_seen = 1;
            } else if (g_reset_seen) {
                g_reset_seen = 0;
                g_cmd_left = 0;
                g_param_n = 0;
                g_irq_pending = 0;
                g_dma_running = 0;
                give_read(0xaa);                /* the reset acknowledgement */
            }
            break;
        case 0xc:                               /* DSP command / parameter */
            dsp_write(value);
            break;
        default:
            break;
    }
}

int sb16_irq(void) { return g_irq; }

void sb16_init(void)
{
    const char *e = getenv("SLIP_TRACE_SB16");
    const char *b = getenv("SLIP_SB_BASE");
    g_trace = e && *e && *e != '0';
    if (b) {
        unsigned base = (unsigned)strtoul(b, NULL, 0);
        if (base + 0x0f <= 0xffff) g_base = (uint16_t)base;
    }
    memset(g_mixer, 0, sizeof g_mixer);
    /* the SB16's power-on mixer values a program may read back */
    g_mixer[0x00] = 0x00; g_mixer[0x04] = 0x00; g_mixer[0x22] = 0x00;
    g_mixer[0x26] = 0x00; g_mixer[0x28] = 0x00; g_mixer[0x2e] = 0x00;
    g_mixer[0x30] = 0x00; g_mixer[0x31] = 0x00; g_mixer[0x32] = 0x00;
    g_mixer[0x33] = 0x00; g_mixer[0x34] = 0x00; g_mixer[0x35] = 0x00;
    g_mixer[0x36] = 0x00; g_mixer[0x37] = 0x00; g_mixer[0x38] = 0x00;
    g_mixer[0x39] = 0x00; g_mixer[0x3a] = 0x00; g_mixer[0x3b] = 0x00;
    g_mixer[0x3c] = 0x00; g_mixer[0x3d] = 0x00; g_mixer[0x3e] = 0x00;
    g_mixer[0x3f] = 0x00; g_mixer[0x40] = 0x00; g_mixer[0x41] = 0x00;
    g_mixer[0x42] = 0x00; g_mixer[0x43] = 0x00; g_mixer[0x44] = 0x00;
    g_mixer[0x45] = 0x00; g_mixer[0x46] = 0x00; g_mixer[0x47] = 0x00;
    g_mixer[0x48] = 0x00; g_mixer[0x49] = 0x00; g_mixer[0x4a] = 0x00;
    g_mixer[0x4b] = 0x00; g_mixer[0x4c] = 0x00; g_mixer[0x4d] = 0x00;
    g_fifo_n = 0;
    g_reset_seen = 0;
    g_cmd_left = 0;
    g_param_n = 0;
    fprintf(stderr, "sb16: Sound Blaster 16 model at %03x (IRQ %d)\n", g_base, g_irq);
}

/* ---- state fixture ------------------------------------------------------------- */
struct sb16_state {
    uint16_t base;
    int      irq, reset_seen, fifo_n, cmd_left, param_n, irq_pending, dma_running;
    uint32_t rate, xfer_left, mixer_index;
    uint8_t  fifo[SB_FIFO], cmd_byte, param[4], mixer[256], fm_addr;
};

size_t sb16_state_size(void) { return sizeof(struct sb16_state); }

void sb16_state_save(void *p)
{
    struct sb16_state *s = (struct sb16_state *)p;
    memset(s, 0, sizeof *s);
    s->base = g_base; s->irq = g_irq; s->reset_seen = g_reset_seen;
    s->fifo_n = g_fifo_n; memcpy(s->fifo, g_fifo, sizeof s->fifo);
    s->cmd_byte = g_cmd; s->cmd_left = g_cmd_left; s->param_n = g_param_n;
    memcpy(s->param, g_param, sizeof s->param);
    s->irq_pending = g_irq_pending; s->dma_running = g_dma_running;
    s->rate = g_rate; s->xfer_left = g_xfer_left;
    memcpy(s->mixer, g_mixer, sizeof s->mixer);
    s->mixer_index = g_mixer_index; s->fm_addr = g_fm_addr;
}

void sb16_state_load(const void *p)
{
    const struct sb16_state *s = (const struct sb16_state *)p;
    g_base = s->base; g_irq = s->irq; g_reset_seen = s->reset_seen;
    g_fifo_n = s->fifo_n; memcpy(g_fifo, s->fifo, sizeof g_fifo);
    g_cmd = s->cmd_byte; g_cmd_left = s->cmd_left; g_param_n = s->param_n;
    memcpy(g_param, s->param, sizeof g_param);
    g_irq_pending = s->irq_pending; g_dma_running = s->dma_running;
    g_rate = s->rate; g_xfer_left = s->xfer_left;
    memcpy(g_mixer, s->mixer, sizeof g_mixer);
    g_mixer_index = (uint8_t)s->mixer_index; g_fm_addr = s->fm_addr;
}