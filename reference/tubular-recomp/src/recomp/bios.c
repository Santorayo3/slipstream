/*
 * bios.c - the BIOS services the game uses (int 10h video, int 16h keyboard).
 */
#include "cpu16.h"
#include "state.h"
#include <stdio.h>
#include <string.h>

extern uint8_t video_mode;
extern uint8_t attr[32];

static int cursor_x, cursor_y;

static void text_clear(void)
{
    for (int i = 0; i < 80 * 25; i++) MEMW16(0xb8000u + i * 2, 0x0720);
    cursor_x = cursor_y = 0;
}

static void text_put(uint8_t ch, uint8_t at, int count)
{
    for (int i = 0; i < count; i++) {
        MEMW16(0xb8000u + (cursor_y * 80 + cursor_x) * 2, (uint16_t)(ch | (at << 8)));
        if (++cursor_x >= 80) { cursor_x = 0; if (++cursor_y >= 25) cursor_y = 24; }
    }
}

void bios_int10(void)
{
    uint8_t ah = R8(0x001), al = R8(0x000);
    uint16_t bx = R16(0x00c), cx = R16(0x004), dx = R16(0x008);
    if (g_trace) fprintf(stderr, "int10 ah=%02x al=%02x\n", ah, al);
    switch (ah) {
    case 0x00:
        vga_mode_set(al);
        if (al == 0x13) memset(g_mem + 0xa0000, 0, 64000);
        else if (al != 0x12) text_clear();
        break;
    case 0x01:                          /* cursor shape */
    case 0x05:                          /* set page */
    case 0x0c:                          /* write pixel: the game writes VRAM directly */
    case 0x0d:
        break;
    case 0x02:                          /* set cursor position */
        cursor_y = (dx >> 8) & 0xff;
        cursor_x = dx & 0xff;
        break;
    case 0x03:                          /* get cursor position */
        R16(0x008) = (uint16_t)((cursor_y << 8) | cursor_x);
        R16(0x004) = 0x0607;
        break;
    case 0x06:
    case 0x07:                          /* scroll */
        text_clear();
        break;
    case 0x08:                          /* read char and attribute */
        R16(0x000) = MEM16(0xb8000u + (cursor_y * 80 + cursor_x) * 2);
        break;
    case 0x09:                          /* write char with attribute */
        text_put(al, (uint8_t)(bx & 0xff), cx ? cx : 1);
        break;
    case 0x0a:                          /* write char only */
        text_put(al, 0x07, cx ? cx : 1);
        break;
    case 0x0f:                          /* get mode */
        R8(0x000) = video_mode;
        R8(0x005) = (video_mode == 0x12 || video_mode == 0x13) ? 40 : 80;
        R8(0x00d) = 0;
        break;
    case 0x10: {                        /* palette */
        uint8_t sub = al;
        if (sub == 0x00) attr[bx & 0x0f] = (uint8_t)((bx >> 8) & 0x3f);
        else if (sub == 0x01) attr[0x14] = (uint8_t)((bx >> 8) & 0xff);
        else if (sub == 0x02) {
            uint32_t a = (uint32_t)R16(0x100) * 16 + dx;
            for (int i = 0; i < 16; i++) attr[i] = (uint8_t)(MEM8(a + i) & 0x3f);
        }
        else if (sub >= 0x10) {
            uint8_t r = (uint8_t)(cx >> 8), g = (uint8_t)(cx & 0xff), b = (uint8_t)(dx >> 8);
            vga_set_dac((uint8_t)bx, r, g, b);
        }
        break;
    }
    case 0x1a:
    case 0x1b:
        R16(0x000) = 0x001a;
        R16(0x00c) = 0x0008;
        break;
    default:
        fprintf(stderr, "bios: int10 ah=%02x al=%02x unhandled\n", ah, al);
        break;
    }
}

void bios_int16(void)
{
    uint8_t ah = R8(0x001);
    uint16_t head = MEM16(0x41a), tail = MEM16(0x41c);
    if (ah == 0x01 || ah == 0x11) {
        R8(0x206) = (uint8_t)(head != tail);
        if (head != tail) R16(0x000) = MEM16(0x400 + tail);
        return;
    }
    if (head != tail) {
        R16(0x000) = MEM16(0x400 + tail);
        MEMW16(0x41c, (uint16_t)((tail + 2) & 0x1e));
    }
    else {
        R16(0x000) = 0;
    }
}

/* A reboot (the logo screen of PART1, then the game, in one process): the text cursor
 * is the only BIOS state that outlives a call, and a fresh boot starts it at 0:0. */
void bios_reset(void)
{
    cursor_x = cursor_y = 0;
}

/* the text cursor is the only BIOS state that outlives a call */
void bios_state_write(struct StateOut *s)
{
    state_out_field(s, "bios.cursor_x", 0, &cursor_x, (uint32_t)sizeof cursor_x);
    state_out_field(s, "bios.cursor_y", 0, &cursor_y, (uint32_t)sizeof cursor_y);
}

int bios_state_read(struct StateIn *s)
{
    if (state_in_field(s, "bios.cursor_x", &cursor_x, (uint32_t)sizeof cursor_x) != 0) return -1;
    if (state_in_field(s, "bios.cursor_y", &cursor_y, (uint32_t)sizeof cursor_y) != 0) return -1;
    return 0;
}
