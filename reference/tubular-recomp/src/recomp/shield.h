/*
 * shield.h - the port's shield (docs/enhancements.md #8).
 *
 * The original game already has a shield: a pickup sets the flag at player+0x30 and
 * adds a point in player+0x31, and the hit handler 0x6a03 spends one point before the
 * player dies.  The port's SHIELD option decides how many points a player has at the
 * start of each life, and turns every hit that costs a point into three seconds of
 * invulnerability with a blinking ship - the original has no such pause, so two
 * quick hits would empty the shield at once.
 *
 * The hooks below are inserted into the generated C by tools/recomp/patch-wide.py;
 * they are not called in the oracle (its recomp.c is unpatched), so a run with
 * Shield=None keeps the two builds byte-identical.
 */
#ifndef SHIELD_H
#define SHIELD_H

#include <stdint.h>

/* At the end of the player record reset 0x5f33, which the game runs for each player at
 * the start of a game and again on every respawn: give the record the points the SHIELD
 * option asks for. */
void shield_player_init(uint16_t rec);
/* At the hit handler 0x6a03, right after it has spent one point (0x6a21): drop every
 * extra the ship carries, arm the invulnerability timer the game already counts down,
 * and keep the points at three when the option is Invul. */
void shield_hit(uint16_t rec);
/* In the player draw 0x65c1, before the hull is blitted: 1 while the ship has to be
 * hidden, i.e. during the off phase of the blink. */
int  shield_hide_ship(uint16_t rec);
/* In the player update 0x60ba, where the game counts its "shield message" timer in
 * +0x30: 1 while the message (and the palette flash it starts, which repaints the
 * ship's own colours) has to be suppressed because the port gives the player a shield
 * for the whole level. */
int  shield_quiet(uint16_t rec);
/* At the end of the level start 0x1732 (called only by 0x1528): with [Gameplay]
 * RenewShield on, every player who carries the port's shield gets the Shield setting's
 * points again, so a level starts with the shield the option names. */
void shield_level_begin(void);

/* The state the HUD bar shows for a player (0 = none, 1 = small, 2 = medium, 3 = big,
 * 4 = invul - the same indices as the [Gameplay] Shield setting). */
int  shield_hud_state(int player);

#endif /* SHIELD_H */
