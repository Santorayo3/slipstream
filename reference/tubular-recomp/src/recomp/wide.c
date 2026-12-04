/*
 * wide.c - the 16:9 playfield (docs/enhancements.md #5).
 *
 * The picture is one linear pixel strip: screen row y starts at S + W*y and the game
 * paints world-x straight into the strip.  Widening therefore means W = 432 in the
 * playfield renderers and in the runtime, while menus and cinematics keep 320.
 *
 * The raster is created at the end of the level-intro function 0x1528 (the layer setup
 * 0x1732), so the intro itself is still drawn and shown 4:3.  The playfield record
 * 0x536 is used exclusively: the original double buffer needs two 384-row strips,
 * which at 432 px/row no longer fit in the 64 KB the guest can address; one strip
 * does, and the runtime latches a complete frame at retrace anyway.
 */
#include "cpu16.h"
#include "settings.h"
#include "wide.h"

#define DG_LEVEL_PTR  0x1d8a   /* current playfield record */
#define DG_SHADOW_SEG 0x007f   /* segment of the 384-row playfield shadow buffer */
#define REC_A         0x0536
#define REC_B         0x0b4b

/* The playfield shadow is 384 rows of one byte per pixel: the game allocates exactly
 * the 4:3 size for it (0x1f40 paragraphs = 384 * 320) and places the level's sprite
 * banks right behind it (0x861d and up).  At 432 pixels per row the buffer needs
 * 0x2880 paragraphs, so it would swallow those banks - and the vertical tube copy
 * (0x1d24) then overwrites them, which is what makes the ship disappear in the final
 * battle (its arena scrolls down, the copy runs, and the ship's own sprite data at
 * 0x861d0 is zeroed).  The wide buffer therefore lives in the free RAM above the VGA
 * window instead; every user of the buffer goes through DGROUP:0x7f, so pointing that
 * word at the new segment moves the whole thing without touching the game's layout. */
#define WIDE_SHADOW_SEG 0xc000

#define DG_MAP_COLUMNS 0x0108
#define DG_MAP_ROWS    0x010a
#define DG_SPAWN_SEG   0x007b
#define DG_SPAWN_COLUMN 0x6b6a
#define SPAWN_TILE_W   8
#define ORIGINAL_SPAWN_LEAD (320 + SPAWN_TILE_W)
#define SPAWN_GAP_COLUMNS 4    /* preserve up to 32 px between occupied columns */

static int opening_spawn_column = -1;
static int spawn_lead = ORIGINAL_SPAWN_LEAD;
static int shadow_seg_saved;
static uint16_t shadow_seg_4_3;

/* Select the buffer the game's playfield shadow lives in.  The 4:3 value is whatever
 * the DOS allocator handed to the game at startup (0x66dd); it is remembered the
 * first time a level starts, so leaving the wide picture restores the original
 * layout and a 4:3 run stays bit-identical to the original bytes. */
static void wide_shadow_select(int wide)
{
    if (!shadow_seg_saved) {
        shadow_seg_4_3 = MEM16(DG_AT(DG_SHADOW_SEG));
        shadow_seg_saved = 1;
    }
    MEMW16(DG_AT(DG_SHADOW_SEG), wide ? WIDE_SHADOW_SEG : shadow_seg_4_3);
}

void wide_level_begin(void)
{
    /* Called from 0x1732, which is only reached at the end of a level start.  The
     * intro screen has already been drawn, so switching the row geometry here makes
     * the playfield wide and leaves the cinematic 4:3. */
    int wide = settings_aspect() && video_mode == 0x13 && (seq[4] & 0x08) == 0;
    vga_playfield_set(wide ? SETTINGS_PF_WIDE_W : 320);
    wide_shadow_select(wide);
    wide_single_buffer_fix();
    opening_spawn_column = -1;
    spawn_lead = ORIGINAL_SPAWN_LEAD;
}

/* A static 320x200 picture drawn by the very strip renderers the playfield uses.
 * Its source rows are 40 tiles wide, so in the wide geometry the renderers would
 * take 54 tiles per row - the picture ends up left of centre and the right-hand
 * columns show the next source row.  Such screens are 4:3, so the geometry goes
 * back to the original 320/80; the next level's 0x1732 calls wide_level_begin()
 * again. */
static void wide_drop_geometry(void)
{
    if (g_pf_w != 320) vga_playfield_set(320);
}

void wide_level_end(void)
{
    /* 0xf848 draws the GET READY / GAME OVER cards. */
    wide_drop_geometry();
}

void wide_world_begin(void)
{
    /* 0x8cac draws the WORLDS transition screen shown before the next world.  It runs
     * after the last level of a world, whose wide geometry is still selected, so it
     * has to drop back to 4:3 here too - otherwise the 320-pixel picture sits left of
     * centre and the right-hand columns show the next source row. */
    wide_drop_geometry();
}

static int spawn_column_occupied(uint32_t base, uint32_t columns,
                                 uint32_t rows, int column)
{
    if (column < 0 || (uint32_t)column >= columns)
        return 0;

    uint32_t address = base + (uint32_t)column;
    for (uint32_t row = 0; row < rows; row++, address += columns)
        if (MEM8(address))
            return 1;
    return 0;
}

/* Keep the opening entries on their original timing. Then recover the extra
 * look-ahead in pieces: wait for four clear columns after the last marker and
 * skip only empty columns beyond the current horizon. The next marker still
 * has to be reached by scrolling, so there is no burst of eligible enemies. */
int wide_spawn_lead(uint16_t camera_x)
{
    if (g_pf_w == 320 || g_pf_spawn != g_pf_w + SPAWN_TILE_W ||
        spawn_lead >= g_pf_spawn)
        return g_pf_spawn;

    uint32_t columns = MEM16(DG_AT(DG_MAP_COLUMNS));
    uint32_t rows = MEM16(DG_AT(DG_MAP_ROWS));
    uint16_t segment = MEM16(DG_AT(DG_SPAWN_SEG));
    if (!segment || !columns || !rows || rows * columns > 0x10000u)
        return g_pf_spawn;

    uint32_t base = (uint32_t)segment * 16u;
    int wide_column = (camera_x + g_pf_spawn) / SPAWN_TILE_W;
    int current_column = (camera_x + spawn_lead) / SPAWN_TILE_W;
    if (opening_spawn_column < 0) {
        opening_spawn_column = current_column;
        for (int column = wide_column; column > current_column; column--)
            if (spawn_column_occupied(base, columns, rows, column)) {
                opening_spawn_column = column;
                break;
            }
        if (opening_spawn_column == current_column) {
            spawn_lead = g_pf_spawn;
            return spawn_lead;
        }
    }

    if (current_column <= opening_spawn_column ||
        MEM16(DG_AT(DG_SPAWN_COLUMN)) <= current_column)
        return spawn_lead;

    for (int column = current_column - SPAWN_GAP_COLUMNS + 1;
         column <= current_column; column++)
        if (spawn_column_occupied(base, columns, rows, column))
            return spawn_lead;

    int column = current_column + 1;
    while (column <= wide_column &&
           !spawn_column_occupied(base, columns, rows, column))
        column++;
    spawn_lead += (column - current_column - 1) * SPAWN_TILE_W;
    return spawn_lead;
}

int wide_skip_page_init(uint16_t record)
{
    return g_pf_w != 320 && record == REC_B;
}

void wide_single_buffer_fix(void)
{
    if (g_pf_w != 320) MEMW16(DG_AT(DG_LEVEL_PTR), REC_A);
}

/* ------------------------------------------- is a level on screen? ---
 * The level paints its status panel through 0x13a5 once per frame (0x12a1 calls it at
 * the top of the loop body), and nothing else does: the menus, the intro and the GET
 * READY / GAME OVER card draw their own pictures.  The windowed frontend therefore
 * only puts the shield bars next to the panel while the level's own painter has run
 * during the last few frames - leaving the level clears them even if the picture
 * geometry has not followed yet (docs/enhancements.md #8). */
static int hud_paint_frame = -1000;
#define LEVEL_LIVE_FRAMES 4

void wide_hud_paint(void)
{
    hud_paint_frame = machine_frames();
}

int wide_level_live(void)
{
    int age = machine_frames() - hud_paint_frame;
    return age >= 0 && age < LEVEL_LIVE_FRAMES;
}
