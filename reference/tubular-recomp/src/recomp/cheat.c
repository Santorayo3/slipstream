/*
 * cheat.c - the debug level select in the main menu (docs/enhancements.md #7).
 *
 * The original game starts a played game at world 0, map A and walks forward on its
 * own: the level driver 0x1068 advances the map letter (AH) after a finished level and
 * returns to the front-end driver 0x1016, which advances the world (CL).  The shipped
 * data has three maps for each of the worlds 0, 2, 4 and 6 (MAP0A..MAP6C, each with its
 * own object list and the world's spawn table, music and character set); the odd worlds
 * 1, 3, 5 are the special "download data" intros whose spawn table is zero, so they are
 * not playable levels.  That makes twelve levels in the game's own order; the level
 * select skips the first one (0A), so the eleven keys F1..F11 start 2..12:
 *
 *   F1  0B   F2  0C
 *   F3  2A   F4  2B   F5  2C
 *   F6  4A   F7  4B   F8  4C
 *   F9  6A   F10 6B   F11 6C
 *
 * F12 starts the final battle: world 7 map A (MAP7A.DAT with CHAR07/ANIM07/SONG07), the
 * arena the game itself only reaches after the last level.  Its handler 0x171b -> 0xf713
 * sets the mode-7 special case up and the object 0xb648 spawns the boss after a countdown
 * (0xf74c); the world's spawn table is zero, so the fight is that object only.  After it
 * the front-end loop reaches CL = 8, returns 0x1267 and the outro 0xf922 plays - it is
 * not the battle.
 *
 * The overlay's keyboard hook (overlay.c) turns the function key into a 1-player
 * confirm and calls cheat_level_request(); the generated level driver then starts at
 * that world/map.  Nothing is patched in the game data and the settings (difficulty,
 * controls, sound) are the ones the menu just applied.
 */
#include "cpu16.h"
#include "cheat.h"
#include <stdio.h>
#include <stdlib.h>

static int pending;                  /* a level was asked for, not started yet */
static int want_world, want_sub;

int cheat_available(void)
{
#ifdef ORACLE
    /* The original bytes have no level select.  ORACLE_CHEAT_HOOKS=1 is a debug
     * switch: it also makes cpu86.c apply the two level-driver hooks at 0x102f and
     * 0x106e, so a scripted F1..F12 level start can be compared with the recompiled
     * build byte for byte (docs/oracle.md). */
    return getenv("ORACLE_CHEAT_HOOKS") != NULL;
#else
    return 1;
#endif
}

void cheat_level_request(int world, int sub)
{
    want_world = world & 7;
    want_sub = sub & 3;
    pending = 1;
}

/* Inserted right before the driver's world loop body (0x102f): the original has just
 * XORed CL to zero, so the request replaces that with its world.  In the attract loop
 * the following CMP makes the driver reload CL from 0x63b5, which is why the cheat can
 * only start a played game (the F-key does exactly that). */
void cheat_level_loop(void)
{
    if (!pending) return;
    R8(0x4) = (uint8_t)want_world;                       /* CL */
}

/* Inserted at the top of the level driver, before AL is stored into DGROUP:0x103:
 * AL is the world (it selects MAPnn/OBJnn, CHAR0n, ANIM0n, SONG0n and the spawn
 * table) and AH is the map letter (0 = A, 1 = B, 2 = C).  The request is used once. */
void cheat_level_begin(void)
{
    if (!pending) return;
    R8(0x0) = (uint8_t)want_world;                       /* AL */
    R8(0x1) = (uint8_t)want_sub;                         /* AH */
    pending = 0;
    printf("cheat: start world %d, map %c (MAP%d%c.DAT)\n",
           want_world, 'A' + want_sub, want_world, 'A' + want_sub);
}
