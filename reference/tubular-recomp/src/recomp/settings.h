/*
 * settings.h - settings.ini: the options of the game's OPTIONS page, kept
 * between runs in a human-readable file next to the executable.
 */
#ifndef SETTINGS_H
#define SETTINGS_H

/* Derive <dir of exe>/settings.ini.  Call before machine_boot(); without it the
 * settings module stays inert (nothing is read or written). */
void settings_init(const char *exe_path);
/* Read settings.ini and poke the guest's option words.  Called at the end of
 * machine_boot(), before the guest runs. */
void settings_apply(void);
/* Read the [Video] settings before the guest boots, so the window can be created
 * at the chosen aspect instead of growing into it on the first present. */
void settings_load_video(void);

/* Compare the guest's option words with the last known values and rewrite
 * settings.ini when the game changed one.  Called once per guest frame. */
void settings_poll(void);

/* One line for the exit report. */
void settings_print(void);

/* Port setting from [Video]: 1 = fullscreen, 0 = windowed.  The frontend reads
 * the value every frame, so a change made in the menu takes effect at once. */
int  settings_fullscreen(void);
void settings_set_fullscreen(int on);

/* Port setting from [Video] Motion, and the presentation mode it selects:
 *   0 Original      every refresh shows a whole latched frame (no interpolation)
 *   1 Interpolated  the camera is interpolated between two latched frames
 *   2 Extrapolated  the camera is predicted ahead to the refresh
 * The windowed frontend re-reads it every refresh, so the CUSTOM OPTIONS page switches
 * presentation without restarting. */
#define SETTINGS_MOTION_ORIGINAL     0
#define SETTINGS_MOTION_INTERPOLATED 1
#define SETTINGS_MOTION_EXTRAPOLATED 2
int  settings_motion(void);
void settings_set_motion(int value);

/* Port setting from [Video] Aspect:
 *   0  4:3    the original picture, pillarboxed in a 16:9 window
 *   1  16:9   the scrolling playfield is extended to the right, menus and
 *             cinematics stay 4:3 with black bars (see docs/enhancements.md #5)
 * SETTINGS_PF_WIDE_W is the width in guest pixels of the wide playfield.  It is
 * 432, not 426.67, because the game addresses its 8-bit level shadow buffer in
 * 16-byte segments (row = W bytes = W/16 segments); 432 is a multiple of 16 and
 * only 1.25% wider than exact 16:9. */
#define SETTINGS_PF_WIDE_W 432
int  settings_aspect(void);
void settings_set_aspect(int wide);

/* Port setting from [Video] Scale: the exact integer zoom of the picture in screen
 * pixels, 1..5.  One unit is the game's 320x200 picture with the CRT's 1.2 vertical
 * correction, i.e. a 320x240 picture, so the window (4:3) is 320x240 * Scale and a
 * 16:9 window is that height by 16:9.  The display's DPI is deliberately not applied:
 * 2x is a 640x480 window and 5x one of 1600x1200 on any monitor (a HiDPI screen gets a
 * physically smaller window, which is what integer scaling means).  Fullscreen ignores
 * the value; the windowed frontend re-reads it every refresh and re-sizes the window at
 * once, so the CUSTOM OPTIONS page changes it without a restart.  --scale overrides it
 * for one run, and 2 - the size the port always started with - is the default. */
#define SETTINGS_SCALE_MIN     1
#define SETTINGS_SCALE_MAX     5
#define SETTINGS_SCALE_DEFAULT 2
#define SETTINGS_SCALE_UNIT_W  320
#define SETTINGS_SCALE_UNIT_H  240
int  settings_scale(void);
void settings_set_scale(int value);
/* The CUSTOM OPTIONS row's value, "3x 960x720": the scale and the window it gives. */
const char *settings_scale_text(void);

/* Port setting from [Gameplay] Shield, the strength a player's shield has.  The
 * gameplay behind it is a later step; for now it selects the sprite row the window
 * draws next to the status panel in the 16:9 picture (docs/enhancements.md #8). */
#define SETTINGS_SHIELD_NONE    0
#define SETTINGS_SHIELD_SMALL   1
#define SETTINGS_SHIELD_MEDIUM  2
#define SETTINGS_SHIELD_BIG     3
#define SETTINGS_SHIELD_INVUL   4
#define SETTINGS_SHIELD_LEVELS  5
int  settings_shield(void);
void settings_set_shield(int value);

/* Port setting from [Gameplay] RenewShield: 1 gives every player the Shield setting's
 * points again at the start of each level.  The player records survive a level change
 * (only the start of a game and a respawn reset them), so without this a shield that
 * was nearly spent stays nearly spent.  0 (the default) keeps that. */
int  settings_renew_shield(void);
void settings_set_renew_shield(int on);

/* Port setting from [Gameplay] Lives: how many ships a new game starts with.  The value
 * is a count 0..9 or SETTINGS_LIVES_UNLIMITED; 2 is the original game's value and the
 * default.  With Unlimited the count is put back to 9 after every death, so it never
 * runs out (docs/enhancements.md #15).  A parity run always reports 2, so the guest can
 * be compared with the original bytes. */
#define SETTINGS_LIVES_DEFAULT   2
#define SETTINGS_LIVES_UNLIMITED (-1)
int  settings_lives(void);
void settings_set_lives(int value);

/* Port setting from [Sound] SFXFix: 1 (the default) lets the port play sound effects
 * on extra voices, so a new effect no longer cuts the previous one off (the AdLib
 * driver has a single effect slot); 0 plays them exactly like the original
 * (docs/enhancements.md #11).  There is no menu entry for it. */
int  settings_sfxfix(void);

/* Port setting from [Sound] Music, which soundtrack is heard:
 *   0 Original   the OPL2 music the guest's own AdLib player produces
 *   1 Remaster   the .OGG file of the same name from the music directory, with the
 *                OPL2 music silenced (sound effects stay; docs/enhancements.md #12)
 * Remaster is the default.  The guest's option words are not touched either way, and
 * a parity run always plays Original. */
#define SETTINGS_MUSIC_ORIGINAL 0
#define SETTINGS_MUSIC_REMASTER 1
int  settings_music(void);
void settings_set_music(int value);

/* Port settings from [Sound] SFXVolume and [Sound] MusicVolume: how loud the
 * synthesised sound effects and the music are, 1..10.  They only scale the mixed
 * stream - the OPL2 effect slot and the extra voices for the effects, the remaining
 * OPL2 channels and the .OGG track for the music - so the guest is untouched.  A
 * parity run reports full volume, so a recording made for a comparison keeps the
 * original mix.  settings_volume_gain() is the taper: (level/10)^2. */
#define SETTINGS_VOLUME_MIN  1
#define SETTINGS_VOLUME_MAX  10
int  settings_sfx_volume(void);
void settings_set_sfx_volume(int value);
int  settings_music_volume(void);
void settings_set_music_volume(int value);
double settings_volume_gain(int level);

/* Port settings from [Keys]: the keyboard key each play action is bound to.  The
 * value is a Win32 virtual-key code; the windowed frontend turns the held key into
 * the guest's own scancode for that action, so a rebound key presses exactly what the
 * original key pressed (no generated code is touched).  Only the keyboard is bound -
 * the gameport joystick and the mouse keep the game's own handling.
 * VK_LCONTROL/VK_RCONTROL (and the left/right halves of Alt and Shift) are bindable
 * so the two halves can differ; the defaults are the original keys - the four
 * cursors and left Ctrl for FIRE (docs/enhancements.md #17). */
enum { SETTINGS_KEY_LEFT, SETTINGS_KEY_RIGHT, SETTINGS_KEY_UP, SETTINGS_KEY_DOWN,
       SETTINGS_KEY_FIRE, SETTINGS_KEY_COUNT };
int  settings_key(int action);
void settings_set_key(int action, int vk);
/* The bound key as the CUSTOM OPTIONS page writes it: "left", "lctrl", "up", "a",
 * "f1"; a key the name table does not know is written "key 175". */
const char *settings_key_text(int action);

/* Parity with the oracle: while it is on, settings_aspect() reports 4:3,
 * settings_shield() reports None and settings_music() the OPL2 soundtrack whatever the
 * file says, and the two volumes mix at full volume, so the guest runs the original
 * configuration and its state and its audio can be compared byte for byte with the
 * original bytes (docs/oracle.md).  The headless frontend turns it on for every state
 * comparison (--mem-hash, --state, --state-dir, --state-out) and for an explicit
 * --parity; nothing is written back to the file. */
void settings_set_parity(int on);
int  settings_parity(void);
/* The file asks for a port enhancement that changes guest state (16:9 or a shield). */
int  settings_enhances_guest(void);

#endif /* SETTINGS_H */
