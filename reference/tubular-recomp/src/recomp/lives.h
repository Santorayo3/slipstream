/*
 * lives.h - the port's LIVES option (docs/enhancements.md #15).
 *
 * The original gives a new game two ships (0x5e74) and takes one away on every death;
 * the setting next to the shield replaces the start value and can make the count
 * unlimited.  The hooks below are inserted into the generated C by
 * tools/recomp/patch-wide.py, so the oracle (whose recomp.c is unpatched) keeps the
 * original two lives.
 */
#ifndef LIVES_H
#define LIVES_H

#include <stdint.h>

/* At the end of the per-player setup 0x5e1e, which a new game runs for both players
 * (its only caller is the new-game entry 0x146c): write the count the setting asks for. */
void lives_player_init(uint16_t rec);
/* At the end of the player record reset 0x5f33: with Unlimited, restore the count that
 * the death paths just took a life from. */
void lives_after_reset(uint16_t rec);

#endif /* LIVES_H */
