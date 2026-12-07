/* The input/time tape, version 1.
 *
 * The simulation-state stream says what the machine held; this file says what it was fed.
 * It is paired with a SLIP_SIM_SNAPSHOT stream at the same cadence: the snapshot gives the
 * initial state and the per-step state, the tape gives the per-step delta and the external
 * input events.  A reimplementation replays the tape from a snapshot and must produce the
 * same state.
 *
 *   SLIP_TAPE=<path>[:<every N polls>]       (default cadence: 0x10000 polls, a frame)
 *
 * Wire format (little endian):
 *
 *   header                                     32 bytes
 *     +0x00  8  "SLIPTAPE"
 *     +0x08  u32 version (1)
 *     +0x0C  u32 record size
 *     +0x10  u32 key bytes (0x108)
 *     +0x14  u32 max events (8)
 *     +0x18  u32 reserved
 *     +0x1C  u32 reserved
 *
 *   record, record size bytes each, back to back
 *     +0x00  u32 step
 *     +0x04  u32 polls                  context (not replayed)
 *     +0x08  u32 delta                  [0x12D6C]
 *     +0x0C  u32 delta_scale            [0x12D70]
 *     +0x10  u32 inverse_delta          [0x12D68]
 *     +0x14  u16 mouse_buttons
 *     +0x16  i16 mouse_x
 *     +0x18  i16 mouse_y
 *     +0x1A  u16 event_count
 *     +0x1C  events[8], 8 bytes each:
 *              u8 kind   1 key make, 2 key break, 3 mouse event
 *              u8 code   scan code for keys, 0 for mouse
 *              i16 x     mouse dx for a mouse event
 *              i16 y     mouse dy for a mouse event
 *              u16 buttons  the event mask for a mouse event
 *     +0x5C  key_table[0x108]          the input module's key table at the capture
 *
 * The event list is the input the machine was given in this step (the scan codes and the
 * mouse events); the key table and the mouse state are the sampled result, kept so a
 * difference can be read without replaying the input chain.  The C# side replays the
 * events, not the table.
 */
#ifndef TAPE_H
#define TAPE_H

#include <stdint.h>

#define TAPE_MAGIC          "SLIPTAPE"
#define TAPE_MAGIC_LEN      8
#define TAPE_VERSION        1u
#define TAPE_HDR_SIZE       0x20u
#define TAPE_KEY_BYTES      0x108u
#define TAPE_MAX_EVENTS     8

#define TAPE_OFF_STEP          0x00
#define TAPE_OFF_POLLS         0x04
#define TAPE_OFF_DELTA         0x08
#define TAPE_OFF_DELTA_SCALE   0x0c
#define TAPE_OFF_INVERSE_DELTA 0x10
#define TAPE_OFF_MOUSE_BUTTONS 0x14
#define TAPE_OFF_MOUSE_X       0x16
#define TAPE_OFF_MOUSE_Y       0x18
#define TAPE_OFF_EVENT_COUNT   0x1a
#define TAPE_OFF_EVENTS        0x1c
#define TAPE_EVENT_SIZE        8
#define TAPE_OFF_KEY_TABLE     (TAPE_OFF_EVENTS + TAPE_MAX_EVENTS * TAPE_EVENT_SIZE)
#define TAPE_RECORD_SIZE       (TAPE_OFF_KEY_TABLE + TAPE_KEY_BYTES)

#define TAPE_EV_KEY_MAKE       1
#define TAPE_EV_KEY_BREAK      2
#define TAPE_EV_MOUSE          3

#endif /* TAPE_H */
