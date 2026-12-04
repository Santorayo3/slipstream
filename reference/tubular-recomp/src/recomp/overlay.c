/*
 * overlay.c - the port's additions to the original main menu.
 *
 * The menu is drawn and driven by translated code, so the port replaces none of it:
 * it rebuilds the *data* the guest renders and lets the guest draw, animate and steer
 * it with its own routines.
 *
 *  - The labels are a glyph list at 0xb892 (0x19 bytes per record) that 0xfdb6 fills
 *    from the string at 0x8494.  Once the guest's own menu text is on its way in, the
 *    port rewrites that list completely: the four original rows, moved onto the
 *    options page's 12-pixel grid, plus "custom options" between OPTIONS and 1 PLAYER.
 *    It also hands the glyphs the animation state 0xfe58 would have given them (font
 *    descriptor, per-glyph delay, start position), so the entries fly in letter by
 *    letter exactly like the guest's own text instead of appearing at once.
 *  - The selection marker is drawn by the guest from the table at [0x8452] + sel*4.
 *    The port points that pointer at a table of its own, in spare DGROUP space, that
 *    holds one (x, y) per row and is rewritten every frame.  The guest therefore
 *    indexes it exactly like the original table - no rebasing, no stale entries.
 *  - Navigation with the keyboard and the sticks stays the guest's (its key repeat
 *    delay, its beeps).  The mouse's *motion* is replaced by a real cursor: the window
 *    forwards the pointer, the port keeps its position, hovers the row it points at and
 *    turns a click into the confirm of that row.  The guest never sees the motion while
 *    one of these screens is up, so the mouse no longer walks the selection.
 *  - Only the confirm is taken: CUSTOM OPTIONS opens the port's page, the other rows
 *    are translated back to the guest's indices (OPTIONS = 0, 1 PLAYER = 1,
 *    2 PLAYER = 2, EXIT TO DOS = 3) before Enter is tapped.
 *
 * CUSTOM OPTIONS is a set of glyph pages in the same style, one level deep: the root
 * page lists DIFFICULTY, DISPLAY, AUDIO and KEYBINDINGS, and each of those opens a page
 * of settings whose bottom row is EXIT and returns to the root.  The guest draws and
 * steers every page (the port sets the selection bound to the page's row count - 1); the
 * port only supplies the list, the marker table and the confirm.
 *
 *   CUSTOM OPTIONS          DIFFICULTY           DISPLAY              AUDIO
 *   DIFFICULTY      ->      LIVES   2            FULLSCREEN WINDOWED  MUSIC  REMASTER
 *   DISPLAY         ->      SHIELD  NONE         MOTION     ...       SFX VOLUME   10
 *   AUDIO           ->      RENEW SHIELD NO      ASPECT     ...       MUSIC VOLUME 10
 *   KEYBINDINGS     ->      EXIT                 EXIT                 EXIT
 *   EXIT
 *
 *   KEYBINDINGS (docs/enhancements.md #17)
 *   LEFT   LEFT          confirming a row waits for the next key press and
 *   RIGHT  RIGHT         binds it to that action; the window turns the held
 *   UP     UP            key into the guest's own scancode, so a rebound key
 *   DOWN   DOWN          presses exactly what the original key pressed.
 *   FIRE   LCTRL         ESC cancels; a key another action holds is swapped.
 *   EXIT
 *
 * LIVES cycles 2, 3, 4, 5, U, 0, 1 - the ships a new game starts with, U for unlimited
 * (docs/enhancements.md #15); SHIELD cycles NONE, SMALL, MEDIUM, BIG, INVUL; RENEW
 * SHIELD toggles NO <-> YES, which gives every player the setting's shield points again
 * at the start of each level (docs/enhancements.md #14); FULLSCREEN toggles FULLSCREEN
 * <-> WINDOWED; MOTION cycles the presentation mode; ASPECT toggles NORMAL (4:3)
 * <-> WIDE (16:9); MUSIC switches ORIGINAL <-> REMASTER (the OPL2 music or the .OGG
 * tracks of the same name, docs/enhancements.md #12); SFX VOLUME and MUSIC VOLUME
 * cycle the loudness 1..10 (docs/enhancements.md #13).  EXIT on the root page returns
 * to the main menu, EXIT on a sub-page to the root page.
 *
 * The guest's own OPTIONS page gets the same cursor without the port touching its list
 * or marker table: the rows of the active marker table already say where they are, so
 * the cursor hovers them and a click taps Enter on the row under it.
 */
#include "cpu16.h"
#include "overlay.h"
#include "settings.h"
#include "cheat.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <stdatomic.h>
#include <pthread.h>

/* guest variables (DGROUP offsets as the disassembly names them) */
#define DG_TICK_CB  0x5c4a      /* per-tick callback: 0x7ff8 while the menu runs */
#define DG_SEL      0x8450      /* selection */
#define DG_BOUND    0x8451      /* highest selection */
#define DG_TABLE    0x8452      /* marker table pointer */
#define DG_TIMER    0x8455      /* idle counter (word) */
#define DG_DEMO_ARM 0x845a      /* attract demo armed */
#define DG_DEMO_GO  0x8459      /* attract demo started */
#define DG_PAGE     0x844e      /* options page open */
#define DG_HOF      0x879c      /* hall-of-fame name entry active */
#define DG_FLAG     0x844f      /* "input enabled" of the current iteration */
#define DG_REPEAT   0x8458      /* direction repeat delay */
#define DG_LIST     0xb892      /* glyph list */
#define DG_FONT     0x878b      /* what 0xfe58 copies into every glyph record */
#define LIST_SLOT   0x19
#define LIST_MAX    0x5e
#define LIST_PAD    8           /* marker entries written (never read past sel) */

/* Spare DGROUP above everything the guest touches (its data ends near 0xc600 and the
 * stack is a segment of its own).  The table is rewritten every frame, so even if a
 * later part of the game used this area the marker would stay correct. */
#define MARK_TABLE  0xe000

struct menu_row { const char *text; int x, y; };

/* The five rows, on the options page's 12-pixel grid, centred like the original. */
static const struct menu_row menu_rows[] = {
    { "options",        138, 102 },
    { "custom options", 110, 114 },
    { "1 player",       136, 126 },
    { "2 player",       136, 138 },
    { "exit to dos",    122, 150 },
};
#define MENU_ROWS ((int)(sizeof menu_rows / sizeof menu_rows[0]))

/* Everything the menu list spells, for the "is this our list" test. */
static const char menu_text[] = "optionscustomoptions1player2playerexittodos";

#define PAGE_LABEL_X 102
#define PAGE_VALUE_X 206       /* the widest label ("music volume") ends at 198 */
/* The rows sit on the options page's 12-pixel grid, the block centred like the guest's
 * own page and four pixels higher than it so the bottom EXIT row stays clear of the
 * copyright lines (177/188).  The tallest page (`PAGE_FULL` rows) starts at PAGE_TOP_Y;
 * a shorter one moves down by half a row per missing row. */
#define PAGE_TOP_Y   104
#define PAGE_ROW_H   12
#define PAGE_FULL    5

enum { MODE_OFF, MODE_MENU, MODE_CUSTOM, MODE_GUEST };

/* The pages below CUSTOM OPTIONS and the kind of row each of them holds. */
enum { PAGE_ROOT, PAGE_DIFFICULTY, PAGE_DISPLAY, PAGE_AUDIO, PAGE_KEYS, PAGE_COUNT };
enum { ROW_SUBMENU, ROW_TOGGLE, ROW_EXIT, ROW_KEY };
enum { OPT_FULLSCREEN, OPT_MOTION, OPT_ASPECT, OPT_SHIELD, OPT_MUSIC,
       OPT_SFX_VOLUME, OPT_MUSIC_VOLUME, OPT_RENEW_SHIELD, OPT_LIVES, OPT_SCALE };

static int mode;
static int page;                     /* PAGE_* while mode is MODE_CUSTOM */
static int page_sel[PAGE_COUNT];     /* selection the guest had on each page */
static int menu_sel;
static int emitting;
static int captured;          /* the button press that is currently down belongs to the port */
static int pending_confirm = -1;
static int pending_frame;
static unsigned long shown_menu, shown_custom;
/* TUBULAR_CURSOR_LOG: one line per frame for the menu cursor (diagnostics) */
static int cursor_log = -1;
/* where the cursor starts on a screen; menu_build and the page entries set it */
static int screen_dirty = 1;
static int guest_homed;

/* --------------------------------------------------------------- the list --- */
static int list_read(int entry, int field)
{
    return MEM8(DG_AT(DG_LIST) + entry * LIST_SLOT + field);
}

static int list_read16(int entry, int field)
{
    return MEM16(DG_AT(DG_LIST) + entry * LIST_SLOT + field);
}

static void list_w8(int entry, int field, int value)
{
    MEMW8(DG_AT(DG_LIST) + entry * LIST_SLOT + field, (uint8_t)value);
}

static void list_w16(int entry, int field, int value)
{
    MEMW16(DG_AT(DG_LIST) + entry * LIST_SLOT + field, (uint16_t)value);
}

static int list_count(void)
{
    int n = 0;
    while (n < LIST_MAX && list_read(n, 0) != 0) n++;
    return n;
}

/* True while a glyph is still flying in.  The guest ignores every confirm until its own
 * animation is over ([0x844f] stays 0 and 0x7bbd busy-waits), so the port must too -
 * otherwise a click that was meant to skip the intro starts a game.  Only active
 * records count: the ones past the terminator keep whatever an older list left. */
static int list_busy(void)
{
    int n = list_count();
    for (int i = 0; i < n; i++)
        if (MEM16(DG_AT(DG_LIST) + i * LIST_SLOT + 0x12) != 0) return 1;
    return n == 0;
}

static int glyph_of(int c)
{
    if (c >= 'a' && c <= 'z') return c - 'a';
    if (c >= 'A' && c <= 'Z') return c - 'A';
    if (c >= '0' && c <= '9') return c - '0' + 0x1a;
    return -1;
}

/* Writes "text" as glyph records from (x, y); a space only advances the pen. */
static int list_put(int entry, const char *text, int x, int y)
{
    for (; *text; text++) {
        int g = glyph_of(*text);
        if (g >= 0) {
            list_w8(entry, 0, 1);
            list_w8(entry, 1, g);
            list_w16(entry, 2, x);
            list_w16(entry, 4, y);
            entry++;
        }
        x += 8;
    }
    return entry;
}

static void list_end(int count)
{
    for (int i = count; i < LIST_MAX; i++) list_w8(i, 0, 0);
}

/* Hands every record the state 0xfdb6/0xfe58 leave behind: the font descriptor, the
 * per-record start delay and the position the animation starts from.  With animate = 0
 * the rows stand still (that is what changing a value looks like). */
static void anim_setup(int count, int animate)
{
    int vx = MEM16(DG_AT(DG_FONT)), vy = MEM16(DG_AT(DG_FONT + 2));
    int ax = MEM16(DG_AT(DG_FONT + 4)), ay = MEM16(DG_AT(DG_FONT + 6));
    int colour = MEM8(DG_AT(DG_FONT + 8));
    int dur = MEM16(DG_AT(DG_FONT + 10));
    int stagger = MEM16(DG_AT(DG_FONT + 12));
    int fade = MEM16(DG_AT(DG_FONT + 14));
    /* 0xff17 walks a glyph home by n*v + a*n*(n+1)/2 sixteenths of a pixel and fades
     * its colour from the descriptor's, but never past 0x10 (that is the colour the
     * test for "already faded" looks at) */
    int drift_x = animate ? dur * vx + ax * dur * (dur + 1) / 2 : 0;
    int drift_y = animate ? dur * vy + ay * dur * (dur + 1) / 2 : 0;
    int colour_done = colour;
    for (int k = 0; k < dur; k++) {
        if ((fade & 0x8000) && colour_done == 0x10) break;
        colour_done = (colour_done + (fade & 0xff)) & 0xff;
    }

    for (int i = 0; i < count; i++) {
        int tx = list_read16(i, 2), ty = list_read16(i, 4);
        int sx = tx * 16 - drift_x, sy = ty * 16 - drift_y;
        list_w16(i, 2, (sx + 8) >> 4);
        list_w16(i, 4, (sy + 8) >> 4);
        list_w16(i, 6, sx);
        list_w16(i, 8, sy);
        list_w16(i, 0xa, vx);
        list_w16(i, 0xc, vy);
        list_w16(i, 0xe, ax);
        list_w16(i, 0x10, ay);
        list_w16(i, 0x12, animate ? dur : 0);
        list_w16(i, 0x14, animate ? i * stagger : 0);
        list_w16(i, 0x16, fade);
        list_w8(i, 0x18, animate ? colour : colour_done);
    }
}

/* ------------------------------------------------------------- the marker --- */
/* One (x, y) per selection, written every frame; the guest reads it as
 * [0x8452] + sel*4 and draws its own marker sprite there. */
static void marker_table(const int *xs, const int *ys, int rows)
{
    for (int i = 0; i < LIST_PAD; i++) {
        int k = i < rows ? i : rows - 1;
        MEMW16(DG_AT(MARK_TABLE) + i * 4, (uint16_t)xs[k]);
        MEMW16(DG_AT(MARK_TABLE) + i * 4 + 2, (uint16_t)ys[k]);
    }
    MEMW16(DG_AT(DG_TABLE), MARK_TABLE);
}

static void menu_marker(void)
{
    int xs[MENU_ROWS], ys[MENU_ROWS];
    for (int i = 0; i < MENU_ROWS; i++) {
        xs[i] = menu_rows[i].x - 8;
        ys[i] = menu_rows[i].y;
    }
    marker_table(xs, ys, MENU_ROWS);
}

/* ------------------------------------------------------------- the cursor --- *//* The original menu turns the mouse's dy into the up/down bits (0x7ad4-0x7afa), so
 * moving the mouse walks the selection.  The port hides that motion from the guest
 * while one of its menu screens is up and keeps a position of its own instead: the
 * window forwards the pointer's motion in 1/16 guest pixels, the position is published
 * for the frontend to draw (it is the only thing on these screens that is not guest
 * output), and overlay_tick() hovers and clicks with it.
 *
 * Only these screens get a cursor - the port's main menu, its CUSTOM OPTIONS page and
 * the guest's own OPTIONS page.  The attract demo runs in the same menu loop but its
 * list is the guest's; nothing is tracked there, and in a game the pointer keeps
 * steering the ship. */
static pthread_mutex_t pointer_lock = PTHREAD_MUTEX_INITIALIZER;
static int pointer_x16, pointer_y16;         /* guest pixels * 16, 0..319 * 0..199 */
static volatile int pointer_track;           /* the window's motion reaches the position */
static volatile int pointer_active;          /* the frontend draws it (settled screen) */
static unsigned long pointer_moves, pointer_hovers, pointer_clicks;

/* How far the pointer has to travel (1/16 guest pixels) after taking the selection
 * before it may take it over again: a one-pixel jitter across a row edge is not a
 * deliberate hover, and it must not undo a keyboard move. */
#define HOVER_SLOP (2 * 16)

/* The pointer never *holds* the selection: it takes it once when it moves onto a row and
 * a keyboard move stays where the player put it until the pointer really moves again
 * (a resting mouse, or the one-pixel jitter of a hand on it, must not decide what the
 * next confirm picks). */

/* Where the cursor starts on a screen: the middle of the row that is selected, so it
 * appears on the marker instead of somewhere arbitrary. */
static void pointer_home(void)
{
    int rows = MEM8(DG_AT(DG_BOUND)) + 1;
    int sel = MEM8(DG_AT(DG_SEL));
    uint16_t table = MEM16(DG_AT(DG_TABLE));
    if (rows < 1) rows = 1;
    if (rows > LIST_PAD) rows = LIST_PAD;
    if (sel >= rows) sel = rows - 1;
    int x = MEM16(DG_AT(table) + sel * 4) + 28;
    int y = MEM16(DG_AT(table) + sel * 4 + 2) + 4;
    pthread_mutex_lock(&pointer_lock);
    pointer_x16 = x * 16;
    pointer_y16 = y * 16;
    pthread_mutex_unlock(&pointer_lock);
}

/* The row the cursor is on, from the table the guest itself draws the marker with: the
 * vertical band is the row's own 12 pixels and spans the whole width, so the label, the
 * value column and a centred row (the root page's captions, the EXIT rows) are all
 * under it.  The rows never share a band, so the y alone decides. */
static int pointer_row(int gx, int gy)
{
    int rows = MEM8(DG_AT(DG_BOUND)) + 1;
    uint16_t table = MEM16(DG_AT(DG_TABLE));
    (void)gx;
    if (rows < 1) return -1;
    if (rows > LIST_PAD) rows = LIST_PAD;
    for (int i = 0; i < rows; i++) {
        int my = MEM16(DG_AT(table) + i * 4 + 2);
        if (gy >= my - 2 && gy < my + 10) return i;
    }
    return -1;
}

void overlay_pointer_move(int dx16, int dy16)
{
    if (!pointer_track || (!dx16 && !dy16)) return;
    pthread_mutex_lock(&pointer_lock);
    int x = pointer_x16 + dx16, y = pointer_y16 + dy16;
    if (x < 0) x = 0;
    if (x > 319 * 16) x = 319 * 16;
    if (y < 0) y = 0;
    if (y > 199 * 16) y = 199 * 16;
    pointer_x16 = x;
    pointer_y16 = y;
    pthread_mutex_unlock(&pointer_lock);
    pointer_moves++;
}

/* The released window knows where the system pointer is, so it places the cursor there
 * instead of accumulating deltas (the two would drift apart and a click would land on
 * another row than the visible pointer). */
void overlay_pointer_set(int x16, int y16)
{
    if (!pointer_track) return;
    if (x16 < 0) x16 = 0;
    if (x16 > 319 * 16) x16 = 319 * 16;
    if (y16 < 0) y16 = 0;
    if (y16 > 199 * 16) y16 = 199 * 16;
    pthread_mutex_lock(&pointer_lock);
    pointer_x16 = x16;
    pointer_y16 = y16;
    pthread_mutex_unlock(&pointer_lock);
    pointer_moves++;
}

int overlay_cursor_active(void)
{
    return pointer_active;
}

int overlay_cursor_pos(int *x16, int *y16)
{
    if (!pointer_active) return 0;
    pthread_mutex_lock(&pointer_lock);
    *x16 = pointer_x16;
    *y16 = pointer_y16;
    pthread_mutex_unlock(&pointer_lock);
    return 1;
}

/* ---------------------------------------------------------- the main menu --- */
static void menu_build(int animate, int reselect)
{
    int n = 0;
    for (int i = 0; i < MENU_ROWS; i++)
        n = list_put(n, menu_rows[i].text, menu_rows[i].x, menu_rows[i].y);
    list_end(n);
    anim_setup(n, animate);
    /* the guest highlights 1 PLAYER when it loads the menu; keep it there now that
     * CUSTOM OPTIONS holds the index below OPTIONS */
    if (reselect && MEM8(DG_AT(DG_SEL)) == 1) MEMW8(DG_AT(DG_SEL), 2);
    screen_dirty = 1;                /* the cursor homes on the rebuilt list */
}

static int menu_is_ours(void)
{
    if (list_count() != (int)sizeof menu_text - 1) return 0;
    for (int i = 0; menu_text[i]; i++)
        if (list_read(i, 1) != glyph_of(menu_text[i])) return 0;
    return 1;
}

/* True once the guest's own menu text is in the list.  The three leading glyphs say
 * which string it came from ('o','p','t' = the menu) and they survive a half-built
 * list, so a rebuild that lands in the middle of the guest's own repairs itself.
 * Positions are deliberately not tested: they move while the text flies in. */
static int menu_recognised(void)
{
    return list_count() >= 3 && list_read(0, 1) == glyph_of('o') &&
           list_read(1, 1) == glyph_of('p') && list_read(2, 1) == glyph_of('t');
}

/* -------------------------------------------------------- the custom page --- */
/* Every page is a list of rows: a caption that opens another page, a setting whose
 * value sits in the right-hand column, or the EXIT row.  Captions are centred like the
 * main menu's entries; a setting row is laid out like the guest's options page. */
struct page_row { const char *label; int kind; int target; const char *(*value)(void); };
struct page_def { const struct page_row *rows; int count; int parent; };

static const char *page_value(void)
{
    return settings_fullscreen() ? "fullscreen" : "windowed";
}

static const char *page_motion(void)
{
    static const char *names[] = { "original", "interpolated", "extrapolated" };
    int m = settings_motion();
    if (m < 0 || m > 2) m = 1;
    return names[m];
}

/* "normal" / "wide" rather than "4:3" / "16:9": the glyph list has no ':' */
static const char *page_aspect(void)
{
    return settings_aspect() ? "wide" : "normal";
}

/* SCALE's value is settings_scale_text() ("2x 640x480"), used directly as the row's
 * value function: the guest's font has digits and letters, and glyph_of() draws both
 * cases with the same glyph, so it reads "2X 640X480" on screen. */

static const char *page_shield(void)
{
    static const char *names[] = { "none", "small", "medium", "big", "invul" };
    int s = settings_shield();
    if (s < 0 || s >= SETTINGS_SHIELD_LEVELS) s = SETTINGS_SHIELD_NONE;
    return names[s];
}

static const char *page_music(void)
{
    return settings_music() == SETTINGS_MUSIC_REMASTER ? "remaster" : "original";
}

static const char *page_renew_shield(void)
{
    return settings_renew_shield() ? "yes" : "no";
}

/* LIVES: a count, or "u" for unlimited.  It cycles 2, 3, 4, 5, u, 0, 1 - up from the
 * original two first, then the harder games; a value the file set but the cycle does
 * not know (e.g. 7) goes back to the start. */
static const int lives_cycle[] = { 2, 3, 4, 5, SETTINGS_LIVES_UNLIMITED, 0, 1 };
#define LIVES_CYCLE ((int)(sizeof lives_cycle / sizeof lives_cycle[0]))

static const char *page_lives(void)
{
    static const char *names[] = { "0", "1", "2", "3", "4", "5", "6", "7", "8", "9" };
    int v = settings_lives();
    if (v == SETTINGS_LIVES_UNLIMITED) return "u";
    if (v < 0 || v > 9) v = SETTINGS_LIVES_DEFAULT;
    return names[v];
}

/* The volume rows show the level itself, 1..10 */
static const char *page_sfx_volume(void)
{
    static const char *levels[] = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "10" };
    int v = settings_sfx_volume();
    if (v < SETTINGS_VOLUME_MIN || v > SETTINGS_VOLUME_MAX) v = SETTINGS_VOLUME_MAX;
    return levels[v - 1];
}

static const char *page_music_volume(void)
{
    static const char *levels[] = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "10" };
    int v = settings_music_volume();
    if (v < SETTINGS_VOLUME_MIN || v > SETTINGS_VOLUME_MAX) v = SETTINGS_VOLUME_MAX;
    return levels[v - 1];
}

static const struct page_row root_rows[] = {
    { "difficulty",  ROW_SUBMENU, PAGE_DIFFICULTY,  NULL },
    { "display",     ROW_SUBMENU, PAGE_DISPLAY,     NULL },
    { "audio",       ROW_SUBMENU, PAGE_AUDIO,       NULL },
    { "keybindings", ROW_SUBMENU, PAGE_KEYS,        NULL },
    { "exit",        ROW_EXIT,    0,                NULL },
};

static const struct page_row difficulty_rows[] = {
    { "lives",        ROW_TOGGLE, OPT_LIVES,        page_lives },
    { "shield",       ROW_TOGGLE, OPT_SHIELD,       page_shield },
    { "renew shield", ROW_TOGGLE, OPT_RENEW_SHIELD, page_renew_shield },
    { "exit",         ROW_EXIT,   0,                NULL },
};

/* The window scale, as the CUSTOM OPTIONS page shows it: "2x 640x480" - the scale and
 * the window it gives (settings_scale_text()).  glyph_of() draws both cases with the same
 * glyph, so it reads "2X 640X480" on screen like the other values. */
static const struct page_row display_rows[] = {
    { "fullscreen", ROW_TOGGLE, OPT_FULLSCREEN, page_value },
    { "scale",      ROW_TOGGLE, OPT_SCALE,      settings_scale_text },
    { "motion",     ROW_TOGGLE, OPT_MOTION,     page_motion },
    { "aspect",     ROW_TOGGLE, OPT_ASPECT,     page_aspect },
    { "exit",       ROW_EXIT,   0,              NULL },
};

static const struct page_row audio_rows[] = {
    { "music",        ROW_TOGGLE, OPT_MUSIC,        page_music },
    { "sfx volume",   ROW_TOGGLE, OPT_SFX_VOLUME,   page_sfx_volume },
    { "music volume", ROW_TOGGLE, OPT_MUSIC_VOLUME, page_music_volume },
    { "exit",         ROW_EXIT,   0,                NULL },
};

/* The five play actions (docs/enhancements.md #17).  A ROW_KEY row shows the key its
 * action is bound to and starts the "press a key" wait when it is confirmed; the target
 * is the SETTINGS_KEY_* action. */
static const struct page_row keys_rows[] = {
    { "left",  ROW_KEY,  SETTINGS_KEY_LEFT,  NULL },
    { "right", ROW_KEY,  SETTINGS_KEY_RIGHT, NULL },
    { "up",    ROW_KEY,  SETTINGS_KEY_UP,    NULL },
    { "down",  ROW_KEY,  SETTINGS_KEY_DOWN,  NULL },
    { "fire",  ROW_KEY,  SETTINGS_KEY_FIRE,  NULL },
    { "exit",  ROW_EXIT, 0,                  NULL },
};

#define ROWS(a) ((int)(sizeof a / sizeof a[0]))
/* parent -1 means EXIT returns to the main menu */
static const struct page_def pages[PAGE_COUNT] = {
    [PAGE_ROOT]       = { root_rows,       ROWS(root_rows),       -1 },
    [PAGE_DIFFICULTY] = { difficulty_rows, ROWS(difficulty_rows), PAGE_ROOT },
    [PAGE_DISPLAY]    = { display_rows,    ROWS(display_rows),    PAGE_ROOT },
    [PAGE_AUDIO]      = { audio_rows,      ROWS(audio_rows),      PAGE_ROOT },
    [PAGE_KEYS]       = { keys_rows,       ROWS(keys_rows),       PAGE_ROOT },
};
#undef ROWS

/* The y of row i of a page with `rows` rows, and the x the row starts at. */
static int page_row_y(int rows, int i)
{
    return PAGE_TOP_Y + (PAGE_FULL - rows) * (PAGE_ROW_H / 2) + i * PAGE_ROW_H;
}

static int page_row_x(const struct page_row *row)
{
    if (row->kind == ROW_TOGGLE || row->kind == ROW_KEY) return PAGE_LABEL_X;
    return (320 - 8 * (int)strlen(row->label)) / 2;
}

/* ------------------------------------------------------- key binding wait --- */
/* While a KEYBINDINGS row is waiting, it shows PRESS KEY and the window offers every
 * key press to overlay_key_capture() instead of turning it into game input.  The key
 * only reaches this (guest) thread, which applies it: the window thread stores the
 * virtual-key code and returns; nothing else is touched from there. */
#define VK_ESCAPE_KEY 0x1b
static int capture_row = -1;                    /* guest thread only, -1 = waiting for none */
static atomic_int capture_armed;                /* the window thread reads this */
static atomic_int capture_vk = ATOMIC_VAR_INIT(-1);   /* the window thread writes this */

static void capture_end(void)
{
    atomic_store_explicit(&capture_armed, 0, memory_order_release);
    atomic_store_explicit(&capture_vk, -1, memory_order_relaxed);
    capture_row = -1;
}

static void capture_begin(int row)
{
    capture_row = row;
    atomic_store_explicit(&capture_vk, -1, memory_order_relaxed);
    atomic_store_explicit(&capture_armed, 1, memory_order_release);
}

/* Called from the window thread for every key down, before the key becomes game input.
 * Returns 1 when the port took the key; the guest thread applies the binding. */
int overlay_key_capture(unsigned vk)
{
    if (!atomic_load_explicit(&capture_armed, memory_order_acquire)) return 0;
    atomic_store_explicit(&capture_vk, (int)(vk & 0xffff), memory_order_release);
    return 1;
}

/* The value a row shows: a setting's own text, or the key a ROW_KEY action is bound to
 * (PRESS KEY while that row is waiting for one). */
static const char *row_value(const struct page_row *row, int i)
{
    if (row->kind == ROW_KEY)
        return capture_row == i ? "press key" : settings_key_text(row->target);
    return row->value();
}

static void page_build(int animate)
{
    const struct page_def *def = &pages[page];
    int n = 0;
    for (int i = 0; i < def->count; i++) {
        const struct page_row *row = &def->rows[i];
        int y = page_row_y(def->count, i);
        n = list_put(n, row->label, page_row_x(row), y);
        if (row->kind == ROW_TOGGLE || row->kind == ROW_KEY)
            n = list_put(n, row_value(row, i), PAGE_VALUE_X, y);
    }
    list_end(n);
    anim_setup(n, animate);
}

/* True while the list is exactly the current page's own: every glyph in the order
 * list_put() would write them (spaces leave no record), and nothing after them.  A
 * count alone is not enough - the rows carry spaces since the volume rows exist.
 * Positions are not tested: they move while the text flies in. */
static int page_is_ours(void)
{
    const struct page_def *def = &pages[page];
    int i = 0;
    for (int r = 0; r < def->count; r++) {
        const struct page_row *row = &def->rows[r];
        const char *text = row->label;
        for (int part = 0; part < 2; part++) {
            for (; *text; text++) {
                int g = glyph_of(*text);
                if (g < 0) continue;
                if (list_read(i++, 1) != g) return 0;
            }
            if (row->kind != ROW_TOGGLE && row->kind != ROW_KEY) break;
            text = row_value(row, r);
        }
    }
    return i > 0 && list_count() == i;
}

static void page_marker(void)
{
    int xs[LIST_PAD], ys[LIST_PAD];
    const struct page_def *def = &pages[page];
    for (int i = 0; i < def->count; i++) {
        xs[i] = page_row_x(&def->rows[i]) - 8;
        ys[i] = page_row_y(def->count, i);
    }
    marker_table(xs, ys, def->count);
}

/* ------------------------------------------------------------- the actions --- */
static void activity(void)
{
    MEMW16(DG_AT(DG_TIMER), 0);
    MEMW8(DG_AT(DG_DEMO_ARM), 0);
    MEMW8(DG_AT(DG_DEMO_GO), 0);
}

static void deliver_confirm(int guest_index)
{
    MEMW8(DG_AT(DG_SEL), (uint8_t)guest_index);
    /* hold the selection still for the iterations that read the key: a stick that is
     * just being deflected would otherwise move it out from under the guest's dispatch
     * (0x8458 is the menu's own repeat delay) */
    MEMW8(DG_AT(DG_REPEAT), 0x14);
    activity();
    /* the guest reads its input flag once per menu iteration and a frame boundary can
     * fall inside an iteration that already saw the demo armed - refresh it for the
     * iteration that will read the key */
    MEMW8(DG_AT(DG_FLAG), 1);
    emitting = 1;
    kbd_push(0x1c);
    kbd_push(0x9c);
    emitting = 0;
}

static void request_confirm(int guest_index)
{
    pending_confirm = guest_index;
    pending_frame = machine_frames();
    activity();
}

/* ------------------------------------------------------- the level select --- */
/* F1..F11 on the settled main menu start a 1-player game on levels 2..12, in the
 * game's own order (worlds 0, 2, 4 and 6 with maps A, B, C, minus the first level 0A);
 * F12 starts the final battle, world 7 map A (MAP7A.DAT) - the arena the game only
 * reaches after its last level, where the mode-7 handler spawns the boss (the world's
 * own spawn table is zero, so the fight is that object alone).  Worlds 1/3/5 are the
 * special "download data" intros (their spawn table is zero); every even world owns
 * exactly three maps (TEDIT/MAP/MAPnn.DAT and TEDIT/OBJ/OBJnn.DAT), one spawn table and
 * one music/character set.  cheat.c receives world + map letter and the generated level
 * driver starts there; the menu's settings are already the current ones. */
static const struct { int world, sub; } cheat_levels[] = {
    { 0, 1 }, { 0, 2 },              /* F1  F2       level 2  3 */
    { 2, 0 }, { 2, 1 }, { 2, 2 },    /* F3  F4  F5   level 4  5  6 */
    { 4, 0 }, { 4, 1 }, { 4, 2 },    /* F6  F7  F8   level 7  8  9 */
    { 6, 0 }, { 6, 1 }, { 6, 2 },    /* F9  F10 F11  level 10 11 12 */
    { 7, 0 },                        /* F12           the final battle */
};
#define CHEAT_LEVELS ((int)(sizeof cheat_levels / sizeof cheat_levels[0]))

static int cheat_key_level(int code)
{
    if (code >= 0x3b && code <= 0x44) return code - 0x3b;   /* F1..F10 */
    if (code == 0x57) return 10;                            /* F11: level 12 */
    if (code == 0x58) return 11;                            /* F12: final battle */
    return -1;
}

static void cheat_confirm(void)
{
    /* leave the menu exactly like its 1 PLAYER row: the guest's index 1 */
    menu_sel = 2;
    MEMW8(DG_AT(DG_SEL), 2);
    request_confirm(1);
}

static void cheat_start(int n)
{
    if (n < 0 || n >= CHEAT_LEVELS) return;
    cheat_level_request(cheat_levels[n].world, cheat_levels[n].sub);
    if (n == 11)
        printf("cheat: F12 -> final battle (world 7, map A)\n");
    else
        printf("cheat: F%d -> level %d (world %d, map %c)\n",
               n + 1, n + 2, cheat_levels[n].world, 'A' + cheat_levels[n].sub);
    cheat_confirm();
}

/* Shows a page: the guest draws and steers the list, the port supplies the rows, the
 * bound, the marker table and the selection the page is entered with.  The cursor homes
 * on the new page's selection; a value change (page_build from page_confirm) leaves it
 * where the player put it. */
static void page_show(int p, int sel, int animate)
{
    capture_end();
    page = p;
    MEMW8(DG_AT(DG_SEL), (uint8_t)sel);
    MEMW8(DG_AT(DG_BOUND), (uint8_t)(pages[p].count - 1));
    page_build(animate);
    page_marker();
    screen_dirty = 1;
}

static void custom_enter(void)
{
    mode = MODE_CUSTOM;
    shown_custom++;
    for (int i = 0; i < PAGE_COUNT; i++) page_sel[i] = 0;
    page_show(PAGE_ROOT, 0, 1);
    pending_confirm = -1;
}

static void custom_leave(void)
{
    capture_end();
    mode = MODE_MENU;
    MEMW8(DG_AT(DG_SEL), (uint8_t)menu_sel);
    MEMW8(DG_AT(DG_BOUND), MENU_ROWS - 1);
    menu_build(1, 0);            /* the guest re-animates the menu after its page too */
    menu_marker();
}

/* EXIT: a sub-page returns to the root page with the selection it had there, the root
 * page to the main menu. */
static void page_leave(void)
{
    int parent = pages[page].parent;
    if (parent < 0) custom_leave();
    else page_show(parent, page_sel[parent], 1);
}

static void page_toggle(int opt)
{
    switch (opt) {
    case OPT_FULLSCREEN: settings_set_fullscreen(!settings_fullscreen()); break;
    case OPT_MOTION:     settings_set_motion((settings_motion() + 1) % 3); break;
    case OPT_ASPECT:     settings_set_aspect(!settings_aspect()); break;
    case OPT_SCALE:      settings_set_scale(
                             settings_scale() % SETTINGS_SCALE_MAX + SETTINGS_SCALE_MIN);
                         break;
    case OPT_SHIELD:     settings_set_shield((settings_shield() + 1) % SETTINGS_SHIELD_LEVELS);
                         break;
    case OPT_MUSIC:      settings_set_music(settings_music() == SETTINGS_MUSIC_REMASTER
                                            ? SETTINGS_MUSIC_ORIGINAL : SETTINGS_MUSIC_REMASTER);
                         break;
    case OPT_SFX_VOLUME: settings_set_sfx_volume(
                             settings_sfx_volume() % SETTINGS_VOLUME_MAX + SETTINGS_VOLUME_MIN);
                         break;
    case OPT_MUSIC_VOLUME: settings_set_music_volume(
                             settings_music_volume() % SETTINGS_VOLUME_MAX + SETTINGS_VOLUME_MIN);
                         break;
    case OPT_RENEW_SHIELD: settings_set_renew_shield(!settings_renew_shield()); break;
    case OPT_LIVES: {
        int cur = settings_lives(), next = lives_cycle[0];
        for (int i = 0; i < LIVES_CYCLE; i++)
            if (lives_cycle[i] == cur) { next = lives_cycle[(i + 1) % LIVES_CYCLE]; break; }
        settings_set_lives(next);
        break;
    }
    }
}

static void menu_confirm(void)
{
    int sel;
    if (list_busy()) return;         /* the guest would swallow it too */
    sel = MEM8(DG_AT(DG_SEL));
    if (sel > MENU_ROWS - 1) sel = MENU_ROWS - 1;
    menu_sel = sel;
    if (sel == 1) custom_enter();
    else request_confirm(sel == 0 ? 0 : sel - 1);
}

/* The page's confirm: a caption opens its sub-page (the selection here is remembered
 * for EXIT), a setting row cycles its value, EXIT goes one level up. */
static void page_confirm(void)
{
    const struct page_def *def = &pages[page];
    const struct page_row *row;
    int sel;
    if (list_busy()) return;
    sel = MEM8(DG_AT(DG_SEL));
    if (sel > def->count - 1) sel = def->count - 1;
    activity();
    row = &def->rows[sel];
    if (row->kind == ROW_EXIT) {
        page_leave();
        return;
    }
    if (row->kind == ROW_SUBMENU) {
        page_sel[page] = sel;
        page_show(row->target, 0, 1);
        return;
    }
    if (row->kind == ROW_KEY) {
        /* wait for the next key; the row shows PRESS KEY until one arrives (the window
         * hands it to overlay_key_capture) or ESC cancels */
        capture_begin(sel);
        page_build(0);
        page_marker();
        return;
    }
    page_toggle(row->target);
    page_build(0);
    page_marker();
}

/* ----------------------------------------------------------- the interface --- */
/* The guest's own options page starts with "level"; the main menu starts with
 * "options", so this is what tells its list apart while it is being built. */
static int guest_page_recognised(void)
{
    return list_count() >= 4 && list_read(0, 1) == glyph_of('l') &&
           list_read(1, 1) == glyph_of('e') && list_read(2, 1) == glyph_of('v') &&
           list_read(3, 1) == glyph_of('e');
}

void overlay_tick(void)
{
    static int prev_mouse, prev_joy, armed, hover_row = -1;
    static int hover_x16 = -1, hover_y16 = -1;
        /* where the pointer last took the selection over, in 1/16 guest pixels: it has to
         * move away from there before it may do so again (HOVER_SLOP) */
        static int hover_lock_x16 = -1, hover_lock_y16 = -1;
    int cb = MEM16(DG_AT(DG_TICK_CB)) == 0x7ff8 && MEM8(DG_AT(DG_HOF)) == 0;
    int guest_page = cb && MEM8(DG_AT(DG_PAGE)) != 0;
    int ours = 0, settled = 0;
    if (cursor_log < 0) {
        const char *e = getenv("TUBULAR_CURSOR_LOG");
        cursor_log = e && *e && *e != '0';
    }

    if (!cb) {
        mode = MODE_OFF;
        pending_confirm = -1;
        capture_end();
        prev_mouse = prev_joy = 0;
        armed = 0;
        captured = 0;
        hover_row = -1;
        hover_x16 = hover_y16 = -1;
        pointer_track = 0;
        pointer_active = 0;
        screen_dirty = 1;
        guest_homed = 0;
        return;
    }
    /* the front end is 320 wide: leave the 16:9 playfield geometry behind before
     * the guest rebuilds a menu's row-offset table */
    if (!guest_page) vga_playfield_set(320);

    if (mode == MODE_OFF) {
        shown_menu++;
        /* a button that is already down - the click that skipped the intro - is not a
         * confirm: only a press that starts after the menu is up counts */
        prev_mouse = input_mouse_buttons() & 1;
        prev_joy = input_joy_buttons() & 1;
        armed = !(prev_mouse || prev_joy);
        mode = guest_page ? MODE_GUEST : MODE_MENU;
        hover_row = -1;
        screen_dirty = 1;
    }
    if (guest_page && mode != MODE_GUEST) {
        mode = MODE_GUEST;
        hover_row = -1;
        screen_dirty = 1;
        guest_homed = 0;
    } else if (!guest_page && mode == MODE_GUEST) {
        mode = MODE_MENU;
        hover_row = -1;
        screen_dirty = 1;
        guest_homed = 0;
    }

    if (mode == MODE_MENU) {
        if (!menu_is_ours() && menu_recognised()) menu_build(1, 1);
        if (menu_is_ours()) {
            MEMW8(DG_AT(DG_BOUND), MENU_ROWS - 1);
            menu_marker();
            menu_sel = MEM8(DG_AT(DG_SEL));
            if (menu_sel > MENU_ROWS - 1) {
                menu_sel = MENU_ROWS - 1;
                MEMW8(DG_AT(DG_SEL), (uint8_t)menu_sel);
            }
            ours = 1;
        }
    } else if (mode == MODE_CUSTOM) {
        int rows = pages[page].count;
        activity();                       /* no attract demo under the page */
        /* a key the window offered while a KEYBINDINGS row waited for one */
        if (capture_row >= 0) {
            int vk = atomic_exchange_explicit(&capture_vk, -1, memory_order_acquire);
            if (page != PAGE_KEYS || capture_row >= rows ||
                MEM8(DG_AT(DG_SEL)) != capture_row) {
                capture_end();            /* off the row: the press is dropped */
            } else if (vk >= 0) {
                if (vk != VK_ESCAPE_KEY)
                    settings_set_key(pages[page].rows[capture_row].target, vk);
                capture_end();
                page_build(0);
            }
        }
        if (!page_is_ours()) page_build(0);
        MEMW8(DG_AT(DG_BOUND), (uint8_t)(rows - 1));
        if (MEM8(DG_AT(DG_SEL)) > rows - 1) MEMW8(DG_AT(DG_SEL), (uint8_t)(rows - 1));
        page_marker();
        ours = 1;
    } else {
        /* the guest's own OPTIONS page: its list and marker table are untouched, the
         * cursor only uses the table the guest itself draws the marker from.  The
         * attract demo can take the page over (0x844e stays set while it shows another
         * screen), so the page only counts while its list is the options list. */
        ours = guest_page_recognised();
        if (ours && !guest_homed) {
            screen_dirty = 1;
            guest_homed = 1;
        }
        if (!ours) guest_homed = 0;
    }

    /* the cursor is up only once the text has landed: while it flies in the guest owns
     * the press (it is what skips the animation) and the rows are still moving */
    settled = ours && !list_busy();
    if (ours && screen_dirty) {
        pointer_home();
        screen_dirty = 0;
    }
    pointer_track = ours;
    pointer_active = settled;

    if (settled) {
        int x16, y16, r;
        pthread_mutex_lock(&pointer_lock);
        x16 = pointer_x16; y16 = pointer_y16;
        pthread_mutex_unlock(&pointer_lock);
        /* a moving pointer is activity: it resets the menu's idle timer exactly like
         * the mouse motion used to, so the attract demo does not start under the
         * cursor */
        if (x16 != hover_x16 || y16 != hover_y16) {
            hover_x16 = x16;
            hover_y16 = y16;
            activity();
        }
        r = pointer_row(x16 >> 4, y16 >> 4);
        if (r >= 0) {
            if (r != hover_row) {
                /* The pointer has to move before it takes the selection over, otherwise
                 * a nudge across a row edge - or a pointer the player left on a row while
                 * steering with the keyboard - would put the selection back where it
                 * happened to stand, and the confirm would take that row instead of the
                 * one the marker shows.  Two guest pixels are a deliberate move; a
                 * one-pixel jitter is not. */
                int far = abs(x16 - hover_lock_x16) > HOVER_SLOP ||
                          abs(y16 - hover_lock_y16) > HOVER_SLOP;
                hover_row = r;
                if (far && MEM8(DG_AT(DG_SEL)) != r) {
                    MEMW8(DG_AT(DG_SEL), (uint8_t)r);
                    pointer_hovers++;
                    hover_lock_x16 = x16;
                    hover_lock_y16 = y16;
                }
            }
        } else {
            hover_row = -1;
        }
    } else {
        hover_x16 = hover_y16 = -1;
    }

    /* the mouse and the gameport confirm like the original menu does, but only while the
     * port's list is up and standing still: while the text is flying in the guest needs
     * its input, and during the attract demo the guest owns everything.  A mouse click is
     * positional - it confirms the row under the cursor - while a gameport button still
     * confirms the selected row (a stick has no pointer). */
    {
        int mb = input_mouse_buttons() & 1, jb = input_joy_buttons() & 1;
        if (!mb && !jb) {
            armed = 1;
            captured = 0;
        }
        /* a confirm on a menu that is still appearing is nothing: the guest is not
         * reading keys yet ([0x844f] = 0 while the logo and the rows arrive) */
        if (settled && armed) {
            if (mb && !prev_mouse) {
                int x16, y16, r;
                pthread_mutex_lock(&pointer_lock);
                x16 = pointer_x16; y16 = pointer_y16;
                pthread_mutex_unlock(&pointer_lock);
                r = pointer_row(x16 >> 4, y16 >> 4);
                /* the press is the port's now, whatever happens next - the page a click
                 * opens starts its own animation, and the guest must not see the same
                 * press again as a confirm of row 0 */
                captured = 1;
                if (r >= 0) {
                    hover_row = r;
                    MEMW8(DG_AT(DG_SEL), (uint8_t)r);
                    pointer_clicks++;
                    if (mode == MODE_CUSTOM) page_confirm();
                    else if (mode == MODE_MENU) menu_confirm();
                    else request_confirm(r);
                }
            }
            if (jb && !prev_joy) {
                captured = 1;
                if (mode == MODE_CUSTOM) page_confirm();
                else if (mode == MODE_MENU) menu_confirm();
                else request_confirm(MEM8(DG_AT(DG_SEL)));
            }
        }
        prev_mouse = mb;
        prev_joy = jb;
    }
    if (pending_confirm >= 0 && machine_frames() >= pending_frame) {
        int idx = pending_confirm;
        pending_confirm = -1;
        deliver_confirm(idx);
    }
    if (cursor_log) {
        int x16 = 0, y16 = 0;
        int n = list_count();
        overlay_cursor_pos(&x16, &y16);
        printf("cursor: frame %d mode %d ours %d n %d busy %d settled %d flag %d mb %d prev %d armed %d "
               "pos %d,%d sel %d\n", machine_frames(), mode, ours, n, list_busy(), settled,
               MEM8(DG_AT(DG_FLAG)),
               input_mouse_buttons() & 1, prev_mouse, armed, x16 >> 4, y16 >> 4,
               MEM8(DG_AT(DG_SEL)));
    }
}

/* True only while the port's own list is on screen *and* standing still: then, and only
 * then, the confirm belongs to the port.  While the text is still flying in the guest
 * owns the key - that is how its own "press to skip" (the 600-step fast-forward at
 * 0x7bbd) advances the animation - and during the attract demo the guest owns everything. */
int overlay_owns_input(void)
{
    if (list_busy()) return 0;
    if (mode == MODE_CUSTOM) return 1;
    return mode == MODE_MENU && menu_is_ours();
}

/* Whether the guest may see the mouse/gameport buttons.  It may, except while the port is
 * handling the press that is down right now: a press taken by the port stays taken until
 * it is released, even if the port's own action (opening the page) starts an animation in
 * the meantime.  The guest's own OPTIONS page keeps its buttons until its text has landed
 * too, so a click there can still skip the flight. */
int overlay_owns_buttons(void)
{
    if (captured || overlay_owns_input()) return 1;
    return mode == MODE_GUEST && pointer_active;
}

/* int 33h fn 0Bh: while one of the menu screens is up the mouse no longer walks the
 * selection, so its motion stays hidden from the guest (it keeps steering the ship in a
 * game, where the mode is off). */
int overlay_hides_motion(void)
{
    return mode != MODE_OFF;
}

/* The guest's menu screens (the title picture and its pages) are up: the windowed
 * frontend shows the wide title background behind them in 16:9. */
int overlay_title_screen(void)
{
    return mode != MODE_OFF;
}

int overlay_key(uint8_t scancode)
{
    if (mode == MODE_OFF || emitting) return 0;
    int code = scancode & 0x7f;
    int brk = (scancode & 0x80) != 0;
    if (!overlay_owns_input()) return 0;   /* the guest may want it to skip its animation */
    if (code == 0x1c) {                          /* Enter */
        if (!brk) {
            if (mode == MODE_CUSTOM) page_confirm();
            else menu_confirm();
        }
        return 1;
    }
    if (mode == MODE_CUSTOM && code == 0x01) {   /* Escape goes one page up */
        if (!brk) page_leave();
        return 1;
    }
    if (mode == MODE_MENU && cheat_available()) {  /* F1..F11 levels, F12 battle */
        int level = cheat_key_level(code);
        if (level >= 0) {
            if (!brk) cheat_start(level);
            return 1;
        }
    }
    return 0;
}

void overlay_print(void)
{
    static const char *page_names[] = { "root", "difficulty", "display", "audio", "keybindings" };
    static const char *motion_names[] = { "original", "interpolated", "extrapolated" };
    static const char *shield_names[] = { "none", "small", "medium", "big", "invul" };
    int m, sh, px = 0, py = 0;
    char where[32];
    if (!shown_menu) return;
    m = settings_motion();
    sh = settings_shield();
    if (mode == MODE_CUSTOM)
        snprintf(where, sizeof where, "custom %s",
                 page_names[page < 0 || page >= PAGE_COUNT ? 0 : page]);
    else
        snprintf(where, sizeof where, "%s", mode == MODE_GUEST ? "options page" :
                                            mode == MODE_MENU ? "main" : "off");
    overlay_cursor_pos(&px, &py);
    printf("  menu: %s, selection=%d, display=%s, scale=%s, motion=%s, aspect=%s, shield=%s, music=%s, "
           "sfxvol=%d, musicvol=%d, lives=%s, ",
           where,
           mode == MODE_CUSTOM ? MEM8(DG_AT(DG_SEL)) : menu_sel,
           settings_fullscreen() ? "fullscreen" : "windowed",
           settings_scale_text(),
           motion_names[m < 0 || m > 2 ? 1 : m],
           settings_aspect() ? "16:9" : "4:3",
           shield_names[sh < 0 || sh >= SETTINGS_SHIELD_LEVELS ? 0 : sh],
           settings_music() == SETTINGS_MUSIC_REMASTER ? "remaster" : "original",
           settings_sfx_volume(), settings_music_volume(),
           settings_lives() == SETTINGS_LIVES_UNLIMITED ? "unlimited" : page_lives());
    if (pointer_active) printf("cursor=on at %d,%d ", px >> 4, py >> 4);
    else printf("cursor=off ");
    printf("(moves %lu, hovers %lu, clicks %lu) (menu shown %lu, custom %lu)\n",
           pointer_moves, pointer_hovers, pointer_clicks, shown_menu, shown_custom);
    {
        char k[SETTINGS_KEY_COUNT][16];
        for (int i = 0; i < SETTINGS_KEY_COUNT; i++)
            snprintf(k[i], sizeof k[i], "%s", settings_key_text(i));
        printf("  keys: left=%s right=%s up=%s down=%s fire=%s%s\n",
               k[SETTINGS_KEY_LEFT], k[SETTINGS_KEY_RIGHT], k[SETTINGS_KEY_UP],
               k[SETTINGS_KEY_DOWN], k[SETTINGS_KEY_FIRE],
               capture_row >= 0 ? " (waiting for a key)" : "");
    }
}
