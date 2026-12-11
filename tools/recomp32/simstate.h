/* The simulation-state contract, version 2.
 *
 * Shared by the two ends: the harness writes it (SLIP_SIM_SNAPSHOT, runtime32.c) and simdiff
 * reads it.  The byte map, the field list and the semantics are in docs/sim-contract.md; this
 * header is only the wire format both sides compile against.
 *
 * v2 fixes v1's game_clock, which read eight bytes of the ISR's own code at 0x12E3A.  The
 * clock is the 64-bit accumulator at 0x12E54/0x12E58 (hi:lo).  v2 also adds the frame delta,
 * the delta scale and the PRNG state, because the original's physics is time-based and its
 * random draws are part of the simulation.
 *
 *   header   8  magic "SLIPSIM\0"
 *            4  u32 version
 *            4  u32 record size
 *            4  u32 field count
 *            4  u32 reserved (0)
 *            .  field descriptors, count of them:
 *                 u16 kind      SIM_U8 .. SIM_BYTES
 *                 u16 count     elements (1 for a scalar)
 *                 u32 offset    byte offset inside the record
 *                 u16 name_len
 *                 u16 flags     SIM_F_CONTEXT = informational, not part of the equality check
 *                 ..  name bytes (name_len), padded with zeros to a 4-byte boundary
 *   record   record_size bytes, one per captured step, written back to back.
 */
#ifndef SIMSTATE_H
#define SIMSTATE_H

#include <stdint.h>

#define SIM_MAGIC       "SLIPSIM"   /* 8 bytes on the wire, including the NUL */
#define SIM_MAGIC_LEN   8
#define SIM_VERSION     2u
#define SIM_HDR_SIZE    0x18u

/* field kinds */
enum {
    SIM_U8 = 1, SIM_U16 = 2, SIM_U32 = 3, SIM_I16 = 4, SIM_I32 = 5, SIM_U64 = 6, SIM_BYTES = 7
};

/* descriptor flags */
#define SIM_F_CONTEXT   0x0001u     /* reported by simdiff, never compared */

/* the v1 record: fixed offsets, mirrored by the field table in runtime32.c */
#define SIM_OFF_STEP        0x000
#define SIM_OFF_POLLS       0x008
#define SIM_OFF_PC          0x010
#define SIM_OFF_GAME_CLOCK  0x018    /* (u64) 0x12E54:0x12E58, hi:lo - not the ISR at 0x12E3A */
#define SIM_OFF_PHASE       0x020
#define SIM_OFF_TRACK       0x024
#define SIM_OFF_LAPS        0x026
#define SIM_OFF_COUNTDOWN   0x028
#define SIM_OFF_DRIVERS     0x02a
#define SIM_OFF_OPPONENTS   0x02c
#define SIM_OFF_AI_PLAYER   0x02e
#define SIM_OFF_AXIS_YAW    0x030
#define SIM_OFF_AXIS_PITCH  0x034
#define SIM_OFF_AXIS_ROLL   0x038

#define SIM_DRIVER_COUNT    10
#define SIM_DRIVER_STRIDE   0x4e
#define SIM_DRIVER_BYTES    (SIM_DRIVER_COUNT * SIM_DRIVER_STRIDE)   /* 780 */
#define SIM_OFF_DRIVERS_RAW 0x040

#define SIM_ENTITY_COUNT    64
#define SIM_ENTITY_STRIDE   0xae
#define SIM_ENTITY_BYTES    (SIM_ENTITY_COUNT * SIM_ENTITY_STRIDE)   /* 11136 at 64 */
#define SIM_OFF_ENTITIES_RAW 0x34c

/* v2: the time base and the random source.  These live after the raw record arrays so the
 * v1 offsets (and the raw arrays) do not move. */
#define SIM_OFF_FRAME_DELTA   (SIM_OFF_ENTITIES_RAW + SIM_ENTITY_BYTES)  /* u32  [0x12D6C]  delta ms of this frame */
#define SIM_OFF_DELTA_SCALE   (SIM_OFF_FRAME_DELTA + 4)   /* u32  [0x12D70]  ((delta >> 2) << 16) / 1000 */
#define SIM_OFF_INVERSE_DELTA (SIM_OFF_FRAME_DELTA + 8)   /* u32  [0x12D68]  1000 / delta */
#define SIM_OFF_RNG_A         (SIM_OFF_FRAME_DELTA + 0xc) /* u16  [0x24254] */
#define SIM_OFF_RNG_B         (SIM_OFF_FRAME_DELTA + 0xe) /* u16  [0x24256] */
#define SIM_OFF_RNG_C         (SIM_OFF_FRAME_DELTA + 0x10)/* u16  [0x24258] */

/* 16-byte aligned so the record stays a whole number of cache lines */
#define SIM_RECORD_SIZE      ((SIM_OFF_RNG_C + 2u + 15u) & ~15u)

typedef struct {
    uint16_t    kind;
    uint16_t    count;
    uint32_t    off;
    uint16_t    flags;
    const char *name;
} sim_field;

#endif /* SIMSTATE_H */
