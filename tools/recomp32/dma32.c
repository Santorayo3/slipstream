/*
 * dma32.c - the 8237 DMA controller.
 *
 * Why: the SB16 driver programs the controller directly instead of letting the card fetch
 * buffers, so with no 8237 model the machine could not say *where* a sample block comes
 * from.  The registers modelled are the ones the driver writes: per channel the address
 * and count (each two bytes through a shared flip-flop), the page register, the mode and
 * the mask; the commands used are clear-flip-flop (0x0C), master clear (0x0D), clear mask
 * (0x0E), write mask (0x0F) and the single mask register (0x0A).
 *
 * The transfer itself is the card's business (sb16.c): this file only remembers what was
 * programmed and resolves it to a linear address, and the harness uses that to compare the
 * block the guest hands the card with the decoded file.
 *
 * Ports: 0x00..0x0F (8-bit channels 0-3 and the command/mask registers), 0x80..0x8F
 * (page registers), 0xC0..0xDF (16-bit channels 4-7 - modelled for completeness, the SB16
 * driver uses the 8-bit half only).
 */
#include "recomp32.h"
#include "dma32.h"
#include "state32.h"
#include "sb16.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define DMA_CHANNELS 8

static uint16_t g_addr[DMA_CHANNELS];       /* programmed address */
static uint16_t g_count[DMA_CHANNELS];      /* programmed count (transfers count + 1 bytes) */
static uint16_t g_cur_addr[DMA_CHANNELS];
static uint16_t g_cur_count[DMA_CHANNELS];
static uint8_t  g_page[DMA_CHANNELS];
static uint8_t  g_mode[DMA_CHANNELS];
static uint8_t  g_mask;                     /* 1 = masked */
static int      g_ff;                       /* 0 = low byte next, 1 = high byte next */
static int      g_armed;                    /* channel whose count was written last */
static int      g_trace;                    /* SLIP_TRACE_DMA=1 */

/* page register port -> channel (the 8237's scrambled wiring) */
static int page_channel(uint16_t port)
{
    switch (port) {
        case 0x87: return 0;
        case 0x83: return 1;
        case 0x81: return 2;
        case 0x82: return 3;
        case 0x8b: return 5;
        case 0x89: return 6;
        case 0x8a: return 7;
        default:   return -1;
    }
}

/* 16-bit channel register port -> { channel, register kind } */
static int word_channel(uint16_t port, int *is_count)
{
    if (port < 0xc0 || port > 0xdf) return -1;
    int ch = 4 + ((port - 0xc0) >> 2);
    *is_count = ((port & 0x03) >= 2);
    return ch;
}

int dma_has_port(uint16_t port)
{
    return port <= 0x0f || (port >= 0x80 && port <= 0x8f) || (port >= 0xc0 && port <= 0xdf);
}

static void write_byte(int ch, int is_count, uint8_t v)
{
    uint16_t *cur = is_count ? &g_cur_count[ch] : &g_cur_addr[ch];
    uint16_t *base = is_count ? &g_count[ch] : &g_addr[ch];
    if (g_ff == 0) *cur = (uint16_t)((*cur & 0xff00u) | v);
    else {
        *cur = (uint16_t)((*cur & 0x00ffu) | ((uint16_t)v << 8));
        *base = *cur;                       /* the base register latches with the high byte */
        if (is_count) g_armed = ch;
    }
    if (g_trace)
        fprintf(stderr, "dma: ch%d %s %s -> %04x\n", ch, is_count ? "count" : "address",
                g_ff ? "hi" : "lo", *cur);
    g_ff ^= 1;
}

/* What a read of a channel's address/count register returns.  While the card is playing, the
 * 8237's current address has advanced and its count has run down: the driver computes how much
 * it may mix from exactly this (see sb16_dma_consumed), so the live value has to be answered
 * and not only the one latched when the channel was armed. */
static void dma_current_registers(int ch, uint16_t *addr, uint16_t *count)
{
    uint32_t consumed = 0, units;
    *addr = g_cur_addr[ch];
    *count = g_cur_count[ch];
    if (!sb16_dma_consumed(ch, &consumed)) return;
    units = ch >= 4 ? consumed / 2u : consumed;         /* a 16-bit channel counts words */
    if (g_count[ch]) {
        uint32_t len = (uint32_t)g_count[ch] + 1u;
        units %= len;                                   /* auto-init reloads at terminal count */
        *addr = (uint16_t)(g_addr[ch] + units);
        *count = (uint16_t)(g_count[ch] - units);
    }
}

uint8_t dma_in(uint16_t port)
{
    int is_count = 0;
    int ch;
    if (port <= 0x07) {                     /* 8-bit channels 0-3: address in the even port */
        ch = (int)(port >> 1);
        is_count = (port & 1) != 0;
    } else {
        ch = word_channel(port, &is_count);
    }
    if (ch >= 0) {
        uint16_t a, c, v;
        uint8_t b;
        dma_current_registers(ch, &a, &c);
        v = is_count ? c : a;
        b = (uint8_t)(g_ff ? (v >> 8) : v);
        g_ff ^= 1;
        return b;
    }
    if (port == 0x08) return (uint8_t)(g_mask ? 0x00 : 0x00);   /* status: no terminal counts */
    return 0xff;
}

void dma_out(uint16_t port, uint8_t value)
{
    int is_count = 0;
    int ch = word_channel(port, &is_count);

    if (ch >= 0) { write_byte(ch, is_count, value); return; }

    if (port <= 0x07) {                     /* channel 0-3 address/count */
        write_byte(port >> 1, (port & 1) != 0, value);
        return;
    }
    switch (port) {
        case 0x0a:                          /* single mask: bit 2 set = mask, 0..1 = channel */
            if (value & 0x04) g_mask |= (uint8_t)(1u << (value & 3));
            else g_mask &= (uint8_t)~(1u << (value & 3));
            if (g_trace) fprintf(stderr, "dma: mask %02x -> %02x\n", value, g_mask);
            break;
        case 0x0b:                          /* mode */
            g_mode[value & 3] = value;
            if (g_trace) fprintf(stderr, "dma: mode ch%d %02x\n", value & 3, value);
            break;
        case 0x0c:                          /* clear flip-flop */
            g_ff = 0;
            break;
        case 0x0d:                          /* master clear */
            memset(g_addr, 0, sizeof g_addr);
            memset(g_count, 0, sizeof g_count);
            memset(g_cur_addr, 0, sizeof g_cur_addr);
            memset(g_cur_count, 0, sizeof g_cur_count);
            memset(g_mode, 0, sizeof g_mode);
            g_mask = 0x0f;
            g_ff = 0;
            g_armed = -1;
            break;
        case 0x0e:                          /* clear mask */
            g_mask = 0;
            break;
        case 0x0f:                          /* write all mask bits */
            g_mask = (uint8_t)(value & 0x0f);
            break;
        case 0x80: case 0x84: case 0x85: case 0x86: case 0x88: case 0x8c:
        case 0x8d: case 0x8e: case 0x8f:    /* unused / refresh: accept and forget */
            break;
        default: {
            int p = page_channel(port);
            if (p >= 0) {
                g_page[p] = value;
                if (g_trace) fprintf(stderr, "dma: page ch%d %02x\n", p, value);
            }
            break;
        }
    }
}

void dma_init(void)
{
    const char *t = getenv("SLIP_TRACE_DMA");
    g_trace = t && *t && *t != '0';
    memset(g_addr, 0, sizeof g_addr);
    memset(g_count, 0, sizeof g_count);
    memset(g_cur_addr, 0, sizeof g_cur_addr);
    memset(g_cur_count, 0, sizeof g_cur_count);
    memset(g_page, 0, sizeof g_page);
    memset(g_mode, 0, sizeof g_mode);
    g_mask = 0x0f;
    g_ff = 0;
    g_armed = -1;
}

int dma_armed_channel(void) { return g_armed; }

int dma_source(int channel, uint32_t *linear, uint32_t *length)
{
    if (channel < 0 || channel >= DMA_CHANNELS) return 0;
    if (channel >= 4) {
        *linear = ((uint32_t)g_page[channel] << 16) + ((uint32_t)g_cur_addr[channel] << 1);
        *length = (uint32_t)g_cur_count[channel] + 1u;
        *length *= 2u;                      /* 16-bit channel: the count is in words */
    } else {
        *linear = ((uint32_t)g_page[channel] << 16) | g_cur_addr[channel];
        *length = (uint32_t)g_cur_count[channel] + 1u;
    }
    return (*length > 0);
}

void dma_complete(int channel, uint32_t bytes, int auto_init)
{
    if (channel < 0 || channel >= DMA_CHANNELS) return;
    if (auto_init) {
        g_cur_addr[channel] = g_addr[channel];
        g_cur_count[channel] = g_count[channel];
    } else {
        uint32_t addr = g_cur_addr[channel] + bytes;
        g_cur_addr[channel] = (uint16_t)addr;
        g_cur_count[channel] = (uint16_t)(g_cur_count[channel] - (bytes > g_cur_count[channel]
                                                                ? g_cur_count[channel] : bytes));
    }
}

/* ---- state fixture ------------------------------------------------------------- */
struct dma_state {
    uint16_t addr[DMA_CHANNELS], count[DMA_CHANNELS];
    uint16_t cur_addr[DMA_CHANNELS], cur_count[DMA_CHANNELS];
    uint8_t  page[DMA_CHANNELS], mode[DMA_CHANNELS];
    uint8_t  mask;
    int      ff, armed;
};

size_t dma_state_size(void) { return sizeof(struct dma_state); }

void dma_state_save(void *p)
{
    struct dma_state *s = (struct dma_state *)p;
    memcpy(s->addr, g_addr, sizeof g_addr);
    memcpy(s->count, g_count, sizeof g_count);
    memcpy(s->cur_addr, g_cur_addr, sizeof g_cur_addr);
    memcpy(s->cur_count, g_cur_count, sizeof g_cur_count);
    memcpy(s->page, g_page, sizeof g_page);
    memcpy(s->mode, g_mode, sizeof g_mode);
    s->mask = g_mask;
    s->ff = g_ff;
    s->armed = g_armed;
}

void dma_state_load(const void *p)
{
    const struct dma_state *s = (const struct dma_state *)p;
    memcpy(g_addr, s->addr, sizeof g_addr);
    memcpy(g_count, s->count, sizeof g_count);
    memcpy(g_cur_addr, s->cur_addr, sizeof g_cur_addr);
    memcpy(g_cur_count, s->cur_count, sizeof g_cur_count);
    memcpy(g_page, s->page, sizeof g_page);
    memcpy(g_mode, s->mode, sizeof g_mode);
    g_mask = s->mask;
    g_ff = s->ff;
    g_armed = s->armed;
}
