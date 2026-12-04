/*
 * cpu16.h - state of the emulated 16-bit DOS machine used by the recompiled code.
 *
 * The recompiled program is a direct translation of the original p-code, so it needs
 * exactly two things from the machine: the register file and the 1 MiB memory image.
 * Registers live in one flat byte array addressed the way Ghidra numbers them, which
 * makes AL/AH/AX alias automatically (little endian):
 *
 *   AX=0x000 CX=0x004 DX=0x008 BX=0x00c SP=0x010 BP=0x014 SI=0x018 DI=0x01c
 *   ES=0x100 CS=0x102 SS=0x104 DS=0x106
 *   CF=0x200 PF=0x202 AF=0x204 ZF=0x206 SF=0x207 DF=0x20a OF=0x20b
 */
#ifndef TUBULAR_CPU16_H
#define TUBULAR_CPU16_H

#include <stdint.h>
#include <stddef.h>

#define MEM_SIZE 0x120000u

extern uint8_t g_mem[MEM_SIZE];
extern uint8_t g_regs[0x400];
extern uint16_t g_cs;
extern uint16_t g_dgroup;
#define DG_AT(o) ((uint32_t)g_cs * 16u + (uint32_t)g_dgroup * 16u + (uint32_t)(o))          /* segment the recompiled image is loaded at */

#define R8(o)  (*(uint8_t  *)(g_regs + (o)))
#define R16(o) (*(uint16_t *)(g_regs + (o)))
#define R32(o) (*(uint32_t *)(g_regs + (o)))

uint8_t mem_read8(uint32_t a);
uint16_t mem_read16(uint32_t a);
uint32_t mem_read32(uint32_t a);
void mem_write8(uint32_t a, uint8_t v);
void mem_write16(uint32_t a, uint16_t v);
void mem_write32(uint32_t a, uint32_t v);

#define MEM8(a)    mem_read8((uint32_t)(a))
#define MEM16(a)   mem_read16((uint32_t)(a))
#define MEM32(a)   mem_read32((uint32_t)(a))
#define MEMW8(a,v)  mem_write8((uint32_t)(a), (uint8_t)(v))
#define MEMW16(a,v) mem_write16((uint32_t)(a), (uint16_t)(v))
#define MEMW32(a,v) mem_write32((uint32_t)(a), (uint32_t)(v))

/* services the recompiled program may call */
uint8_t port_in(uint16_t port);
void port_out(uint16_t port, uint8_t value);
void dos_int(uint8_t vector);

/* control transfer helpers used by the generated code */
void call_near(uint16_t offset);
void jump_out(uint16_t offset);
void bad_call(uint16_t offset);
void bad_entry(uint16_t offset);

/* The program side of the machine.  Two backends implement these: the generated C
 * (src/recomp/backend_recomp.c) and the interpreter that runs the original bytes
 * (src/oracle/backend.c).  The windowed frontend links both translations - PART1's
 * logo screen and PART2's game - and uses backend_dual.c, which forwards these to
 * the program guest_program_select() last selected.  Everything else in the runtime
 * is shared. */
void guest_start(void);              /* run the program from the entry point */
void guest_call(uint16_t offset);    /* run a near routine (interrupt delivery) */
void guest_reset(uint16_t entry_ip); /* set the entry point before guest_start */
/* Only the windowed build has two programs: 1 = PART1 (the logo screen), 2 = PART2
 * (the game).  guest_program_available() reports whether that translation is linked
 * into this binary. */
void guest_program_select(int part);
int  guest_program_available(int part);
/* Run one function alone and return after its RET, i.e. when the guest stack frame
 * it was entered with has been left.  The per-function harness calls this from a
 * restored state fixture (docs/oracle.md). */
void guest_replay(uint16_t offset);

/* -------------------------------------------------- state fixtures (state.c) ---
 * A fixture is the whole machine state at the entry of one function, so any build
 * can replay that function from exactly that point and have its result compared
 * against the oracle's.  machine_state_write_file() records the current state,
 * machine_state_read_file() restores one, and the record_* hooks make a normal run
 * stop at (or dump) the entry of a function. */
int  machine_state_write_file(const char *path, uint32_t target_ip, uint32_t entry_sp);
int  machine_state_read_file(const char *path);
void machine_state_in(const char *path);            /* --state: replay this fixture */
void machine_state_out(const char *path);           /* --state-out: write the state */
void machine_record_state_dir(const char *dir);                    /* every entry */
void machine_record_state_call(uint32_t addr, const char *path);    /* one entry */
void machine_set_replay_budget(unsigned long long polls);
void machine_override_target(uint32_t addr);   /* replay a function the fixture did not record */

/* Per-module parts of a fixture (state.c owns the container). */
struct StateOut;
struct StateIn;
void vga_state_write(struct StateOut *s);
int  vga_state_read(struct StateIn *s);
void dos_state_write(struct StateOut *s);
int  dos_state_read(struct StateIn *s);
void bios_state_write(struct StateOut *s);
int  bios_state_read(struct StateIn *s);
/* EmitC exports the loop heads it polls at: 8192 bytes, one bit per code offset. */
extern const unsigned char guest_poll_sites[8192];
/* The function entries from g_fns[], so the interpreter reports the same call trace. */
extern const unsigned char guest_func_sites[8192];

/* frontend options (main.c) */
extern int  g_max_frames;
extern int  g_pace_after_frames; /* --fast-until N: run unpaced before guest frame N */
extern int  g_dump_every;
extern int  g_dump_from;   /* --dump-from N: only write frames at or after N */
extern int  g_dump_capture; /* --dump-capture: write the playfield capture (guard band) instead */
extern int  g_mem_hash;    /* --mem-hash: print a hash of guest RAM + VGA state per frame */
extern char g_dump_dir[512];
extern int  g_trace;
extern int  g_no_opl;      /* --no-sound: make the AdLib probe fail, as on real hardware without a card */

/* Port fix inserted into the sound driver (0x04da, the volume substream): 0 when the
 * track has no volume stream at all (pointer 0, which every sound-effect record uses),
 * in which case the original bytes would alias the song's own music events into the
 * effect slot and silence it (see docs/enhancements.md #9).  Reports 1 in a parity
 * run, where the guest must stay identical to the oracle. */
int  snd_volume_stream_active(uint16_t ptr);

/* Port switch inserted in fn_00f887, right after the effect install (0x0180): 1 when
 * that effect must stay inaudible - world 7's arena retriggers its laser every frame
 * and it would own the single effect slot for the whole level
 * (docs/enhancements.md #10).  Always 0 in a parity run. */
int  snd_effect_muted(uint16_t id);


/* Applies that switch to the effect slot's volume byte at `slot` (ES:0x20a): the muted
 * effect gets 0, which 0x0307 renders as the carrier's total level 0x3f, and the byte
 * is put back the way it was for the next effect that is not muted.  Also marks the
 * effect slot as live, which is what tells the synthesiser that OPL channel 0 carries
 * effects and that a key-on there may be put on a virtual voice. */
void snd_effect_volume(uint16_t id, uint32_t slot);

/* 1 while an effect owns the driver's single effect slot (set by snd_effect_volume(),
 * cleared when 0x06ad restores the music's own streams at song start and on the loop). */
int  snd_effect_live(void);
void snd_effect_slot_clear(void);

/* The synthesiser's own effect voices (docs/enhancements.md #11): every "play effect"
 * call is reported here so an effect that the game re-triggers every frame keeps
 * sounding on a voice of its own, and the install tells the synth which effect the
 * next note on channel 0 belongs to. */
void opl_effect_request(uint16_t id, double t);
void opl_effect_installed(uint16_t id);
void opl_effect_reset(void);
/* How often that effect was requested inside the last 0.35 s (see opl_effect_request). */
int  opl_effect_requests(uint16_t id);

/* machine */
int  machine_boot(const char *image_path, const char *layout_path, uint16_t load_segment);
/* The same, with the image and its layout already in memory - a distribution boots
 * them out of its data file (pack.h). */
int  machine_boot_image(const void *image, size_t size, const char *layout_text,
                        uint16_t load_segment);
/* Boot another program in the same process: guest RAM, the devices, the DOS layer,
 * the timers and the input queues are put back to the state a fresh process has
 * first.  The windowed frontend runs PART1's logo screen and then the game with it. */
int  machine_reboot(const char *image_path, const char *layout_path, uint16_t load_segment);
int  machine_reboot_image(const void *image, size_t size, const char *layout_text,
                          uint16_t load_segment);
void machine_reset_registers(void);
void machine_run(void);
void machine_shutdown(void);
void machine_request_exit(void);   /* stop the guest at the next frame boundary */
void host_tick(void);
void host_poll(void);
void dos_set_install_root(const char *path);
void dos_set_save_root(const char *path);   /* writable overlay; the install tree is read-only */
void dos_reset(void);                       /* a reboot: no open handles, free heap */
int  machine_dump_mem(uint32_t addr, int len, const char *path);  /* raw guest memory, for diffs */
void bios_int10(void);
void bios_int16(void);
void bios_reset(void);              /* a reboot: the text cursor starts at 0:0 */

/* video (mode 12h planar, 640x480x16) */
extern uint8_t seq_index, seq[8];
extern uint8_t gc_index, gc[16];
extern uint8_t crtc_index, crtc[64];
extern uint8_t attr_index, attr[32];
extern int     attr_flip;
extern uint8_t dac[256][3];
extern uint8_t dac_index;
extern int     dac_component;
extern uint8_t video_mode;
extern unsigned long vga_write_count;
extern unsigned long vga_nz_writes;
extern unsigned long vga_min_off, vga_max_off;

unsigned long vga_nz_bytes(void);
extern unsigned long vga_mode_count[4], vga_alu_count[4], vga_rotate_count[8];
extern unsigned long vga_bitmask_count, vga_setreset_count, vga_chain_writes, vga_planar_writes;
void vga_init(void);
void vga_reset(void);               /* a reboot: forget the latched picture and the counters */
void vga_mode_set(uint8_t mode);
void vga_write8(uint32_t offset, uint8_t value);
uint8_t vga_read8(uint32_t offset);
uint8_t vga_status(void);
void vga_present(void);
void vga_frame_poll(void);          /* latch the displayed frame at vertical retrace */
void vga_latch_frame(void);
extern void (*vga_frame_notify)(void);  /* called after a frame was latched (any thread) */
double vga_frame_phase(void);       /* beam position inside the frame, 0..1 */
double vga_frame_period(void);      /* seconds per displayed frame (from the CRTC) */
void vga_crt_reload(void);          /* recompute the beam after a CRTC/misc write */
void vga_misc_write(uint8_t value); /* 3C2h misc output register (dot clock, lines) */
void vga_live_size(int *w, int *h); /* the mode the guest runs, for input coordinates */
extern unsigned long vga_latch_count, vga_frame_changes;
extern int vga_camera_log;          /* --cam-log: one line per latched frame */
int  vga_dump_ppm(const char *path);
int  vga_dump_raw(const char *path);
/* State capture ("F12"): one complete picture + machine state per file, written at the
 * next latch.  vga_set_capture_dir() also arms TUBULAR_CAPTURE_AT=<frame>. */
void vga_set_capture_dir(const char *dir);
void vga_request_capture(void);
uint32_t vga_state_hash(void);      /* --mem-hash: planes + CRTC/seq/gc/attr + DAC */
void vga_set_dac(uint8_t index, uint8_t r, uint8_t g, uint8_t b);
int  vga_frame_rgba(uint8_t *dst, int pitch, int *w, int *h);
int  vga_width(void);
int  vga_height(void);
int  vga_split_row(void);           /* first row of the status panel, -1 when none */
void vga_display_palette(uint8_t *rgb6);  /* the displayed palette, 256*3 six-bit */
void vga_target_palette(uint8_t *rgb6);   /* DGROUP:0x58c2, the palette a fade runs to */

/* ---------------------------------------------- camera aware capture ---
 * A latched picture together with the camera the beam found it at, for a frontend that
 * wants to slide the scrolling playfield between two guest frames instead of showing
 * whole guest pixels only (docs/enhancements.md #4).  `cam_x`/`cam_y` are the level
 * position of the picture's top-left pixel: cam_x in 0..319, cam_y counting 320-pixel
 * rows, exactly the pair the CRTC start address and the pixel panning describe.
 *
 * vga_capture_frame() renders the latched picture into `dst` (top-down 32bpp BGRA) as
 * the playfield with `guard` pixels of the level around it, followed by the stationary
 * status panel; it returns 0 (and out->ok 0) when the picture is not a scrolled
 * playfield and has to be presented as latched. */
#define VGA_CAP_MAX_W 448
#define VGA_CAP_MAX_H 216
struct vga_capture {
    int  ok;             /* 1: the capture is usable for interpolated presentation */
    int  w, h;           /* guest picture size */
    int  split;          /* first row of the status panel */
    int  guard;          /* guard pixels captured around the playfield */
    int  cap_w, cap_h;   /* size of the captured image */
    long cam_x, cam_y;   /* level position of the picture's top-left pixel */
};
int vga_capture_frame(uint8_t *dst, int pitch, int guard, struct vga_capture *out);
int vga_dump_capture(const char *path);   /* --dump-capture: the capture as a PPM */

/* A guest divide by zero raises interrupt 0 instead of crashing the host.  The guard
 * must not change the type of the divisor: the emitted code divides signed operands
 * for IDIV/INT_SREM, and casting the divisor to unsigned would make C convert the
 * dividend too, i.e. turn the signed divide into an unsigned one.  That is not
 * theoretical - FUN_0000_60ba divides a steering velocity by 9, so a negative
 * velocity (any movement up or left) came out as 0x1C71C6BC instead of -96, the ship
 * integrated that as a step of 115 pixels and teleported across the screen within one
 * frame.  __typeof__ keeps the operand's own type, so DIV stays unsigned and IDIV
 * stays signed. */
unsigned div_guard_zero(unsigned d);

#define div_guard(d) ((d) ? (d) : (__typeof__(d))div_guard_zero(0))

/* ---------------------------------------------- wide playfield (16:9) ---
 * The translated playfield renderers (tile painter, sprite display list, tube,
 * scroll and clip) use these instead of the original 320/80 constants.  In 4:3
 * they hold 320/80, so the generated code computes exactly what the original
 * bytes do.  (docs/enhancements.md #5)
 *
 *   g_pf_w      picture width in pixels (320 or 432)
 *   g_pf_row    bytes per row in one plane (g_pf_w / 4)
 *   g_pf_rm1    g_pf_row - 1, the per-row advance of the planar blitters
 *   g_pf_wm1    g_pf_w - 1, the per-row advance of the 8-bit shadow blitters
 *   g_pf_wrap   24 * g_pf_w: the segment size of the 384-row tube buffer
 *   g_pf_spawn  g_pf_w + 8: the tile-script spawn horizon
 * Defined in vga.c; changed by wide.c at level start. */
extern int g_pf_w, g_pf_row, g_pf_rm1, g_pf_wm1, g_pf_wrap, g_pf_spawn;
void vga_playfield_set(int width);   /* 320 = original, 432 = 16:9 */

/* debug: address of the generated C function currently executing */
extern uint32_t g_fun;
extern double   g_vtime;
extern double   g_time_quantum;
/* the guest clock at poll resolution (one poll = g_time_quantum / 64): the CRT
 * status register and the PIT counter use it so they resolve sub-quantum time */
double guest_time_fine(void);
extern int      g_wall_clock;
extern int      g_watchdog;
/* guest interrupt flag: set by STI/CLI in the recompiled code */
extern uint8_t  g_iflag;

/* mid-body call target: set by call_near() when an offset is not a function entry */
extern uint16_t g_entry;
/* ring buffer of the last function entries, printed when the guest stalls */
#define CALLTRACE 32
extern uint32_t g_calltrace[CALLTRACE];
extern int      g_calltrace_pos;
/* the same for the entries the program made itself (no interrupt handler running) */
#define OUTER_TRACE 16
extern uint32_t g_outer_trace[OUTER_TRACE];
extern int      g_outer_pos;
/* bitmap of every function that was executed at least once */
extern uint8_t  g_hits[8192];
void recomp_enter(uint32_t addr);
extern int      g_watch_ds;
extern int      g_log_calls;
extern int      g_log_frame;    /* --log-frame N: function entries of frame N */
#define ENTRY(a) recomp_enter((uint32_t)(a))

/* timer / input */
void timer_tick_poll(void);
int  timer_ticks(void);
void kbd_push(uint8_t scancode);
void kbd_push_ascii(uint8_t scancode, uint8_t ascii);
void machine_schedule_press(int frame, int scancode, int hold);
void machine_schedule_press_poll(unsigned long long at, int scancode, unsigned long long hold);
int  machine_frames(void);
void machine_mark(uint32_t addr);
int  input_poll(int *key);
/* keyboard input from the windowed frontend: queued and delivered by host_poll() */
void input_inject(uint8_t scancode);

/* mouse (int 33h): the frontend posts motion and button state, the guest polls them */
void mouse_post(int dx, int dy, int buttons);    /* any thread; buttons 1 = left, 2 = right */
void mouse_int33(void);
/* the raw host-side mouse / joystick button state (the port's menu reads them) */
int  input_mouse_buttons(void);
int  input_joy_buttons(void);
void machine_schedule_mouse(int frame, int dx, int dy, int buttons, int hold);
extern int g_no_mouse;                           /* --no-mouse: report "no driver" */
extern unsigned long mouse_polls;

/* gameport (port 201h): the frontend posts the axis positions and buttons of the two
 * sticks, the guest times the one-shots its own way (FUN_0000_0f82).
 *   x: 0 = left, 65535 = right;  y: 0 = up, 65535 = down
 *   buttons: bit 0 = button 1, bit 1 = button 2 (1 = pressed)
 * joy_post()/machine_schedule_joy() are gameport A (Joyport1), the "2" versions B. */
void joy_post(int x, int y, int buttons);        /* any thread */
void joy_post2(int x, int y, int buttons);       /* any thread */
void machine_schedule_joy(int frame, int x, int y, int buttons, int hold);
void machine_schedule_joy2(int frame, int x, int y, int buttons, int hold);
extern int g_no_joy;                             /* --no-joy: keep the port idle */
extern unsigned long joy_reads;
/* a real stick answered: the windowed frontend says so before the guest boots, and a
 * first start then defaults player 1/2 to the stick (settings.c) */
void input_pad_seen(int which);                  /* 0 = Joyport1, 1 = Joyport2 */
int  input_pad_present(int which);

/* sound (OPL2) - the register file lives in machine.c, the synthesiser in opl.c */
void opl_write(uint8_t reg, uint8_t value);
extern uint8_t opl[256];
extern unsigned long opl_writes;
void opl_synth_write(uint8_t reg, uint8_t value);
void opl_synth_render(int16_t *dst, int frames);   /* stereo, OPL_SAMPLE_RATE Hz */
#define OPL_SAMPLE_RATE 48000

/* audio output (sound.c) */
int  sound_init(const char *record_path);   /* NULL = no WAV recording */
int  sound_start_playback(void);            /* real-time playback (windowed frontend) */
void sound_advance(double dt);
void sound_shutdown(void);
long sound_frames(void);
/* real-time output diagnostics: device open, buffers accepted, write failures, buffers
 * that had to be padded with silence (the ring ran dry) and the length of audio handed
 * to the device (prints as `audio:` in the state dump) */
void sound_playback_stats(int *open, unsigned long *writes, unsigned long *errors,
                          unsigned long *starved, double *seconds);

#endif
