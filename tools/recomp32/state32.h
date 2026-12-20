/*
 * state32.h - the machine-state fixture the per-function harness records and replays.
 *
 * A fixture is "the whole machine at one function entry": the register file, the x87
 * stack, guest RAM and the state of every device model (8253, 8259s, VGA, OPL2, SB16,
 * DOS/DPMI) plus the virtual clock.  Both builds restore it through this one container,
 * so a replay in the translation and a replay in the interpreter start from the same
 * bytes - which is what makes a byte difference between their results a translation bug.
 *
 * The container is the 32-bit counterpart of the 16-bit project's src/recomp/state.c.
 * Two things it deliberately leaves out, exactly as there: the run counters that only
 * feed the reports (polls/entries), and the latched picture (there is none - the
 * framebuffer is guest RAM).
 */
#ifndef SLIPSTREAM_STATE32_H
#define SLIPSTREAM_STATE32_H

#include <stdint.h>
#include <stddef.h>

/* ---- the per-model state blocks (each model packs its own statics) ------------- */
size_t pit_state_size(void);   void pit_state_save(void *p);   void pit_state_load(const void *p);
size_t vga_state_size(void);   void vga_state_save(void *p);   void vga_state_load(const void *p);
size_t opl_state_size(void);   void opl_state_save(void *p);   void opl_state_load(const void *p);
size_t sb16_state_size(void);  void sb16_state_save(void *p);  void sb16_state_load(const void *p);
size_t intr_state_size(void);  void intr_state_save(void *p);  void intr_state_load(const void *p);
size_t dos32_state_size(void); void dos32_state_save(void *p); void dos32_state_load(const void *p);

/* ---- the fixture --------------------------------------------------------------- */
#define STATE_MAX_BLOCKS 8

typedef struct {
    char     id[5];
    uint32_t len;
    uint8_t *data;
} state_blk;

typedef struct {
    /* header: what the fixture was recorded at */
    uint32_t entry;                 /* the function entry (the translated body start) */
    uint32_t target;                /* the address control arrived at */
    uint32_t entry_esp;
    uint64_t polls, vt_us;

    uint8_t  regs[0x1400];
    uint8_t  fpu[64];               /* g_st[] packed as eight doubles (STATE_FPU_BYTES) */
    uint32_t fpu_len;
    int      iflag;

    uint32_t ram_len;
    uint8_t *ram;                   /* unpacked guest RAM */

    state_blk blk[STATE_MAX_BLOCKS];
    int       nblk;
} guest_state;

/* Write the machine's current state to a fixture file.  Returns 1 on success. */
int  state_save_file(const char *path, uint32_t entry, uint32_t target);

/* Read a fixture file.  Returns 1 on success (the caller must state_free() it). */
int  state_load_file(const char *path, guest_state *st);
void state_free(guest_state *st);

/* Load a fixture into the live machine (g_regs, g_st, g_mem, the models, the clock).
 * Returns 1 when every block the fixture carries was applied. */
int  state_apply(const guest_state *st);

/* Compare two fixtures and print each difference as
 *   state diff: <what> <where>: <a> != <b>
 * Returns the number of differing bytes/fields. */
long state_diff(const guest_state *a, const guest_state *b);

#endif /* SLIPSTREAM_STATE32_H */
