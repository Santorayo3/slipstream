/*
 * plugin32.h - the recompiled machine as a native plugin for the Unity player.
 *
 * The gameplay of the original runs as its own translated code (re\recomp32, emitted from
 * the program's p-code) on the machine in tools\recomp32.  That is the fidelity rule for
 * behaviour this project must reproduce exactly (docs/unity-plan.md, "How an item is
 * implemented"): the rule is not re-written in C#, it is executed.
 *
 * The host owns one guest thread.  The guest parks itself at its own frame boundary - the
 * rising edge of the VGA retrace bit it waits on (FUN_0002CB82) - so the caller steps the
 * program exactly one original frame per call, and the state it reads is the state at that
 * instant.  Pausing adds no time to the machine (the virtual clock advances in host_poll,
 * which is not reached while parked).
 *
 * Input is delivered the way IRQ1 delivers it (the guest's INT 15h hook, then the BIOS
 * buffer), at the frame boundary, so the frame about to run samples exactly the keys the
 * caller asked for.  The front end is walked by a poll-scheduled script - the same script
 * tools/README.md measures for the harness - until the race's own phase word says a race
 * has loaded.
 */
#ifndef SLIPSTREAM_PLUGIN32_H
#define SLIPSTREAM_PLUGIN32_H

#include <stdint.h>

#define SLIP_API __declspec(dllexport)

/* The player's controls, as the keys the original binds them to. */
enum {
    SLIP_CONTROL_THROTTLE = 1u << 0,   /* Space 0x39, button 0 */
    SLIP_CONTROL_FIRE     = 1u << 1,   /* Alt   0x38, button 1 */
    SLIP_CONTROL_SELECT   = 1u << 2,   /* Ctrl  0x1D, button 2 */
    SLIP_CONTROL_UP       = 1u << 3,   /* Up    0x48, axis 1 positive */
    SLIP_CONTROL_DOWN     = 1u << 4,   /* Down  0x50, axis 1 negative */
    SLIP_CONTROL_LEFT     = 1u << 5,   /* Left  0x4B, axis 0 negative */
    SLIP_CONTROL_RIGHT    = 1u << 6,   /* Right 0x4D, axis 0 positive */
};

#ifdef __cplusplus
extern "C" {
#endif

/* Builds the flat image from `exe_path` (the user's own SLIPSTRM.EXE), boots the machine
 * with `res_root` as the archive directory and starts the guest.  Returns 1, or 0 with the
 * reason in `err`. */
SLIP_API int slip_machine_open(const char *exe_path, const char *res_root, char *err, int err_len);

/* The same, from a recorded machine instead of the program's entry: the fixture
 * (tools/recomp32/state32.h) is applied over the booted machine and the guest is entered
 * at the body the fixture was recorded at, so a race setup runs without the front end
 * walk (docs/unity-plan.md §0c).  The guest is not started yet: slip_race_config_set()
 * writes the words first, and the first slip_step()/slip_run_to_race() starts the thread
 * at the recorded entry.  Returns 1, or 0 with the reason in `err`. */
SLIP_API int slip_machine_open_state(const char *exe_path, const char *res_root,
                                     const char *fixture, char *err, int err_len);

/* The garage's loadout, as the original's garage writes it into the player's driver record
 * (docs/formats/garage.md): the two pods' weapon ids and rounds at +0x32/+0x3A and
 * +0x36/+0x3E, the fitted turbo index at +0x42, the systems mask at +0x46 (bit 0 Charger,
 * bit 1 Targetter, bit 2 Loader) and the cash left at +0x04. */
typedef struct {
    int left_weapon;   /* 0..11, or -1 for an empty pod */
    int left_ammo;     /* rounds, or -1 for the Blaster */
    int right_weapon;  /* 0..11, or -1 for an empty pod */
    int right_ammo;    /* rounds, or -1 for the Blaster */
    int turbo;         /* 0..4, or -1 for none */
    int systems;       /* bit mask, 0..7 */
    int cash;          /* non-negative */
} slip_loadout;

/* The race configuration, as the measured words (docs/formats/race-config.md).  A field
 * set to 0 keeps the fixture's value.  Only the words a fixture captured at the race
 * setup's entry can still honour are settable: the track (the row the menu would have
 * chosen, and the id it maps to) and, when has_loadout is 1, the garage's loadout.  The
 * mode and the vehicle are *checked* against the fixture and refused when they differ,
 * because the countdown and the driver records are built before that entry - writing them
 * there would build a race the fields do not describe.
 *
 * two_player turns the race into the split-screen two-player race the front end's
 * Two Players -> Split Screen branch builds (docs/formats/race-config.md, "Two players"):
 * [0x543F4] = 1, [0x54402] = 1, [0x543F8] = vehicle and [0x543FA] = second_vehicle, the
 * driver records rewritten as FUN_00058448 builds them for two players (record 0 is player
 * 1, record 1 is player 2, the field at [0x54440]/[0x54444] is `field`: 2 = Head to Head
 * or 10 = Single Race), the AI records renumbered and given the remaining vehicles.  In
 * this mode `vehicle` is writable too: the fixture was built with the single-player
 * vehicle, so the two player records are rewritten instead of being checked. */
typedef struct {
    int mode;        /* 0x11 Practice / 0x12 Single Race / 0x13 Championship, or 0 */
    int vehicle;     /* 1..10, or 0 */
    int track_row;   /* 1..10, or 0 - the Choose Track row */
    int track_id;    /* 1..10, or 0 to derive it from the guest's byte[0x54E0F + row] */
    int has_loadout; /* 1 = write the loadout into the player's driver record */
    slip_loadout loadout;
    int two_player;  /* 1 = split-screen two-player race */
    int second_vehicle;      /* 1..10 - player 2's craft (two_player only) */
    int has_second_loadout;  /* 1 = write second_loadout into player 2's record */
    slip_loadout second_loadout;
    int field;       /* two_player: driver records, 2 = Head to Head or 10 = Single Race, 0 = 10 */
} slip_race_config;

/* Writes the configuration into the open machine.  Must be called after
 * slip_machine_open_state() and before the guest is started (it changes guest RAM the
 * setup reads as soon as it runs).  Returns 1, or 0 with the reason in `err`. */
SLIP_API int slip_race_config_set(const slip_race_config *cfg, char *err, int err_len);

/* The loadout alone, writable on any open machine while the guest is parked: the
 * front-end walk has no fixture to write it before the guest starts, so the host applies
 * it once the race has been reached.  Returns 1, or 0 with the reason in `err`. */
SLIP_API int slip_loadout_set(const slip_loadout *loadout, char *err, int err_len);

SLIP_API void slip_machine_close(void);

/* Where the guest's own progress and fault messages are written (the harness's stderr).
 * Call before slip_machine_open; the file is truncated by the open, so one session's log
 * is that session.  Without it the messages go to SLIP_LOG, and to nothing. */
SLIP_API void slip_set_log(const char *path);

/* Builds the flat image from `exe_path` into `dst` (tools/recomp32/le32.c), for the check
 * against the file le-image.ps1 produced.  Returns the image length, or 0 with `err`. */
SLIP_API int slip_build_image(const char *exe_path, void *dst, int capacity, char *err, int err_len);

/* The front-end script, in polls (the harness's SLIP_PRESS / SLIP_MOUSE / SLIP_POKE).
 * Add before the machine boots past the poll they are scheduled at. */
SLIP_API int slip_script_press(unsigned long long at, unsigned long long release_at, int scan);
SLIP_API int slip_script_mouse(unsigned long long at, int event, int dx, int dy);
SLIP_API int slip_script_poke(unsigned long long at, uint32_t addr, int len, uint32_t value);

/* Runs whole original frames back to back, parked between each: the machine never runs
 * unparked, so a host can stop it at any moment (a Unity play-mode exit) without a race. */
SLIP_API long long slip_run_frames(int frames);

/* Runs whole original frames until a race has loaded (phase 0x11/0x12/0x13 and a driver
 * record).  Returns the frames stepped, or -1 when the budget ran out. */
SLIP_API long long slip_run_to_race(long long max_frames);
/* Also runs until the loaded race's countdown has finished (phase word 0). */
SLIP_API long long slip_run_to_start(long long max_frames);

/* One original frame.  Returns 1 when the machine is parked at the next frame boundary,
 * 0 when the program ended (DOS exit). */
SLIP_API int slip_step(void);

/* The original's own run length: run whole frames until its clock ([0x12E54], ms) reaches
 * `target_ms`, so a host that renders at the display's rate sees 0, 1 or N frames per
 * render frame - which is what D1 asks for.  Returns the frames run, or -1 when the
 * program ended. */
SLIP_API long long slip_run_until_ms(unsigned long long target_ms, int max_frames);

/* [0x12E54]: the guest's millisecond clock. */
SLIP_API unsigned long long slip_guest_ms(void);

/* Why the guest's clock is (or is not) moving - diagnosis only, nothing depends on it.
 * Writes RUNTIME_IRQ_STATE_WORDS words: { IF, inside a handler, no-interrupt switch, ticks
 * reported by the PIT model, ticks delivered to the guest, programmed divisor, reloads,
 * [0x12E54] }.  The retrace tick is what advances the clock and it is delivered only with IF
 * set (runtime32.c host_poll), so a tick count that climbs while the delivery count stays
 * put means a gate is shut. */
SLIP_API int slip_irq_state(int *out);

/* The race's one-shot voices + listener as the machine's play pass saw them (see runtime32.c
 * and docs/race-sounds.md): RUNTIME_SOUND_STATE_BYTES into `dst`, or 0 before the first pass.
 * The table at 0x4b0f0 is cleared right after the play pass, so the parked frame cannot show
 * it - this is the only way a host sees what the race just played. */
SLIP_API int slip_sound_state(void *dst, int len);

/* The player's controls, applied at the next frame boundary. */
SLIP_API void slip_set_controls(unsigned controls);

/* Player 2's controls (the split-screen race): the same seven bits, delivered as the
 * second binding record's keys (0x492CA: O/P/Q/A the axes, M/X/Z the buttons). */
SLIP_API void slip_set_controls2(unsigned controls);

/* State at the parked boundary. */
SLIP_API unsigned long long slip_polls(void);
SLIP_API int  slip_record(void *dst, int len);          /* SIM_RECORD_SIZE bytes (0x1100) */
SLIP_API int  slip_read(uint32_t addr, void *dst, int len);
SLIP_API uint32_t slip_read32(uint32_t addr);
SLIP_API int  slip_is_race(void);
SLIP_API int  slip_ended(void);
/* Why the machine stopped, or why the last call failed (the reason slip_machine_open would
 * have given), kept current after a successful open.  Returns the length. */
SLIP_API int  slip_error(char *dst, int len);
SLIP_API int  slip_frame_count(void);

#ifdef __cplusplus
}
#endif

#endif /* SLIPSTREAM_PLUGIN32_H */
