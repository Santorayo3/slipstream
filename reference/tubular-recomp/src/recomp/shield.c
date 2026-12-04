/*
 * shield.c - the port's shield (docs/enhancements.md #8).
 *
 * The original game already has a shield pickup and a hit handler that spends one
 * point of it before the player dies (0x6a03).  What it does not have is the pause
 * the port's SHIELD option asks for: a player who loses a point must be unhittable
 * for three seconds, with his ship blinking.  The game already keeps an
 * invulnerability timer for a respawn in the player record (+0x208): 0x60ba counts it
 * down once per frame and skips the collision checks while it runs, and 0x6a03 lets a
 * hit through untouched while it is set.  So the port only has to
 *
 *   - give each player the points of the setting when his record is reset (0x5f33),
 *   - arm that timer when a hit spends a point (0x6a21), drop the ship's extras (the
 *     weapon levels 0x6d07 raises) and, for Invul, put the points back to three so the
 *     shield can never run out,
 *   - hide the ship on every other blink phase (0x65c1).
 *
 * Everything else stays the game's: the point counter, the HUD digit, the pickups that
 * add points, and the death when the shield is gone.
 */
#include "cpu16.h"
#include "settings.h"
#include "shield.h"

#define DG_PLAYER1 0x10e        /* player 1 record (player 2 is at 0x322) */
#define DG_PLAYER2 0x322
#define P_SHIELD   0x30         /* carries a shield: 0 = none, else a wrapping message counter */
#define P_POINTS   0x31         /* shield points left */
#define P_INVUL    0x208        /* invulnerability timer, counted down by 0x60ba */
/* The ship's extras, all raised by the pickup handler 0x6d07. */
#define P_WEAPON   0x28         /* selected weapon: 0..2 */
#define P_LEVEL    0x29         /* level of the selected weapon: 0..3 */
#define P_LEVELS   0x2a         /* +0x2a/+0x2b/+0x2c: level per weapon type, 0xff = not owned */
#define P_EXTRA4   0x2d         /* carries the extra of item type 4 */
#define P_EXTRA3   0x2f         /* carries the extra of item type 3 */
#define P_SPEED    0x206        /* speed upgrade level: 1 at the start, 4 when maxed */

/* 3 s at the game's 70.09 frames a second. */
#define SHIELD_INVUL_FRAMES 210
/* Four blinks a second: 70.09 / (2 * 4) = 8.8 frames per phase. */
#define SHIELD_BLINK_FRAMES 9

static int blink_until[2];      /* frame until which each player's ship blinks */

static int player_index(uint16_t rec)
{
    return rec == DG_PLAYER2 ? 1 : 0;
}

/* The points the [Gameplay] Shield option gives a player at the start of a life. */
static int start_points(void)
{
    switch (settings_shield()) {
    case SETTINGS_SHIELD_SMALL:  return 1;
    case SETTINGS_SHIELD_MEDIUM: return 2;
    case SETTINGS_SHIELD_BIG:    return 3;
    case SETTINGS_SHIELD_INVUL:  return 3;
    default:                     return 0;
    }
}

/* A shield hit costs the ship everything it picked up (docs/enhancements.md #8): the
 * base weapon of type 0 at level 0, the other two weapon types unowned (0xff - the
 * value 0x5f33 leaves after a respawn, which is what a death costs in the original),
 * no extras and the base speed.  Lives, the shield points and the "extras collected"
 * counter +0x36 are not upgrades and stay. */
static void drop_extras(uint16_t rec)
{
    MEMW8(DG_AT(rec + P_WEAPON), 0);
    MEMW8(DG_AT(rec + P_LEVEL), 0);
    MEMW8(DG_AT(rec + P_LEVELS + 0), 0);
    MEMW8(DG_AT(rec + P_LEVELS + 1), 0xff);
    MEMW8(DG_AT(rec + P_LEVELS + 2), 0xff);
    MEMW8(DG_AT(rec + P_EXTRA4), 0);
    MEMW8(DG_AT(rec + P_EXTRA3), 0);
    MEMW16(DG_AT(rec + P_SPEED), 1);
}

/* Arms the setting's points at the end of 0x5f33, the record reset the game runs at
 * the start of a game and on every respawn.  The invulnerability timer is left alone:
 * 0x1068 sets it for a respawn before it calls 0x5f33. */
void shield_player_init(uint16_t rec)
{
    int points = start_points();
    MEMW8(DG_AT(rec + P_SHIELD), points > 0 ? 1 : 0);
    MEMW8(DG_AT(rec + P_POINTS), (uint8_t)points);
    blink_until[player_index(rec)] = 0;
}

/* The hit hook sits before 0x6a24, which is only reached when a point was really
 * spent: the hit takes the shield's point *and* every extra the ship carries.  With
 * the setting off there is no port shield at all, so the guest keeps the original
 * behaviour even when the game itself hands out a shield (the original bytes arm no
 * invulnerability timer on a hit - only a respawn does, and its extras are only lost
 * by the death itself). */
void shield_hit(uint16_t rec)
{
    if (settings_shield() == SETTINGS_SHIELD_NONE) return;
    drop_extras(rec);
    if (settings_shield() == SETTINGS_SHIELD_INVUL) {        /* the hit spent a point above; Invul always keeps three of them, so the
         * counter never reaches zero and the player can never die (a pickup that
         * pushed the count higher stays where it is) */
        MEMW8(DG_AT(rec + P_SHIELD), 1);
        if (MEM8(DG_AT(rec + P_POINTS)) < 3) MEMW8(DG_AT(rec + P_POINTS), 3);
    }
    MEMW16(DG_AT(rec + P_INVUL), SHIELD_INVUL_FRAMES);
    blink_until[player_index(rec)] = machine_frames() + SHIELD_INVUL_FRAMES;
}

int shield_hide_ship(uint16_t rec)
{
    int p = player_index(rec);
    if (machine_frames() >= blink_until[p]) return 0;
    return ((machine_frames() / SHIELD_BLINK_FRAMES) & 1) != 0;
}

/* 0x6283 counts a message timer in +0x30 while a shield is carried and, twice per
 * 89-frame cycle, hands seven colours to 0x0987 (0x65a3) so the game flashes the
 * "SHIELD" text and the item name above the ship.  Those seven entries (0xf0, or 0xf7
 * for player 2) are the ship's own colours, so a shield that lasts a whole level would
 * have the ship repainted over and over.  The port's shield therefore keeps the counter
 * where it is: the flag stays "carries a shield" and the message never fires.  With
 * Shield=None nothing is skipped, so a shield the game hands out behaves as it always
 * did. */
int shield_quiet(uint16_t rec)
{
    if (settings_shield() == SETTINGS_SHIELD_NONE) return 0;
    return MEM8(DG_AT(rec + P_SHIELD)) != 0;
}

/* [Gameplay] RenewShield, called at the end of every level start (0x1732, which only
 * 0x1528 calls).  The player records survive a level change - the level-complete path
 * returns to the driver's level loop without the record reset of 0x5f33 - so a shield
 * that lost points keeps them into the next level.  With the setting on, every record
 * that carries the port's shield gets the Shield setting's points again.
 *
 * A record without the port's shield is left alone: that is Shield=None (where a shield
 * can only come from the game's own pickup, and the original behaviour has to stay) and
 * the records of a level the game is playing without anyone at the controls.  A living
 * player always carries the shield, because 0x6a03 takes the last point and the ship
 * with it. */
void shield_level_begin(void)
{
    static const uint16_t recs[2] = { DG_PLAYER1, DG_PLAYER2 };
    if (!settings_renew_shield()) return;
    if (settings_shield() == SETTINGS_SHIELD_NONE) return;
    for (int i = 0; i < 2; i++) {
        uint16_t rec = recs[i];
        if (MEM8(DG_AT(rec + P_SHIELD)) == 0) continue;
        MEMW8(DG_AT(rec + P_POINTS), (uint8_t)start_points());
    }
}

int shield_hud_state(int player)
{
    uint16_t rec = player ? DG_PLAYER2 : DG_PLAYER1;
    if (settings_shield() == SETTINGS_SHIELD_INVUL) return SETTINGS_SHIELD_INVUL;
    if (MEM8(DG_AT(rec + P_SHIELD)) == 0) return SETTINGS_SHIELD_NONE;
    int points = MEM8(DG_AT(rec + P_POINTS));
    if (points > 3) points = 3;          /* the sheet has no more than "big" */
    return points;
}
