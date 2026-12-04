/*
 * cheat.h - the debug level select in the main menu (docs/enhancements.md #7).
 *
 * F1..F11 on the settled main menu ask for one of the game's levels 2..12 (worlds
 * 0/2/4/6, maps A/B/C, without the first level 0A) and F12 asks for the final battle:
 * world 7 map A (MAP7A, the arena whose mode-7 handler spawns the boss), the level the
 * game itself reaches only after its last one.  The choice is handed to two hooks the
 * build inserts into the generated translation unit:
 *
 *   cheat_level_loop()   at the level driver's outer loop (0x102d): the world counter
 *                        (CL) starts at the requested world instead of 0
 *   cheat_level_begin()  at the top of the level driver (0x1068): AL/AH - the world
 *                        and the map letter that build MAPnn/OBJnn, the character set,
 *                        the music and the spawn table - come from the request
 *
 * The request is consumed by the first level started after it, so the game then
 * continues on its own (next map letter, then the next world; after the battle's world
 * the outro 0xf922 plays).
 */
#ifndef CHEAT_H
#define CHEAT_H

/* 1 when this build has the level-select hooks (the oracle does not: a function key
 * must leave the original bytes' behaviour alone). */
int  cheat_available(void);

/* Ask for the next started game to use `world` (0..7; 7 is the final battle) and
 * map `sub` (0 = A, 1 = B, 2 = C). */
void cheat_level_request(int world, int sub);

/* The two hooks inserted into the generated level driver. */
void cheat_level_loop(void);
void cheat_level_begin(void);

#endif /* CHEAT_H */
