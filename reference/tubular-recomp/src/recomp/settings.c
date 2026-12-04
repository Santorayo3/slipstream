/*
 * settings.c - settings.ini: the options of the game's OPTIONS page.
 *
 * The original game keeps its options in four words of DGROUP and forgets them
 * when it exits.  This module keeps a human-readable copy next to the
 * executable: the values are read at boot, written back whenever the game
 * changes one, and can be edited by hand between runs.
 *
 *   DGROUP 0x86f5  level / difficulty   0 Easy    1 Normal   2 Hard
 *   DGROUP 0x86f9  player 1 control     0 Keyboard  1 Mouse  2 Joyport1  3 Joyport2
 *   DGROUP 0x86fd  player 2 control     (same values)
 *   DGROUP 0x8701  sound                0 NoSound 1 MusicAndFx 2 FxOnly
 *
 * The guest reads those words when a game starts (0x146c/0x7946) and the
 * OPTIONS page (0x7caa) cycles them, so patching them before the guest boots
 * and mirroring every change is enough - no generated code is touched.
 *
 * The two control words are the one place where the default is not the original's:
 * a start that finds no ControlsPl1/Pl2 line fills them in from what is plugged in -
 * player 1 takes a gamepad when one answered before the guest booted
 * (input_pad_present(0), set by the windowed frontend), player 2 a second one, and a
 * player without a stick gets the mouse (1) or the keyboard (2) as the original
 * defaulted to.  The choice is written back, so it is the *first* start's default and
 * nothing later depends on what is plugged in (docs/enhancements.md #19).
 *
 * The sound mode is special: the menu re-initialises the option from the
 * effective mode word DGROUP 0x52c0 on every entry (0x7946) and the startup
 * probe fills that word from the card detection, so the saved mode is also
 * written there (see settings_poll).
 *
 * The [Gameplay] Shield value is a port setting with no guest word behind it: the
 * gameplay it selects is implemented separately, and it also chooses the state the
 * window's shield bar (beside the status panel in 16:9, in the viewport's top corners
 * in 4:3) draws.
 *
 * The [Sound] Music value is the other kind of port setting: the guest keeps playing
 * its own AdLib music, but with Remaster the runtime silences those notes and plays
 * the .OGG of the same name instead (see music.c); Original restores the OPL2 music.
 *
 * [Sound] SFXVolume and [Sound] MusicVolume are port settings of the same kind: they
 * only scale the mixed stream (opl.c for the effects, music.c for the .OGG), so the
 * guest's registers and its state stay untouched.
 *
 * [Gameplay] RenewShield is read by the shield's level-start hook (shield.c): the player
 * records survive a level change, so without it a shield that was nearly spent stays
 * nearly spent.
 *
 * [Keys] is the table behind the KEYBINDINGS page of CUSTOM OPTIONS: one Win32
 * virtual-key code per play action.  The window turns the held key into the guest's own
 * scancode for the action, so the guest and its state are untouched
 * (docs/enhancements.md #17).  Only the keyboard is bound.
 */
#include "cpu16.h"
#include "settings.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <ctype.h>

#define DG_LEVEL     0x86f5
#define DG_CONTROL1  0x86f9
#define DG_CONTROL2  0x86fd
#define DG_SOUND     0x8701
/* The game takes the sound option from the effective mode word when the menu
 * opens (0x7946: MOV AX,[0x52c0]; MOV [0x8701],AX) and stores the chosen mode
 * back into it when the options page cycles (0x7c55), so the persisted value
 * has to be mirrored onto that word after the startup probe set it. */
#define DG_SOUND_FX  0x52c0

#define COUNT(a) ((int)(sizeof (a) / sizeof (a)[0]))

static const char *level_names[]    = { "Easy", "Normal", "Hard" };
static const char *control_names[]  = { "Keyboard", "Mouse", "Joyport1", "Joyport2" };
static const char *sound_names[]    = { "NoSound", "MusicAndFx", "FxOnly" };
static const char *motion_names[]   = { "Original", "Interpolated", "Extrapolated" };
static const char *aspect_names[]   = { "4:3", "16:9" };
static const char *shield_names[]   = { "None", "Small", "Medium", "Big", "Invul" };
static const char *music_names[]    = { "Original", "Remaster" };

/* --------------------------------------------------------- key bindings --- */
static int ci_equal(const char *a, const char *b);

/* [Keys] stores a Win32 virtual-key code per action.  The codes below are written out
 * because this module does not include <windows.h> - they are the Win32 values, and
 * the windowed frontend compares its wParam against them, so they must not change.
 * VK_LCONTROL and friends are real virtual-key codes that a key down never reports
 * directly (the window sees VK_CONTROL plus the extended bit); they exist so a binding
 * can name one half of a modifier pair. */
#define VK_BACK      0x08
#define VK_TAB       0x09
#define VK_RETURN    0x0d
#define VK_SHIFT     0x10
#define VK_CONTROL   0x11
#define VK_MENU      0x12
#define VK_CAPITAL   0x14
#define VK_ESCAPE    0x1b
#define VK_SPACE     0x20
#define VK_PRIOR     0x21
#define VK_NEXT      0x22
#define VK_END       0x23
#define VK_HOME      0x24
#define VK_LEFT      0x25
#define VK_UP        0x26
#define VK_RIGHT     0x27
#define VK_DOWN      0x28
#define VK_INSERT    0x2d
#define VK_DELETE    0x2e
#define VK_NUMPAD0   0x60
#define VK_F1        0x70
#define VK_LSHIFT    0xa0
#define VK_RSHIFT    0xa1
#define VK_LCONTROL  0xa2
#define VK_RCONTROL  0xa3
#define VK_LMENU     0xa4
#define VK_RMENU     0xa5
#define VK_OEM_PLUS  0xbb
#define VK_OEM_COMMA 0xbc
#define VK_OEM_MINUS 0xbd
#define VK_OEM_PERIOD 0xbe
#define VK_OEM_2     0xbf

/* The names are lower case letters, digits and spaces only: the guest's font (the only
 * one a CUSTOM OPTIONS page can draw with) has no punctuation, so a value like "l ctrl"
 * has to be spelled with those glyphs.  "lctrl" is the same key without the space. */
static const struct { const char *name; int vk; } key_names[] = {
    { "left",      VK_LEFT },      { "right",     VK_RIGHT },
    { "up",        VK_UP },        { "down",      VK_DOWN },
    { "space",     VK_SPACE },     { "enter",     VK_RETURN },
    { "tab",       VK_TAB },       { "backspace", VK_BACK },
    { "esc",       VK_ESCAPE },    { "capslock",  VK_CAPITAL },
    { "insert",    VK_INSERT },    { "delete",    VK_DELETE },
    { "home",      VK_HOME },      { "end",       VK_END },
    { "pgup",      VK_PRIOR },     { "pgdn",      VK_NEXT },
    { "ctrl",      VK_CONTROL },   { "lctrl",     VK_LCONTROL },
    { "rctrl",     VK_RCONTROL },  { "alt",       VK_MENU },
    { "lalt",      VK_LMENU },     { "ralt",      VK_RMENU },
    { "shift",     VK_SHIFT },     { "lshift",    VK_LSHIFT },
    { "rshift",    VK_RSHIFT },    { "minus",     VK_OEM_MINUS },
    { "plus",      VK_OEM_PLUS },  { "comma",     VK_OEM_COMMA },
    { "period",    VK_OEM_PERIOD },{ "slash",     VK_OEM_2 },
    { "f1",  VK_F1 },     { "f2",  VK_F1 + 1 },  { "f3",  VK_F1 + 2 },
    { "f4",  VK_F1 + 3 }, { "f5",  VK_F1 + 4 },  { "f6",  VK_F1 + 5 },
    { "f7",  VK_F1 + 6 }, { "f8",  VK_F1 + 7 },  { "f9",  VK_F1 + 8 },
    { "f10", VK_F1 + 9 }, { "f11", VK_F1 + 10 }, { "f12", VK_F1 + 11 },
    { "pad0", VK_NUMPAD0 }, { "pad1", VK_NUMPAD0 + 1 }, { "pad2", VK_NUMPAD0 + 2 },
    { "pad3", VK_NUMPAD0 + 3 }, { "pad4", VK_NUMPAD0 + 4 }, { "pad5", VK_NUMPAD0 + 5 },
    { "pad6", VK_NUMPAD0 + 6 }, { "pad7", VK_NUMPAD0 + 7 }, { "pad8", VK_NUMPAD0 + 8 },
    { "pad9", VK_NUMPAD0 + 9 },
    { "a", 'A' }, { "b", 'B' }, { "c", 'C' }, { "d", 'D' }, { "e", 'E' }, { "f", 'F' },
    { "g", 'G' }, { "h", 'H' }, { "i", 'I' }, { "j", 'J' }, { "k", 'K' }, { "l", 'L' },
    { "m", 'M' }, { "n", 'N' }, { "o", 'O' }, { "p", 'P' }, { "q", 'Q' }, { "r", 'R' },
    { "s", 'S' }, { "t", 'T' }, { "u", 'U' }, { "v", 'V' }, { "w", 'W' }, { "x", 'X' },
    { "y", 'Y' }, { "z", 'Z' },
    { "0", '0' }, { "1", '1' }, { "2", '2' }, { "3", '3' }, { "4", '4' },
    { "5", '5' }, { "6", '6' }, { "7", '7' }, { "8", '8' }, { "9", '9' },
};

/* The original game's keys: the four cursors and left Ctrl for FIRE.  settings_apply()
 * puts them back before the file is read, so a missing line means the original key. */
static const int key_defaults[SETTINGS_KEY_COUNT] = {
    VK_LEFT, VK_RIGHT, VK_UP, VK_DOWN, VK_LCONTROL
};
static int key_vk[SETTINGS_KEY_COUNT] = {
    VK_LEFT, VK_RIGHT, VK_UP, VK_DOWN, VK_LCONTROL
};

static int key_index_of(int vk)
{
    for (int i = 0; i < COUNT(key_names); i++)
        if (key_names[i].vk == vk) return i;
    return -1;
}

/* A binding from its name, or from a number ("0xaf" / "175") for a key the table has
 * no name for.  -1 when the text is not a key. */
static int key_vk_from_name(const char *s)
{
    for (int i = 0; i < COUNT(key_names); i++)
        if (ci_equal(s, key_names[i].name)) return key_names[i].vk;
    char *end = NULL;
    long v = strtol(s, &end, 0);
    if (s[0] && end && !*end && v > 0 && v <= 0xff) return (int)v;
    return -1;
}

/* The text a binding is written with: its name, or "key 175". */
static void key_ini_text(int vk, char *out, size_t n)
{
    int i = key_index_of(vk);
    if (i >= 0) snprintf(out, n, "%s", key_names[i].name);
    else snprintf(out, n, "key %d", vk);
}


static char ini_path[600];
static int  ready;                    /* settings_init() was called */
static int  active;                   /* the option words were applied to the guest */
static int  wrote_warning;
static int  values[4];                /* level, control 1, control 2, sound */
static int  saw_controls;             /* the file named a control source for a player */
static int  fullscreen_on = 1;        /* port setting: [Video] Fullscreen, fullscreen by default */
static int  motion;                   /* port setting: [Video] Motion, an index into motion_names */
static int  saw_motion;               /* the file already carried a Motion line */
static int  aspect_wide = 1;          /* port setting: [Video] Aspect, 0 = 4:3, 1 = 16:9 (default) */
static int  saw_aspect;               /* the file already carried an Aspect line */
static int  scale = SETTINGS_SCALE_DEFAULT;   /* port setting: [Video] Scale, 1..5 */
static int  saw_scale;                /* the file already carried a Scale line */
static int  shield;                   /* port setting: [Gameplay] Shield, an index into shield_names */
static int  saw_shield;               /* the file already carried a Shield line */
static int  renew_shield;             /* port setting: [Gameplay] RenewShield, 1 = at every level start */
static int  saw_renew;                /* the file already carried a RenewShield line */
static int  lives = SETTINGS_LIVES_DEFAULT;   /* port setting: [Gameplay] Lives, -1 = unlimited */
static int  saw_lives;                /* the file already carried a Lives line */
static int  sfxfix = 1;               /* port setting: [Sound] SFXFix, extra effect voices */
static int  saw_sfxfix;               /* the file already carried an SFXFix line */
static int  music = SETTINGS_MUSIC_REMASTER;   /* port setting: [Sound] Music */
static int  saw_music;                /* the file already carried a Music line */
static int  sfx_volume = SETTINGS_VOLUME_MAX;    /* [Sound] SFXVolume, 1..10 */
static int  saw_sfxvol;               /* the file already carried an SFXVolume line */
static int  music_volume = SETTINGS_VOLUME_MAX;  /* [Sound] MusicVolume, 1..10 */
static int  saw_musicvol;             /* the file already carried a MusicVolume line */
/* Parity with the oracle (docs/oracle.md) is only defined for the original
 * configuration: the 16:9 playfield rewrites the guest's own row geometry, and the
 * port's shield hands the guest points the original bytes never get.  A state
 * comparison therefore pins those two port-only settings - the game's own options
 * (difficulty, controls, sound) stay as the file says, because both builds apply
 * them the same way. */
static int  parity;

/* ------------------------------------------------------------------ path --- */
void settings_init(const char *exe_path)
{
    snprintf(ini_path, sizeof ini_path, "%s", exe_path ? exe_path : "");
    char *slash = NULL;
    for (char *p = ini_path; *p; p++)
        if (*p == '\\' || *p == '/') slash = p;
    if (slash) slash[1] = 0;          /* keep the separator: "build\" */
    else ini_path[0] = 0;             /* no directory in argv[0]: use the cwd */
    size_t n = strlen(ini_path);
    snprintf(ini_path + n, sizeof ini_path - n, "settings.ini");
    ready = 1;
}

/* ---------------------------------------------------------------- parsing --- */
static char *trim(char *s)
{
    while (*s && isspace((unsigned char)*s)) s++;
    char *e = s + strlen(s);
    while (e > s && isspace((unsigned char)e[-1])) *--e = 0;
    return s;
}

static int ci_equal(const char *a, const char *b)
{
    while (*a && *b) {
        if (tolower((unsigned char)*a) != tolower((unsigned char)*b)) return 0;
        a++;
        b++;
    }
    return *a == *b;
}

static int name_to_index(const char *s, const char **names, int count, int *out)
{
    for (int i = 0; i < count; i++)
        if (ci_equal(s, names[i])) { *out = i; return 1; }
    char *end = NULL;
    long v = strtol(s, &end, 10);
    if (s[0] && end && !*end && v >= 0 && v < count) { *out = (int)v; return 1; }
    return 0;
}

/* A 1..10 volume.  A number outside the range is clamped instead of rejected, so a
 * hand-edited 0 or 11 still gives a usable setting. */
static int parse_volume(const char *s, int *out)
{
    char *end = NULL;
    long v = strtol(s, &end, 10);
    if (!s[0] || !end || *end) return 0;
    if (v < SETTINGS_VOLUME_MIN) v = SETTINGS_VOLUME_MIN;
    if (v > SETTINGS_VOLUME_MAX) v = SETTINGS_VOLUME_MAX;
    *out = (int)v;
    return 1;
}

/* A life count, 0..9 (the panel draws 0..3 as ship icons and 4..9 as a digit).  A
 * larger number is clamped. */
static int parse_lives(const char *s, int *out)
{
    char *end = NULL;
    long v = strtol(s, &end, 10);
    if (!s[0] || !end || *end) return 0;
    if (v < 0) v = 0;
    if (v > 9) v = 9;
    *out = (int)v;
    return 1;
}

/* A window scale, written "2" or "2x" like the CUSTOM OPTIONS page shows it.  A
 * number outside 1..5 is clamped, so a hand-edited 0 or 7 still gives a usable size. */
static int parse_scale(const char *s, int *out)
{
    char *end = NULL;
    long v = strtol(s, &end, 10);
    if (!s[0] || !end) return 0;
    if (*end == 'x' || *end == 'X') end++;
    if (*end) return 0;
    if (v < SETTINGS_SCALE_MIN) v = SETTINGS_SCALE_MIN;
    if (v > SETTINGS_SCALE_MAX) v = SETTINGS_SCALE_MAX;
    *out = (int)v;
    return 1;
}

/* Returns 1 when the file was read, 0 when it does not exist (the compile-time
 * defaults in the image stay in place). */
static int settings_read(void)
{
    FILE *f = fopen(ini_path, "rb");
    if (!f) return 0;
    char line[512];
    int bad = 0;
    while (fgets(line, sizeof line, f)) {
        char *s = trim(line);
        if (!*s || *s == ';' || *s == '#' || *s == '[') continue;
        char *eq = strchr(s, '=');
        if (!eq) continue;
        *eq = 0;
        char *key = trim(s);
        char *val = eq + 1;
        for (char *p = val; *p; p++)
            if (*p == ';' || *p == '#') { *p = 0; break; }
        val = trim(val);
        int v;
        if (ci_equal(key, "Level") || ci_equal(key, "Difficulty")) {
            if (name_to_index(val, level_names, COUNT(level_names), &v)) values[0] = v;
            else bad = 1;
        } else if (ci_equal(key, "ControlsPl1") || ci_equal(key, "ControlsPlayer1")) {
            saw_controls = 1;
            if (name_to_index(val, control_names, COUNT(control_names), &v)) values[1] = v;
            else bad = 1;
        } else if (ci_equal(key, "ControlsPl2") || ci_equal(key, "ControlsPlayer2")) {
            saw_controls = 1;
            if (name_to_index(val, control_names, COUNT(control_names), &v)) values[2] = v;
            else bad = 1;
        } else if (ci_equal(key, "Sound")) {
            if (name_to_index(val, sound_names, COUNT(sound_names), &v)) values[3] = v;
            else bad = 1;
        } else if (ci_equal(key, "Fullscreen")) {
            static const char *on_names[] = { "No", "Yes" };
            if (name_to_index(val, on_names, COUNT(on_names), &v)) fullscreen_on = v;
            else if (ci_equal(val, "On") || ci_equal(val, "True")) fullscreen_on = 1;
            else if (ci_equal(val, "Off") || ci_equal(val, "False")) fullscreen_on = 0;
            else bad = 1;
        } else if (ci_equal(key, "Motion") || ci_equal(key, "Smooth")) {
            saw_motion = 1;
            if (ci_equal(val, "Off") || ci_equal(val, "None")) motion = 0;
            else if (ci_equal(val, "On")) motion = 1;
            else if (name_to_index(val, motion_names, COUNT(motion_names), &v)) motion = v;
            else bad = 1;
        } else if (ci_equal(key, "Aspect") || ci_equal(key, "Widescreen")) {
            saw_aspect = 1;
            if (ci_equal(val, "4:3") || ci_equal(val, "Normal") || ci_equal(val, "Off") ||
                ci_equal(val, "No")) aspect_wide = 0;
            else if (ci_equal(val, "16:9") || ci_equal(val, "Wide") || ci_equal(val, "On") ||
                     ci_equal(val, "Yes")) aspect_wide = 1;
            else if (name_to_index(val, aspect_names, COUNT(aspect_names), &v)) aspect_wide = v;
            else bad = 1;
        } else if (ci_equal(key, "Scale") || ci_equal(key, "WindowScale")) {
            saw_scale = 1;
            if (parse_scale(val, &v)) scale = v;
            else bad = 1;
        } else if (ci_equal(key, "SFXFix") || ci_equal(key, "MoreEffects")) {
            saw_sfxfix = 1;
            static const char *on_names[] = { "No", "Yes" };
            if (name_to_index(val, on_names, COUNT(on_names), &v)) sfxfix = v;
            else if (ci_equal(val, "On") || ci_equal(val, "True")) sfxfix = 1;
            else if (ci_equal(val, "Off") || ci_equal(val, "False")) sfxfix = 0;
            else bad = 1;
        } else if (ci_equal(key, "Shield")) {
            saw_shield = 1;
            if (name_to_index(val, shield_names, COUNT(shield_names), &v)) shield = v;
            else bad = 1;
        } else if (ci_equal(key, "RenewShield") || ci_equal(key, "Renew")) {
            saw_renew = 1;
            static const char *on_names[] = { "No", "Yes" };
            if (name_to_index(val, on_names, COUNT(on_names), &v)) renew_shield = v;
            else if (ci_equal(val, "On") || ci_equal(val, "True")) renew_shield = 1;
            else if (ci_equal(val, "Off") || ci_equal(val, "False")) renew_shield = 0;
            else bad = 1;
        } else if (ci_equal(key, "Lives")) {
            saw_lives = 1;
            if (ci_equal(val, "U") || ci_equal(val, "Unlimited") || ci_equal(val, "Infinite"))
                lives = SETTINGS_LIVES_UNLIMITED;
            else if (parse_lives(val, &v)) lives = v;
            else bad = 1;
        } else if (ci_equal(key, "Music")) {
            saw_music = 1;
            if (name_to_index(val, music_names, COUNT(music_names), &v)) music = v;
            else bad = 1;
        } else if (ci_equal(key, "SFXVolume") || ci_equal(key, "EffectsVolume")) {
            saw_sfxvol = 1;
            if (parse_volume(val, &v)) sfx_volume = v;
            else bad = 1;
        } else if (ci_equal(key, "MusicVolume")) {
            saw_musicvol = 1;
            if (parse_volume(val, &v)) music_volume = v;
            else bad = 1;
        } else if (ci_equal(key, "Left") || ci_equal(key, "KeyLeft")) {
            v = key_vk_from_name(val);
            if (v > 0) key_vk[SETTINGS_KEY_LEFT] = v; else bad = 1;
        } else if (ci_equal(key, "Right") || ci_equal(key, "KeyRight")) {
            v = key_vk_from_name(val);
            if (v > 0) key_vk[SETTINGS_KEY_RIGHT] = v; else bad = 1;
        } else if (ci_equal(key, "Up") || ci_equal(key, "KeyUp")) {
            v = key_vk_from_name(val);
            if (v > 0) key_vk[SETTINGS_KEY_UP] = v; else bad = 1;
        } else if (ci_equal(key, "Down") || ci_equal(key, "KeyDown")) {
            v = key_vk_from_name(val);
            if (v > 0) key_vk[SETTINGS_KEY_DOWN] = v; else bad = 1;
        } else if (ci_equal(key, "Fire") || ci_equal(key, "KeyFire")) {
            v = key_vk_from_name(val);
            if (v > 0) key_vk[SETTINGS_KEY_FIRE] = v; else bad = 1;
        }
    }
    fclose(f);
    if (bad && !wrote_warning) {
        wrote_warning = 1;
        fprintf(stderr, "settings: %s has a value that is not understood; "
                        "the default is used instead\n", ini_path);
    }
    return 1;
}

/* ---------------------------------------------------------------- writing --- */
static const char *lives_name(void)
{
    static char text[16];
    if (lives == SETTINGS_LIVES_UNLIMITED) snprintf(text, sizeof text, "Unlimited");
    else snprintf(text, sizeof text, "%d", lives);
    return text;
}

static int settings_write(void)
{
    char key_text[SETTINGS_KEY_COUNT][16];
    for (int i = 0; i < SETTINGS_KEY_COUNT; i++) key_ini_text(key_vk[i], key_text[i], sizeof key_text[i]);
    FILE *f = fopen(ini_path, "wb");
    if (!f) {
        if (!wrote_warning) {
            wrote_warning = 1;
            fprintf(stderr, "settings: cannot write %s\n", ini_path);
        }
        return -1;
    }
    fprintf(f,
        "; Tubular Worlds - saved settings\r\n"
        ";\r\n"
        "; These are the options of the game's OPTIONS page.  The game writes this\r\n"
        "; file whenever you change an option there, and reads it when it starts,\r\n"
        "; so you can also edit the values by hand between runs.\r\n"
        "; A ';' or '#' starts a comment - also at the end of a line.\r\n"
        "\r\n"
        "[Difficulty]\r\n"
        "; Level selects how hard the worlds are.\r\n"
        ";   Easy | Normal | Hard\r\n"
        "Level=%s\r\n"
        "\r\n"
        "[Controls]\r\n"
        "; What each player steers with.\r\n"
        ";   Keyboard | Mouse | Joyport1 | Joyport2\r\n"
        "; Joyport1 is the first stick on the gameport, Joyport2 the second one.\r\n"
        "; The first start fills these in: a gamepad that is plugged in then becomes\r\n"
        "; player 1's stick (a second one player 2's), otherwise player 1 gets the\r\n"
        "; mouse and player 2 the keyboard.  A choice made in the game (or written\r\n"
        "; here) is kept from then on.\r\n"
        "ControlsPl1=%s\r\n"
        "ControlsPl2=%s\r\n"
        "\r\n"
        "[Sound]\r\n"
        ";   NoSound | MusicAndFx | FxOnly\r\n"
        "Sound=%s\r\n"
        "; Music selects the soundtrack: the AdLib music the game plays itself, or the\r\n"
        "; remastered .OGG file of the same name from the music directory (assets/music).\r\n"
        "; Sound effects are always the game's own.\r\n"
        ";   Original | Remaster\r\n"
        "Music=%s\r\n"
        "; SFXVolume and MusicVolume set how loud the sound effects and the music\r\n"
        "; are: 1 is very quiet (but audible), 10 is full volume.\r\n"
        ";   1 .. 10\r\n"
        "SFXVolume=%d\r\n"
        "MusicVolume=%d\r\n"
        "; SFXFix plays sound effects on extra voices, so that a new effect no\r\n"
        "; longer cuts the previous one off (the AdLib driver has one effect slot).\r\n"
        ";   No | Yes\r\n"
        "SFXFix=%s\r\n"
        "\r\n"
        "[Video]\r\n"
        "; Fullscreen fits the picture to the whole monitor, in the shape Aspect asks\r\n"
        "; for (16:9 by default); Windowed shows it in a normal window (--scale sets\r\n"
        "; its size).\r\n"
        ";   Yes | No\r\n"
        "Fullscreen=%s\r\n"
        "\r\n"
        "; Scale is the exact zoom of the windowed picture in screen pixels: the\r\n"
        "; window is 320x240 times Scale (2x = 640x480, 5x = 1600x1200), the same on\r\n"
        "; any display.  Fullscreen ignores it, and --scale on the command line\r\n"
        "; overrides it for one run.\r\n"
        ";   1x | 2x | 3x | 4x | 5x\r\n"
        "Scale=%dx\r\n"
        "\r\n"
        "; Motion is how the scrolling playfield follows the monitor's refresh rate.\r\n"
        ";   Original      every refresh shows a whole guest frame, exactly as latched\r\n"
        ";   Interpolated  the camera is slid between two guest frames (one guest tick\r\n"
        ";                 behind, but smooth on any refresh rate)\r\n"
        ";   Extrapolated  the camera is predicted ahead to the refresh (no added delay)\r\n"
        "Motion=%s\r\n"
        "\r\n"
        "; Aspect is the shape the picture is shown in.  4:3 is the original CRT\r\n"
        "; shape.  16:9 (the default) extends the scrolling playfield to the right\r\n"
        "; (more of the level is visible) and shows the title picture's own wide\r\n"
        "; artwork behind the menus; the attract intro, the level intro and the world\r\n"
        "; transition stay 4:3 with black bars on the left and right.\r\n"
        "; The status panel stays centred.\r\n"
        ";   4:3 | 16:9\r\n"
        "Aspect=%s\r\n"
        "\r\n"
        "[Gameplay]\r\n"
        "; Lives is how many ships a new game starts with (2 is the original value) or\r\n"
        "; Unlimited, which never runs out (the panel shows 9 then).\r\n"
        ";   0 .. 9 | Unlimited\r\n"
        "Lives=%s\r\n"
        "; Shield is the strength of the shield the ship carries; the bar is beside\r\n"
        "; the status panel in the 16:9 picture and in the viewport's top corners\r\n"
        "; in the 4:3 one.\r\n"
        ";   None | Small | Medium | Big (default) | Invul\r\n"
        "Shield=%s\r\n"
        "; RenewShield gives the shield back its full strength at the start of every\r\n"
        "; level; No keeps the points the last level left (the default is Yes).\r\n"
        ";   No | Yes\r\n"
        "RenewShield=%s\r\n"
        "\r\n"
        "[Keys]\r\n"
        "; The keyboard keys of the play actions, as the CUSTOM OPTIONS page's\r\n"
        "; KEYBINDINGS page sets them.  Only the keyboard is bound - the joystick\r\n"
        "; and the mouse keep the game's own handling.  A key can be named\r\n"
        ";   left | right | up | down | space | enter | esc | tab | backspace |\r\n"
        ";   insert | delete | home | end | pgup | pgdn | capslock |\r\n"
        ";   ctrl | lctrl | rctrl | alt | lalt | ralt | shift | lshift | rshift |\r\n"
        ";   a .. z | 0 .. 9 | f1 .. f12 | pad0 .. pad9 | minus | plus | comma |\r\n"
        ";   period | slash\r\n"
        "; or written as a number if the table has no name for it.\r\n"
        "Left=%s\r\n"
        "Right=%s\r\n"
        "Up=%s\r\n"
        "Down=%s\r\n"
        "Fire=%s\r\n",
        level_names[values[0]], control_names[values[1]], control_names[values[2]],
        sound_names[values[3]], music_names[music], sfx_volume, music_volume,
        sfxfix ? "Yes" : "No",
        fullscreen_on ? "Yes" : "No", scale,
        motion_names[motion],
        aspect_names[aspect_wide], lives_name(), shield_names[shield],
        renew_shield ? "Yes" : "No",
        key_text[SETTINGS_KEY_LEFT], key_text[SETTINGS_KEY_RIGHT],
        key_text[SETTINGS_KEY_UP], key_text[SETTINGS_KEY_DOWN],
        key_text[SETTINGS_KEY_FIRE]);
    if (fclose(f) != 0) return -1;
    return 0;
}

/* -------------------------------------------------------------- interface --- */
void settings_apply(void)
{
    if (!ready) return;
    /* the image's own defaults, which is what the game used before this file */
    values[0] = 0;                    /* Easy */
    values[1] = 1;                    /* Mouse */
    values[2] = 0;                    /* Keyboard */
    values[3] = 1;                    /* MusicAndFx */
    motion = 1;                       /* Interpolated: the port's smooth scrolling */
    aspect_wide = 1;                  /* 16:9: the wide playfield the port draws */
    scale = SETTINGS_SCALE_DEFAULT;   /* 2x: the size the window always started with */
    shield = SETTINGS_SHIELD_BIG;     /* three points: the port's default */
    renew_shield = 1;                 /* the points come back at every level start */
    lives = SETTINGS_LIVES_DEFAULT;   /* two ships, as the original game */
    sfxfix = 1;                       /* extra effect voices: the port default */
    music = SETTINGS_MUSIC_REMASTER;  /* the port's remastered soundtrack */
    sfx_volume = SETTINGS_VOLUME_MAX;     /* full volume, as the original */
    music_volume = SETTINGS_VOLUME_MAX;
    for (int i = 0; i < SETTINGS_KEY_COUNT; i++) key_vk[i] = key_defaults[i];
    int existed = settings_read();
    /* A start that finds no saved control choice picks one: a gamepad that is plugged
     * in then becomes player 1's stick (or player 2's, if there are two), otherwise the
     * mouse the original defaulted to, and the keyboard for any player without a stick.
     * The choice is written below, so it is a *first* start's default and unplugging a
     * pad later does not change it. */
    if (!saw_controls) {
        values[1] = input_pad_present(0) ? 2 : 1;   /* Joyport1, else Mouse */
        values[2] = input_pad_present(1) ? 3 : 0;   /* Joyport2, else Keyboard */
    }
    MEMW16(DG_AT(DG_LEVEL),    values[0]);
    MEMW16(DG_AT(DG_CONTROL1), values[1]);
    MEMW16(DG_AT(DG_CONTROL2), values[2]);
    MEMW16(DG_AT(DG_SOUND),    values[3]);
    active = 1;
    if (parity && settings_enhances_guest())
        printf("settings: parity run - Aspect=4:3, Shield=None and Lives=2 keep the guest"
               " comparable with the oracle; %s asks for Aspect=%s Shield=%s Lives=%s\n",
               ini_path, aspect_names[aspect_wide], shield_names[shield], lives_name());
    /* a file from an older version has no Scale/Motion/Shield/RenewShield/Lives/SFXFix/
     * Music/volume line: write the new default so the setting can be found (and edited)
     * where the others are.  A file without a control choice gets the one chosen above. */
    if (!existed || !saw_controls || !saw_scale || !saw_motion || !saw_aspect ||
        !saw_shield || !saw_sfxfix || !saw_music || !saw_sfxvol || !saw_musicvol ||
        !saw_renew || !saw_lives)
        settings_write();
}

void settings_load_video(void)
{
    if (!ready) return;
    /* the window is created before the guest boots, but its shape already depends on
     * the file; the option words read here are applied by settings_apply() later */
    settings_read();
}

int settings_fullscreen(void)
{
    return fullscreen_on;
}

void settings_set_fullscreen(int on)
{
    on = on ? 1 : 0;
    if (on == fullscreen_on) return;
    fullscreen_on = on;
    if (active) settings_write();
}

int settings_motion(void) { return motion; }

void settings_set_motion(int value)
{
    if (value < 0 || value > 2) return;
    if (value == motion) return;
    motion = value;
    if (active) settings_write();
}

void settings_set_parity(int on) { parity = on ? 1 : 0; }

int settings_parity(void) { return parity; }

/* Does the saved file ask for a port enhancement that changes guest state? */
int settings_enhances_guest(void)
{
    return aspect_wide || shield != SETTINGS_SHIELD_NONE || lives != SETTINGS_LIVES_DEFAULT;
}

/* Parity plays the original configuration: two lives, as 0x5e74 sets them. */
int settings_lives(void) { return parity ? SETTINGS_LIVES_DEFAULT : lives; }

void settings_set_lives(int value)
{
    if (value < SETTINGS_LIVES_UNLIMITED || value > 9) return;
    if (value == lives) return;
    lives = value;
    if (active) settings_write();
}

int settings_aspect(void) { return parity ? 0 : aspect_wide; }

void settings_set_aspect(int wide)
{
    wide = wide ? 1 : 0;
    if (wide == aspect_wide) return;
    aspect_wide = wide;
    if (active) settings_write();
}

/* The window scale is presentation only (it never touches the guest), so parity leaves
 * it alone; the frontend just re-sizes its window. */
int settings_scale(void) { return scale; }

void settings_set_scale(int value)
{
    if (value < SETTINGS_SCALE_MIN) value = SETTINGS_SCALE_MIN;
    if (value > SETTINGS_SCALE_MAX) value = SETTINGS_SCALE_MAX;
    if (value == scale) return;
    scale = value;
    if (active) settings_write();
}

/* "3x 960x720" for the CUSTOM OPTIONS row: the scale and the window it gives. */
const char *settings_scale_text(void)
{
    static char text[32];
    int v = settings_scale();
    if (v < SETTINGS_SCALE_MIN || v > SETTINGS_SCALE_MAX) v = SETTINGS_SCALE_DEFAULT;
    snprintf(text, sizeof text, "%dx %dx%d", v,
             SETTINGS_SCALE_UNIT_W * v, SETTINGS_SCALE_UNIT_H * v);
    return text;
}

int settings_shield(void) { return parity ? SETTINGS_SHIELD_NONE : shield; }

/* Parity plays the effects the way the original bytes do: one effect at a time. */
int settings_sfxfix(void) { return parity ? 0 : sfxfix; }

/* Parity also keeps the soundtrack the original machine had: the OPL2 music. */
int settings_music(void) { return parity ? SETTINGS_MUSIC_ORIGINAL : music; }

void settings_set_music(int value)
{
    if (value < 0 || value > 1) return;
    if (value == music) return;
    music = value;
    if (active) settings_write();
}

void settings_set_shield(int value)
{
    if (value < 0 || value >= SETTINGS_SHIELD_LEVELS) return;
    if (value == shield) return;
    shield = value;
    if (active) settings_write();
}

/* [Gameplay] RenewShield: shield.c's level-start hook gives every player the Shield
 * setting's points again when this is on.  Not pinned by parity: a parity run has no
 * port shield at all (settings_shield() is None), so the hook has nothing to renew. */
int settings_renew_shield(void) { return renew_shield; }

void settings_set_renew_shield(int on)
{
    on = on ? 1 : 0;
    if (on == renew_shield) return;
    renew_shield = on;
    if (active) settings_write();
}

/* Parity mixes the stream the way the original machine did - full volume - so a
 * recording made for a comparison does not depend on the file. */
int settings_sfx_volume(void) { return parity ? SETTINGS_VOLUME_MAX : sfx_volume; }

void settings_set_sfx_volume(int value)
{
    if (value < SETTINGS_VOLUME_MIN || value > SETTINGS_VOLUME_MAX) return;
    if (value == sfx_volume) return;
    sfx_volume = value;
    if (active) settings_write();
}

int settings_music_volume(void) { return parity ? SETTINGS_VOLUME_MAX : music_volume; }

void settings_set_music_volume(int value)
{
    if (value < SETTINGS_VOLUME_MIN || value > SETTINGS_VOLUME_MAX) return;
    if (value == music_volume) return;
    music_volume = value;
    if (active) settings_write();
}

/* [Keys]: the window reads the bindings from its own thread, so the table is only ever
 * written here (from the menu, on the guest's thread) and read as a plain int - the
 * same way the frontend reads the other port settings every frame. */
int settings_key(int action)
{
    if (action < 0 || action >= SETTINGS_KEY_COUNT) return 0;
    return key_vk[action];
}

void settings_set_key(int action, int vk)
{
    if (action < 0 || action >= SETTINGS_KEY_COUNT || vk <= 0) return;
    if (vk == key_vk[action]) return;
    /* a key another action holds moves over to this one - the two swap, so no action
     * is ever left without a key */
    for (int i = 0; i < SETTINGS_KEY_COUNT; i++)
        if (i != action && key_vk[i] == vk) key_vk[i] = key_vk[action];
    key_vk[action] = vk;
    if (active) settings_write();
}

const char *settings_key_text(int action)
{
    static char text[16];
    key_ini_text(settings_key(action), text, sizeof text);
    return text;
}

/* The taper from a 1..10 level to an amplitude factor: (level/10)^2, so 10 is full
 * volume, 5 is a quarter (-12 dB) and 1 is 1% (-40 dB) - quiet but still audible. */
double settings_volume_gain(int level)
{
    double g = (double)level / (double)SETTINGS_VOLUME_MAX;
    if (g < 0.0) g = 0.0;
    if (g > 1.0) g = 1.0;
    return g * g;
}

void settings_poll(void)
{
    if (!active) return;
    static const int dg[4] = { DG_LEVEL, DG_CONTROL1, DG_CONTROL2, DG_SOUND };
    static const int max[4] = { 2, 3, 3, 2 };
    int changed = 0;
    for (int i = 0; i < 3; i++) {
        int v = MEM16(DG_AT(dg[i]));
        if (v == values[i]) continue;
        if (v >= 0 && v <= max[i]) {
            values[i] = v;
            changed = 1;
        } else {
            /* the guest never writes this; keep the file and the guest in step */
            MEMW16(DG_AT(dg[i]), values[i]);
        }
    }

    /* Sound: the options page writes the same value into the option word and the
     * effective mode word (0x52c0), the menu entry copies the mode back into the
     * option, and the startup probe sets the mode from the detected card.  Only a
     * change made while the options page is open (0x844e) is a player change;
     * outside the page the mode word is made to follow the saved option.  A
     * detected value of 0 means no card, and is left alone so --no-sound still
     * behaves like a machine without one (and does not rewrite the file). */
    int page = MEM8(DG_AT(0x844e)) != 0;
    int opt = MEM16(DG_AT(DG_SOUND));
    int eff = MEM16(DG_AT(DG_SOUND_FX));
    if (opt != values[3]) {
        if (page && opt == eff && opt >= 0 && opt <= max[3]) {
            values[3] = opt;
            changed = 1;
        } else if (!page) {
            MEMW16(DG_AT(DG_SOUND), values[3]);      /* the menu copied the mode in */
        }
    }
    eff = MEM16(DG_AT(DG_SOUND_FX));
    if (!page && eff != 0 && eff != values[3])
        MEMW16(DG_AT(DG_SOUND_FX), values[3]);       /* apply the saved mode */

    if (changed) settings_write();
}

void settings_print(void)
{
    if (!active) return;
    printf("  settings: level=%s controls=%s/%s sound=%s display=%s scale=%dx motion=%s aspect=%s shield=%s renewsh=%s lives=%s sfxfix=%s music=%s sfxvol=%d musicvol=%d%s (%s)\n",
           level_names[values[0]], control_names[values[1]], control_names[values[2]],
           sound_names[values[3]], fullscreen_on ? "fullscreen" : "windowed",
           settings_scale(), motion_names[motion], aspect_names[settings_aspect()],
           shield_names[settings_shield()], settings_renew_shield() ? "on" : "off",
           settings_lives() == SETTINGS_LIVES_UNLIMITED ? "unlimited" : lives_name(),
           settings_sfxfix() ? "on" : "off",
           music_names[settings_music()],
           settings_sfx_volume(), settings_music_volume(),
           parity ? " parity" : "", ini_path);
    {
        char k[SETTINGS_KEY_COUNT][16];
        for (int i = 0; i < SETTINGS_KEY_COUNT; i++)
            key_ini_text(key_vk[i], k[i], sizeof k[i]);
        printf("  keys: left=%s right=%s up=%s down=%s fire=%s\n",
               k[SETTINGS_KEY_LEFT], k[SETTINGS_KEY_RIGHT], k[SETTINGS_KEY_UP],
               k[SETTINGS_KEY_DOWN], k[SETTINGS_KEY_FIRE]);
    }
}
