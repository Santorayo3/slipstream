/* The simulation-state contract, version 1.
 *
 * Shared by the two ends: the harness writes it (SLIP_SIM_SNAPSHOT, runtime32.c) and simdiff
 * reads it.  The byte map, the field list and the semantics are in docs/sim-contract.md; this
 * header is only the wire format both sides compile against.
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
#define SIM_VERSION     1u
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
#define SIM_OFF_GAME_CLOCK  0x018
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

#define SIM_ENTITY_COUNT    20
#define SIM_ENTITY_STRIDE   0xae
#define SIM_ENTITY_BYTES    (SIM_ENTITY_COUNT * SIM_ENTITY_STRIDE)   /* 3480 */
#define SIM_OFF_ENTITIES_RAW 0x34c

#define SIM_RECORD_SIZE     (SIM_OFF_ENTITIES_RAW + SIM_ENTITY_BYTES) /* 0x10e4 */

typedef struct {
    uint16_t    kind;
    uint16_t    count;
    uint32_t    off;
    uint16_t    flags;
    const char *name;
} sim_field;

#endif /* SIMSTATE_H */
