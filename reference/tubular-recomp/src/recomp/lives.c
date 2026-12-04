/*
 * lives.c - the port's LIVES option (docs/enhancements.md #15).
 *
 * The original starts a new game with two ships: the per-player setup 0x5e1e stores 2
 * in player+0x34 (0x5e74) - but only when 0x52b9 is 0, the flag that is set once a game
 * has been won - and every death takes one away (0x110a for a respawn, 0x11ad/0x11bf/
 * 0x11d8 when the last player dies).  A count below zero sets the game-over flag +0x35,
 * and 0x60f6 leaves the player record alone while the count is 0.
 *
 * The port's setting replaces that start value, and with Unlimited it keeps the count
 * from ever running out: every record reset (0x5f33, at the start of a game and after
 * every death) puts it back to 9, so a death only takes it to 8 - neither negative nor
 * zero - and the reset that follows the death restores it.  The panel shows the digit 9
 * then, because 0x5ed6 draws 0..3 as ship icons and 4..9 as a digit.
 */
#include "cpu16.h"
#include "settings.h"
#include "lives.h"

#define P_LIVES 0x34            /* ships left, decremented by the death paths */

/* What the panel can show; above 3 it draws a digit and clamps to 9. */
#define LIVES_UNLIMITED 9

/* At the end of the per-player setup 0x5e1e: give a new game the setting's lives.  The
 * hook runs after the game's own "two lives" (0x5e74) and also on the path that skips
 * it, so the count is the setting's value either way. */
void lives_player_init(uint16_t rec)
{
    int lives = settings_lives();
    if (lives == SETTINGS_LIVES_UNLIMITED) lives = LIVES_UNLIMITED;
    MEMW8(DG_AT(rec + P_LIVES), (uint8_t)lives);
}

/* At the end of the player record reset 0x5f33: with Unlimited, top the count up again.
 * The reset runs at the start of a game and after every death - that is, after the death
 * path has already taken its life - so this is what makes the count last forever. */
void lives_after_reset(uint16_t rec)
{
    if (settings_lives() != SETTINGS_LIVES_UNLIMITED) return;
    MEMW8(DG_AT(rec + P_LIVES), LIVES_UNLIMITED);
}
