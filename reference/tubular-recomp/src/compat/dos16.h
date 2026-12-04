/*
 * dos16.h - execution model for the decompiled 16-bit MS-DOS code of Tubular Worlds.
 *
 * The program was a small-model DOS executable: 64 KiB code segment at paragraph 0,
 * the data segment (DGROUP) directly behind it, the stack after the image.  In real
 * mode a linear address is segment*16 + offset, so the whole machine is one flat
 * byte range, and the decompiled C refers to its globals by those linear addresses.
 *
 *   dos_mem[0 .. 0xffff]        code segment  (CS = 0x0000)
 *   dos_mem[0xffd0 .. ]         data segment  (DS = 0x0ffd, part2)
 *   dos_mem[0x1c1a0 .. ]        stack         (SS = 0x1c1a, part2)
 *
 * The image itself is loaded by the runtime; everything here is only the model.
 */
#ifndef TUBULAR_DOS16_H
#define TUBULAR_DOS16_H

#include <stdint.h>
#include <stddef.h>
#include <stdbool.h>

typedef uint8_t undefined1;
typedef uint16_t undefined2;
typedef uint32_t undefined4;
typedef uint64_t undefined8;
typedef uint8_t undefined;
typedef int8_t sbyte;
typedef uint8_t byte;
typedef unsigned int uint;
typedef uint16_t ushort;
typedef uint32_t ulong;
typedef int16_t sshort;
typedef int32_t slong;

#define DOS_MEM_SIZE 0x110000u

extern uint8_t dos_mem[DOS_MEM_SIZE];

/* A linear real-mode address -> host pointer into the emulated memory. */
#define DOS_AT(a) (dos_mem + (uint32_t)(a))

/* Calling convention keywords the decompiler prints inside prototypes. */
#define __cdecl16near
#define __stdcall16near
#define __cdecl16far
#define __stdcall16far
#define __regcall
#define __far
#define __near

/* Ghidra's "code" type: a pointer to executable code (called through swi() below). */
typedef undefined2 code();

/* Software interrupt: returns the address of the handler (DOS/BIOS dispatch). */
void *swi(int vector);
/* Port I/O. */
uint8_t in(uint16_t port);
void out(uint16_t port, uint8_t value);
/* Reachable only from data: the decompiler emits this where control flow is bogus. */
void halt_baddata(void);

/* Value manipulation helpers the 16-bit decompiler emits. */
#define CONCAT11(a,b)  ((uint16_t)(((uint16_t)(uint8_t)(a) << 8) | (uint8_t)(b)))
#define CONCAT12(a,b)  ((uint32_t)(((uint32_t)(uint8_t)(a) << 16) | (uint16_t)(b)))
#define CONCAT13(a,b)  ((uint32_t)(((uint32_t)(uint8_t)(a) << 24) | (uint32_t)(b) & 0x00ffffffu))
#define CONCAT21(a,b)  ((uint32_t)(((uint32_t)(uint16_t)(a) << 16) | (uint8_t)(b)))
#define CONCAT22(a,b)  ((uint32_t)(((uint32_t)(uint16_t)(a) << 16) | (uint16_t)(b)))
#define CONCAT31(a,b)  ((uint32_t)(((uint32_t)(a) << 8) | (uint8_t)(b)))
#define CONCAT44(a,b)  ((uint64_t)(((uint64_t)(uint32_t)(a) << 32) | (uint32_t)(b)))

#define SUB41(x,n)     ((uint8_t)((uint32_t)(x) >> (8 * (n))))
#define SUB42(x,n)     ((uint16_t)((uint32_t)(x) >> (8 * (n))))
#define SUB21(x,n)     ((uint8_t)((uint16_t)(x) >> (8 * (n))))
#define SUB81(x,n)     ((uint8_t)((uint64_t)(x) >> (8 * (n))))
#define SUB82(x,n)     ((uint16_t)((uint64_t)(x) >> (8 * (n))))
#define SUB84(x,n)     ((uint32_t)((uint64_t)(x) >> (8 * (n))))

#define ZEXT12(x)      ((uint16_t)(uint8_t)(x))
#define ZEXT14(x)      ((uint32_t)(uint8_t)(x))
#define ZEXT18(x)      ((uint64_t)(uint8_t)(x))
#define ZEXT24(x)      ((uint32_t)(uint16_t)(x))
#define ZEXT28(x)      ((uint64_t)(uint16_t)(x))
#define ZEXT48(x)      ((uint64_t)(uint32_t)(x))
#define SEXT12(x)      ((uint16_t)(int16_t)(int8_t)(x))
#define SEXT14(x)      ((uint32_t)(int32_t)(int8_t)(x))
#define SEXT18(x)      ((uint64_t)(int64_t)(int8_t)(x))
#define SEXT24(x)      ((uint32_t)(int32_t)(int16_t)(x))
#define SEXT28(x)      ((uint64_t)(int64_t)(int16_t)(x))
#define SEXT48(x)      ((uint64_t)(int64_t)(int32_t)(x))

#define CARRY1(a,b)    ((uint8_t)((uint8_t)((a) + (b)) < (uint8_t)(a)))
#define CARRY2(a,b)    ((uint8_t)((uint16_t)((a) + (b)) < (uint16_t)(a)))
#define CARRY4(a,b)    ((uint8_t)((uint32_t)((a) + (b)) < (uint32_t)(a)))
#define CARRY8(a,b)    ((uint8_t)((uint64_t)((a) + (b)) < (uint64_t)(a)))
#define SCARRY1(a,b)   ((uint8_t)((int8_t)((a) + (b)) < (int8_t)(a)))
#define SCARRY2(a,b)   ((uint8_t)((int16_t)((a) + (b)) < (int16_t)(a)))
#define SCARRY4(a,b)   ((uint8_t)((int32_t)((a) + (b)) < (int32_t)(a)))
#define SBORROW1(a,b)  ((uint8_t)((int8_t)((a) - (b)) < (int8_t)(a)))
#define SBORROW2(a,b)  ((uint8_t)((int16_t)((a) - (b)) < (int16_t)(a)))
#define SBORROW4(a,b)  ((uint8_t)((int32_t)((a) - (b)) < (int32_t)(a)))

#endif /* TUBULAR_DOS16_H */
