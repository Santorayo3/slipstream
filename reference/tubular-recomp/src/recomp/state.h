/*
 * state.h - machine-state fixtures for the per-function differential harness.
 *
 * The whole-run oracle diff (docs/oracle.md) localises a bug to a frame; this
 * container makes it possible to do the same for one function.  A fixture holds
 * everything the guest can observe - the register file, guest RAM, the video card,
 * the PIT/OPL/clock state and the DOS/BIOS state - so that a run can be stopped at
 * the entry of a function and replayed from exactly that point in another build.
 *
 * A fixture is a list of named fields:
 *
 *   "TWSTATE1"  u32 version  u32 target_ip  u32 entry_sp  u32 frame  u32 nfields
 *   nfields * { u32 name_len, name, u8 rle, u32 data_len, data }
 *
 * `target_ip` is the function the fixture was taken at, `entry_sp` the guest SP when
 * it was entered (the replay stops as soon as the stack frame is left) and `frame`
 * the frame counter of the run it was recorded in (so a driver can pick fixtures from
 * different points of the run).  A field with the `rle` flag is (count, value) pairs,
 * which is what makes the 1.1 MiB of guest memory small enough to keep one fixture per
 * function.
 */
#ifndef TUBULAR_STATE_H
#define TUBULAR_STATE_H

#include <stdint.h>

typedef struct StateOut StateOut;
typedef struct StateIn StateIn;

StateOut *state_out_open(const char *path, uint32_t target_ip, uint32_t entry_sp, uint32_t frame);
void state_out_field(StateOut *s, const char *name, int rle, const void *data, uint32_t len);
int  state_out_close(StateOut *s);              /* 0 = written, -1 = error */

StateIn *state_in_open(const char *path);       /* NULL on error */
uint32_t state_in_target(StateIn *s);
uint32_t state_in_entry_sp(StateIn *s);
uint32_t state_in_frame(StateIn *s);
/* Copy one field into `out` (RLE is decoded on the way).  Returns 0, or -1 when the
 * field is missing or its size differs. */
int  state_in_field(StateIn *s, const char *name, void *out, uint32_t len);
/* 0 when the fixture carries `name` (does not read it), so a field that only newer
 * recordings have can be picked up when present */
int  state_in_has(StateIn *s, const char *name);
const char *state_in_pending(StateIn *s);       /* first field that was never read */
void state_in_close(StateIn *s);

/* Compare two fixtures byte by byte and print every difference that matters:
 * registers by name, memory by linear address, video planes per plane.  Returns
 * 0 when the two states are identical, 1 when they differ, -1 on error. */
int state_diff(const char *path_a, const char *path_b);

#endif
