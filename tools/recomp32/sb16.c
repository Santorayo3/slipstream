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
#include "dma32.h"
#include "intr.h"
#include "oracle32.h"           /* host_polls()/host_virtual_us(): the clock the card runs on */

#define SB_MAX_BASE 0x2f8
#define SB_CAPTURE_MAX 64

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
static uint32_t g_rate;             /* samples/second, from 0x41 (or the 0x40 time constant) */
static uint32_t g_xfer_left;        /* bytes left in the armed transfer */
static uint32_t g_block_size;       /* 0x48: auto-init block size */

/* The transfer the card is playing.  Completion is driven by the virtual clock (host_poll
 * charges 1 us per poll), so a block lasts exactly len/rate seconds of guest time in the
 * translation and in the interpreter alike, and the terminal-count IRQ is delivered by the
 * same poll path that delivers the timer. */
static int      g_xfer_on;
static int      g_xfer_auto;        /* the 0xC4 family sets bit 2 */
static int      g_xfer_ch;          /* the DMA channel the driver armed */
static uint32_t g_xfer_len;         /* bytes */
static uint32_t g_xfer_addr;        /* linear source */
static unsigned long long g_xfer_end_us;
static unsigned g_captures;

/* the mixer register file (0x00..0x4F are the documented ones, the rest are echoed) */
static uint8_t  g_mixer[256];
static uint8_t  g_mixer_index;

/* FM/OPL2: the driver may poke it; nothing is synthesised yet */
static uint8_t  g_fm_addr;

/* ---- parameter counts --------------------------------------------------------- */
/* How many parameter bytes each DSP command takes.  These are the SB16's documented
 * lengths (the table in Creative's "Sound Blaster Series Hardware Programming Guide", and
 * the same table DOSBox ships as dsp_cmd_len_sb16); getting one wrong desynchronises the
 * whole command stream, which is what happened to 0x41 (two bytes) before this model.
 *
 * The ones this program sends: 0xE1 version (0), 0x41 output rate (2), 0xC4 auto-init
 * 8-bit DMA (3), 0xD0/0xD1/0xD3/0xD4 halt/continue/speaker (0) and 0xE8/0xE4 test. */
static int dsp_params(uint8_t cmd)
{
    /* explicit table, so a command the program did not send still gets its real length */
    switch (cmd) {
        case 0x08: case 0x10: case 0x38: case 0x40: case 0xe0: case 0xe2: case 0xe4:
        case 0xf9:
            return 1;
        case 0x05: case 0x0e: case 0x0f:    /* identification/ASP: not used */
            return cmd == 0x0f ? 1 : 2;
        case 0x14: case 0x16: case 0x1c: case 0x1e:
        case 0x24: case 0x26: case 0x2c: case 0x2e:
        case 0x41: case 0x42: case 0x48:
        case 0x74: case 0x75: case 0x76: case 0x77:
        case 0x80:
            return 2;
        case 0xb0: case 0xb1: case 0xb2: case 0xb3: case 0xb4: case 0xb5: case 0xb6:
        case 0xb7: case 0xb8: case 0xb9: case 0xba: case 0xbb: case 0xbc: case 0xbd:
        case 0xbe: case 0xbf:
        case 0xc0: case 0xc1: case 0xc2: case 0xc3: case 0xc4: case 0xc5: case 0xc6:
        case 0xc7: case 0xc8: case 0xc9: case 0xca: case 0xcb: case 0xcc: case 0xcd:
        case 0xce: case 0xcf:
            return 3;
        default:                        /* 0xD0..0xDF, 0xE1, 0xF2 and the unknown ones */
            return 0;
    }
}

static void capture_block(uint32_t linear, uint32_t len)
{
    const char *prefix = getenv("SLIP_DMA_CAPTURE");
    long limit = SB_CAPTURE_MAX;
    const char *lim = getenv("SLIP_DMA_MAX");
    if (lim && *lim) limit = strtol(lim, NULL, 0);
    if (limit < 0) limit = 0;
    if (g_captures >= (unsigned)limit) return;
    if (prefix && *prefix) {
        char path[600];
        FILE *f;
        snprintf(path, sizeof path, "%s-%03u.bin", prefix, g_captures);
        f = fopen(path, "wb");
        if (f) {
            fwrite(g_mem + linear, 1, len, f);
            fclose(f);
        }
        snprintf(path, sizeof path, "%s.log", prefix);
        f = fopen(path, g_captures ? "ab" : "wb");
        if (f) {
            fprintf(f, "block %u poll %llu addr %08x len %u rate %u auto %d channel %d\n",
                    g_captures, host_polls(), linear, len, g_rate, g_xfer_auto, g_xfer_ch);
            fclose(f);
        }
    }
    g_captures++;
}

/* The card has consumed [len] bytes: the 8237 advances (or reloads), and the terminal
 * count raises the card's IRQ. */
static void transfer_done(void)
{
    uint32_t addr = g_xfer_addr, len = g_xfer_len;
    int ch = g_xfer_ch;
    g_xfer_on = 0;
    g_xfer_left = 0;
    g_irq_pending = 1;
    intr_raise(g_irq);
    if (ch >= 0) dma_complete(ch, len, g_xfer_auto);
    if (g_trace)
        fprintf(stderr, "sb16: block done addr %08x len %u ch %d auto %d\n",
                addr, len, ch, g_xfer_auto);
}

/* Start playing [len] bytes from the channel the driver just programmed.  The source is
 * what the card would read off the bus, which is exactly what the sample decoder must
 * reproduce. */
static void start_transfer(uint32_t len, int auto_init)
{
    uint32_t linear = 0, dlen = 0;
    int ch = dma_armed_channel();
    if (ch < 0 || !dma_source(ch, &linear, &dlen)) {
        if (g_trace) fprintf(stderr, "sb16: transfer of %u bytes with no DMA channel\n", len);
        return;
    }
    if (linear + len > GUEST_RAM_SIZE) {
        if (g_trace) fprintf(stderr, "sb16: transfer %08x+%u outside ram\n", linear, len);
        return;
    }
    g_xfer_ch = ch;
    g_xfer_addr = linear;
    g_xfer_len = len;
    g_xfer_auto = auto_init;
    g_xfer_left = len;
    g_xfer_on = 1;
    g_dma_running = 1;
    {
        uint32_t rate = g_rate ? g_rate : 11025u;
        g_xfer_end_us = host_virtual_us() + (unsigned long long)len * 1000000ull / rate;
    }
    if (g_trace)
        fprintf(stderr, "sb16: play addr %08x len %u (%u bytes on the 8237) auto %d %u Hz\n",
                linear, len, dlen, auto_init, g_rate);
    capture_block(linear, len);
}

void sb16_tick(unsigned long long vt_us)
{
    if (!g_xfer_on || vt_us < g_xfer_end_us) return;
    transfer_done();
    if (g_xfer_auto) start_transfer(g_block_size ? g_block_size : g_xfer_len, 1);
}

/* The card consumes the block as it plays, so the 8237's current address advances and its
 * count runs down *during* the transfer - not only at terminal count.  The SOS driver never
 * takes its block completion from the IRQ (its handler only acknowledges the DSP and sends
 * the EOI); it polls channel 1's count register (out 0x0C, in 0x03 twice) and mixes that many
 * bytes into the ring.  A model whose register only moves at the end answers "nothing has
 * played" on every poll, the mixer advances no voice, and a one-shot sample therefore never
 * reports finished (FUN_000114E4 -> FUN_0006388D), which left the race's opponent comments
 * stuck after the first one.  Derived from the virtual clock, so the value is identical in the
 * translation and in the interpreter. */
int sb16_dma_consumed(int channel, uint32_t *bytes)
{
    uint32_t rate;
    unsigned long long span, start, now, played;
    if (!g_xfer_on || channel < 0 || channel != g_xfer_ch) return 0;
    rate = g_rate ? g_rate : 11025u;
    span = (unsigned long long)g_xfer_len * 1000000ull / rate;
    start = g_xfer_end_us > span ? g_xfer_end_us - span : 0;
    now = host_virtual_us();
    played = now > start ? (now - start) * rate / 1000000ull : 0;
    if (played > g_xfer_len) played = g_xfer_len;
    *bytes = (uint32_t)played;
    return 1;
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
        case 0x40:                      /* set time constant: rate = 1e6/(256 - tc) */
            if (g_param_n >= 1) {
                uint32_t tc = g_param[0];
                g_rate = tc ? (1000000u / (256u - tc)) : 0;
            }
            break;
        case 0x41:                      /* set output sample rate: the parameter IS the rate */
            if (g_param_n >= 2)
                g_rate = ((uint32_t)g_param[0] << 8) | g_param[1];
            break;
        case 0x48:                      /* set DMA block size (auto-init reloads) */
            if (g_param_n >= 2)
                g_block_size = 1u + g_param[0] + ((uint32_t)g_param[1] << 8);
            break;
        /* 0x14/0x1C single-cycle / auto-init 8-bit DMA, length - 1 in the two bytes,
         * unsigned mono (the old commands have no mode byte). */
        case 0x14: case 0x1c: case 0x24: case 0x2c:
        case 0x16: case 0x1e: case 0x26: case 0x2e:
            if (g_param_n >= 2) {
                uint32_t len = 1u + g_param[0] + ((uint32_t)g_param[1] << 8);
                start_transfer(len, (g_cmd & 0x04) != 0);
            }
            break;
        /* 0xB0..0xCF: the SB16's generic DMA command family.  Byte 0 is the mode (0x10 =
         * signed, 0x20 = stereo), the next two are the length - 1; bit 4 of the command
         * selects 16-bit data, bit 2 auto-init. */
        default:
            if ((g_cmd & 0xf0) == 0xb0 || (g_cmd & 0xf0) == 0xc0) {
                if (g_param_n >= 3) {
                    uint32_t len = 1u + g_param[1] + ((uint32_t)g_param[2] << 8);
                    if (!(g_cmd & 0x10)) start_transfer(len, (g_cmd & 0x04) != 0);
                    else if (g_trace) fprintf(stderr, "sb16: 16-bit transfer not modelled\n");
                }
                break;
            }
            if (g_cmd == 0xd0 || g_cmd == 0xd2) g_dma_running = 0;   /* halt */
            else if (g_cmd == 0xd4 || g_cmd == 0xd6) g_dma_running = 1;  /* continue */
            else if (g_cmd == 0xf2) g_irq_pending = 1;               /* force an interrupt */
            else if (g_cmd == 0xe0) {                               /* identification */
                if (g_param_n >= 1) give_read((uint8_t)~g_param[0]);
            }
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
    g_rate = 0;
    g_block_size = 0;
    g_xfer_on = 0;
    g_xfer_auto = 0;
    g_xfer_ch = -1;
    g_xfer_end_us = 0;
    g_xfer_left = 0;
    g_captures = 0;
    fprintf(stderr, "sb16: Sound Blaster 16 model at %03x (IRQ %d)\n", g_base, g_irq);
}

/* ---- state fixture ------------------------------------------------------------- */
struct sb16_state {
    uint16_t base;
    int      irq, reset_seen, fifo_n, cmd_left, param_n, irq_pending, dma_running;
    uint32_t rate, xfer_left, mixer_index, block_size;
    uint32_t xfer_addr, xfer_len;
    int      xfer_on, xfer_auto, xfer_ch;
    unsigned long long xfer_end_us;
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
    s->rate = g_rate; s->xfer_left = g_xfer_left; s->block_size = g_block_size;
    s->xfer_on = g_xfer_on; s->xfer_auto = g_xfer_auto; s->xfer_ch = g_xfer_ch;
    s->xfer_addr = g_xfer_addr; s->xfer_len = g_xfer_len; s->xfer_end_us = g_xfer_end_us;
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
    g_rate = s->rate; g_xfer_left = s->xfer_left; g_block_size = s->block_size;
    g_xfer_on = s->xfer_on; g_xfer_auto = s->xfer_auto; g_xfer_ch = s->xfer_ch;
    g_xfer_addr = s->xfer_addr; g_xfer_len = s->xfer_len; g_xfer_end_us = s->xfer_end_us;
    memcpy(g_mixer, s->mixer, sizeof g_mixer);
    g_mixer_index = (uint8_t)s->mixer_index; g_fm_addr = s->fm_addr;
}