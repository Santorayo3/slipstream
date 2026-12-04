/*
 * frontend_win.c - windowed frontend for the recompiled game.
 *
 * The recompiled program runs on a worker thread; a second worker presents frames: the
 * guest signals `vga_frame_notify` whenever it latches a new frame at vertical retrace,
 * and the presenter composes the picture into a memory DC and puts it on screen with a
 * single StretchBlt, then waits for the compositor (DwmFlush).  That keeps the picture
 * tear-free and paced to the game instead of to a low-priority WM_TIMER.  The window
 * thread itself only forwards key presses, mouse motion and joystick positions, so the
 * message loop never blocks on the guest.  Sound goes through the waveOut ring in
 * sound.c, and the guest clock follows the host clock so the game runs at its original
 * speed.
 *
 *   tubular [--install DIR] [--saves DIR] [--music DIR] [--scale N] [--mute] [--log FILE]
 *           [--no-mouse] [--no-joy] [--no-grab] [--frames N] [--watchdog] [--no-logo]
 *           [--press FRAME:SCAN[:HOLD]] [--fast-until FRAME]
 *           [--smooth original|interpolated|extrapolated]
 *
 * --scale overrides [Video] Scale (1x..5x, the CUSTOM OPTIONS page's window size) for
 * one run; without it the window opens at the saved scale.
 *
 * The window runs both programs of the release, the way TUBWORLD.BAT did: PART1 (the
 * "Creative Game Design" logo screen) boots first, plays its two logos and exits by
 * itself after ~9 s, then the machine reboots into PART2, the game.  --no-logo starts
 * with the game, --logo-image/--logo-layout name another translation of PART1.  Frame
 * numbers (--press, --frames, --fast-until) count from the boot of the game.
 *
 * --press schedules a key the way the headless frontend does, and --fast-until runs
 * the guest unpaced up to that frame, so `--press 14800:1c --fast-until 25500` lands
 * in a level within seconds instead of after the four-minute attract loop.
 *
 * --smooth (or `[Video] Motion` in settings.ini, or the CUSTOM OPTIONS page) selects
 * how the scrolling playfield follows the monitor: "original" presents whole latched
 * pictures, "interpolated" slides the playfield by the fraction of a guest pixel the
 * camera has moved between the two surrounding pictures (one guest tick of latency),
 * "extrapolated" predicts the camera to the refresh itself.  The machine is not
 * touched in any of them - see the camera interpolation block below and
 * docs/enhancements.md.
 *
 * The mouse is a relative device in the game (int 33h fn 0Bh, the driver cursor is
 * hidden and no guest code reads the cursor position), so the window grabs it for as
 * long as it has the focus, keeps it invisible and forwards the raw device motion
 * (WM_INPUT) - the game integrates that into a steering rate, so the motion has to be
 * exact.  In a game that is what makes the ship follow the mouse without stopping at
 * the window edge.  The menus are the exception: there the port replaces the original
 * "motion walks the selection" with a real cursor (docs/enhancements.md #6), which is
 * drawn here from assets\custom\mouse_cursor.png over the finished picture while the
 * guest's own input no longer sees the motion.  Ctrl+F10 releases the grab and grabs it
 * again; --no-grab starts released, where the pointer is mapped over the picture like a
 * normal window.
 *
 * The window also draws the shield bars of the two players from
 * assets\custom\shield_bar.png (docs/enhancements.md #8): beside the status panel in the
 * 16:9 picture, in the viewport's own top corners in the 4:3 one, the same way the menu
 * cursor is composited into the frame.
 */
#include "cpu16.h"
#include "settings.h"
#include "overlay.h"
#include "shield.h"
#include "wide.h"
#include "music.h"
#include "pack.h"
#include "winres.h"
#include <windows.h>
#include <ole2.h>
#include <mmsystem.h>
#include <dwmapi.h>
#include <gdiplus.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <math.h>

#define APP_CLASS "TubularWorldsRecomp"
#define APP_TITLE "Tubular Worlds Custom"
#define GAME_W 320                       /* mode X, the game's own resolution */
#define GAME_H 200
/* A VGA picture was shown on a 4:3 raster: mode 13h/X is 640x400 active dots (320
 * pixels of two dots by 200 lines of two scanlines), so its pixels are 5/6 as wide
 * as they are tall - not square - and 640x480 is 4:3 already.  The picture is
 * therefore always fitted to 4:3, exactly the shape the CRT gave it: 320x200 is
 * stretched by 1.2 vertically, a 640x480 mode-12h screen (PART1's logos, the attract
 * intro) needs no correction and comes out with square pixels.
 *
 * 16:9 is the extended scrolling playfield of a level (432x200) and nothing else; a
 * 320x200 menu or cinematic and a 640x480 screen stay 4:3 and are pillarboxed in the
 * wider window. */
#define GAME_ASPECT (4.0 / 3.0)
#define GAME_ASPECT_169 (16.0 / 9.0)
#define GAME_DISP_H ((GAME_H * 6) / 5)   /* GAME_W wide at 4:3: 200 lines x 1.2 */
/* one unit of [Video] Scale is this 4:3 picture in screen pixels (settings.h) */
_Static_assert(GAME_W == SETTINGS_SCALE_UNIT_W && GAME_DISP_H == SETTINGS_SCALE_UNIT_H,
               "the window scale unit and the game's picture geometry disagree");

/* Is this guest picture the wide playfield?  Only a mode X picture wider than the
 * game's own 320 pixels qualifies; the mode 12h screens are wider too (640), but they
 * are 480 lines tall and were 4:3 on the CRT. */
static int wide_picture(int gw, int gh) { return gw > GAME_W && gh <= GAME_H; }

static HWND      hwnd;
/* the game's icon, embedded by src\recomp\tubular.rc (assets\custom\app_icon.png through
 * tools\recomp\make-icon.py): the window's title bar and Alt-Tab entry use the small one,
 * the taskbar and the class's large icon the big one, and the .exe carries the same */
static HICON     app_icon, app_icon_small;
static int       scale = SETTINGS_SCALE_DEFAULT;   /* live window scale (screen pixels per 4:3 unit) */
static int       scale_cli;         /* --scale N: overrides [Video] Scale for this run */
static int       scale_posted;      /* a scale change is on its way to the window thread */
static HANDLE    guest_thread;
static char      image_path[512], layout_path[512], install_path[512], log_path[512], save_path[512];
static char      music_path[512];
/* TUBWORLD.BAT ran PART1 (the logo screen) before the game; the window does the same
 * unless --no-logo asks it not to */
static char      logo_image_path[512], logo_layout_path[512];
static int       run_logo = 1;
static int       mute;

/* ------------------------------------------------------------- data files ---
 * A distribution is the executable plus, beside it, gamedata.bin (the original data
 * tree and the recompiled program images) and musicdata.bin (the remastered
 * soundtrack).  Both are optional: without them the game reads the development
 * directories exactly as before, and without the music file the OPL2 music plays.
 * When the data file is there every path is taken relative to the executable, so the
 * build runs from any working directory. */
static int       pack_mode;             /* the data file next to the exe is in use */
static char      exe_dir[512];
static char      data_pack_path[600], music_pack_path[600];

static void split_exe_dir(const char *path, char *dir, size_t n)
{
    snprintf(dir, n, "%s", path ? path : "");
    char *slash = NULL;
    for (char *p = dir; *p; p++)
        if (*p == '\\' || *p == '/') slash = p;
    if (slash) slash[1] = 0;             /* keep the separator */
    else dir[0] = 0;                     /* no directory in argv[0]: the cwd */
}

static const char *base_name(const char *path)
{
    const char *base = path ? path : "";
    for (const char *p = base; *p; p++)
        if (*p == '\\' || *p == '/') base = p + 1;
    return base;
}

/* Boots an image (and its layout) from the data file when it carries them, else off
 * the file system.  Returns 0 on success. */
static int boot_program(const char *path, const char *layout, uint16_t segment, int reboot)
{
    size_t image_size = 0, layout_size = 0;
    const void *image = pack_find("image", base_name(path), &image_size);
    const void *text = pack_find("image", base_name(layout), &layout_size);
    if (image && text) {
        char *copy = malloc(layout_size + 1);
        if (copy) {
            memcpy(copy, text, layout_size);
            copy[layout_size] = 0;
            printf("frontend: %s from the data file\n", base_name(path));
            int rc = reboot ? machine_reboot_image(image, image_size, copy, segment)
                            : machine_boot_image(image, image_size, copy, segment);
            free(copy);
            return rc;
        }
    }
    return reboot ? machine_reboot(path, layout, segment)
                  : machine_boot(path, layout, segment);
}

/* The picture is composed in a memory DC (one 32-bpp DIB section) and presented with a
 * single StretchBlt, so a frame reaches the screen in one go.  The guest signals the
 * event whenever it latches a new frame at retrace; the presenter walks the
 * compositor's own refresh grid (see render_main) so that every refresh shows the
 * freshest game state that exists at its deadline. */
#define DIB_W 640                        /* largest mode we render (mode 12h) */
#define DIB_H 480
static CRITICAL_SECTION frame_lock;      /* guards the DIB and the blit geometry */
static HDC      memdc;
static HBITMAP  dib;
static void    *dib_bits;
static HANDLE   frame_event;
static HANDLE   render_thread;
static volatile int render_run;
static unsigned long blit_count, blit_new_frames;
static unsigned long last_latched_seen;
static double perf_freq;
static LONGLONG last_blit_qpc, blit_gap_sum, blit_gap_max;
static unsigned long blit_gaps;
/* the refresh grid the presenter follows, and what the refresh statistics say */
static LONGLONG present_period;          /* QPC units of one compositor refresh, 0 = unknown */
static LONGLONG latch_qpc;               /* when the guest latched the picture being shown */
static unsigned long present_skipped;    /* refreshes without a new picture (refresh > 70 Hz) */
static unsigned long present_late;       /* composes that did not finish before the refresh */
static unsigned long present_missed;     /* refreshes the presenter never filled at all */
static LONGLONG present_age_sum, present_age_max, present_work_max, present_work_sum;
static unsigned long present_ages;
static int present_log;                  /* TUBULAR_PRESENT_LOG: one line per compose */
static int present_legacy;               /* TUBULAR_PRESENT=legacy: present on the latch */

/* ------------------------------------------------- camera interpolation ---
 * The guest latches 70.09 pictures a second and the compositor refreshes at its own
 * rate, so the playfield camera advances by a non-integer number of guest pixels
 * between two refreshes: at 60 Hz every sixth refresh shows a two-pixel step where the
 * eye expects one.  The capture of a latched frame carries the camera it was latched
 * with (the CRTC start address plus the panning register, vga_capture_frame), so a
 * refresh can show the newest guest picture *slid* by the fraction of a guest pixel the
 * camera has moved since - at physical screen pixel granularity, which at 7x scaling is
 * a step of 1/7 of a guest pixel.  Nothing of the game changes: this is a translation
 * of the finished picture.
 *
 * The playfield is the whole scrolled area above the line compare split; the status
 * panel below it is copied from the capture untouched and never moved.
 *
 *   Smooth=Original      the picture is shown as latched (what this frontend did)
 *   Smooth=Interpolated  the camera is read one guest tick in the past and taken
 *                        between the two surrounding latched pictures: exact, one
 *                        guest tick of added latency
 *   Smooth=Extrapolated  the camera is predicted forward from the last two pictures to
 *                        the refresh itself: no added latency, at the cost of the
 *                        prediction being wrong when the camera stops or turns
 *
 * A camera sample is the pair (cam_x, cam_y) of one capture.  cam_y counts 320-pixel
 * rows, and the game moves both by its own scroll step: 1 pixel sideways, one row
 * vertically, and it wraps x at the screen width and y at the level's height (the
 * playfield is a torus in both directions - the rows just outside the window hold the
 * level, which is what makes the guard band work).  The level is double buffered, so
 * consecutive pictures sit in two buffers 384 rows apart; 384 is a multiple of the
 * level's height, so a per-sample row delta taken modulo the height sees neither the
 * buffer swap nor the wrap, only the camera's own motion. */
#define CAM_GUARD  4                     /* guard pixels captured around the playfield */
#define CAM_SLOTS  12                    /* captures kept for interpolation */
#define CAM_FIT    5                     /* samples the camera motion is fitted through */
#define CAM_MAX_STEP 6                   /* largest camera motion (guest px / rows) smoothed */
enum { SMOOTH_ORIGINAL, SMOOTH_INTERPOLATED, SMOOTH_EXTRAPOLATED };

struct cam_frame {
    unsigned long serial;                /* vga_latch_count of the capture */
    LONGLONG      qpc;                   /* wall clock when the guest latched it */
    LONGLONG      vqpc;                  /* guest clock then, on the wall clock's scale */
    int           ok;                    /* usable: sampled and continuous with the previous */
    int           cont;                  /* continuous with the picture latched before it */
    int           have_px;               /* the pixels below were captured (smooth modes) */
    int           w, h, split;           /* the guest picture it was captured from */
    int           cap_w, cap_h;          /* size of the capture (playfield+guard, then panel) */
    double        cam_x, cam_y;          /* continuous level position of the picture's (0,0) */
    uint8_t       px[VGA_CAP_MAX_W * VGA_CAP_MAX_H * 4];
};
static struct cam_frame cam_ring[CAM_SLOTS];
static CRITICAL_SECTION cam_lock;
static int       cam_head;               /* ring slot the guest writes next */
static int       cam_count;              /* samples published so far */
static int       smooth_mode = SMOOTH_INTERPOLATED;
static int       cam_have_prev;          /* the previous sample is a usable predecessor */
static unsigned long cam_prev_serial;
static double    cam_prev_x, cam_prev_y; /* unwrapped camera of the previous sample */
static long      cam_prev_rawy;          /* its raw row, for the buffer swap */
static long      cam_swap_off;           /* rows between the two playfield buffers */
static long      cam_swap_seen[16];      /* the recent measurements it is taken from */
static int       cam_swap_count, cam_swap_next;
static int       cam_swap_split;         /* the level layout the distance belongs to */
static int       cam_prev_split, cam_prev_ok;
static LONGLONG  cam_delay;              /* interpolation delay (one guest tick) */
/* The guest clock and the wall clock run at the same rate, but the pacing that keeps
 * them together corrects in milliseconds, so the wall time a picture was latched at
 * jitters by a few milliseconds while the guest produced it evenly.  The camera is
 * therefore interpolated on the *guest* clock, and the offset between the two is
 * smoothed here: a jittery offset would be visible as a jittery camera, a smoothly
 * drifting one is only a little latency nobody can see. */
static LONGLONG  cam_off;                /* wall minus guest, QPC units */
static int       cam_off_valid;
static int       cam_last_events;        /* corners the last fit used (diagnostics) */
static double    cam_pred_px, cam_pred_py, cam_pred_vx, cam_pred_vy; /* last prediction */
static LONGLONG  cam_pred_t;
/* statistics for the exit report */
static LONGLONG  cam_capture_sum, cam_capture_max;
static unsigned long cam_capture_n, cam_resets, cam_clamped, cam_presents;
static double    cam_pred_err_sum, cam_pred_err_max;
static unsigned long cam_pred_err_n;
static LONGLONG  present_first_qpc, present_last_qpc;
static unsigned long presented_serial, presented_serial_prev;
static unsigned long latch_base;         /* vga_latch_count when presenting started */
static LONGLONG  latch_first_qpc, latch_last_qpc;

static LONGLONG qpc_now(void);
static LONGLONG qpc_units(double micros);
static double   qpc_micros(LONGLONG units);
static void     cam_note_step(int continuous, double pos_x, double pos_y, int idle);
static void     cam_fit(struct cam_frame **f, int n, LONGLONG at, double *out_x, double *out_y);
static void     mouse_pointer_move(double dx, double dy);
static LONGLONG measure_shown;           /* the refresh the present path is filling */
static int      present_timed;           /* this compose is one for a refresh */
static LONGLONG last_shown;              /* the refresh the last compose filled */

/* ------------------------------------------------------------- keyboard --- */
/* The guest reads its keys through port 0x60 in its own int 9 handler, so the
 * window's scancodes go straight into the runtime's input queue. */
static const struct { int vk; uint8_t scan; } keymap[] = {
    { VK_ESCAPE, 0x01 }, { '1', 0x02 }, { '2', 0x03 }, { '3', 0x04 }, { '4', 0x05 },
    { '5', 0x06 }, { '6', 0x07 }, { '7', 0x08 }, { '8', 0x09 }, { '9', 0x0a },
    { '0', 0x0b }, { VK_OEM_MINUS, 0x0c }, { VK_OEM_PLUS, 0x0d }, { VK_BACK, 0x0e },
    { VK_TAB, 0x0f }, { 'Q', 0x10 }, { 'W', 0x11 }, { 'E', 0x12 }, { 'R', 0x13 },
    { 'T', 0x14 }, { 'Y', 0x15 }, { 'U', 0x16 }, { 'I', 0x17 }, { 'O', 0x18 },
    { 'P', 0x19 }, { VK_RETURN, 0x1c }, { VK_CONTROL, 0x1d }, { 'A', 0x1e },
    { 'S', 0x1f }, { 'D', 0x20 }, { 'F', 0x21 }, { 'G', 0x22 }, { 'H', 0x23 },
    { 'J', 0x24 }, { 'K', 0x25 }, { 'L', 0x26 }, { VK_SHIFT, 0x2a }, { 'Z', 0x2c },
    { 'X', 0x2d }, { 'C', 0x2e }, { 'V', 0x2f }, { 'B', 0x30 }, { 'N', 0x31 },
    { 'M', 0x32 }, { VK_OEM_COMMA, 0x33 }, { VK_OEM_PERIOD, 0x34 }, { VK_OEM_2, 0x35 },
    { VK_SPACE, 0x39 }, { VK_CAPITAL, 0x3a }, { VK_F1, 0x3b }, { VK_F2, 0x3c },
    { VK_F3, 0x3d }, { VK_F4, 0x3e }, { VK_F5, 0x3f }, { VK_F6, 0x40 },
    { VK_F7, 0x41 }, { VK_F8, 0x42 }, { VK_F9, 0x43 }, { VK_F10, 0x44 },
    { VK_F11, 0x57 }, { VK_F12, 0x58 },
    { VK_UP, 0x48 }, { VK_LEFT, 0x4b }, { VK_RIGHT, 0x4d }, { VK_DOWN, 0x50 },
    { VK_HOME, 0x47 }, { VK_END, 0x4f }, { VK_PRIOR, 0x49 }, { VK_NEXT, 0x51 },
    { VK_INSERT, 0x52 }, { VK_DELETE, 0x53 },
    /* Alt arrives as WM_SYSKEYDOWN/WM_SYSKEYUP with the generic VK_MENU, never
     * with VK_LMENU/VK_RMENU (those are only for GetKeyState), so the game's
     * fire key has to be mapped from VK_MENU. */
    { VK_MENU, 0x38 }, { VK_LMENU, 0x38 }, { VK_RMENU, 0x38 },
};

static int scancode_of(WPARAM vk)
{
    for (size_t i = 0; i < sizeof keymap / sizeof keymap[0]; i++)
        if (keymap[i].vk == (int)vk) return keymap[i].scan;
    return -1;
}

/* The guest's fire button is Alt (scancode 0x38), and the keyboard key the CUSTOM
 * OPTIONS page's KEYBINDINGS page binds to FIRE fires with it - left Ctrl until the
 * player picks another one (docs/enhancements.md #17).  Both are combined, so releasing
 * one does not clear the other. */
static int alt_held, fire_key_held, fire_sent;

static void fire_update(void)
{
    int want = alt_held || fire_key_held;
    if (want == fire_sent) return;
    input_inject(want ? 0x38 : (0x38 | 0x80));
    fire_sent = want;
}

/* ---------------------------------------------------------- key bindings --- */
/* The five keyboard actions the KEYBINDINGS page binds.  A bound key is turned into the
 * guest's own scancode for its action and swallowed, so the guest sees exactly what the
 * original key sent; and the key an action left behind is swallowed as well, because a
 * binding replaces the key instead of adding to it.  Only the keyboard is bound - the
 * gameport and the mouse keep the game's own handling. */
static const uint8_t action_scan[SETTINGS_KEY_FIRE] = { 0x4b, 0x4d, 0x48, 0x50 };

/* The action this key message belongs to, or -1.  Ctrl/Alt/Shift arrive as the generic
 * VK_CONTROL/VK_MENU/VK_SHIFT; the scancode (lParam bits 16-23) and the extended bit
 * (bit 24) tell the two halves apart, so a binding to "lctrl" only matches the left one. */
static int action_of_key(WPARAM wp, LPARAM lp)
{
    unsigned long long bits = (unsigned long long)lp;
    unsigned sc = (unsigned)(bits >> 16) & 0xff;
    int ext = (int)((bits >> 24) & 1);
    for (int a = 0; a < SETTINGS_KEY_COUNT; a++) {
        int vk = settings_key(a), hit;
        switch (vk) {
        case VK_LCONTROL: hit = wp == VK_CONTROL && sc == 0x1d && !ext; break;
        case VK_RCONTROL: hit = wp == VK_CONTROL && sc == 0x1d && ext; break;
        case VK_LSHIFT:   hit = wp == VK_SHIFT && sc == 0x2a; break;
        case VK_RSHIFT:   hit = wp == VK_SHIFT && sc == 0x36; break;
        case VK_LMENU:    hit = wp == VK_MENU && sc == 0x38 && !ext; break;
        case VK_RMENU:    hit = wp == VK_MENU && sc == 0x38 && ext; break;
        default:          hit = (int)wp == vk; break;
        }
        if (hit) return a;
    }
    return -1;
}

/* The window's key down reports VK_CONTROL/VK_MENU/VK_SHIFT for both halves, but a
 * binding can name one of them (docs/enhancements.md #17), so a captured key is the half
 * that was pressed: the scancode (lParam bits 16-23) and the extended bit (bit 24) say
 * which one it is - the same fields action_of_key() compares against. */
static unsigned captured_half(WPARAM wp, LPARAM lp)
{
    unsigned long long bits = (unsigned long long)lp;
    unsigned sc = (unsigned)(bits >> 16) & 0xff;
    int ext = (int)((bits >> 24) & 1);
    switch ((int)wp) {
    case VK_CONTROL: return (sc == 0x1d && ext) ? VK_RCONTROL : VK_LCONTROL;
    case VK_MENU:    return ext ? VK_RMENU : VK_LMENU;
    case VK_SHIFT:   return sc == 0x36 ? VK_RSHIFT : VK_LSHIFT;
    }
    return (unsigned)wp;
}

/* A cursor scancode is the bindings' business: a physical key that sends one without
 * being the key its action is bound to (the cursors after a rebind) is swallowed. */
static int bound_cursor_scancode(int sc)
{
    for (int a = 0; a < SETTINGS_KEY_FIRE; a++)
        if (action_scan[a] == sc) return 1;
    return 0;
}

/* ---------------------------------------------------------------- mouse --- */
/* The guest plays with the int 33h relative motion: `int33` hides the driver
 * cursor at startup and FUN_0000_0fe6 turns fn 0Bh (motion) into the same
 * up/down/left/right bits the keys and the stick produce, so the menus follow
 * the mouse and, in the default configuration (player 1 = [DGROUP:0x86f9] = 1),
 * so does the ship.  No guest code reads the cursor position, so the window
 * behaves like a DOS box with a captured mouse: while it has the focus the
 * pointer is grabbed, clipped to the picture and left invisible.
 *
 * The motion is the raw device report (WM_INPUT), not the difference of two
 * cursor positions.  FUN_0000_60ba integrates it into a steering rate on a ring
 * of 512 units: 0x6169-0x6182 flips the sign of a step of 256 or more, so one
 * bogus step does not just drift the ship, it throws it across the picture in
 * the opposite direction.  Raw input is the only source without such a step:
 * it is the device movement itself, so Windows neither scales it with the
 * pointer acceleration nor clamps it at a screen edge, and it needs no warping
 * of the pointer - after a SetCursorPos the messages that were already queued
 * still carry the old position, and the difference between the two is exactly
 * that bogus step.  Ctrl+F10 drops the grab (and takes it back), --no-grab
 * starts without it; released, the pointer is mapped over the letterboxed
 * picture with WM_MOUSEMOVE deltas as before. */
static int mouse_buttons;
static int mouse_grab_on = 1;           /* Ctrl+F10 flips this */
static int mouse_grabbed;
static int mouse_raw_on;                /* WM_INPUT is registered */
static int mouse_abs_last;              /* the device reports positions, not steps */
static LONG mouse_abs_x, mouse_abs_y;
static POINT mouse_saved;               /* screen point given back on release */
static int swallow_f10;                 /* key-up that belongs to a Ctrl+F10 toggle */
static int swallow_f12;                 /* key-up that belongs to a Ctrl+F12 capture */
static WPARAM capture_wp;               /* the key a KEYBINDINGS row took, 0 = none */
static unsigned capture_sc;             /* its scancode, so the key-up is matched */
static unsigned long mouse_reports;     /* stream statistics for the exit report */
static int mouse_step_x, mouse_step_y;           /* largest step seen */
static int last_gx = -1, last_gy = -1;
static double cursor_acc_x, cursor_acc_y;   /* 1/16 guest px the raw motion has not spent */
static RECT blit_rect;                  /* client rectangle of the last frame */
static int blit_gw, blit_gh;
/* the part of that rectangle that is the guest's own picture: for the wide title
 * screen the client shows a 432x200 composition with the guest's 320x200 menu in the
 * middle, and the pointer has to be mapped into that menu, not into the margins */
static RECT pic_rect;
static int pic_gw, pic_gh;
static int last_dw, last_dh;        /* the picture size of the last blit */

/* PART1 (the logo screen) leaves a logo as soon as a key arrives in its int 9 buffer
 * (FUN_0000_0554 appends it, FUN_0000_06af consumes it).  It has no gameport or mouse
 * support of its own, so while it runs the left mouse button is injected as Escape too -
 * the same make/break pair the pad's buttons send. */
#define JOY_ESC_MAKE  0x01
#define JOY_ESC_BREAK (0x01 | 0x80)
static volatile int joy_logo;            /* PART1 (the logos) is running */
static volatile int logo_mouse_sent;     /* the left button sent Escape make */

static void mouse_set_buttons(int buttons)
{
    if (buttons == mouse_buttons) return;
    int left_down = (buttons & 1) && !(mouse_buttons & 1);
    int left_up = !(buttons & 1) && (mouse_buttons & 1);
    mouse_buttons = buttons;
    mouse_post(0, 0, mouse_buttons);
    if (!joy_logo) return;
    if (left_down) {
        logo_mouse_sent = 1;
        input_inject(JOY_ESC_MAKE);
        printf("logo: left mouse button -> Escape\n");
    } else if (left_up && logo_mouse_sent) {
        logo_mouse_sent = 0;
        input_inject(JOY_ESC_BREAK);
    }
}

/* The logo screen is over: a make it still owes a break (the button was held while
 * PART1 exited) must not stay down in the game that boots next. */
static void logo_mouse_end(void)
{
    if (!logo_mouse_sent) return;
    logo_mouse_sent = 0;
    input_inject(JOY_ESC_BREAK);
}

/* released: the pointer is somewhere in the letterboxed blit, so map it to guest
 * pixels and forward only the delta (a button drag keeps working outside) */
static void mouse_move_to(int cx, int cy)
{
    int cw = pic_rect.right - pic_rect.left, chh = pic_rect.bottom - pic_rect.top;
    if (cw <= 0 || chh <= 0 || pic_gw <= 0) return;
    int gx = (cx - pic_rect.left) * pic_gw / cw;
    int gy = (cy - pic_rect.top) * pic_gh / chh;
    if (last_gx >= 0) {
        /* the released pointer's position is the port's menu cursor position, so a
         * click lands where the system arrow is */
        mouse_post(gx - last_gx, gy - last_gy, mouse_buttons);
    }
    overlay_pointer_set(gx * 16, gy * 16);
    last_gx = gx;
    last_gy = gy;
}

/* The invisible pointer stays inside the picture: neither the edges of the screen
 * (which clamp a cursor but not the device) nor the desktop's hot corners may
 * react while the game is steering. */
static void mouse_clip(int on)
{
    RECT cr;
    POINT tl, br;
    if (!on) { ClipCursor(NULL); return; }
    if (!hwnd || !GetClientRect(hwnd, &cr)) return;
    tl.x = cr.left; tl.y = cr.top;
    br.x = cr.right; br.y = cr.bottom;
    ClientToScreen(hwnd, &tl);
    ClientToScreen(hwnd, &br);
    cr.left = tl.x; cr.top = tl.y; cr.right = br.x; cr.bottom = br.y;
    ClipCursor(&cr);
}

/* Register only while the window is grabbed, so a background window never takes
 * the mouse away from the program the user is working in.  RIDEV_INPUTSINK asks
 * for the reports even when another window owns the foreground window: Windows
 * routes raw input to the foreground window, and a fullscreen program in the
 * background can keep that status while our window already has the focus.  The
 * reports are dropped unless the grab is on, so nothing else is affected. */
static int mouse_raw_register(int on)
{
    RAWINPUTDEVICE rid;
    rid.usUsagePage = 0x01;             /* generic desktop */
    rid.usUsage = 0x02;                 /* mouse */
    rid.dwFlags = on ? RIDEV_INPUTSINK : RIDEV_REMOVE;
    rid.hwndTarget = on ? hwnd : NULL;  /* a removal wants no target */
    return RegisterRawInputDevices(&rid, 1, sizeof rid) ? 1 : 0;
}

/* WM_SETFOCUS is also sent while the window is still being created (the global
 * hwnd is not set yet and there is no client area), so a grab before the window
 * is on screen is dropped; WinMain grabs again once it is shown. */
static void mouse_grab(int on)
{
    RECT cr;
    if (on == mouse_grabbed) return;
    if (on) {
        if (!hwnd || !GetClientRect(hwnd, &cr) || cr.right <= cr.left || cr.bottom <= cr.top) return;
        if (!mouse_raw_register(1)) {
            /* without raw input the steering could only guess, so leave the pointer
               free and steer with the released mapping instead */
            printf("mouse: raw input is not available, the pointer stays free\n");
            mouse_grab_on = 0;
            return;
        }
        mouse_raw_on = 1;
        mouse_abs_last = 0;
        GetCursorPos(&mouse_saved);
        SetCapture(hwnd);
        SetCursor(NULL);
        mouse_clip(1);
        mouse_grabbed = 1;
    } else {
        mouse_grabbed = 0;
        mouse_abs_last = 0;
        mouse_set_buttons(0);           /* a held button must not stay down */
        mouse_clip(0);
        if (mouse_raw_on) { mouse_raw_register(0); mouse_raw_on = 0; }
        if (GetCapture() == hwnd) ReleaseCapture();
        SetCursorPos(mouse_saved.x, mouse_saved.y);
        SetCursor(LoadCursor(NULL, IDC_ARROW));
    }
    last_gx = last_gy = -1;
    cursor_acc_x = cursor_acc_y = 0.0;
    printf("mouse: %s (focus=%d capture=%d)\n", on ? "grabbed" : "released",
           GetFocus() == hwnd, GetCapture() == hwnd);
}

/* WM_INPUT: one report per device packet, already in device counts.  A remote
 * desktop or a tablet device reports absolute positions instead, so those are
 * turned into steps here. */
static void mouse_raw_input(HRAWINPUT hri)
{
    RAWINPUT ri;
    UINT size = sizeof ri;
    if (!mouse_grabbed || !mouse_raw_on) return;
    UINT got = GetRawInputData(hri, RID_INPUT, &ri, &size, sizeof(RAWINPUTHEADER));
    if (got != size || ri.header.dwType != RIM_TYPEMOUSE) return;
    LONG dx = ri.data.mouse.lLastX, dy = ri.data.mouse.lLastY;
    if (ri.data.mouse.usFlags & MOUSE_MOVE_ABSOLUTE) {
        if (mouse_abs_last) { dx -= mouse_abs_x; dy -= mouse_abs_y; }
        else { dx = dy = 0; }
        mouse_abs_last = 1;
        mouse_abs_x = ri.data.mouse.lLastX;
        mouse_abs_y = ri.data.mouse.lLastY;
    }
    int buttons = mouse_buttons;
    USHORT bf = ri.data.mouse.usButtonFlags;
    if (bf & RI_MOUSE_LEFT_BUTTON_DOWN) buttons |= 1;
    if (bf & RI_MOUSE_LEFT_BUTTON_UP) buttons &= ~1;
    if (bf & RI_MOUSE_RIGHT_BUTTON_DOWN) buttons |= 2;
    if (bf & RI_MOUSE_RIGHT_BUTTON_UP) buttons &= ~2;
    if (dx || dy) {
        if (getenv("TUBULAR_MOUSE_LOG"))
            printf("raw %ld %ld\n", dx, dy);
        if (labs(dx) > mouse_step_x) mouse_step_x = (int)labs(dx);
        if (labs(dy) > mouse_step_y) mouse_step_y = (int)labs(dy);
        mouse_reports++;
        mouse_pointer_move((double)dx, (double)dy);   /* the port's own menu cursor */
        mouse_post((int)dx, (int)dy, buttons);
    }
    mouse_set_buttons(buttons);
}

/* ------------------------------------------------------------- joystick --- */
/* The guest's stick support is digital.  FUN_0000_0e7c latches the counts of the first
 * probe of port 201h as the stick's centre and FUN_0000_0ebe turns
 * (count - centre) >> 3 into the up/down/left/right bits, so only the sign of a
 * deflection reaches the ship and the dead zone is eight counts out of ~367, a little
 * over 2% of the travel.  That centre is sampled once, at boot, and never again: a
 * stick that rests anywhere else than where it was at that instant creeps in one
 * direction, and one that was deflected then has no travel left on that side.
 *
 * So the window owns the calibration and hands the guest a stick that is exactly
 * centred at rest.  The driver announces the axis range (JOYCAPS), which gives the
 * rest position and the half travel; a thumb-stick dead zone of the size Microsoft's
 * XInput sample uses (JOY_DEADZONE) - far wider than the game's eight counts - keeps
 * driver noise and a worn pot away from the ship, with a little hysteresis so a stick
 * parked on the edge of it cannot flap; and a deflection is posted at the end of the
 * range, which is all the game looks at.  joy_reset_centre() posts the neutral
 * position before the guest boots, so the count its startup probe latches IS the
 * neutral count and every later read at rest returns exactly the same one.
 *
 * A d-pad is a POV hat on a DualShock and on an Xbox pad alike, and drives the same
 * two axes.  The four face buttons and the two shoulders all fire: DirectInput numbers
 * them alike on both families - 1..4 are square/cross/circle/triangle on a DualShock
 * and A/B/X/Y on an Xbox pad, 5/6 are L1/R1 and LB/RB - and the two buttons below them
 * are the game's second button (L2/R2 on a DualShock, Back on an Xbox pad).  The pad's
 * Start button (Options on a DualShock, Start on an Xbox pad) is the keyboard's Escape,
 * the key the game aborts a level with and the port leaves its pages with, so a pad
 * alone can play the whole game.  Two pads are read at once - joystick 1 into gameport
 * A (Joyport1), joystick 2 into gameport B (Joyport2) - so two players can each fly with
 * a stick.  TUBULAR_JOY_LOG traces what the sticks do. */
#define JOY_AXIS_MID 32768               /* the runtime's 0 = left/up, 65535 = right/down */
/* 7849 of 32767: the dead zone of Microsoft's XInput sample for a thumb stick */
#define JOY_DEADZONE (7849.0 / 32767.0)
#define JOY_RELEASE  (JOY_DEADZONE * 3.0 / 4.0)     /* a latched direction stays on */
/* the guest's own stick state, for TUBULAR_JOY_LOG: the counts FUN_0000_0f82 measured
 * and the direction bytes FUN_0000_0ebe wrote (bits 1/2/4/8 = down/up/left/right,
 * 0x10/0x20 = the two buttons) */
#define DG_JOY_CUR_X 0x5d9c
#define DG_JOY_CUR_Y 0x5d9e
#define DG_JOY_DIR1  0x5da5
#define DG_JOY_DIR2  0x5da6
#define DG_KEY_ESC   0x5c57      /* the game's own scancode table (0x5c56 + scancode) */

/* The pad's "start" button is the keyboard's Escape, which is how the game aborts a
 * level (FUN_0000_0e5f tests scancode 1) and how the port leaves its options pages, so
 * a pad alone can play the whole game.  DirectInput does not number it the same way on
 * the two families: it is button 8 (0x80, "Start") on an Xbox pad and button 10
 * (0x200, "Options") on a DualShock.  JOY_ESC_MAKE/BREAK are defined above the mouse
 * section, which uses them for the logo screen too. */

/* Two pads are read: joystick 1 is gameport A (the OPTIONS page's Joyport1) and joystick
 * 2 gameport B (Joyport2), so two players can each fly with a stick.  Each pad has its
 * own range, dead zone latch and start button, because the two can be different
 * devices - and the same mapping (axes, d-pad, fire, start) applies to both.
 *
 * The guest samples the gameport once per frame (70.09 Hz) and its menus move the
 * selection on the *edge* of a direction or button bit (FUN_0000_7946 keeps the "was
 * down" latches at DGROUP:0x8454, and FUN_0000_0e5f looks at the Escape key's level), so
 * a short tap needs two things: a poll that sees it, and the post staying deflected
 * until at least one guest frame has read it.  Reading the pad on the presenter's beat
 * gave only ~31-43 polls a second - fewer than the guest's 70 - and taps were lost.  So
 * each pad has its own thread that polls as fast as the driver allows, every direction,
 * button and the start key is held for JOY_HOLD_US (two guest frames) before it is
 * released, and an empty joystick slot (whose read costs ~18 ms - it makes the poll
 * loop collapse to ~50 Hz) is parked and only probed again every couple of seconds. */
#define JOY_HOLD_US 30000.0      /* two guest frames of 14.27 ms, plus margin */
#define JOY_POLL_MS 1            /* the sleep between two polls of one pad */
#define JOY_RESCAN_US 2000000.0  /* an absent pad is looked for again this often */

struct joy_pad {
    UINT     id;                 /* JOYSTICKID1 / JOYSTICKID2 */
    int      min_x, max_x, min_y, max_y;   /* the range the driver announces */
    int      caps;               /* ... has been read */
    unsigned start_bits;         /* the pad's start button */
    int      present;            /* a device answered the last read */
    LONGLONG retry_at;           /* an absent one is read again at this instant */
    int      dir_x, dir_y;       /* latched -1/0/+1 per axis */
    int      out_x, out_y;       /* what is posted: the above, held for a moment */
    LONGLONG until_x, until_y;   /* ... at least until this instant */
    int      buttons;            /* what is posted as the two buttons */
    LONGLONG buttons_until;
    int      start_sent;         /* the Escape make code is out (the break waits) */
    LONGLONG start_until;
    int      lg_pov, lg_x, lg_y, lg_buttons;   /* what the trace printed last */
    CRITICAL_SECTION lock;       /* this pad's poll thread and the boot reset */
};
static struct joy_pad joy_pads[2] = {
    { .id = JOYSTICKID1, .max_x = 65535, .max_y = 65535, .start_bits = 0x200,
      .lg_pov = -1, .lg_x = -1, .lg_y = -1, .lg_buttons = -1 },
    { .id = JOYSTICKID2, .max_x = 65535, .max_y = 65535, .start_bits = 0x200,
      .lg_pov = -1, .lg_x = -1, .lg_y = -1, .lg_buttons = -1 },
};
static int      joy_log = -1;            /* TUBULAR_JOY_LOG: trace what is read */
static HANDLE   joy_thread[2];
static volatile LONG joy_thread_run;
static volatile int  joy_hold;           /* hold the ports neutral until the boot probe */
static LONGLONG joy_hold_until = 0;      /* ... but never past this instant */
static unsigned long joy_hold_from;      /* port 201h reads when the hold started */

/* one read: does a device answer on that joystick id? */
static int joy_readable(UINT id)
{
    JOYINFOEX ji;
    memset(&ji, 0, sizeof ji);
    ji.dwSize = sizeof ji;
    ji.dwFlags = JOY_RETURNX | JOY_RETURNY;
    return joyGetPosEx(id, &ji) == JOYERR_NOERROR;
}

static void joy_send(int which, int x, int y, int buttons)
{
    if (which) joy_post2(x, y, buttons);
    else joy_post(x, y, buttons);
}

static void joy_read_caps(struct joy_pad *p)
{
    JOYCAPS caps;
    if (p->caps) return;
    if (joyGetDevCapsA(p->id, &caps, sizeof caps) != JOYERR_NOERROR) return;
    p->min_x = caps.wXmax > caps.wXmin ? (int)caps.wXmin : 0;
    p->max_x = caps.wXmax > caps.wXmin ? (int)caps.wXmax : 65535;
    p->min_y = caps.wYmax > caps.wYmin ? (int)caps.wYmin : 0;
    p->max_y = caps.wYmax > caps.wYmin ? (int)caps.wYmax : 65535;
    if (caps.wMid == 0x045e) p->start_bits = 0x80;   /* Microsoft (Xbox): button 8 */
    p->caps = 1;
}

/* One axis: normalise against the announced range and turn a deflection past the dead
 * zone into -1/+1, keeping a direction that is already on until it is well back. */
static int joy_axis_dir(int raw, int lo, int hi, int *latched)
{
    double half = (hi - lo) / 2.0;
    double d = half > 0.0 ? ((double)raw - (lo + half)) / half : 0.0;
    double a = fabs(d);
    int dir = a >= JOY_DEADZONE ? (d > 0.0 ? 1 : -1)
            : a <= JOY_RELEASE ? 0 : *latched;
    *latched = dir;
    return dir;
}

/* The hat: eight 4500-hundredths sectors with up at 0, centred is 0xffff. */
static void joy_pov_dirs(unsigned pov, int *up, int *down, int *left, int *right)
{
    static const unsigned char sector[8][4] = {   /* up, down, left, right */
        { 1, 0, 0, 0 }, { 1, 0, 0, 1 }, { 0, 0, 0, 1 }, { 0, 1, 0, 1 },
        { 0, 1, 0, 0 }, { 0, 1, 1, 0 }, { 0, 0, 1, 0 }, { 1, 0, 1, 0 },
    };
    const unsigned char *s = NULL;
    if (pov < 36000u) s = sector[((pov + 2250u) / 4500u) % 8u];
    *up = s ? s[0] : 0;
    *down = s ? s[1] : 0;
    *left = s ? s[2] : 0;
    *right = s ? s[3] : 0;
}

/* Before the guest boots (and before the reboot out of the logo into the game): the
 * startup probe takes the counts of what the port reports now as the stick's centre,
 * so it has to be the neutral position.  The hold lasts until the guest has read the
 * port a thousand times - the probe loop itself is ~192 reads, so that is well past
 * it - with a second as a safety net for a program that never looks at a stick at all
 * (PART1, the logo screen).  Posting live values in between would let a stick that is
 * being held during the boot shift the centre. */
static void joy_reset_centre(void)
{
    /* A real read first: settings_apply() asks whether pads are plugged in before the
     * guest boots, and on a first start that is what makes the control sources the
     * sticks (docs/enhancements.md #19). */
    for (int i = 0; i < 2; i++)
        if (joy_readable(joy_pads[i].id)) input_pad_seen(i);
    joy_hold = 1;                        /* the poll threads stop posting */
    /* Both ports report a centred stick from now on, whatever is plugged in: the guest
     * latches these counts as the centre of each, so a pad that appears later still
     * rests in the middle. */
    joy_send(0, JOY_AXIS_MID, JOY_AXIS_MID, 0);
    joy_send(1, JOY_AXIS_MID, JOY_AXIS_MID, 0);
    for (int i = 0; i < 2; i++) {
        struct joy_pad *p = &joy_pads[i];
        EnterCriticalSection(&p->lock);
        p->dir_x = p->dir_y = p->out_x = p->out_y = 0;
        p->until_x = p->until_y = 0;
        p->buttons = 0;
        p->buttons_until = 0;
        p->start_sent = 0;               /* the rebooted guest starts with no key down */
        p->start_until = 0;
        LeaveCriticalSection(&p->lock);
    }
    joy_hold_from = joy_reads;
    joy_hold_until = qpc_now() + qpc_units(1000000.0);
}

/* A direction (or a button mask) that a poll saw stays posted for JOY_HOLD_US, so the
 * guest's once-per-frame read cannot miss a tap; a zero is posted as soon as the hold
 * has run out. */
static int joy_hold_value(int value, int *out, LONGLONG *until, LONGLONG now)
{
    if (value) {
        *out = value;
        *until = now + qpc_units(JOY_HOLD_US);
    } else if (now >= *until) {
        *out = 0;
    }
    return *out;
}

/* While the guest is booting its ports stay neutral, so the probe FUN_0000_0e7c takes
 * the counts of a centred stick.  The hold ends once the guest has read the port a
 * thousand times (the probe loop is ~192 reads) or after a second, whichever comes
 * first - PART1 never looks at a stick. */
static int joy_holding(void)
{
    if (!joy_hold) return 0;
    if (joy_reads - joy_hold_from < 1024ul && qpc_now() < joy_hold_until) return 1;
    joy_hold = 0;
    return 0;
}

/* One pad: read it, map it onto the gameport the guest is timing, trace it.  Called
 * with the pad's lock held, from its own thread.  Returns 0 when the slot is parked. */
static int joy_poll_pad(int which)
{
    struct joy_pad *p = &joy_pads[which];
    LONGLONG now = qpc_now();
    if (!p->present && now < p->retry_at) return 0;   /* an empty slot: do not read it */
    JOYINFOEX ji;
    memset(&ji, 0, sizeof ji);
    ji.dwSize = sizeof ji;
    ji.dwFlags = JOY_RETURNX | JOY_RETURNY | JOY_RETURNPOV | JOY_RETURNBUTTONS;
    if (joyGetPosEx(p->id, &ji) != JOYERR_NOERROR) {
        /* no pad on that port (or it was unplugged mid-game): a centred stick, so a
         * deflection the last read saw can never stick, and no start button held */
        p->present = 0;
        p->retry_at = now + qpc_units(JOY_RESCAN_US);
        p->dir_x = p->dir_y = p->out_x = p->out_y = 0;
        p->until_x = p->until_y = 0;
        p->buttons = 0;
        p->buttons_until = 0;
        if (p->start_sent) {
            p->start_sent = 0;
            input_inject(JOY_ESC_BREAK);
        }
        joy_send(which, JOY_AXIS_MID, JOY_AXIS_MID, 0);
        return 1;
    }
    p->present = 1;
    p->retry_at = 0;
    joy_read_caps(p);
    /* PART1 (the logo screen) leaves a logo as soon as a key arrives in its own int 9
     * buffer and has no gameport or mouse support at all, so while it runs every pad
     * button sends Escape (the left mouse button does the same through
     * mouse_set_buttons()) - then either alone skips the logos too.  In PART2 only the
     * start button is Escape. */
    unsigned press_bits = p->start_bits;
    if (joy_logo) press_bits |= 0x3fu | (0xc0u & ~p->start_bits);   /* fire, second, start */
    int start = (ji.dwButtons & press_bits) != 0;
    if (start) {
        if (!p->start_sent) {
            p->start_sent = 1;
            input_inject(JOY_ESC_MAKE);
            if (joy_log) {
                printf("joy%d: %s -> Escape make (guest esc %02x)\n", which + 1,
                       joy_logo ? "logo button" : "start down", MEM8(DG_AT(DG_KEY_ESC)));
                fflush(stdout);
            }
        }
        p->start_until = now + qpc_units(JOY_HOLD_US);
    } else if (p->start_sent && now >= p->start_until) {
        p->start_sent = 0;
        input_inject(JOY_ESC_BREAK);
        if (joy_log) {
            printf("joy%d: start up -> Escape break (guest esc %02x)\n", which + 1,
                   MEM8(DG_AT(DG_KEY_ESC)));
            fflush(stdout);
        }
    }
    int dx = joy_axis_dir((int)ji.dwXpos, p->min_x, p->max_x, &p->dir_x);
    int dy = joy_axis_dir((int)ji.dwYpos, p->min_y, p->max_y, &p->dir_y);
    int up, down, left, right;
    joy_pov_dirs(ji.dwPOV, &up, &down, &left, &right);
    if (!dx) dx = right ? 1 : left ? -1 : 0;
    if (!dy) dy = down ? 1 : up ? -1 : 0;
    int buttons = 0;
    if (ji.dwButtons & 0x3f) buttons |= 1;   /* the face and shoulder buttons fire */
    unsigned second = 0xc0u & ~p->start_bits;    /* L2/R2 on a DualShock, Back on Xbox */
    if (ji.dwButtons & second) buttons |= 2;

    dx = joy_hold_value(dx, &p->out_x, &p->until_x, now);
    dy = joy_hold_value(dy, &p->out_y, &p->until_y, now);
    buttons = joy_hold_value(buttons, &p->buttons, &p->buttons_until, now);
    int x = dx > 0 ? 65535 : dx < 0 ? 0 : JOY_AXIS_MID;
    int y = dy > 0 ? 65535 : dy < 0 ? 0 : JOY_AXIS_MID;
    if (joy_log && (x != p->lg_x || y != p->lg_y || buttons != p->lg_buttons ||
                    (int)ji.dwPOV != p->lg_pov)) {
        /* the guest's own view (FUN_0000_0ebe writes the two direction bytes, FUN_0000_0f82
         * the counts it measured) is what the ship actually steers by */
        printf("joy%d: raw %lu,%lu pov %lu buttons %08lx -> axes %d,%d buttons %x"
               " | guest %04x,%04x dir1 %02x dir2 %02x esc %02x\n", which + 1,
               (unsigned long)ji.dwXpos, (unsigned long)ji.dwYpos,
               (unsigned long)ji.dwPOV, (unsigned long)ji.dwButtons, x, y, buttons,
               MEM16(DG_AT(DG_JOY_CUR_X + 4 * which)), MEM16(DG_AT(DG_JOY_CUR_Y + 4 * which)),
               MEM8(DG_AT(DG_JOY_DIR1)), MEM8(DG_AT(DG_JOY_DIR2)),
               MEM8(DG_AT(DG_KEY_ESC)));
        fflush(stdout);
        p->lg_pov = (int)ji.dwPOV;
        p->lg_x = x; p->lg_y = y; p->lg_buttons = buttons;
    }
    joy_send(which, x, y, buttons);
    return 1;
}

/* One thread per pad, so a slow (or empty) slot cannot throttle the other one, and at
 * the fastest rate the driver allows - the guest samples the gameport once per frame
 * (70.09 Hz) and the presenter's loop gave only ~31-43 polls a second, which lost taps
 * in the menus. */
static DWORD WINAPI joy_main(LPVOID arg)
{
    int which = (int)(INT_PTR)arg;
    struct joy_pad *p = &joy_pads[which];
    unsigned long polls = 0;
    double read_us = 0.0;
    LONGLONG rate_at = 0;
    timeBeginPeriod(1);
    while (joy_thread_run) {
        if (joy_holding()) {
            Sleep(JOY_POLL_MS);
            continue;
        }
        if (!rate_at) { rate_at = qpc_now(); polls = 0; read_us = 0.0; }
        EnterCriticalSection(&p->lock);
        LONGLONG began = qpc_now();
        int read = joy_poll_pad(which);
        LeaveCriticalSection(&p->lock);
        if (read) {
            read_us += qpc_micros(qpc_now() - began);
            polls++;
        }
        if (joy_log && qpc_now() - rate_at >= qpc_units(1000000.0)) {
            if (p->present)
                printf("joy%d: %lu polls/s, joyGetPosEx %.2f ms\n", which + 1, polls,
                       polls ? read_us / (double)polls / 1000.0 : 0.0);
            else
                printf("joy%d: no pad in that slot\n", which + 1);
            fflush(stdout);
            rate_at = qpc_now();
            polls = 0;
            read_us = 0.0;
        }
        Sleep(JOY_POLL_MS);
    }
    timeEndPeriod(1);
    return 0;
}

/* --------------------------------------------------------------- window --- */
static int  fullscreen_now;                 /* the window is borderless fullscreen */
static int  aspect_now = -1;                /* [Video] Aspect applied to the window */
static RECT saved_window_rect;
static void resize_client_for_aspect(int wide);

/* Borderless fullscreen on the monitor the window is on.  The blit fits the 4:3
 * picture to the screen (black bars on the sides of a widescreen monitor), so the
 * geometry stays the one the original CRT produced. */
static void set_fullscreen(int on)
{
    if (!hwnd) return;
    on = on ? 1 : 0;
    if (on == fullscreen_now) return;
    LONG_PTR style = GetWindowLongPtr(hwnd, GWL_STYLE);
    if (on) {
        GetWindowRect(hwnd, &saved_window_rect);
        HMONITOR mon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        MONITORINFO mi;
        mi.cbSize = sizeof mi;
        if (!GetMonitorInfoA(mon, &mi)) return;
        SetWindowLongPtr(hwnd, GWL_STYLE,
                         (style & ~(LONG_PTR)WS_OVERLAPPEDWINDOW) | WS_POPUP | WS_VISIBLE);
        SetWindowPos(hwnd, HWND_TOP, mi.rcMonitor.left, mi.rcMonitor.top,
                     mi.rcMonitor.right - mi.rcMonitor.left,
                     mi.rcMonitor.bottom - mi.rcMonitor.top,
                     SWP_FRAMECHANGED | SWP_NOOWNERZORDER);
    } else {
        SetWindowLongPtr(hwnd, GWL_STYLE,
                         (style & ~(LONG_PTR)WS_POPUP) |
                         (WS_OVERLAPPEDWINDOW & ~WS_THICKFRAME & ~WS_MAXIMIZEBOX) | WS_VISIBLE);
        SetWindowPos(hwnd, HWND_TOP,
                     saved_window_rect.left, saved_window_rect.top,
                     saved_window_rect.right - saved_window_rect.left,
                     saved_window_rect.bottom - saved_window_rect.top,
                     SWP_FRAMECHANGED | SWP_NOOWNERZORDER);
    }
    fullscreen_now = on;
    /* the shape comes from the aspect, not from the rectangle saved when the window
     * went fullscreen (a 4:3 window is restored 4:3, a 16:9 one keeps its width) */
    if (!on) resize_client_for_aspect(aspect_now >= 0 ? aspect_now : settings_aspect());
    if (mouse_grabbed) mouse_clip(1);
    {
        RECT cr = { 0, 0, 0, 0 };
        GetClientRect(hwnd, &cr);
        int cw = (int)(cr.right - cr.left), chh = (int)(cr.bottom - cr.top);
        int dw = cw, dh = chh;
        double aspect = wide_picture(vga_width(), vga_height()) ? GAME_ASPECT_169 : GAME_ASPECT;
        if ((double)dw > (double)dh * aspect) dw = (int)((double)dh * aspect + 0.5);
        else dh = (int)((double)dw / aspect + 0.5);
        printf("frontend: fullscreen %d, client %dx%d, picture %dx%d at %s\n",
               on, cw, chh, dw, dh, aspect == GAME_ASPECT_169 ? "16:9" : "4:3");
    }
}

/* the port's CUSTOM OPTIONS menu flips the [Video] setting; the render thread asks
 * the window thread to apply it (window style changes belong to its own thread) */
#define WM_APP_FULLSCREEN (WM_APP + 1)
#define WM_APP_ASPECT     (WM_APP + 2)
#define WM_APP_SCALE      (WM_APP + 3)
static int  fullscreen_posted;
static int  aspect_posted;

/* The window's client size follows the chosen aspect: 4:3 is the original shape,
 * 16:9 is a wider window for the extended playfield.  4:3 content inside a 16:9
 * window is pillarboxed by geom_compute below.
 *
 * `[Video] Scale`/`--scale` is the exact integer zoom in *physical* pixels: one unit is
 * 320x240 (the game's 320x200 with the CRT's 1.2 vertical correction), so 2x is a
 * 640x480 window and 5x one of 1600x1200, on any display.  The DPI is deliberately not
 * applied - a HiDPI display gets a physically smaller window at the same scale, which
 * is what integer scaling means - and the process is DPI-aware, so one client pixel is
 * one screen pixel. */
static void client_size_for_aspect(int wide, int *w, int *h)
{
    int ht = SETTINGS_SCALE_UNIT_H * scale;
    *h = ht;
    *w = wide ? (int)((double)ht * GAME_ASPECT_169 + 0.5)
              : SETTINGS_SCALE_UNIT_W * scale;
}

/* Windowed: make the client the shape the aspect asks for, keeping the position. */
static void resize_client_for_aspect(int wide)
{
    if (fullscreen_now || !hwnd) return;
    int w, h;
    client_size_for_aspect(wide, &w, &h);
    RECT r = { 0, 0, w, h };
    AdjustWindowRect(&r, WS_OVERLAPPEDWINDOW & ~WS_THICKFRAME & ~WS_MAXIMIZEBOX, FALSE);
    SetWindowPos(hwnd, NULL, 0, 0, r.right - r.left, r.bottom - r.top,
                 SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE);
}

/* The letterbox bars are static, so they are painted only when the picture geometry
 * changes and not on every present.  A present has to be a *single* drawing operation:
 * filling the client black and blitting the picture afterwards are two of them, and a
 * compositor that composes between the two shows a completely black frame - which is
 * exactly the flicker that appeared once the compose moved to just before the refresh
 * (an all-black frame every few hundred, at irregular intervals). */
static int blit_fill_w, blit_fill_h, blit_fill_ox, blit_fill_oy, blit_fill_dw, blit_fill_dh;
static int blit_fill_valid;
static unsigned long blit_fills;
static int fill_every;                   /* TUBULAR_FILL_EVERY: the old fill+blit present */

static void blit_force_fill(void) { blit_fill_valid = 0; }

/* Where the guest picture goes in the client: the rectangle that gives it the shape
 * the CRT gave it - 4:3, centred, with black bars around it (or the whole 16:9 client
 * for the wide playfield).  `sx` and `sy` are the horizontal and vertical scale the
 * picture is drawn with; they differ by 1.2 for mode 13h/X, because those pixels were
 * not square on a 4:3 CRT, and are equal for a 640x480 mode-12h screen, whose pixels
 * were.  The picture size is passed in: the guest may
 * latch a frame of another size while the window is composing, and what is presented
 * has to be the size of the pixels that were actually drawn. */
struct geom {
    int cw, chh;            /* client size */
    int gw, gh;             /* guest picture size */
    int ox, oy, dw, dh;     /* the picture's rectangle in the client */
    double sx, sy;          /* scale from guest pixels to client pixels */
    int wide_title;         /* the picture is the wide title screen (16:9 menus) */
};

static int geom_compute(struct geom *g, int gw, int gh)
{
    RECT cr;
    if (!hwnd) return 0;
    GetClientRect(hwnd, &cr);
    g->cw = cr.right - cr.left;
    g->chh = cr.bottom - cr.top;
    g->gw = gw;
    g->gh = gh;
    g->sx = g->sy = 1.0;
    g->wide_title = 0;
    if (g->cw <= 0 || g->chh <= 0) return 0;
    if (g->gw > DIB_W || g->gh > DIB_H) return 0;   /* nothing sensible to show */
    /* the wide playfield is shown at 16:9; everything else - a 320-pixel menu or
     * cinematic, a 640x480 mode-12h screen such as PART1's logos - keeps the CRT's
     * 4:3 and is pillarboxed inside the wider window */
    double aspect = wide_picture(g->gw, g->gh) ? GAME_ASPECT_169 : GAME_ASPECT;
    int dw = g->cw, dh = g->chh;
    if ((double)dw > (double)dh * aspect) {
        dw = (int)((double)dh * aspect + 0.5);
        if (dw > g->cw) dw = g->cw;
    } else {
        dh = (int)((double)dw / aspect + 0.5);
        if (dh > g->chh) dh = g->chh;
    }
    g->dw = dw;
    g->dh = dh;
    g->ox = (g->cw - dw) / 2;
    g->oy = (g->chh - dh) / 2;
    g->sx = (double)dw / (double)g->gw;
    g->sy = (double)dh / (double)g->gh;
    return 1;
}

/* ------------------------------------------------------------ menu cursor ---
 * The game's menus no longer walk the selection with the mouse's motion; the port
 * keeps a real cursor instead.  Its position is overlay.c's (guest pixels, 1/16
 * precision, moved by the raw device motion with `mouse_pointer_move` below), and its
 * artwork is `assets\custom\mouse_cursor.png` - 32x32 pixels *of the game*, the point
 * at the image centre (16, 16).
 *
 * It is therefore not drawn onto the window at Windows-cursor size: the sprite is
 * composited into the 320x200 frame DIB right after `vga_frame_rgba()`, and the single
 * `StretchBlt` that presents the picture scales it with everything else, on the game's
 * pixel grid and 4:3 aspect.  Nothing of it reaches guest RAM or the video card, exactly
 * like the letterbox bars - the state remains the original machine's.
 *
 * The sprite is decoded from the PNG (GDI+, C interface) into a 32-bpp buffer once, at
 * window creation, and blended per pixel (its alpha is 0 or 255, but the blend is
 * general). */
#define CURSOR_FILE "assets\\custom\\mouse_cursor.png"
static uint8_t  *cursor_px;              /* BGRA, top-down, cursor_w * cursor_h * 4 */
static int       cursor_w, cursor_h, cursor_hx, cursor_hy;
static int       cursor_ok;
static ULONG_PTR gdiplus_token;
static unsigned long cursor_draws;

/* The motion that moves the cursor: raw device counts in, guest 1/16 pixels out.  One
 * device count is one client pixel (the system's own mapping at default pointer speed),
 * so the fraction of a guest pixel it covers is what the picture's scale says.  The
 * remainder is kept in cursor_acc_x/y so slow motion is not lost to rounding. */
static void mouse_pointer_move(double dx, double dy)
{
    int cw = pic_rect.right - pic_rect.left, chh = pic_rect.bottom - pic_rect.top;
    if (cw <= 0 || chh <= 0 || pic_gw <= 0 || pic_gh <= 0) return;
    cursor_acc_x += dx * 16.0 * (double)pic_gw / (double)cw;
    cursor_acc_y += dy * 16.0 * (double)pic_gh / (double)chh;
    int ix = (int)floor(cursor_acc_x + 0.5);
    int iy = (int)floor(cursor_acc_y + 0.5);
    if (!ix && !iy) return;
    cursor_acc_x -= ix;
    cursor_acc_y -= iy;
    overlay_pointer_move(ix, iy);
}

/* GDI+ is needed by every PNG the frontend reads (the menu pointer, the shield bar);
 * it is started once, on the first load. */
static int gdiplus_start(void)
{
    if (gdiplus_token) return 1;
    GdiplusStartupInput gsi;
    memset(&gsi, 0, sizeof gsi);
    gsi.GdiplusVersion = 1;
    if (GdiplusStartup(&gdiplus_token, &gsi, NULL) != 0) {
        gdiplus_token = 0;
        return 0;
    }
    return 1;
}

/* A decoded bitmap as a top-down 32-bpp BGRA buffer (alpha included), or NULL.  The
 * caller frees it. */
static uint8_t *image_to_bgra(void *img, int *out_w, int *out_h)
{
    UINT w = 0, h = 0;
    GdipGetImageWidth(img, &w);
    GdipGetImageHeight(img, &h);
    BitmapData bd;
    memset(&bd, 0, sizeof bd);
    uint8_t *px = NULL;
    if (w >= 2 && h >= 2 && w <= 512 && h <= 512 &&
        GdipBitmapLockBits(img, &(GpRect){ 0, 0, (INT)w, (INT)h }, 1 /*ImageLockModeRead*/,
                           PixelFormat32bppARGB, &bd) == 0) {
        px = (uint8_t *)malloc((size_t)w * h * 4);
        if (px) {
            /* a 32-bpp ARGB lock is already BGRA in memory */
            for (UINT y = 0; y < h; y++)
                memcpy(px + (size_t)y * w * 4,
                       (const uint8_t *)bd.Scan0 + (ptrdiff_t)y * bd.Stride, (size_t)w * 4);
            *out_w = (int)w;
            *out_h = (int)h;
        }
        GdipBitmapUnlockBits(img, &bd);
    }
    return px;
}

static uint8_t *png_load_bgra(const char *path, int *out_w, int *out_h)
{
    if (!gdiplus_start()) {
        printf("%s: GDI+ did not start\n", path);
        return NULL;
    }
    WCHAR wpath[MAX_PATH];
    MultiByteToWideChar(CP_ACP, 0, path, -1, wpath, MAX_PATH);
    void *img = NULL;
    if (GdipCreateBitmapFromFile(wpath, &img) != 0 || !img) return NULL;
    uint8_t *px = image_to_bgra(img, out_w, out_h);
    GdipDisposeImage(img);
    return px;
}

/* The same PNG out of the executable's resources (tubular.rc).  GDI+ reads it through
 * an IStream over the resource bytes, so nothing has to be unpacked to disk. */
static uint8_t *png_load_bgra_resource(int id, int *out_w, int *out_h)
{
    if (!gdiplus_start()) return NULL;
    HRSRC res = FindResourceA(NULL, MAKEINTRESOURCEA(id), RT_RCDATA);
    if (!res) return NULL;
    DWORD size = SizeofResource(NULL, res);
    const void *data = LockResource(LoadResource(NULL, res));
    if (!size || !data) return NULL;
    HGLOBAL mem = GlobalAlloc(GMEM_MOVEABLE, size);
    if (!mem) return NULL;
    void *copy = GlobalLock(mem);
    if (!copy) { GlobalFree(mem); return NULL; }
    memcpy(copy, data, size);
    GlobalUnlock(mem);
    IStream *stream = NULL;
    if (CreateStreamOnHGlobal(mem, TRUE, &stream) != 0 || !stream) {
        GlobalFree(mem);
        return NULL;
    }
    void *img = NULL;
    GdipCreateBitmapFromStream(stream, &img);
    stream->lpVtbl->Release(stream);        /* owns and frees mem */
    if (!img) return NULL;
    uint8_t *px = image_to_bgra(img, out_w, out_h);
    GdipDisposeImage(img);
    return px;
}

/* The artwork the frontend draws: the file if there is one (TUBULAR_CURSOR /
 * TUBULAR_SHIELD override the path), else the copy embedded in the executable. */
static uint8_t *artwork_load(const char *override_path, const char *file, int id,
                             int *out_w, int *out_h, const char **used)
{
    if (override_path && *override_path) {
        *used = override_path;
        return png_load_bgra(override_path, out_w, out_h);
    }
    uint8_t *px = png_load_bgra(file, out_w, out_h);
    if (px) { *used = file; return px; }
    px = png_load_bgra_resource(id, out_w, out_h);
    if (px) { *used = "the executable"; return px; }
    *used = file;
    return NULL;
}

static void cursor_load(void)
{
    int w = 0, h = 0;
    const char *used = NULL;
    cursor_px = artwork_load(getenv("TUBULAR_CURSOR"), CURSOR_FILE, TUBULAR_CURSOR_ID,
                             &w, &h, &used);
    if (!cursor_px) {
        printf("cursor: cannot read %s, the menu has no pointer\n", used ? used : CURSOR_FILE);
        return;
    }
    cursor_w = w;
    cursor_h = h;
    cursor_hx = w / 2;                      /* the sprite's centre is the point */
    cursor_hy = h / 2;
    cursor_ok = 1;
    printf("cursor: %s, %dx%d game pixels, hotspot %d,%d\n", used, cursor_w, cursor_h,
           cursor_hx, cursor_hy);
}

/* -------------------------------------------------- the 16:9 title screen ---
 * The guest's menu screens are 320x200, so in a 16:9 client they would sit
 * pillarboxed in the middle of a wide window.  The port keeps `assets\custom\`
 * `title_16_9.png` - the title picture's own artwork extended to 432x200, the bubbles
 * carried out into the margins - and in 16:9 that artwork *is* the picture: it is
 * drawn over the whole frame and the game's own drawing (the logo, the menu's rows,
 * the copyright) is laid on it.  The result looks like the original title screen, only
 * 432 columns wide and filling the window the way the playfield does.
 *
 * Telling the game's drawing from the backdrop is a key against
 * `assets\export\menu_background.png`, the same picture at its original 320x200 with
 * nothing drawn on it: a pixel that the backdrop (at the screen's brightness) does not
 * explain is a pixel the game drew, and it is copied over the artwork as it is.  Both
 * the brightness and the recognition of the title screen come from the same fit - the
 * game's attract loop draws the title long before the loop that handles the input
 * starts, so the picture itself has to say when it is up.
 *
 * Nothing of it reaches guest RAM or the video card: it is composited into the frame
 * DIB after `vga_frame_rgba()`, next to the menu pointer and the shield bars. */
#define TITLE_FILE "assets\\custom\\title_16_9.png"
#define TITLE_REF_FILE "assets\\export\\menu_background.png"
#define TITLE_W 432
#define TITLE_H 200
/* The guest picture's own left and right edge columns are black - not part of the
 * backdrop - so the key looks at the picture from its third column on, and the
 * background carries the texture there (the picture it was made from keeps the bubbles
 * in those columns). */
#define TITLE_INSET 2
#define TITLE_SHIFT_X ((TITLE_W - GAME_W) / 2)          /* 56: guest x = 0 */
/* The rows of the title picture that always show the backdrop: above them the logo
 * drops in, below them the menu's rows and the copyright are drawn. */
#define TITLE_BAND_Y0 78
#define TITLE_BAND_Y1 97
#define TITLE_TOL 24                    /* per channel, in 8-bit steps: the fit's band */
#define TITLE_KEY_TOL 32                /* ... and "the backdrop does not explain this" */
#define TITLE_FIT_MIN 0.25              /* darker than this is a black screen */
#define TITLE_MATCH_ENTER 70            /* of the band, to recognise the title */
#define TITLE_MATCH_HOLD 60             /* ... and to keep it */

static uint8_t  *title_px;              /* BGRA, top-down, TITLE_W * TITLE_H * 4 */
static uint8_t  *title_ref;             /* BGRA, top-down, GAME_W * GAME_H * 4 */
static int       title_ok;
static int       title_shift_x;         /* guest x = 0 inside the wide frame, or 0 */
static int       title_latch;           /* the guest is on the title/menu screen */
static int       title_menu_up;         /* overlay_title_screen() at the last compose */
static double    title_k = 1.0;         /* fitted brightness; fallback for unmapped colours */
static int       title_match;           /* how much of the band the backdrop explains */

/* The game fades a picture by ramping the uploaded DAC toward the target palette one
 * 6-bit step per frame: FUN_0000_0add sets the whole target to black with period 1 and
 * FUN_0000_09ec ticks it once per screen frame, so every colour loses one DAC step per
 * frame and clamps at zero (measured identically on the oracle and the translation:
 * 63 steps, frames 7102..7164 after Enter at 7100).  That is a subtract-one ramp, not
 * a scale - multiplying the artwork by the fitted brightness leaves its darker colours
 * brighter than the 4:3 picture it extends, and the two visibly part company.
 *
 * Every colour of the wide artwork is one of the original backdrop's colours, so the
 * artwork can be drawn with the *displayed* palette value of the same entry the game
 * shows: the exact per-entry ramp, on the same frame, at every brightness.  The
 * ordinals below index a small table of the artwork's distinct colours; title_pal_idx
 * maps each of them to the palette entry, rebuilt whenever the target palette changes
 * to a new (non-black) one.  A fade-out sets the target to black, so the mapping is
 * kept through the ramp - exactly like the shield bar's colour mapping. */
#define TITLE_COLOURS_MAX 256
static uint8_t  title_ord_px[TITLE_W * TITLE_H];      /* colour ordinal, 0xff = none */
static uint8_t  title_ord_ref[GAME_W * GAME_H];
static uint8_t  title_colour[TITLE_COLOURS_MAX][3];   /* R, G, B */
static int      title_colour_n;
static int      title_pal_idx[TITLE_COLOURS_MAX];     /* palette entry, -1 = none */
static uint8_t  title_pal_full[256 * 3];              /* the palette the map was made for */
static int      title_pal_full_ok;
static int      title_pal_found = -1;                 /* for the one-line log */

/* 1 while the last compose put the wide title picture on the screen; the pointer and
 * the menu cursor use it to address the guest's 320x200 menu inside the 432x200 one. */
static int title_picture_shown(void) { return title_shift_x != 0; }

/* The ordinal of one BGRA pixel's colour, adding it to the table the first time. */
static uint8_t title_colour_add(const uint8_t *px)
{
    for (int i = 0; i < title_colour_n; i++)
        if (title_colour[i][0] == px[2] && title_colour[i][1] == px[1] &&
            title_colour[i][2] == px[0])
            return (uint8_t)i;
    if (title_colour_n >= TITLE_COLOURS_MAX - 1) return 0xff;
    title_colour[title_colour_n][0] = px[2];
    title_colour[title_colour_n][1] = px[1];
    title_colour[title_colour_n][2] = px[0];
    return (uint8_t)title_colour_n++;
}

static void title_build_colour_table(void)
{
    for (int i = 0; i < TITLE_COLOURS_MAX; i++) title_pal_idx[i] = -1;
    title_colour_n = 0;
    for (int i = 0; i < TITLE_W * TITLE_H; i++)
        title_ord_px[i] = title_colour_add(title_px + (size_t)i * 4);
    for (int i = 0; i < GAME_W * GAME_H; i++)
        title_ord_ref[i] = title_colour_add(title_ref + (size_t)i * 4);
    printf("title: %d colours keyed for the per-entry fade\n", title_colour_n);
}

/* Point every artwork colour at the palette entry whose full-brightness value it is.
 * The target palette (DGROUP:0x58c2) holds the colours before a fade starts; a fade-out
 * then blackens it, so only a new *non-black* target replaces the map.  If the first
 * compose of the title comes after the target has already gone black (a game started
 * the instant the menu appeared), the displayed palette has lost the same number of
 * steps everywhere: recover that offset from the artwork's own colours, rebuild the
 * full palette from it, and map against that. */
static int title_clamp6(int v) { return v < 63 ? v : 63; }

static void title_map_palette(void)
{
    uint8_t target[256 * 3], pal[256 * 3];
    vga_target_palette(target);
    int any = 0;
    for (int i = 0; i < 256 * 3; i++) if (target[i]) { any = 1; break; }
    if (any) {
        if (title_pal_full_ok && memcmp(target, title_pal_full, sizeof target) == 0) return;
        memcpy(pal, target, sizeof pal);
    } else {
        if (title_pal_full_ok) return;  /* the target of a fade-out: keep the map */
        uint8_t shown[256 * 3];
        vga_display_palette(shown);
        int shown_any = 0;
        for (int i = 0; i < 256 * 3; i++) if (shown[i]) { shown_any = 1; break; }
        if (!shown_any) return;
        int best_t = 0, best_hits = -1;
        for (int t = 0; t < 64; t++) {
            int hits = 0;
            for (int c = 0; c < title_colour_n; c++)
                for (int i = 0; i < 256; i++)
                    if (title_clamp6(shown[i * 3 + 0] + t) * 255 / 63 == title_colour[c][0] &&
                        title_clamp6(shown[i * 3 + 1] + t) * 255 / 63 == title_colour[c][1] &&
                        title_clamp6(shown[i * 3 + 2] + t) * 255 / 63 == title_colour[c][2]) {
                        hits++;
                        break;
                    }
            if (hits > best_hits) { best_hits = hits; best_t = t; }
        }
        if (best_hits <= 0) return;
        for (int i = 0; i < 256 * 3; i++) pal[i] = (uint8_t)title_clamp6(shown[i] + best_t);
    }
    int idx_new[TITLE_COLOURS_MAX];
    int found = 0;
    for (int c = 0; c < title_colour_n; c++) {
        int idx = -1;
        for (int i = 0; i < 256; i++)
            if (pal[i * 3 + 0] * 255 / 63 == title_colour[c][0] &&
                pal[i * 3 + 1] * 255 / 63 == title_colour[c][1] &&
                pal[i * 3 + 2] * 255 / 63 == title_colour[c][2]) {
                idx = i;
                break;
            }
        idx_new[c] = idx;
        if (idx >= 0) found++;
    }
    /* a palette animation changes only a range of the target: keep a mapping that
     * explains the artwork rather than replacing it with one that does not */
    if (title_pal_full_ok && found * 4 < title_colour_n * 3) return;
    memcpy(title_pal_full, pal, sizeof pal);
    title_pal_full_ok = 1;
    for (int c = 0; c < title_colour_n; c++) title_pal_idx[c] = idx_new[c];
    if (found != title_pal_found) {
        title_pal_found = found;
        printf("title: fade palette, %d of %d artwork colours mapped (%s)\n",
               found, title_colour_n,
               found == title_colour_n ? "per-entry fade" : "brightness fallback");
    }
}

static void title_load(void)
{
    int w = 0, h = 0;
    const char *used = NULL;
    title_px = artwork_load(getenv("TUBULAR_TITLE"), TITLE_FILE, TUBULAR_TITLE_ID,
                            &w, &h, &used);
    if (!title_px) {
        printf("title: cannot read %s, the 16:9 title screen keeps its 4:3 picture\n",
               used ? used : TITLE_FILE);
        return;
    }
    if (w != TITLE_W || h != TITLE_H) {
        printf("title: %s is %dx%d, expected %dx%d - ignored\n", used, w, h, TITLE_W, TITLE_H);
        free(title_px);
        title_px = NULL;
        return;
    }
    int rw = 0, rh = 0;
    const char *ref_used = NULL;
    title_ref = artwork_load(getenv("TUBULAR_TITLE_REF"), TITLE_REF_FILE,
                             TUBULAR_TITLE_REF_ID, &rw, &rh, &ref_used);
    if (!title_ref) {
        printf("title: cannot read %s, the 16:9 title screen keeps its 4:3 picture\n",
               ref_used ? ref_used : TITLE_REF_FILE);
        free(title_px);
        title_px = NULL;
        return;
    }
    if (rw != GAME_W || rh != GAME_H) {
        printf("title: %s is %dx%d, expected %dx%d - ignored\n", ref_used, rw, rh,
               GAME_W, GAME_H);
        free(title_ref);
        free(title_px);
        title_ref = NULL;
        title_px = NULL;
        return;
    }
    title_ok = 1;
    title_build_colour_table();
    printf("title: %s, %dx%d game pixels for the 16:9 title screen (backdrop %s)\n",
           used, w, h, ref_used);
}

/* Fit the original backdrop to the guest's picture: `k` is the brightness the title is
 * being shown at, `match` the percentage of the band the fitted backdrop explains.
 *
 * The band has the backdrop only, so the first fit is already close; what it cannot
 * explain is the game's own drawing (the logo, the menu's rows, the copyright), which is
 * dropped in a second fit over the whole picture.  That keeps the brightness right when
 * a menu of the port covers the band, and through a fade, where every colour of the
 * screen is scaled by it. */
static void title_fit(const uint8_t *frame, int pitch, double *k_out, int *match_out)
{
    double num = 0.0, den = 0.0, k;
    int x, y, c;
    for (y = TITLE_BAND_Y0; y <= TITLE_BAND_Y1; y++) {
        const uint8_t *f = frame + (size_t)y * pitch + (size_t)TITLE_INSET * 4;
        const uint8_t *r = title_ref + ((size_t)y * GAME_W + TITLE_INSET) * 4;
        for (x = TITLE_INSET; x < GAME_W - TITLE_INSET; x += 2, f += 8, r += 8)
            for (c = 0; c < 3; c++) {
                num += (double)f[c] * r[c];
                den += (double)r[c] * r[c];
            }
    }
    k = den > 0.0 ? num / den : 0.0;
    if (k < 0.0) k = 0.0;
    if (k > 1.0) k = 1.0;
    int hit = 0, all = 0;
    for (y = TITLE_BAND_Y0; y <= TITLE_BAND_Y1; y++) {
        const uint8_t *f = frame + (size_t)y * pitch + (size_t)TITLE_INSET * 4;
        const uint8_t *r = title_ref + ((size_t)y * GAME_W + TITLE_INSET) * 4;
        for (x = TITLE_INSET; x < GAME_W - TITLE_INSET; x += 2, f += 8, r += 8) {
            int ok = 1;
            for (c = 0; c < 3; c++)
                if (fabs((double)f[c] - (double)r[c] * k) > TITLE_TOL) { ok = 0; break; }
            hit += ok;
            all++;
        }
    }
    /* the brightness, over everything the backdrop explains - never over the drawing */
    for (int pass = 0; pass < 2; pass++) {
        double n2 = 0.0, d2 = 0.0;
        for (y = 0; y < GAME_H; y += 2) {
            const uint8_t *f = frame + (size_t)y * pitch + (size_t)TITLE_INSET * 4;
            const uint8_t *r = title_ref + ((size_t)y * GAME_W + TITLE_INSET) * 4;
            for (x = TITLE_INSET; x < GAME_W - TITLE_INSET; x += 2, f += 8, r += 8) {
                int in = 1;
                for (c = 0; c < 3; c++)
                    if (fabs((double)f[c] - (double)r[c] * k) > TITLE_KEY_TOL) { in = 0; break; }
                if (!in) continue;
                for (c = 0; c < 3; c++) {
                    n2 += (double)f[c] * r[c];
                    d2 += (double)r[c] * r[c];
                }
            }
        }
        if (d2 <= 0.0) break;
        k = n2 / d2;
        if (k < 0.0) k = 0.0;
        if (k > 1.0) k = 1.0;
    }
    *k_out = k;
    *match_out = all ? hit * 100 / all : 0;
}

/* Is the guest's picture the title screen - the one the wide artwork belongs behind -
 * and how bright is it?  The port's own menus say so themselves; the game's attract loop
 * draws the same picture, which the backdrop fit recognises.  Either way the answer is
 * latched, so a screen that fades out stays wide while it goes dark instead of snapping
 * back to 4:3 halfway.
 *
 * The latch ends with the menu, though: a game started from it fades the title out and
 * then fades its own level intro in from black, and that intro is darker than
 * TITLE_FIT_MIN - the hold would carry the wide artwork behind it, filling the 4:3
 * picture's margins with the menu's background.  So the first compose after the port's
 * menu has gone drops the latch, and the next screen gets the original black bars. */
static int title_screen_up(const uint8_t *frame, int pitch, double *k_out)
{
    double k = 0.0;
    int match = 0;
    title_fit(frame, pitch, &k, &match);
    *k_out = k;
    title_match = match;
    int menu = overlay_title_screen();
    int left_menu = title_menu_up && !menu;
    title_menu_up = menu;
    if (menu) {
        title_latch = 1;
        return 1;
    }
    if (left_menu) {
        title_latch = 0;
        return 0;
    }
    if (k >= TITLE_FIT_MIN && match < TITLE_MATCH_HOLD) {
        title_latch = 0;                /* a bright picture that is not the title */
        return 0;
    }
    if (title_latch) return 1;          /* hold through the fades of the title */
    title_latch = k >= TITLE_FIT_MIN && match >= TITLE_MATCH_ENTER;
    return title_latch;
}

/* Copy the guest's 320x200 menu out of the frame at row y, all 320 columns. */
static void title_row_out(uint8_t *dst, const uint8_t *dst_frame, int pitch, int y)
{
    memcpy(dst + (size_t)y * GAME_W * 4, dst_frame + (size_t)y * pitch, (size_t)GAME_W * 4);
}

static int title_row_blank(const uint8_t *menu, int y)
{
    const uint8_t *p = menu + (size_t)y * GAME_W * 4;
    for (int x = 0; x < GAME_W; x++, p += 4)
        if (p[0] | p[1] | p[2]) return 0;
    return 1;
}

/* The wide title picture: the artwork over the whole frame, with what the game drew
 * over the original backdrop laid on it.  Reports the composed size; returns 0 when the
 * wide title screen does not apply to the frame that is in the DIB (any other picture,
 * 4:3, no artwork, no title up). */
static int title_compose(uint8_t *dst, int pitch, int *w, int *h)
{
    static uint8_t menu[GAME_W * GAME_H * 4];
    if (!title_ok || !settings_aspect() || *w != GAME_W || *h != GAME_H) {
        title_latch = 0;
        return 0;
    }
    double k = 1.0;
    if (!title_screen_up(dst, pitch, &k)) {
        title_latch = 0;
        return 0;
    }
    /* the palette the beam is showing, in the artwork's BGRA channel order: a pixel
     * whose colour is a palette entry is drawn with that entry's displayed value, so
     * the fade (a per-entry subtract-one ramp) is the one the 4:3 picture goes through */
    title_map_palette();
    uint8_t pal[256][3];
    {
        uint8_t shown[256 * 3];
        vga_display_palette(shown);
        for (int i = 0; i < 256; i++) {
            pal[i][0] = (uint8_t)(shown[i * 3 + 2] * 255 / 63);
            pal[i][1] = (uint8_t)(shown[i * 3 + 1] * 255 / 63);
            pal[i][2] = (uint8_t)(shown[i * 3 + 0] * 255 / 63);
        }
    }
    for (int y = 0; y < GAME_H; y++) title_row_out(menu, dst, pitch, y);
    /* the picture's rows below the copyright are pure black and stay that way even at
     * full brightness: they are the game's filler, not the backdrop, so the artwork is
     * kept there - which is what gives the wide picture its full height */
    int rows = GAME_H;
    while (rows > 0 && title_row_blank(menu, rows - 1)) rows--;
    for (int y = 0; y < TITLE_H; y++) {
        const uint8_t *s = title_px + (size_t)y * TITLE_W * 4;
        uint8_t *d = dst + (size_t)y * pitch;
        for (int x = 0; x < TITLE_W; x++, s += 4, d += 4) {
            uint8_t o = title_ord_px[(size_t)y * TITLE_W + x];
            int pi = o != 0xff ? title_pal_idx[o] : -1;
            if (pi >= 0) {
                d[0] = pal[pi][0];
                d[1] = pal[pi][1];
                d[2] = pal[pi][2];
            } else {
                d[0] = (uint8_t)(s[0] * k);
                d[1] = (uint8_t)(s[1] * k);
                d[2] = (uint8_t)(s[2] * k);
            }
            d[3] = 255;
        }
    }
    /* everything the game drew over the backdrop goes on top of it, as it is */
    for (int y = 0; y < rows; y++) {
        const uint8_t *m = menu + (size_t)y * GAME_W * 4 + (size_t)TITLE_INSET * 4;
        const uint8_t *r = title_ref + (size_t)y * GAME_W * 4 + (size_t)TITLE_INSET * 4;
        uint8_t *d = dst + (size_t)y * pitch + (size_t)(TITLE_SHIFT_X + TITLE_INSET) * 4;
        for (int x = TITLE_INSET; x < GAME_W - TITLE_INSET; x++, m += 4, r += 4, d += 4) {
            uint8_t o = title_ord_ref[(size_t)y * GAME_W + x];
            int pi = o != 0xff ? title_pal_idx[o] : -1;
            int drawn = 0;
            for (int c = 0; c < 3; c++) {
                double backdrop = pi >= 0 ? (double)pal[pi][c] : (double)r[c] * k;
                double diff = (double)m[c] - backdrop;
                if (diff < 0.0) diff = -diff;
                if (diff > TITLE_KEY_TOL) { drawn = 1; break; }
            }
            if (drawn) { d[0] = m[0]; d[1] = m[1]; d[2] = m[2]; }
        }
    }
    title_shift_x = TITLE_SHIFT_X;
    title_k = k;
    *w = TITLE_W;
    *h = TITLE_H;
    return 1;
}

/* One line when the wide title screen comes and goes. */
static void title_note(int on)
{
    static int last = -1;
    if (on == last) return;
    last = on;
    if (on)
        printf("title: 16:9 title screen on (background at %d%%, backdrop match %d%%)\n",
               (int)(title_k * 100 + 0.5), title_match);
    else
        printf("title: 16:9 title screen off\n");
}

/* One pixel of the top-down 32-bpp DIB, alpha-blended in. */
static void dib_blend(uint8_t *dst, int pitch, int x, int y, const uint8_t *src)
{
    if (x < 0 || y < 0 || x >= DIB_W || y >= DIB_H) return;
    uint8_t *p = dst + (size_t)y * (size_t)pitch + (size_t)x * 4;
    unsigned a = src[3];
    if (a == 255) {
        memcpy(p, src, 4);
    } else if (a) {
        p[0] = (uint8_t)((p[0] * (255 - a) + src[0] * a) / 255);
        p[1] = (uint8_t)((p[1] * (255 - a) + src[1] * a) / 255);
        p[2] = (uint8_t)((p[2] * (255 - a) + src[2] * a) / 255);
        p[3] = 255;
    }
}

/* One guest pixel of the frame, alpha-blended into `dst` (the top-down 32-bpp DIB). */
static void frame_pixel(uint8_t *dst, int pitch, const struct geom *g, int x, int y,
                        const uint8_t *src)
{
    if (x < 0 || y < 0 || x >= g->gw || y >= g->gh) return;
    dib_blend(dst, pitch, x, y, src);
}

/* The sprite is 32x32 *game* pixels: put it into the frame at the pointer's rounded
 * guest position, its centre on the point, and let the picture's own StretchBlt scale
 * it. */
static void draw_menu_cursor(uint8_t *dst, int pitch, const struct geom *g)
{
    int x16, y16;
    static int shown_state = -1;
    int active = overlay_cursor_active();
    if (shown_state >= 0 && active != shown_state)
        printf("cursor: menu pointer %s\n", active ? "shown" : "hidden");
    shown_state = active;
    if (!active || !overlay_cursor_pos(&x16, &y16)) return;
    if (!mouse_grabbed) return;          /* released: the system pointer is on screen */
    int gx = ((x16 + 8) >> 4) + title_shift_x, gy = (y16 + 8) >> 4;
    if (!cursor_ok) {
        /* no sprite: a small crosshair at the same place, so the cursor still works */
        static const uint8_t black[4] = { 0, 0, 0, 255 };
        static const uint8_t white[4] = { 255, 255, 255, 255 };
        for (int i = -6; i <= 6; i++) {
            frame_pixel(dst, pitch, g, gx + i, gy, black);
            frame_pixel(dst, pitch, g, gx, gy + i, black);
        }
        for (int i = -5; i <= 5; i++) {
            frame_pixel(dst, pitch, g, gx + i, gy, white);
            frame_pixel(dst, pitch, g, gx, gy + i, white);
        }
        cursor_draws++;
        return;
    }
    int left = gx - cursor_hx, top = gy - cursor_hy;
    for (int y = 0; y < cursor_h; y++)
        for (int x = 0; x < cursor_w; x++)
            frame_pixel(dst, pitch, g, left + x, top + y,
                        cursor_px + ((size_t)y * cursor_w + x) * 4);
    cursor_draws++;
}

/* ------------------------------------------------------------- shield bar ---
 * The shield of a player (`[Gameplay] Shield`, the SHIELD row of CUSTOM OPTIONS).
 * Its artwork is `assets\custom\shield_bar.png`: a sheet of one column and five rows
 * - Invul, Big, Medium, Small, None from the top - one 20x8 sprite each.  Where a bar
 * goes is decided by the shape of the picture:
 *
 *   16:9  the picture keeps the status panel at its original 320 pixels in the
 *         centre, so the 56 columns to either side of it are free: player 1's bar
 *         goes into the left margin, right next to the panel, and player 2's into the
 *         right one, mirrored.
 *    4:3  the picture is the viewport, so the bars go into its own top corners,
 *         SHIELD_PAD guest pixels in from the border: player 1's top left and player
 *         2's top right.  The sheet's frame is opaque and its interior clear, so the
 *         level shows through and nothing has to be cleared around them.
 *
 * The bar is drawn in the game's own palette, not in the sheet's fixed RGB: each
 * colour of the sheet is looked up in the palette the screen fades to (DGROUP:0x58c2)
 * and drawn with the value the displayed palette has for that entry.  The level
 * fades in from black by ramping its palette, so the bar brightens exactly like the
 * HUD beside it instead of popping in at full colour (and the same holds for the
 * fade-outs and the palette animations).
 *
 * Like the menu pointer it is composited into the frame DIB after the picture is
 * rendered, in guest pixels, so the single StretchBlt scales it with everything else
 * and nothing of it reaches guest RAM or the video card (docs/enhancements.md #8). */
#define SHIELD_FILE "assets\\custom\\shield_bar.png"
#define SHIELD_FRAMES 5
#define SHIELD_COLORS 32                 /* the sheet has nine, the rest is slack */
#define SHIELD_MAP_MAX 10                /* per-channel tolerance when matching a colour */
#define SHIELD_PAD 2                     /* 4:3: guest pixels to the viewport border */
static uint8_t *shield_slot;             /* per pixel: index into shield_color, 255 = clear */
static int      shield_w, shield_fh;
static int      shield_ok;
static unsigned long shield_draws;
static struct shield_color { uint8_t r, g, b; int pal; } shield_color[SHIELD_COLORS];
static int      shield_colors;
static uint8_t  shield_target[256 * 3];  /* the target palette the mapping was made for */

static void shield_load(void)
{
    int w = 0, h = 0;
    const char *used = NULL;
    uint8_t *px = artwork_load(getenv("TUBULAR_SHIELD"), SHIELD_FILE, TUBULAR_SHIELD_ID,
                               &w, &h, &used);
    if (!px) {
        printf("shield: cannot read %s, the status panel has no shield bar\n",
               used ? used : SHIELD_FILE);
        return;
    }
    if (w < 2 || w > 64 || h % SHIELD_FRAMES != 0 || h / SHIELD_FRAMES < 2) {
        printf("shield: %s is %dx%d, expected one column of %d rows\n",
               used, w, h, SHIELD_FRAMES);
        free(px);
        return;
    }
    shield_slot = (uint8_t *)malloc((size_t)w * (size_t)h);
    if (!shield_slot) {
        printf("shield: out of memory reading %s\n", used);
        free(px);
        return;
    }
    /* the distinct colours of the sheet, and which one each pixel uses */
    for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++) {
            const uint8_t *p = px + ((size_t)y * (size_t)w + (size_t)x) * 4;
            if (p[3] != 255) { shield_slot[(size_t)y * (size_t)w + (size_t)x] = 255; continue; }
            int c;
            for (c = 0; c < shield_colors; c++)
                if (shield_color[c].r == p[2] && shield_color[c].g == p[1] &&
                    shield_color[c].b == p[0]) break;
            if (c == SHIELD_COLORS) { shield_slot[(size_t)y * (size_t)w + (size_t)x] = 255; continue; }
            if (c == shield_colors) {
                shield_color[c].r = p[2];
                shield_color[c].g = p[1];
                shield_color[c].b = p[0];
                shield_color[c].pal = -1;
                shield_colors++;
            }
            shield_slot[(size_t)y * (size_t)w + (size_t)x] = (uint8_t)c;
        }
    free(px);                                /* only the slots and the colours are kept */
    shield_w = w;
    shield_fh = h / SHIELD_FRAMES;
    shield_ok = 1;
    printf("shield: %s, %dx%d per state, %d states, %d colours\n",
           used, shield_w, shield_fh, SHIELD_FRAMES, shield_colors);
}

/* Look every sheet colour up in the palette the picture is fading to and remember the
 * entry; the drawing then takes the displayed (possibly faded) value of it.  The
 * mapping is only redone when that palette changes, and only for colours the palette
 * actually contains (a colour without a close entry keeps its own RGB rather than
 * jumping to an unrelated one). */
static void shield_map_colours(void)
{
    uint8_t target[256 * 3];
    vga_target_palette(target);
    if (memcmp(target, shield_target, sizeof target) == 0) return;   /* same palette */
    int any = 0;
    for (int i = 0; i < 256 * 3; i++) if (target[i]) { any = 1; break; }
    if (!any) return;                       /* no palette programmed yet */
    memcpy(shield_target, target, sizeof target);
    for (int c = 0; c < shield_colors; c++) {
        int best = -1;
        long best_d = 0;
        for (int i = 0; i < 256; i++) {
            long dr = (long)target[i * 3 + 0] * 255 / 63 - shield_color[c].r;
            long dg = (long)target[i * 3 + 1] * 255 / 63 - shield_color[c].g;
            long db = (long)target[i * 3 + 2] * 255 / 63 - shield_color[c].b;
            long d = dr * dr + dg * dg + db * db;
            if (best < 0 || d < best_d) { best = i; best_d = d; }
        }
        if (best_d <= (long)SHIELD_MAP_MAX * SHIELD_MAP_MAX * 3)
            shield_color[c].pal = best;
    }
}

/* How far the picture has faded in, 0..63: the game ramps the uploaded palette toward
 * the target one, so the ratio of their totals is the fade the whole screen (the HUD
 * included) is going through.  Used for a sheet colour the palette has no close entry
 * for, so even such a colour still fades in with the picture. */
static int shield_fade_scale(void)
{
    uint8_t shown[256 * 3], target[256 * 3];
    vga_display_palette(shown);
    vga_target_palette(target);
    long s = 0, t = 0;
    for (int i = 0; i < 256 * 3; i++) { s += shown[i]; t += target[i]; }
    if (t <= 0) return 63;
    long f = s * 63 / t;
    return f > 63 ? 63 : (int)f;
}

/* One state at guest (x, y) of the DIB.  The sheet runs Invul, Big, Medium, Small,
 * None from the top and the setting counts from None = 0 upwards, so the row is
 * last - value.  The caller has checked that the sprite fits the picture. */
static void shield_draw_state(uint8_t *dst, int pitch, int x, int y, int value)
{
    uint8_t shown[256 * 3];
    int fade = 63;
    if (value < 0 || value >= SHIELD_FRAMES) value = 0;
    shield_map_colours();
    vga_display_palette(shown);
    const uint8_t *slot = shield_slot +
        (size_t)(SHIELD_FRAMES - 1 - value) * (size_t)shield_fh * (size_t)shield_w;
    for (int row = 0; row < shield_fh; row++)
        for (int col = 0; col < shield_w; col++) {
            int s = slot[(size_t)row * (size_t)shield_w + (size_t)col];
            if (s == 255) continue;
            uint8_t px[4];
            int p = shield_color[s].pal;
            if (p >= 0) {                    /* the colour the screen shows for that entry */
                px[0] = (uint8_t)(shown[p * 3 + 2] * 255 / 63);   /* B */
                px[1] = (uint8_t)(shown[p * 3 + 1] * 255 / 63);   /* G */
                px[2] = (uint8_t)(shown[p * 3 + 0] * 255 / 63);   /* R */
            } else {
                if (fade == 63) fade = shield_fade_scale();
                px[0] = (uint8_t)(shield_color[s].b * fade / 63);
                px[1] = (uint8_t)(shield_color[s].g * fade / 63);
                px[2] = (uint8_t)(shield_color[s].r * fade / 63);
            }
            px[3] = 255;
            dib_blend(dst, pitch, x + col, y + row, px);
        }
    shield_draws++;
}

/* One line whenever the bars appear or disappear: they only exist in a level (beside
 * the status panel of a 16:9 picture, in the top corners of a 4:3 one), so this is what
 * tells a menu or the intro from a level. */
static void shield_note_visible(int drawn, const struct geom *g, int split)
{
    static int last = -1;
    if (drawn == last) return;
    last = drawn;
    printf("shield: bars %s (picture %dx%d, panel row %d)\n",
           drawn ? "shown" : "cleared", g->gw, g->gh, split);
}

/* The rectangle a bar occupies, cleared to the black of the margin.  The picture is
 * redrawn under the bars every frame, but clearing first means a bar can never leave
 * anything of its own behind - not when the state changes (Invul -> None) and not when
 * the picture around it is wide for another reason. */
static void shield_clear(uint8_t *dst, int pitch, int x, int y)
{
    static const uint8_t black[4] = { 0, 0, 0, 255 };
    for (int row = 0; row < shield_fh; row++)
        for (int col = 0; col < shield_w; col++)
            dib_blend(dst, pitch, x + col, y + row, black);
}

/* Both bars.  `x0` is the DIB column of picture x = 0, `panel_y0` the DIB row of the
 * picture's row 0 in the status panel and `pf_y0` the same in the playfield: the two
 * differ in the capture smooth_present presents, which repeats the playfield's bottom
 * guard rows below the panel's first row.  In blit() all three are 0.  Returns 1 when
 * the bars were drawn. */
static int draw_shield_bars(uint8_t *dst, int pitch, const struct geom *g,
                            int x0, int panel_y0, int pf_y0, int split)
{
    if (!shield_ok || !wide_level_live() || split <= 0 || split >= g->gh) {
        shield_note_visible(0, g, split);
        return 0;
    }
    if (g->gw > GAME_W) {
        /* 16:9: the free columns beside the status panel */
        int margin = (g->gw - GAME_W) / 2;
        int gap = 2;                         /* between the bar and the panel */
        int y = g->gh - shield_fh;           /* flush with the panel's bottom rows */
        if (y < split) y = split;
        if (margin < shield_w + gap) {       /* no room beside the panel */
            shield_note_visible(0, g, split);
            return 0;
        }
        int x1 = x0 + margin - gap - shield_w;
        int x2 = x0 + margin + GAME_W + gap;
        shield_clear(dst, pitch, x1, panel_y0 + y);
        shield_clear(dst, pitch, x2, panel_y0 + y);
        /* what each player still has - the guest's own shield count, so the bar follows
         * every hit the game lets through (and stays on the Invul state there) */
        shield_draw_state(dst, pitch, x1, panel_y0 + y, shield_hud_state(0));
        shield_draw_state(dst, pitch, x2, panel_y0 + y, shield_hud_state(1));
    } else {
        /* 4:3: the picture is the viewport itself, so the bars are its top corners */
        if (g->gw < 2 * SHIELD_PAD + 2 * shield_w) {
            shield_note_visible(0, g, split);
            return 0;
        }
        int y = pf_y0 + SHIELD_PAD;
        shield_draw_state(dst, pitch, x0 + SHIELD_PAD, y, shield_hud_state(0));
        shield_draw_state(dst, pitch, x0 + g->gw - SHIELD_PAD - shield_w, y,
                          shield_hud_state(1));
    }
    shield_note_visible(1, g, split);
    return 1;
}

/* Letterbox bars: painted once per picture geometry (never per frame - a second
 * drawing operation next to a composition is what produced an occasional black
 * frame).  Returns the DC the picture has to be drawn into. */
static HDC blit_begin(const struct geom *g)
{
    HDC dc = GetDC(hwnd);
    if (g->dw < g->cw || g->dh < g->chh) {
        if (fill_every || !blit_fill_valid || blit_fill_w != g->cw || blit_fill_h != g->chh ||
            blit_fill_ox != g->ox || blit_fill_oy != g->oy ||
            blit_fill_dw != g->dw || blit_fill_dh != g->dh) {
            RECT client = { 0, 0, g->cw, g->chh };             /* letterbox bars */
            FillRect(dc, &client, (HBRUSH)GetStockObject(BLACK_BRUSH));
            blit_fill_w = g->cw; blit_fill_h = g->chh;
            blit_fill_ox = g->ox; blit_fill_oy = g->oy;
            blit_fill_dw = g->dw; blit_fill_dh = g->dh;
            blit_fill_valid = 1;
            blit_fills++;
        }
    } else {
        /* the picture covers the whole client (the wide title screen or the wide
         * playfield), so the bars of the last smaller picture are gone: a 4:3 picture
         * that follows has to paint them again, even when it lands on the exact same
         * rectangle as before - otherwise the margins keep the wide artwork it showed
         * (the menu's background around the level intro, a level around a card) */
        blit_fill_valid = 0;
    }
    SetStretchBltMode(dc, COLORONCOLOR);
    return dc;
}

/* Debug aid: TUBULAR_SHOT=prefix writes what the client actually shows after a compose -
 * the presentation itself, with the translation and the two regions - as
 * prefix_NNNN.ppm, at most one every 0.5 s and at most 12 of them, so it can be looked at
 * without a screenshot of the desktop (which needs the window on top). */
static void shot_client(HDC dc, const struct geom *g)
{
    static LONGLONG shot_last;
    static int shot_count;
    const char *prefix = getenv("TUBULAR_SHOT");
    if (!prefix || !*prefix || g->cw <= 0 || g->chh <= 0 || shot_count >= 12) return;
    LONGLONG now = qpc_now();
    if (shot_last && now - shot_last < qpc_units(500000.0)) return;
    shot_last = now;
    BITMAPINFO bi;
    memset(&bi, 0, sizeof bi);
    bi.bmiHeader.biSize = sizeof bi.bmiHeader;
    bi.bmiHeader.biWidth = g->cw;
    bi.bmiHeader.biHeight = -g->chh;                 /* top row first */
    bi.bmiHeader.biPlanes = 1;
    bi.bmiHeader.biBitCount = 32;
    bi.bmiHeader.biCompression = BI_RGB;
    void *bits = NULL;
    HDC mem = CreateCompatibleDC(dc);
    HBITMAP bmp = CreateDIBSection(dc, &bi, DIB_RGB_COLORS, &bits, NULL, 0);
    if (mem && bmp && bits) {
        HGDIOBJ old = SelectObject(mem, bmp);
        BitBlt(mem, 0, 0, g->cw, g->chh, dc, 0, 0, SRCCOPY);
        char path[MAX_PATH];
        snprintf(path, sizeof path, "%s_%04d.ppm", prefix, ++shot_count);
        FILE *f = fopen(path, "wb");
        if (f) {
            fprintf(f, "P6\n%d %d\n255\n", g->cw, g->chh);
            for (int y = 0; y < g->chh; y++)
                for (int x = 0; x < g->cw; x++) {
                    const uint8_t *q = (const uint8_t *)bits + ((size_t)y * g->cw + x) * 4;
                    uint8_t rgb[3] = { q[2], q[1], q[0] };
                    fwrite(rgb, 1, 3, f);
                }
            fclose(f);
        }
        SelectObject(mem, old);
    }
    if (bmp) DeleteObject(bmp);
    if (mem) DeleteDC(mem);
}

static void blit_end(HDC dc, const struct geom *g)
{
    shot_client(dc, g);
    ReleaseDC(hwnd, dc);
    last_dw = g->dw;
    last_dh = g->dh;
    if (blit_gw != g->gw || blit_gh != g->gh) last_gx = last_gy = -1;   /* mode changed */
    blit_rect.left = g->ox; blit_rect.top = g->oy;
    blit_rect.right = g->ox + g->dw; blit_rect.bottom = g->oy + g->dh;
    blit_gw = g->gw;
    blit_gh = g->gh;
    pic_rect = blit_rect;
    pic_gw = g->gw;
    pic_gh = g->gh;
    if (g->wide_title) {
        /* the guest's 320x200 menu sits in the middle of a 432x200 composition: the
         * pointer belongs to the menu's own rectangle, not to the whole picture */
        int left = g->ox + (int)((double)g->dw * TITLE_SHIFT_X / (double)TITLE_W + 0.5);
        int width = (int)((double)g->dw * GAME_W / (double)TITLE_W + 0.5);
        if (width < 1) width = 1;
        pic_rect.left = left;
        pic_rect.right = left + width;
        pic_gw = GAME_W;
        pic_gh = GAME_H;
    }
    unsigned long latched = vga_latch_count;
    if (latched != last_latched_seen) { blit_new_frames++; last_latched_seen = latched; }
    blit_count++;
    /* the presentation statistics only count the composes the presenter makes for a
     * refresh, not the ones a paint or a fullscreen switch asks for */
    if (present_timed) {
        present_timed = 0;
        if (!present_first_qpc) { present_first_qpc = qpc_now(); latch_base = vga_latch_count; }
        present_last_qpc = qpc_now();
        if (last_blit_qpc) {
            LONGLONG gap = present_last_qpc - last_blit_qpc;
            blit_gap_sum += gap;
            if (gap > blit_gap_max) blit_gap_max = gap;
            blit_gaps++;
        }
        last_blit_qpc = present_last_qpc;
    }
}

static void blit(void)
{
    struct geom g;
    EnterCriticalSection(&frame_lock);
    int w = 0, h = 0;
    if (!vga_frame_rgba(dib_bits, DIB_W * 4, &w, &h)) {
        LeaveCriticalSection(&frame_lock);
        return;
    }
    /* the 16:9 title screen: the guest's menu over the port's wide background */
    title_shift_x = 0;
    title_note(title_compose((uint8_t *)dib_bits, DIB_W * 4, &w, &h));
    if (!geom_compute(&g, w, h)) {
        LeaveCriticalSection(&frame_lock);
        return;
    }
    g.wide_title = title_picture_shown();
    draw_shield_bars((uint8_t *)dib_bits, DIB_W * 4, &g, 0, 0, 0, vga_split_row());
    draw_menu_cursor((uint8_t *)dib_bits, DIB_W * 4, &g);
    presented_serial = vga_latch_count;
    HDC dc = blit_begin(&g);
    StretchBlt(dc, g.ox, g.oy, g.dw, g.dh, memdc, 0, 0, g.gw, g.gh, SRCCOPY);
    blit_end(dc, &g);
    LeaveCriticalSection(&frame_lock);
    /* in the original mode this is what the smoothness statistic measures: the camera
     * of the picture that was just shown, quantised to the output pixel grid */
    if (smooth_mode == SMOOTH_ORIGINAL && measure_shown) {
        LONGLONG shown = measure_shown;
        EnterCriticalSection(&cam_lock);
        int n = cam_count < CAM_SLOTS ? cam_count : CAM_SLOTS;
        if (n >= 1 && cam_ring[((cam_head - 1) % CAM_SLOTS + CAM_SLOTS) % CAM_SLOTS].ok) {
            struct cam_frame *f = &cam_ring[((cam_head - 1) % CAM_SLOTS + CAM_SLOTS) % CAM_SLOTS];
            cam_note_step(f->cont, floor(f->cam_x * g.sx + 0.5), floor(f->cam_y * g.sy + 0.5),
                          (shown - f->qpc) > qpc_units(100000.0));
        }
        LeaveCriticalSection(&cam_lock);
        measure_shown = 0;
    } else {
        measure_shown = 0;
    }
}
/* [Video] Aspect changed in the CUSTOM OPTIONS page: the window thread resizes the
 * client (windowed) and repaints; the picture itself only changes when the guest
 * switches between a 320-wide menu and the 432-wide playfield. */
static void apply_aspect(int wide)
{
    wide = wide ? 1 : 0;
    if (wide == aspect_now) return;
    aspect_now = wide;
    resize_client_for_aspect(wide);
    blit_force_fill();
    blit();
}

/* -------------------------------------------------- the interpolated present ---
 * Choose the latched picture whose camera is nearest to the one the refresh should
 * show, put it in the DIB and draw it as two rectangles: the playfield (guard band
 * included) slid by the fraction of a guest pixel the camera has moved, and the status
 * panel exactly where the line compare split puts it.  Both rectangles are clipped to
 * fixed areas, so the boundary between them never moves and no pixel of the client is
 * left undrawn.
 *
 * The translation is computed in *physical* pixels from the two camera positions
 * rounded once each (`round(cam * scale)`), never accumulated, so a long slow scroll
 * cannot drift: what the eye sees is the camera's own position, quantised to the
 * output pixel grid - at 7x scaling that is 1/7 of a guest pixel.
 *
 * Returns 0 when there is nothing to interpolate (a menu, the 640x480 intro, a mode
 * change), and the caller presents the latched picture as it always did. */
static int smooth_present(LONGLONG shown, struct geom *g, LONGLONG *latch_out)
{
    struct cam_frame *f[CAM_SLOTS];
    int n, tex = 0, tx = 0, ty = 0;
    double cx, cy;
    double pos_x, pos_y;
    int pf_h, gx, gy, cw, chh, split;
    LONGLONG target = shown;

    if (!memdc) return 0;
    /* The port's menu cursor points at rows of a fixed 320x200 screen, so a menu with
     * the cursor up is presented as the whole latched picture: sliding it by the camera
     * (which a menu does not have) could move the rows out from under the pointer.  The
     * caller then uses blit(), which draws the cursor over it. */
    if (overlay_cursor_active()) return 0;
    EnterCriticalSection(&cam_lock);
    n = cam_count < CAM_SLOTS ? cam_count : CAM_SLOTS;
    for (int k = 0; k < n; k++)
        f[k] = &cam_ring[((cam_head - 1 - k) % CAM_SLOTS + CAM_SLOTS) % CAM_SLOTS];
    if (n < 1 || !f[0]->ok) { LeaveCriticalSection(&cam_lock); return 0; }
    /* the guest clock this refresh belongs to */
    LONGLONG now_v = shown - cam_off;
    if (smooth_mode == SMOOTH_EXTRAPOLATED) {
        if (n >= 2 && f[0]->ok && f[1]->ok && f[0]->vqpc > f[1]->vqpc &&
            f[0]->serial == f[1]->serial + 1) {
            /* predict at most one guest tick ahead of the newest picture */
            LONGLONG t = now_v;
            if (t > f[0]->vqpc + cam_delay) t = f[0]->vqpc + cam_delay;
            target = t;
            cam_fit(f, n, t, &cx, &cy);
            double h = (double)(t - f[0]->vqpc);
            cam_pred_px = cx;
            cam_pred_py = cy;
            cam_pred_vx = h > 0.0 ? (cx - f[0]->cam_x) / h : 0.0;
            cam_pred_vy = h > 0.0 ? (cy - f[0]->cam_y) / h : 0.0;
            cam_pred_t = f[0]->vqpc;
        } else {
            target = f[0]->vqpc;
            cx = f[0]->cam_x;
            cy = f[0]->cam_y;
        }
        tex = 0;
    } else {
        target = now_v - cam_delay;
        int lo = -1;
        for (int k = 0; k < n; k++)
            if (f[k]->ok && f[k]->vqpc <= target) { lo = k; break; }
        /* lo == 0 means the aim time has slipped just past the newest picture: the fit
         * still answers for it (a fraction of a guest pixel ahead), which is far better
         * than holding the picture still for one refresh and jumping after it. */
        int usable = lo > 0
                     ? (f[lo - 1]->ok && f[lo - 1]->serial == f[lo]->serial + 1)
                     : lo == 0;
        if (usable) {
            struct cam_frame *a = f[lo > 0 ? lo : 0], *bb = f[lo > 0 ? lo - 1 : 0];
            /* fit through the corners of the staircase, which lie on the real motion */
            cam_fit(f, n, target, &cx, &cy);
            /* The fit may not wander further from the two surrounding samples than
             * those samples are quantised themselves (half a guest pixel), so a stop or
             * a turn cannot be overshot while slow motion keeps its even velocity. */
            double lox = (a->cam_x < bb->cam_x ? a->cam_x : bb->cam_x) - 0.5;
            double hix = (a->cam_x > bb->cam_x ? a->cam_x : bb->cam_x) + 0.5;
            double loy = (a->cam_y < bb->cam_y ? a->cam_y : bb->cam_y) - 0.5;
            double hiy = (a->cam_y > bb->cam_y ? a->cam_y : bb->cam_y) + 0.5;
            if (cx < lox) cx = lox;
            if (cx > hix) cx = hix;
            if (cy < loy) cy = loy;
            if (cy > hiy) cy = hiy;
            tex = lo > 0 ? lo - 1 : 0;    /* show the newer picture, slid back */
        } else {
            tex = lo < 0 ? n - 1 : lo;    /* nothing to interpolate: show it as it is */
            cx = f[tex]->cam_x;
            cy = f[tex]->cam_y;
        }
    }
    /* the texture has to have the same framing as the newest picture, and its pixels
     * have to have been captured (a picture latched before the mode switched to a
     * smooth one carries the camera but no image) */
    if (!f[tex]->have_px || f[tex]->split != f[0]->split ||
        f[tex]->w != f[0]->w || f[tex]->h != f[0]->h) {
        LeaveCriticalSection(&cam_lock);
        return 0;
    }
    /* keep the slide inside the guard band that was actually captured.  An estimate that
     * far from the picture's own camera is a broken sample, so the picture is shown as it
     * was latched instead of slid to the limit of the guard. */
    if (fabs(cx - f[tex]->cam_x) > CAM_GUARD) {
        cx = f[tex]->cam_x;
        cam_clamped++;
    }
    if (fabs(cy - f[tex]->cam_y) > CAM_GUARD) {
        cy = f[tex]->cam_y;
        cam_clamped++;
    }
    pos_x = floor(cx * g->sx + 0.5);
    pos_y = floor(cy * g->sy + 0.5);
    tx = (int)(floor(f[tex]->cam_x * g->sx + 0.5) - pos_x);
    ty = (int)(floor(f[tex]->cam_y * g->sy + 0.5) - pos_y);
    if (tx > CAM_GUARD * g->sx) tx = (int)(CAM_GUARD * g->sx);
    if (tx < -CAM_GUARD * g->sx) tx = -(int)(CAM_GUARD * g->sx);
    if (ty > CAM_GUARD * g->sy) ty = (int)(CAM_GUARD * g->sy);
    if (ty < -CAM_GUARD * g->sy) ty = -(int)(CAM_GUARD * g->sy);

    /* the geometry has to be the one of the capture actually presented: the guest can
     * latch a frame of another width while this compose runs, and the bars are placed
     * from the picture size */
    if (g->gw != f[tex]->w || g->gh != f[tex]->h) {
        struct geom prev = *g;
        if (!geom_compute(g, f[tex]->w, f[tex]->h)) *g = prev;
    }
    cw = f[tex]->cap_w;
    chh = f[tex]->cap_h;
    split = f[tex]->split;
    for (int r = 0; r < chh; r++)
        memcpy((uint8_t *)dib_bits + (size_t)r * (DIB_W * 4),
               f[tex]->px + (size_t)r * (VGA_CAP_MAX_W * 4), (size_t)cw * 4);
    /* the bars sit in the capture's panel rows, at the capture's guard columns; the
     * 4:3 ones are drawn into the playfield and slide with it, like the level under
     * them */
    draw_shield_bars((uint8_t *)dib_bits, DIB_W * 4, g, CAM_GUARD, 2 * CAM_GUARD,
                     CAM_GUARD, split);
    *latch_out = f[tex]->qpc;
    presented_serial = f[tex]->serial;
    cam_note_step(f[tex]->cont, pos_x, pos_y, (shown - f[0]->qpc) > qpc_units(100000.0));
    if (present_log)
        printf("slide %lu shown=%lld tex=%lu latch=%lld px=%.2f py=%.2f cam=%.2f,%.2f "
               "camera_age=%.1f us ev=%d\n",
               blit_count + 1, (long long)shown, f[tex]->serial, (long long)f[tex]->qpc,
               pos_x, pos_y, cx, cy, qpc_micros(shown - cam_off - target), cam_last_events);
    LeaveCriticalSection(&cam_lock);

    /* the two rectangles */
    gx = (int)floor(CAM_GUARD * g->sx + 0.5);
    gy = (int)floor(CAM_GUARD * g->sy + 0.5);
    pf_h = (int)floor(split * g->sy + 0.5);
    HDC dc = blit_begin(g);
    int pf_w = g->dw;
    int src_pf_h = split + 2 * CAM_GUARD;
    SelectClipRgn(dc, NULL);
    IntersectClipRect(dc, g->ox, g->oy, g->ox + pf_w, g->oy + pf_h);
    StretchBlt(dc, g->ox - gx + tx, g->oy - gy + ty,
               (int)floor(cw * g->sx + 0.5), (int)floor(src_pf_h * g->sy + 0.5),
               memdc, 0, 0, cw, src_pf_h, SRCCOPY);
    int panel_src_y = src_pf_h;
    int panel_src_h = chh - src_pf_h;
    if (panel_src_h > 0) {
        SelectClipRgn(dc, NULL);
        IntersectClipRect(dc, g->ox, g->oy + pf_h, g->ox + pf_w, g->oy + g->dh);
        /* the panel starts past the capture's guard band: it must not move, so its guard
         * columns are skipped rather than blitted */
        StretchBlt(dc, g->ox, g->oy + pf_h, pf_w, g->dh - pf_h,
                   memdc, CAM_GUARD, panel_src_y, f[tex]->w, panel_src_h, SRCCOPY);
    }
    SelectClipRgn(dc, NULL);
    blit_end(dc, g);
    cam_presents++;
    return 1;
}



/* The camera of a latched picture is quantised twice: to whole guest pixels and to
 * whole guest ticks, and the game's scroll is slower than one pixel per tick, so the
 * samples read 108, 109, 109, 110, 110 - a staircase.  Fitting a line through *all* of
 * them follows the staircase itself, which is exactly the uneven velocity this change
 * is meant to remove.  The corners of the staircase are different: the camera changed
 * at that tick, so the corner lies exactly on the motion behind it.  A line through the
 * corners is therefore the camera's real position and velocity, and it is evaluated for
 * the aim time and clamped to within half a pixel of the two surrounding samples, so a
 * stop or a turn cannot be overshot.  The two axes are fitted separately: a camera that
 * moves diagonally steps its x and its y at different ticks, and mixing them would put
 * half the corners into the wrong phase. */
static double cam_axis_fit(struct cam_frame **f, int n, int axis, LONGLONG at)
{
    double sx = 0, sxx = 0, sy = 0, sxy = 0;
    int m = 0;
    for (int k = 0; k + 1 < n && m < CAM_FIT; k++) {
        if (!f[k]->ok || !f[k + 1]->ok) break;
        double v = axis ? f[k]->cam_y : f[k]->cam_x;
        double p = axis ? f[k + 1]->cam_y : f[k + 1]->cam_x;
        if (v == p) continue;            /* inside a step of the staircase */
        double t = (double)(f[k]->vqpc - at);
        sx += t;
        sxx += t * t;
        sy += v;
        sxy += t * v;
        m++;
    }
    double hold = floor((axis ? f[0]->cam_y : f[0]->cam_x) + 0.5);
    if (axis == 0) cam_last_events = m;
    if (m < 2) return hold;              /* standing still, or just started moving */
    double mean_t = sx / (double)m, mean_y = sy / (double)m;
    double den = (double)m * sxx - sx * sx;
    double b = den != 0.0 ? ((double)m * sxy - sx * sy) / den : 0.0;
    return mean_y - b * mean_t;
}

static void cam_fit(struct cam_frame **f, int n, LONGLONG at, double *out_x, double *out_y)
{
    *out_x = cam_axis_fit(f, n, 0, at);
    *out_y = cam_axis_fit(f, n, 1, at);
}

/* the camera advance one present makes, in physical pixels: the number that tells
 * smooth scrolling from juddering, per axis.  A present that repeats a picture the
 * guest stopped updating is not part of the measurement - there is no motion to be
 * smooth about. */
struct cam_stats {
    double sum, sq, min, max;
    unsigned long n, off1;
};
static struct cam_stats cam_step[2];
static double cam_prev_pos[2];
static int    cam_stat_have;

/* A step only means something when the picture just shown continues the one before it:
 * across a chain reset, a level change or the fast-forward the camera teleports, and
 * counting that as a presentation step would swamp the measurement. */
static void cam_note_step(int continuous, double pos_x, double pos_y, int idle)
{
    double p[2] = { pos_x, pos_y };
    for (int axis = 0; axis < 2; axis++) {
        if (cam_stat_have && continuous && !idle) {
            double adv = p[axis] - cam_prev_pos[axis];
            struct cam_stats *s = &cam_step[axis];
            if (adv >= -400.0 && adv <= 400.0) {
                double mean = s->n ? s->sum / (double)s->n : adv;
                s->sum += adv;
                s->sq += adv * adv;
                if (!s->n || adv < s->min) s->min = adv;
                if (!s->n || adv > s->max) s->max = adv;
                if (fabs(adv - mean) > 1.5) s->off1++;
                s->n++;
            }
        }
        cam_prev_pos[axis] = p[axis];
    }
    cam_stat_have = 1;
}

/* wrap a coordinate delta into (-period/2, period/2]: the camera's x repeats every
 * screen width and its row every level height, so a wrap reads as the small step it is
 * on screen */
static int cam_wrap(long v, int period)
{
    long r = v % period;
    if (r < 0) r += period;
    if (r > period / 2) r -= period;
    return (int)r;
}

/* The distance between the game's two playfield buffers, measured rather than assumed:
 * a picture that swapped buffers differs from the one before it by that distance plus the
 * scroll step of the tick, so the median of the recent measurements is the distance. */
#define CAM_SWAP_N ((int)(sizeof cam_swap_seen / sizeof cam_swap_seen[0]))
static void cam_note_swap(long mag)
{
    cam_swap_seen[cam_swap_next] = mag;
    cam_swap_next = (cam_swap_next + 1) % CAM_SWAP_N;
    if (cam_swap_count < CAM_SWAP_N) cam_swap_count++;
    long v[CAM_SWAP_N];
    for (int i = 0; i < cam_swap_count; i++) v[i] = cam_swap_seen[i];
    for (int i = 1; i < cam_swap_count; i++) {           /* the list is 16 long at most */
        long k = v[i];
        int j = i - 1;
        while (j >= 0 && v[j] > k) { v[j + 1] = v[j]; j--; }
        v[j + 1] = k;
    }
    cam_swap_off = cam_swap_count >= 3 ? v[cam_swap_count / 2] : 0;
}

static void cam_forget_swap(void)
{
    cam_swap_off = 0;
    cam_swap_count = 0;
    cam_swap_next = 0;
}

/* The machine is rebooted between PART1's logo screen and the game (guest_main), so
 * the guest clock and the latch counter start over: nothing of the samples, the
 * wall/guest offset or the interpolation chain of the program that just exited may be
 * used for the new one. */
static void cam_forget_all(void)
{
    EnterCriticalSection(&cam_lock);
    cam_head = 0;
    cam_count = 0;
    cam_have_prev = 0;
    cam_prev_ok = 0;
    cam_off_valid = 0;
    cam_pred_t = 0;
    title_latch = 0;
    title_menu_up = 0;
    cam_forget_swap();
    cam_resets++;
    LeaveCriticalSection(&cam_lock);
}

/* The guest called us from its retrace latch: a fresh frame is in the snapshot.  The
 * capture is taken here, on the guest thread, so it is exactly the picture the beam
 * found - and only once per guest frame, not once per refresh. */
static void frame_latched(void)
{
    LONGLONG now = qpc_now();
    latch_qpc = now;
    if (!latch_first_qpc) latch_first_qpc = now;
    latch_last_qpc = now;
    /* One guest tick of delay makes both surrounding pictures available; 1.5 ms more
     * keeps that true while the smoothed wall/guest offset is a little off, and costs
     * nothing visible. */
    cam_delay = qpc_units(vga_frame_period() * 1e6 + 1500.0);
    LONGLONG vnow = (LONGLONG)(guest_time_fine() * perf_freq + 0.5);
    /* The picture itself is only captured in the interpolating modes; the camera is
     * sampled in every mode, because the smoothness statistic has to be comparable
     * between them.  Nothing at all is sampled while --fast-until runs the guest
     * unpaced: the fast-forward is not limited by presentation work. */
    if (!(g_pace_after_frames && machine_frames() < g_pace_after_frames)) {
        int pixels = smooth_mode != SMOOTH_ORIGINAL;
        struct cam_frame *f = &cam_ring[cam_head % CAM_SLOTS];
        struct vga_capture cap;
        LONGLONG began = qpc_now();
        /* the smoothed wall-minus-guest offset this picture is placed on.  The pacing
         * that keeps the guest clock on the wall clock corrects in milliseconds, so the
         * raw offset swings by a few of them - a third of a guest pixel - while the two
         * clocks themselves run at the same rate.  The filter is deliberately long
         * (about a second) and snaps only on a real change, so the interpolation sees a
         * clock running at the guest's own even pace. */
        LONGLONG off = now - vnow;
        if (!cam_off_valid || cam_off - off > qpc_units(30000.0) || off - cam_off > qpc_units(30000.0)) {
            cam_off = off;
            cam_off_valid = 1;
        } else {
            cam_off += (off - cam_off) / 64;
        }
        if (vga_capture_frame(pixels ? f->px : NULL, VGA_CAP_MAX_W * 4, CAM_GUARD, &cap)) {
            f->serial = vga_latch_count;
            f->qpc = now;
            f->vqpc = vnow;
            f->w = cap.w;
            f->h = cap.h;
            f->split = cap.split;
            f->cap_w = cap.cap_w;
            f->cap_h = cap.cap_h;
            /* Continuity.  The game double buffers the playfield: consecutive pictures
             * live in two buffers a whole number of level rows apart, so a raw row delta
             * of that size is no motion at all.  The distance is a property of the level's
             * buffer layout and the raw delta is that distance plus the scroll step of the
             * tick, so it is measured from the pictures themselves and the *median* of the
             * recent measurements is taken: while the camera scrolls vertically the deltas
             * are the distance +- 1 or +- 2, and a single wrong value would turn into a
             * phantom one-row scroll every frame (the two buffers alternate every frame).
             * The camera's x wraps at the screen width, a step larger than a scroll is a
             * jump (a transition, a teleport, a mode change) that must not be slid. */
            int ok = 0;
            if (cam_prev_split != cap.split) cam_forget_swap();
            cam_swap_split = cap.split;
            if (cam_have_prev && cam_prev_ok && cam_prev_serial + 1 == f->serial &&
                cam_prev_split == cap.split) {
                long dyr = (long)cap.cam_y - cam_prev_rawy;
                int dx = cam_wrap((long)cap.cam_x - (long)cam_prev_x, cap.w);
                int dy;
                if (dyr >= -CAM_MAX_STEP && dyr <= CAM_MAX_STEP) {
                    dy = (int)dyr;
                } else {
                    if (labs(dyr) >= 50) cam_note_swap(labs(dyr));
                    if (cam_swap_off && labs(labs(dyr) - cam_swap_off) <= CAM_MAX_STEP)
                        dy = (int)(dyr > 0 ? dyr - cam_swap_off : dyr + cam_swap_off);
                    else
                        dy = CAM_MAX_STEP + 1;        /* a jump: break the chain */
                }
                if (abs(dx) <= CAM_MAX_STEP && abs(dy) <= CAM_MAX_STEP) {
                    f->cam_x = cam_prev_x + dx;
                    f->cam_y = cam_prev_y + dy;
                    ok = 1;
                }
            }
            if (!ok) {
                f->cam_x = (double)cap.cam_x;
                f->cam_y = (double)cap.cam_y;
                cam_resets++;
            }
            f->ok = 1;
            f->cont = ok;
            /* how far the extrapolating presenter's prediction for this picture was off;
             * a picture that broke the chain is a jump, not a prediction miss */
            if (ok && cam_pred_t && f->vqpc > cam_pred_t) {
                double h = (double)(f->vqpc - cam_pred_t);
                double px = cam_pred_px + cam_pred_vx * h;
                double py = cam_pred_py + cam_pred_vy * h;
                double err = fabs(px - f->cam_x) + fabs(py - f->cam_y);
                if (err < 20.0) {
                    cam_pred_err_sum += err;
                    if (err > cam_pred_err_max) cam_pred_err_max = err;
                    cam_pred_err_n++;
                }
                cam_pred_t = 0;
            } else if (!ok) {
                cam_pred_t = 0;
            }
            cam_prev_x = f->cam_x;
            cam_prev_y = f->cam_y;
            cam_prev_rawy = (long)cap.cam_y;
            cam_prev_serial = f->serial;
            cam_prev_split = cap.split;
            cam_prev_ok = 1;
            cam_have_prev = 1;
            f->have_px = pixels;
            if (pixels) {
                cam_capture_sum += qpc_now() - began;
                if (qpc_now() - began > cam_capture_max) cam_capture_max = qpc_now() - began;
                cam_capture_n++;
            }
        } else {
            /* not a scrolled playfield (a menu, the 640x480 intro, a mode change): the
               chain is broken and the picture is presented as latched */
            f->ok = 0;
            f->cont = 0;
            f->serial = vga_latch_count;
            f->qpc = now;
            cam_have_prev = 0;
            cam_prev_ok = 0;
        }
        EnterCriticalSection(&cam_lock);
        cam_head++;
        if (cam_count < CAM_SLOTS) cam_count++;
        LeaveCriticalSection(&cam_lock);
    } else {
        cam_have_prev = 0;               /* never interpolate across a stretch that was
                                            captured not at all (or unpaced) */
        cam_prev_ok = 0;
        cam_off_valid = 0;               /* the pacing restart moves the offset */
    }
    SetEvent(frame_event);
}

/* ------------------------------------------------------ the refresh grid --- */
/* The guest latches a picture once per emulated vertical retrace, 70.09 times a
 * second, and the window can only show what the compositor refreshes - 60 times a
 * second on a 60 Hz screen, 144 on a 144 Hz one.  Presenting on the latch event (as
 * this thread first did) decides *which* picture a refresh gets from where the two
 * clocks happen to be when a blocking DwmFlush() returns, and it composes as early as
 * possible after a latch instead of as late as possible before the refresh, so the
 * picture on screen is up to a whole guest frame older than the one that existed at
 * the refresh.
 *
 * The presenter therefore walks the compositor's own refresh grid: DWM says when the
 * next vertical blank is due (qpcVBlank/qpcRefreshPeriod), the thread sleeps until
 * `lead` before it - the measured cost of one compose - and blits the newest latched
 * picture there.  A refresh that has no newer picture is skipped, so the loop also
 * does the right thing on a screen faster than the game: every guest picture is shown
 * once, on a refresh boundary, and a slow screen shows the state nearest to each of
 * its refreshes.  Nothing in the machine changes; this is presentation only. */
static LONGLONG qpc_now(void)
{
    LARGE_INTEGER q;
    QueryPerformanceCounter(&q);
    return q.QuadPart;
}

static LONGLONG qpc_units(double micros)
{
    return (LONGLONG)(micros * perf_freq / 1e6 + 0.5);
}

static double qpc_micros(LONGLONG units)
{
    return (double)units * 1e6 / perf_freq;
}

/* one compositor refresh in QPC units, 0 when DWM does not tell us */
static LONGLONG compositor_period(void)
{
    DWM_TIMING_INFO ti;
    memset(&ti, 0, sizeof ti);
    ti.cbSize = sizeof ti;
    if (FAILED(DwmGetCompositionTimingInfo(hwnd, &ti))) return 0;
    if ((LONGLONG)ti.qpcRefreshPeriod < qpc_units(2000.0)) return 0;   /* implausible */
    return (LONGLONG)ti.qpcRefreshPeriod;
}

/* QPC time of the next refresh DWM will compose, 0 when it does not tell us */
static LONGLONG refresh_grid(LONGLONG period)
{
    DWM_TIMING_INFO ti;
    LONGLONG now = qpc_now();
    memset(&ti, 0, sizeof ti);
    ti.cbSize = sizeof ti;
    if (FAILED(DwmGetCompositionTimingInfo(hwnd, &ti)) || !ti.qpcVBlank) return 0;
    LONGLONG vb = (LONGLONG)ti.qpcVBlank;
    if (vb > now) vb -= period;                 /* a prediction, not a blank: step back */
    return vb + ((now - vb) / period + 1) * period;
}

/* Sleep() only has a timer-tick resolution (1 ms here), so the last stretch to a
 * deadline is a yield loop: a thousand microseconds of it is cheap next to a 16.7 ms
 * refresh and keeps the compose where it belongs. */
static void sleep_until(LONGLONG t, volatile int *keep_running)
{
    for (;;) {
        LONGLONG left = t - qpc_now();
        if (left <= 0) return;
        if (!keep_running || *keep_running) {
            double us = qpc_micros(left);
            if (us > 2000.0) Sleep((DWORD)(us / 1000.0 - 1.0));
            else SwitchToThread();
        } else {
            return;
        }
    }
}

/* the longest of the last few composes, which is what `lead` has to cover; an
 * all-time maximum would keep a single hiccup (the first blit after a mode change)
 * in the lead for the rest of the run and waste the freshness the loop is for */
#define WORK_RING 32
static LONGLONG work_ring[WORK_RING];
static int      work_pos;

static LONGLONG work_lead(void)
{
    LONGLONG m = 0;
    for (int i = 0; i < WORK_RING; i++) if (work_ring[i] > m) m = work_ring[i];
    /* the blit has to be *in* the compositor's frame, not merely started: leave room
     * for the compositor to pick the surface up before its own deadline */
    return qpc_units(qpc_micros(m) + 1500.0);
}

/* Bookkeeping for one present: `work` is what composing cost, `shown` is when the
 * compositor puts it on the screen and `latch` when the guest produced that picture.
 * `shown - latch` is the number that matters - how much older than the machine the
 * picture is when the eye sees it - not how long the blit itself took. */
static void record_present(LONGLONG work, LONGLONG shown, LONGLONG latch)
{
    work_ring[work_pos++ & (WORK_RING - 1)] = work;
    present_work_sum += work;
    if (work > present_work_max) present_work_max = work;
    LONGLONG stale = latch ? shown - latch : 0;
    /* only a picture that is appearing for the first time says anything about how old
     * the state on screen is; a refresh that repeats it (a screen faster than the game,
     * or a stalled guest) would only inflate the average */
    if (presented_serial != presented_serial_prev) {
        presented_serial_prev = presented_serial;
        if (stale > 0) {
            present_age_sum += stale;
            if (stale > present_age_max) present_age_max = stale;
            present_ages++;
        }
    }
    if (present_log) {
        printf("present %lu shown=%lld work=%.0f us stale=%.0f us period=%.0f us\n",
               blit_count, (long long)shown, qpc_micros(work), qpc_micros(stale),
               qpc_micros(present_period));
        fflush(stdout);
    }
}

/* the work the presenter does on its own beat, whatever present path is in use: the
 * gameport is sampled by its own thread (joy_main), and the CUSTOM OPTIONS page's
 * display setting is followed within one refresh */
static void present_services(void)
{
    if (settings_fullscreen() != fullscreen_now && !fullscreen_posted) {
        fullscreen_posted = 1;
        PostMessage(hwnd, WM_APP_FULLSCREEN, (WPARAM)settings_fullscreen(), 0);
    }
    if (settings_aspect() != aspect_now && !aspect_posted) {
        aspect_posted = 1;
        PostMessage(hwnd, WM_APP_ASPECT, (WPARAM)settings_aspect(), 0);
    }
    /* the window scale of [Video] Scale; --scale overrides it for this run */
    int want_scale = scale_cli > 0 ? scale_cli : settings_scale();
    if (want_scale < 1) want_scale = 1;
    if (want_scale != scale && !scale_posted) {
        scale_posted = 1;
        PostMessage(hwnd, WM_APP_SCALE, (WPARAM)want_scale, 0);
    }
}

/* the presentation mode follows [Video] Motion, so the CUSTOM OPTIONS page switches it
 * within one refresh; a switch starts a fresh interpolation chain so nothing is slid
 * across the change */
static int smooth_override = -1;         /* --smooth / TUBULAR_SMOOTH: ignore the file */
static void smooth_follow_setting(void)
{
    int m = smooth_override >= 0 ? smooth_override : settings_motion();
    if (m == smooth_mode) return;
    smooth_mode = m;
    cam_have_prev = 0;
    cam_prev_ok = 0;
    cam_resets++;
}

/* One compose for the refresh at `shown`.  Returns 1 when the interpolating path drew
 * the picture, 0 when there is nothing to interpolate and the caller has to present the
 * latched picture as it is.  `latch` is updated to the frame that was actually shown,
 * which is what the picture-age statistic has to measure. */
static int present_one(LONGLONG shown, LONGLONG *latch)
{
    struct geom g;
    if (smooth_mode == SMOOTH_ORIGINAL) return 0;
    /* In 16:9 only the wide playfield has a camera to follow: a 320x200 picture is a
     * menu or a cinematic, and it is what blit() composes the wide title screen into. */
    if (settings_aspect() && vga_width() == GAME_W && vga_height() == GAME_H) return 0;
    EnterCriticalSection(&frame_lock);
    if (!geom_compute(&g, vga_width(), vga_height())) {
        LeaveCriticalSection(&frame_lock);
        return 0;
    }
    int drew = smooth_present(shown, &g, latch);
    LeaveCriticalSection(&frame_lock);
    return drew;
}

static DWORD WINAPI render_main(LPVOID arg)
{
    (void)arg;
    timeBeginPeriod(1);                  /* Sleep() in milliseconds, not timer ticks */
    present_period = present_legacy ? 0 : compositor_period();
    LONGLONG target = 0;                 /* the refresh this iteration fills */
    while (render_run) {
        smooth_follow_setting();
        /* while --fast-until runs the guest unpaced, do not present: the blit and the
         * deadline sleep would limit it to the compositor rate, which is exactly what
         * the fast-forward is for.  The services still run, so a key scheduled in that
         * stretch lands and the display setting is still followed. */
        if (g_pace_after_frames && machine_frames() < g_pace_after_frames) {
            present_services();
            Sleep(5);
            continue;
        }
        LONGLONG period = present_period;
        if (!period) {                   /* no timing info: follow the latch (old way) */
            if (WaitForSingleObject(frame_event, 100) != WAIT_OBJECT_0) continue;
            if (!render_run) break;
            present_services();
            LONGLONG latch = latch_qpc;
            LONGLONG began = qpc_now();
            present_timed = 1;
            present_one(qpc_now(), &latch);
            DwmFlush();
            record_present(qpc_now() - began, qpc_now(), latch);
            if (!present_legacy) present_period = compositor_period();
            continue;
        }

        /* Our own grid carries the deadline; DWM's vblank count only re-anchors it when
         * the two have drifted apart (a mode change, a resize, a refresh we missed).
         * Taking the target from qpcVBlank every frame instead lets DWM's prediction
         * wiggle, which composes twice into one refresh and leaves the next one empty. */
        LONGLONG ref = refresh_grid(period);
        if (!target || target < qpc_now() - period / 2) {
            target = ref ? ref : qpc_now() + period;
        }
        else if (ref && (ref - target > qpc_units(2000.0) || target - ref > qpc_units(2000.0))) {
            target = ref;                /* more than 2 ms out of phase: follow DWM */
        }
        LONGLONG lead = work_lead();
        if (lead > period / 2) lead = period / 2;
        LONGLONG wake = target - lead;

        /* wait for the guest's next picture, but never past the refresh deadline; the
         * background services run here, on the same beat as the picture */
        while (qpc_now() < wake && render_run) {
            LONGLONG left = wake - qpc_now();
            DWORD ms = (DWORD)(qpc_micros(left) / 1000.0);
            if (ms > 20) ms = 20;        /* re-check the grid now and then */
            if (WaitForSingleObject(frame_event, ms) == WAIT_OBJECT_0) {
                if (!render_run) break;
                present_services();
            }
        }
        if (!render_run) break;

        if (smooth_mode == SMOOTH_ORIGINAL && vga_latch_count == last_latched_seen) {
            present_skipped++;           /* refresh faster than the game: nothing newer */
            sleep_until(target, &render_run);
            target += period;
            continue;
        }

        sleep_until(wake, &render_run);
        LONGLONG latch = latch_qpc;
        LONGLONG began = qpc_now();
        present_timed = 1;
        int drew = present_one(target, &latch);
        if (!drew && vga_latch_count == last_latched_seen) {
            /* nothing interpolatable and no newer picture: let this refresh pass */
            present_skipped++;
            target += period;
            continue;
        }
        if (!drew) { measure_shown = target; blit(); }
        LONGLONG work = qpc_now() - began;
        if (qpc_now() > target) {        /* the compose missed this refresh */
            present_late++;
            target += period;
        }
        LONGLONG shown = target;         /* the compositor shows it at this refresh */
        if (last_shown && shown - last_shown > period + period / 2) present_missed++;
        last_shown = shown;
        target += period;
        DwmFlush();                      /* ... and this returns once it did */
        record_present(work, shown, latch);
    }
    timeEndPeriod(1);
    return 0;
}

static DWORD WINAPI guest_main(LPVOID arg)
{
    (void)arg;
    dos_set_install_root(install_path);
    dos_set_save_root(save_path);
    music_set_root(music_path);
    g_wall_clock = 1;                    /* real time, the game's own speed */
    if (!mute) sound_start_playback();

    /* TUBWORLD.BAT ran PART1 first: the publisher's logo screen (LG01.DAT / LG02.DAT
     * in mode 12h), which exits by itself, and then the game.  The window does the
     * same, in one process - machine_reboot() resets the machine in between - so the
     * logos show up on every start, as they did on a 1994 PC.  --no-logo skips them. */
    int tried_logo = 0;
    if (run_logo && logo_image_path[0] && guest_program_available(1)) {
        tried_logo = 1;
        guest_program_select(1);
        printf("frontend: PART1 (%s) runs first\n", base_name(logo_image_path));
        joy_logo = 1;                   /* pad buttons and the left mouse button send Escape */
        joy_hold = 0;                   /* PART1 has no gameport probe to protect */
        if (boot_program(logo_image_path, logo_layout_path, 0x1000, 0) != 0) {
            fprintf(stderr, "frontend: cannot boot %s - starting the game directly\n",
                    logo_image_path);
        } else {
            machine_run();
            if (!IsWindow(hwnd)) return 0;   /* the window was closed while the logo played */
            printf("frontend: PART1 exited, rebooting into PART2\n");
            /* the new program starts with an empty presentation history */
            cam_forget_all();
        }
        logo_mouse_end();               /* a held left button must not stay down */
        joy_logo = 0;
    }
    guest_program_select(2);
    joy_reset_centre();                  /* the game's probe latches the stick's centre */
    int rc = boot_program(image_path, layout_path, 0x1000, tried_logo);
    if (rc != 0) {
        fprintf(stderr, "boot failed\n");
        /* a window has no console: say what a distribution needs to find */
        char msg[1024];
        snprintf(msg, sizeof msg,
                 "The game could not be started.\n\n"
                 "The program image %s was not found.\n\n"
                 "A distribution keeps \"gamedata.bin\" and \"musicdata.bin\" beside\n"
                 "the executable (expected: %s); a development tree reads\n"
                 "assets\\install and re\\import, and --pack points the game at\n"
                 "another data archive.",
                 base_name(image_path), data_pack_path);
        MessageBoxA(hwnd, msg, APP_TITLE, MB_ICONERROR | MB_OK);
        PostMessage(hwnd, WM_CLOSE, 0, 0);
        return 1;
    }
    machine_run();

    if (g_max_frames > 0) {
        /* --frames: leave the last frame on screen so a test can capture it */
        SetWindowTextA(hwnd, APP_TITLE " - stopped");
        return 0;
    }
    PostMessage(hwnd, WM_CLOSE, 0, 0);
    return 0;
}

static LRESULT CALLBACK wnd_proc(HWND h, UINT msg, WPARAM wp, LPARAM lp)
{
    switch (msg) {
    case WM_CREATE: {
        int w, ht;
        if (app_icon) SendMessageA(h, WM_SETICON, ICON_BIG, (LPARAM)app_icon);
        if (app_icon_small) SendMessageA(h, WM_SETICON, ICON_SMALL, (LPARAM)app_icon_small);
        aspect_now = settings_aspect();  /* already loaded before the window existed */
        client_size_for_aspect(settings_aspect(), &w, &ht);
        RECT r = { 0, 0, w, ht };
        AdjustWindowRect(&r, WS_OVERLAPPEDWINDOW & ~WS_THICKFRAME & ~WS_MAXIMIZEBOX, FALSE);
        SetWindowPos(h, NULL, 0, 0, r.right - r.left, r.bottom - r.top, SWP_NOMOVE | SWP_NOZORDER);
        HDC screen = GetDC(NULL);
        memdc = CreateCompatibleDC(screen);
        ReleaseDC(NULL, screen);
        BITMAPINFO bi;
        memset(&bi, 0, sizeof bi);
        bi.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
        bi.bmiHeader.biWidth = DIB_W;
        bi.bmiHeader.biHeight = -DIB_H;              /* top-down */
        bi.bmiHeader.biPlanes = 1;
        bi.bmiHeader.biBitCount = 32;
        bi.bmiHeader.biCompression = BI_RGB;
        dib = CreateDIBSection(memdc, &bi, DIB_RGB_COLORS, &dib_bits, NULL, 0);
        if (dib) SelectObject(memdc, dib);
        frame_event = CreateEvent(NULL, FALSE, FALSE, NULL);   /* auto-reset */
        vga_frame_notify = frame_latched;
        cursor_load();                  /* the menu pointer's sprite, if present */
        shield_load();                  /* the shield bars' sprite, if present */
        title_load();                   /* the 16:9 title screen's background */
        render_run = 1;
        render_thread = CreateThread(NULL, 0, render_main, NULL, 0, NULL);
        {
            const char *e = getenv("TUBULAR_JOY_LOG");
            joy_log = e && *e && *e != '0';
        }
        for (int i = 0; i < 2; i++) InitializeCriticalSection(&joy_pads[i].lock);
        joy_reset_centre();             /* the boot probe latches this as the centre */
        joy_thread_run = 1;
        joy_thread[0] = CreateThread(NULL, 0, joy_main, (LPVOID)(INT_PTR)0, 0, NULL);
        joy_thread[1] = CreateThread(NULL, 0, joy_main, (LPVOID)(INT_PTR)1, 0, NULL);
        guest_thread = CreateThread(NULL, 0, guest_main, NULL, 0, NULL);
        return 0;
    }
    case WM_ERASEBKGND:
        return 1;                       /* the blit covers the client area */
    case WM_APP_FULLSCREEN:
        fullscreen_posted = 0;
        set_fullscreen((int)wp);
        blit_force_fill();
        blit();
        return 0;
    case WM_APP_ASPECT:
        aspect_posted = 0;
        apply_aspect((int)wp);
        return 0;
    case WM_APP_SCALE:
        /* [Video] Scale changed (or a deferred one arrives): re-size the windowed
         * client, leave fullscreen alone (the picture fills the monitor there) */
        scale_posted = 0;
        if ((int)wp >= 1) scale = (int)wp;
        if (!fullscreen_now) {
            resize_client_for_aspect(aspect_now >= 0 ? aspect_now : settings_aspect());
            blit_force_fill();
            blit();
        }
        return 0;
    case WM_PAINT: {
        PAINTSTRUCT ps;
        BeginPaint(h, &ps);
        EndPaint(h, &ps);
        /* the client was invalidated (restored, uncovered, DPI change): the bars are
         * part of what has to be painted again */
        blit_force_fill();
        blit();
        return 0;
    }
    case WM_GETMINMAXINFO: {            /* no shrinking to nothing */
        MINMAXINFO *mm = (MINMAXINFO *)lp;
        mm->ptMinTrackSize.x = settings_aspect() ? 427 : 320;
        mm->ptMinTrackSize.y = 240;
        return 0;
    }
    case WM_SETCURSOR:
        if (mouse_grabbed) {            /* the game draws no cursor of its own */
            SetCursor(NULL);
            return TRUE;
        }
        break;
    case WM_SETFOCUS:
        if (mouse_grab_on) mouse_grab(1);
        return 0;
    case WM_KILLFOCUS:
        mouse_grab(0);
        if (alt_held || fire_key_held) { /* the key-ups go to the other window */
            alt_held = fire_key_held = 0;
            fire_update();
        }
        return 0;
    case WM_CAPTURECHANGED:
        if (mouse_grabbed) mouse_grab(0);   /* lost the capture behind our back */
        return 0;
    case WM_WINDOWPOSCHANGED:
        if (mouse_grabbed) mouse_clip(1);   /* the picture moved on the screen */
        break;
    case WM_KEYDOWN:
    case WM_SYSKEYDOWN: {
        if (msg == WM_SYSKEYDOWN && wp == VK_F4 && (GetKeyState(VK_MENU) & 0x8000)) {
            /* Alt+F4 is a system command, not game input.  The keyboard driver posts
             * SC_CLOSE for it, but the fullscreen window is a WS_POPUP without a system
             * menu and DefWindowProc drops the command there, so post it ourselves - it
             * lands in the WM_SYSCOMMAND case below, which is also where the window menu
             * and the taskbar's "Close" end up. */
            PostMessage(h, WM_SYSCOMMAND, SC_CLOSE, 0);
            return 0;
        }
        if (wp == VK_F10 && (GetKeyState(VK_CONTROL) & 0x8000)) {
            if (!(lp & (1 << 30))) {            /* ignore auto-repeat */
                swallow_f10 = 1;
                mouse_grab_on = !mouse_grab_on;
                if (mouse_grab_on) mouse_grab(1);
                else mouse_grab(0);
            }
            return 0;
        }
        if (wp == VK_F12 && (GetKeyState(VK_CONTROL) & 0x8000)) {
            if (!(lp & (1 << 30))) {                /* state capture, see vga.c */
                swallow_f12 = 1;
                vga_request_capture();
            }
            return 0;
        }
        /* a KEYBINDINGS row is waiting for a key: it belongs to the port, not the game */
        if (overlay_key_capture(captured_half(wp, lp))) {
            capture_wp = wp;
            capture_sc = (unsigned)(((unsigned long long)lp >> 16) & 0xff);
            return 0;
        }
        int action = action_of_key(wp, lp);
        if (action >= 0) {
            if (action == SETTINGS_KEY_FIRE) {
                fire_key_held = 1;
                fire_update();
            } else {
                input_inject(action_scan[action]);
            }
            return 0;
        }
        int sc = scancode_of(wp);
        if (bound_cursor_scancode(sc)) return 0;    /* the binding owns that cursor */
        if (sc == 0x38) {                       /* Alt: fire */
            alt_held = 1;
            fire_update();
            return 0;
        }
        if (sc >= 0) {
            input_inject((uint8_t)sc);
            return 0;
        }
        break;
    }
    case WM_KEYUP:
    case WM_SYSKEYUP: {
        if (swallow_f10 && wp == VK_F10) {      /* do not leak a half pair */
            swallow_f10 = 0;
            return 0;
        }
        if (swallow_f12 && wp == VK_F12) {      /* same for Ctrl+F12 */
            swallow_f12 = 0;
            return 0;
        }
        if (capture_wp && wp == capture_wp &&
            (unsigned)(((unsigned long long)lp >> 16) & 0xff) == capture_sc) {
            capture_wp = 0;                     /* the key the port took is done */
            return 0;
        }
        int action = action_of_key(wp, lp);
        if (action >= 0) {
            if (action == SETTINGS_KEY_FIRE) {
                fire_key_held = 0;
                fire_update();
            } else {
                input_inject((uint8_t)(action_scan[action] | 0x80));
            }
            return 0;
        }
        int sc = scancode_of(wp);
        if (bound_cursor_scancode(sc)) return 0;
        if (sc == 0x38) {
            alt_held = 0;
            fire_update();
            return 0;
        }
        if (sc >= 0) {
            input_inject((uint8_t)(sc | 0x80));
            return 0;
        }
        break;
    }
    case WM_MOUSEMOVE: {
        if (mouse_grabbed) return 0;    /* the motion comes from WM_INPUT */
        TRACKMOUSEEVENT tme;
        memset(&tme, 0, sizeof tme);
        tme.cbSize = sizeof tme;
        tme.dwFlags = TME_LEAVE;
        tme.hwndTrack = h;
        TrackMouseEvent(&tme);
        if (GetFocus() != h) {          /* a background window steers nothing */
            last_gx = last_gy = -1;
            return 0;
        }
        mouse_move_to((int)(short)LOWORD(lp), (int)(short)HIWORD(lp));
        return 0;
    }
    case WM_INPUT:
        mouse_raw_input((HRAWINPUT)lp);
        return 0;
    case WM_MOUSELEAVE:
        last_gx = last_gy = -1;         /* re-entering must not look like motion */
        return 0;
    case WM_LBUTTONDOWN:
        if (!mouse_grabbed) { SetCapture(h); last_gx = last_gy = -1; }
        mouse_set_buttons(mouse_buttons | 1);
        return 0;
    case WM_LBUTTONUP:
        mouse_set_buttons(mouse_buttons & ~1);
        if (!mouse_grabbed && !(mouse_buttons & 3)) ReleaseCapture();
        return 0;
    case WM_RBUTTONDOWN:
        if (!mouse_grabbed) { SetCapture(h); last_gx = last_gy = -1; }
        mouse_set_buttons(mouse_buttons | 2);
        return 0;
    case WM_RBUTTONUP:
        mouse_set_buttons(mouse_buttons & ~2);
        if (!mouse_grabbed && !(mouse_buttons & 3)) ReleaseCapture();
        return 0;
    case WM_CLOSE:
        mouse_grab(0);                  /* give the pointer back where it came from */
        machine_request_exit();
        DestroyWindow(h);
        return 0;
    case WM_SYSCOMMAND:
        /* every "close me" command ends up here: the window menu, the taskbar, Alt+F4
         * (posted above).  Without a system menu DefWindowProc would ignore SC_CLOSE, so
         * turn it into the close request the rest of the program understands. */
        if ((wp & 0xFFF0) == SC_CLOSE) {
            PostMessage(h, WM_CLOSE, 0, 0);
            return 0;
        }
        break;
    case WM_DESTROY:
        PostQuitMessage(0);
        return 0;
    default:
        break;
    }
    return DefWindowProc(h, msg, wp, lp);
}

int WINAPI WinMain(HINSTANCE inst, HINSTANCE prev, LPSTR cmdline, int show)
{
    (void)prev; (void)cmdline;
    snprintf(image_path, sizeof image_path, "re\\import\\part2.img");
    snprintf(layout_path, sizeof layout_path, "re\\import\\part2.layout.txt");
    snprintf(logo_image_path, sizeof logo_image_path, "re\\import\\part1.img");
    snprintf(logo_layout_path, sizeof logo_layout_path, "re\\import\\part1.layout.txt");
    snprintf(install_path, sizeof install_path, "assets\\install");
    snprintf(save_path, sizeof save_path, "saves");
    snprintf(music_path, sizeof music_path, "assets\\music");

    int argc = 0;
    (void)argc;
    char **argv = __argv;
    char pack_file[600] = "", music_pack_file[600] = "";
    int install_given = 0, saves_given = 0, music_given = 0;
    for (int i = 1; i < __argc; i++) {
        if (!strcmp(argv[i], "--install") && i + 1 < __argc) { snprintf(install_path, sizeof install_path, "%s", argv[++i]); install_given = 1; }
        else if (!strcmp(argv[i], "--saves") && i + 1 < __argc) { snprintf(save_path, sizeof save_path, "%s", argv[++i]); saves_given = 1; }
        else if (!strcmp(argv[i], "--music") && i + 1 < __argc) { snprintf(music_path, sizeof music_path, "%s", argv[++i]); music_given = 1; }
        else if (!strcmp(argv[i], "--pack") && i + 1 < __argc) snprintf(pack_file, sizeof pack_file, "%s", argv[++i]);
        else if (!strcmp(argv[i], "--music-pack") && i + 1 < __argc) snprintf(music_pack_file, sizeof music_pack_file, "%s", argv[++i]);
        else if (!strcmp(argv[i], "--image") && i + 1 < __argc) snprintf(image_path, sizeof image_path, "%s", argv[++i]);
        else if (!strcmp(argv[i], "--layout") && i + 1 < __argc) snprintf(layout_path, sizeof layout_path, "%s", argv[++i]);
        else if (!strcmp(argv[i], "--logo-image") && i + 1 < __argc) snprintf(logo_image_path, sizeof logo_image_path, "%s", argv[++i]);
        else if (!strcmp(argv[i], "--logo-layout") && i + 1 < __argc) snprintf(logo_layout_path, sizeof logo_layout_path, "%s", argv[++i]);
        else if (!strcmp(argv[i], "--no-logo")) run_logo = 0;
        else if (!strcmp(argv[i], "--scale") && i + 1 < __argc) scale_cli = atoi(argv[++i]);
        else if (!strcmp(argv[i], "--smooth") && i + 1 < __argc) {
            const char *v = argv[++i];
            if (!strcmp(v, "original") || !strcmp(v, "off") || !strcmp(v, "0")) smooth_override = SMOOTH_ORIGINAL;
            else if (!strcmp(v, "interpolated") || !strcmp(v, "interp") || !strcmp(v, "1")) smooth_override = SMOOTH_INTERPOLATED;
            else if (!strcmp(v, "extrapolated") || !strcmp(v, "extrap") || !strcmp(v, "2")) smooth_override = SMOOTH_EXTRAPOLATED;
            else printf("frontend: --smooth wants original, interpolated or extrapolated\n");
        }
        else if (!strcmp(argv[i], "--frames") && i + 1 < __argc) g_max_frames = atoi(argv[++i]);
        else if (!strcmp(argv[i], "--fast-until") && i + 1 < __argc) g_pace_after_frames = atoi(argv[++i]);
        else if (!strcmp(argv[i], "--press") && i + 1 < __argc) {
            char spec[64] = "";
            snprintf(spec, sizeof spec, "%s", argv[++i]);
            char *f = spec, *s = strchr(spec, ':');
            int hold = 0;
            if (s) {
                *s++ = 0;
                char *hh = strchr(s, ':');
                if (hh) { *hh++ = 0; hold = (int)strtol(hh, NULL, 10); }
                machine_schedule_press((int)strtol(f, NULL, 10),
                                       (int)strtol(s, NULL, 16), hold);
            }
        }
        else if (!strcmp(argv[i], "--log") && i + 1 < __argc) snprintf(log_path, sizeof log_path, "%s", argv[++i]);
        else if (!strcmp(argv[i], "--no-mouse")) g_no_mouse = 1;
        else if (!strcmp(argv[i], "--no-grab")) mouse_grab_on = 0;
        else if (!strcmp(argv[i], "--no-joy")) g_no_joy = 1;
        else if (!strcmp(argv[i], "--watchdog")) g_watchdog = 1;
        else if (!strcmp(argv[i], "--mute")) mute = 1;
        argc += 0;
    }
    if (scale_cli < 0) scale_cli = 0;
    { const char *pl = getenv("TUBULAR_PRESENT_LOG"); if (pl && *pl && *pl != '0') present_log = 1; }
    { const char *pm = getenv("TUBULAR_PRESENT"); if (pm && !strcmp(pm, "legacy")) present_legacy = 1; }
    { const char *pf = getenv("TUBULAR_FILL_EVERY"); if (pf && *pf && *pf != '0') fill_every = 1; }
    if (smooth_override < 0) {
        const char *ps = getenv("TUBULAR_SMOOTH");
        if (ps && *ps) {
            if (!strcmp(ps, "original") || !strcmp(ps, "off") || !strcmp(ps, "0")) smooth_override = SMOOTH_ORIGINAL;
            else if (!strcmp(ps, "interpolated") || !strcmp(ps, "interp") || !strcmp(ps, "1")) smooth_override = SMOOTH_INTERPOLATED;
            else if (!strcmp(ps, "extrapolated") || !strcmp(ps, "extrap") || !strcmp(ps, "2")) smooth_override = SMOOTH_EXTRAPOLATED;
        }
    }
    if (log_path[0]) {
        freopen(log_path, "w", stdout);                /* a window has no console */
        setvbuf(stdout, NULL, _IONBF, 0);
    }
    /* the data files of a distribution, beside the executable */
    split_exe_dir(__argv[0], exe_dir, sizeof exe_dir);
    if (pack_file[0]) snprintf(data_pack_path, sizeof data_pack_path, "%s", pack_file);
    else snprintf(data_pack_path, sizeof data_pack_path, "%sgamedata.bin", exe_dir);
    if (music_pack_file[0]) snprintf(music_pack_path, sizeof music_pack_path, "%s", music_pack_file);
    else snprintf(music_pack_path, sizeof music_pack_path, "%smusicdata.bin", exe_dir);
    pack_mode = pack_add(data_pack_path);
    pack_add(music_pack_path);                          /* optional: the OPL2 music replaces it */
    if (pack_mode) {
        /* the data file is the installation: the writable parts stay beside the exe */
        if (!install_given) snprintf(install_path, sizeof install_path, "%sassets\\install", exe_dir);
        if (!saves_given) snprintf(save_path, sizeof save_path, "%ssaves", exe_dir);
        if (!music_given) snprintf(music_path, sizeof music_path, "%sassets\\music", exe_dir);
        printf("frontend: data file %s\n", data_pack_path);
    }
    SetProcessDPIAware();               /* one window pixel is one physical pixel */
    settings_init(__argv[0]);
    settings_load_video();              /* the window opens at the saved shape */
    /* the window's pixel scale: [Video] Scale from the file, or --scale for this run
     * (the CUSTOM OPTIONS page changes the file value at runtime) */
    scale = scale_cli > 0 ? scale_cli : settings_scale();
    if (scale < 1) scale = 1;
    {   /* the state capture (F12) writes next to the executable, beside settings.ini */
        char dir[600];
        snprintf(dir, sizeof dir, "%s", __argv[0] ? __argv[0] : "");
        char *slash = strrchr(dir, '\\');
        if (!slash) slash = strrchr(dir, '/');
        if (slash) slash[1] = 0; else dir[0] = 0;
        size_t n = strlen(dir);
        snprintf(dir + n, sizeof dir - n, "captures");
        vga_set_capture_dir(dir);
    }

    InitializeCriticalSection(&frame_lock);
    InitializeCriticalSection(&cam_lock);
    {
        LARGE_INTEGER f;
        QueryPerformanceFrequency(&f);
        perf_freq = (double)f.QuadPart;
    }

    /* the game's icon (TUBULAR_ICON_ID, embedded by tubular.rc): the largest one the
     * resource carries for the window's big icon, the system's small-icon size for the
     * title bar.  LoadImage picks the closest size of the multi-size .ico and scales
     * only when the display asks for one the .ico does not have. */
    app_icon = (HICON)LoadImageA(inst, MAKEINTRESOURCEA(TUBULAR_ICON_ID), IMAGE_ICON,
                                 GetSystemMetrics(SM_CXICON), GetSystemMetrics(SM_CYICON),
                                 LR_DEFAULTCOLOR);
    app_icon_small = (HICON)LoadImageA(inst, MAKEINTRESOURCEA(TUBULAR_ICON_ID), IMAGE_ICON,
                                       GetSystemMetrics(SM_CXSMICON),
                                       GetSystemMetrics(SM_CYSMICON), LR_DEFAULTCOLOR);

    WNDCLASSEXA wc;
    memset(&wc, 0, sizeof wc);
    wc.cbSize = sizeof wc;
    wc.lpfnWndProc = wnd_proc;
    wc.hInstance = inst;
    wc.hCursor = LoadCursor(NULL, IDC_ARROW);
    wc.hIcon = app_icon;
    wc.hIconSm = app_icon_small;
    wc.lpszClassName = APP_CLASS;
    RegisterClassExA(&wc);

    int win_w, win_h;
    client_size_for_aspect(settings_aspect(), &win_w, &win_h);
    hwnd = CreateWindowA(APP_CLASS, APP_TITLE,
                         WS_OVERLAPPEDWINDOW & ~WS_THICKFRAME & ~WS_MAXIMIZEBOX,
                         CW_USEDEFAULT, CW_USEDEFAULT, win_w + 16, win_h + 40,
                         NULL, NULL, inst, NULL);
    if (!hwnd) return 1;
    ShowWindow(hwnd, show);
    UpdateWindow(hwnd);
    if (mouse_grab_on && GetFocus() == hwnd) mouse_grab(1);   /* the creation-time one came too early */

    MSG m;
    while (GetMessage(&m, NULL, 0, 0) > 0) {
        TranslateMessage(&m);
        DispatchMessage(&m);
    }
    render_run = 0;
    joy_thread_run = 0;
    if (frame_event) SetEvent(frame_event);          /* wake the render thread */
    if (render_thread) {
        WaitForSingleObject(render_thread, 2000);
        CloseHandle(render_thread);
    }
    if (joy_thread[0]) {
        WaitForSingleObject(joy_thread[0], 2000);
        CloseHandle(joy_thread[0]);
    }
    if (joy_thread[1]) {
        WaitForSingleObject(joy_thread[1], 2000);
        CloseHandle(joy_thread[1]);
    }
    vga_frame_notify = NULL;
    if (guest_thread) {
        WaitForSingleObject(guest_thread, 3000);
        CloseHandle(guest_thread);
    }
    printf("frontend: blits=%lu new frames=%lu latched=%lu changed=%lu mean gap=%.1f ms max gap=%.1f ms "
           "client fills=%lu\n",
           blit_count, blit_new_frames, vga_latch_count, vga_frame_changes,
           blit_gaps ? (double)blit_gap_sum / (double)blit_gaps / perf_freq * 1e3 : 0.0,
           (double)blit_gap_max / perf_freq * 1e3, blit_fills);
    if (present_period)
        printf("frontend: refresh %.2f Hz\n", perf_freq / (double)present_period);
    printf("frontend: present: %lu refreshes without a new picture, %lu composes late, "
           "%lu refreshes missed, "
           "picture age mean %.1f ms max %.1f ms, compose mean %.1f ms max %.1f ms\n",
           present_skipped, present_late, present_missed,
           present_ages ? (double)present_age_sum / (double)present_ages / perf_freq * 1e3 : 0.0,
           (double)present_age_max / perf_freq * 1e3,
           blit_count ? (double)present_work_sum / (double)blit_count / perf_freq * 1e3 : 0.0,
           (double)present_work_max / perf_freq * 1e3);
    /* what the camera-aware presentation did (docs/enhancements.md #4) */
    {
        static const char *names[] = { "original", "interpolated", "extrapolated" };
        double secs = present_last_qpc > present_first_qpc
                      ? (double)(present_last_qpc - present_first_qpc) / perf_freq : 0.0;
        double guest_secs = latch_last_qpc > latch_first_qpc
                      ? (double)(latch_last_qpc - latch_first_qpc) / perf_freq : 0.0;
        printf("frontend: motion=%s", names[smooth_mode]);
        if (guest_secs > 0.0)
            printf(", guest clock %.2f Hz (%.3f ms per picture)", 1.0 / vga_frame_period(),
                   vga_frame_period() * 1e3);
        if (secs > 0.0)
            printf(", latched %.2f Hz, presented %.2f Hz",
                   (double)(vga_latch_count - latch_base) / secs,
                   (double)blit_count / secs);
        printf("\n");
        if (smooth_mode != SMOOTH_ORIGINAL) {
            printf("frontend: camera: %lu slid presents, %lu interpolation resets, %lu slides refused, "
                   "capture %.0f us mean %.0f us max, delay %.1f ms\n",
                   cam_presents, cam_resets, cam_clamped,
                   cam_capture_n ? qpc_micros(cam_capture_sum / (LONGLONG)cam_capture_n) : 0.0,
                   qpc_micros(cam_capture_max),
                   smooth_mode == SMOOTH_EXTRAPOLATED ? 0.0 : qpc_micros(cam_delay));
            if (smooth_mode == SMOOTH_EXTRAPOLATED && cam_pred_err_n)
                printf("frontend: prediction error %.2f px mean, %.2f px max\n",
                       cam_pred_err_sum / (double)cam_pred_err_n, cam_pred_err_max);
        }
        for (int axis = 0; axis < 2; axis++) {
            struct cam_stats *s = &cam_step[axis];
            if (!s->n) continue;
            double mean = s->sum / (double)s->n;
            double var = s->sq / (double)s->n - mean * mean;
            printf("frontend: camera step %s between presents (physical px): mean %.2f sd %.2f "
                   "min %.2f max %.2f, %lu of %lu more than 1 px off the mean\n",
                   axis ? "down" : "right", mean, var > 0.0 ? sqrt(var) : 0.0,
                   s->min, s->max, s->off1, s->n);
        }
    }
    {
        RECT cr = { 0, 0, 0, 0 };
        if (hwnd) GetClientRect(hwnd, &cr);
        printf("frontend: display=%s scale=%dx client=%ldx%ld picture=%dx%d\n",
               fullscreen_now ? "fullscreen" : "windowed", scale,
               cr.right - cr.left, cr.bottom - cr.top,
               last_dw, last_dh);
    }
    printf("mouse: %lu reports, largest step %d,%d units\n",
           mouse_reports, mouse_step_x, mouse_step_y);
    printf("cursor: %lu menu draws, sprite %s\n", cursor_draws,
           cursor_ok ? "loaded" : "unavailable");
    printf("shield: %lu bars drawn, sprite %s\n", shield_draws,
           shield_ok ? "loaded" : "unavailable");
    sound_shutdown();
    if (dib) DeleteObject(dib);
    if (memdc) DeleteDC(memdc);
    free(cursor_px);
    free(shield_slot);
    if (gdiplus_token) GdiplusShutdown(gdiplus_token);
    if (frame_event) CloseHandle(frame_event);
    if (app_icon) DestroyIcon(app_icon);
    if (app_icon_small) DestroyIcon(app_icon_small);
    DeleteCriticalSection(&frame_lock);
    return 0;
}
