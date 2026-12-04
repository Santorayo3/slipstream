/*
 * wide.h - the 16:9 playfield (port enhancement, docs/enhancements.md #5).
 *
 * The translated level renderers use the g_pf_* globals from cpu16.h instead of the
 * original 320/80 constants.  These hooks are inserted by
 * tools/recomp/patch-wide.py into the generated C of PART2:
 *
 *   wide_level_begin()        at the start of 0x1732 (level layer setup), before the
 *                             layer records and the row-offset table are built
 *   wide_level_end()          at the start of 0xf848, which draws the GET READY /
 *                             GAME OVER cards: a static 320x200 picture, so the
 *                             playfield goes back to 4:3 for it
 *   wide_world_begin()        at the start of 0x8cac, which draws the WORLDS
 *                             transition screen between worlds: another static
 *                             320x200 picture, so 4:3 again
 *   wide_spawn_lead()         controls spawn look-ahead at 0x13fb
 *   wide_skip_page_init()     skips the second planar page at the start of 0x5146
 *   wide_single_buffer_fix()  at the end of 0x12a1: keeps the playfield record on
 *                             0x536, so the wide layout fits in the VGA's 64 KB/plane
 *
 * They are no-ops unless [Video] Aspect=16:9 and a mode X playfield is being set up.
 */
#ifndef WIDE_H
#define WIDE_H

#include <stdint.h>

void wide_level_begin(void);
void wide_level_end(void);
void wide_world_begin(void);
int wide_spawn_lead(uint16_t camera_x);
int wide_skip_page_init(uint16_t record);
void wide_single_buffer_fix(void);

/* The level's own HUD painter (0x13a5) runs once per level frame; the window uses that
 * as the positive "a level is on screen" signal for the port's shield bars, which only
 * belong in a level (beside the panel in 16:9, in the viewport's top corners in 4:3;
 * docs/enhancements.md #8). */
void wide_hud_paint(void);
int  wide_level_live(void);

#endif /* WIDE_H */
