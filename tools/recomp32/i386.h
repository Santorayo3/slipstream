/*
 * i386.h - a 32-bit 386 interpreter for the modules the program loads at run time.
 *
 * Slipstream's sound support is not in SLIPSTRM.EXE: the executable loads a per-card
 * driver body out of HMIDRV.386 into a DPMI block, builds a descriptor for it and calls
 * it through a far pointer.  That body is flat 32-bit code whose *own* addressing is
 * segment-relative - `MOV [0xBA],DS`, a service table of 32-bit offsets at +0x100 and
 * `CALL EBX` into it - so it cannot be part of the translated image, whose code assumes
 * base 0 for every selector.  An interpreter that carries real segment bases runs it
 * unmodified, and on the same memory the translated program uses.
 */
#ifndef SLIPSTREAM_I386_H
#define SLIPSTREAM_I386_H

#include <stdint.h>

/* Enter a loaded module at offset:selector and execute until it returns to the caller
 * (the far return frame the caller pushed).  Returns 1 when it returned, 0 when it
 * stopped instead (an opcode the interpreter does not implement, a step budget that ran
 * out, or a fault) - the reason has then been reported on stderr. */
int i386_call_far(uint32_t offset, uint16_t selector);

/* The same for real-mode code: the input module the program copies into a DOS block is a
 * 16-bit INT 15h keyboard hook, so operand and address size default to 2. */
int i386_call_far16(uint32_t offset, uint16_t selector);

/* Run the program's own code at a linear address with the interpreter, from a clean
 * register file (segments base 0, ESP = the stack top with a sentinel return address),
 * until the region returns to the sentinel.  SLIP_RUN_AT=<addr> selects it.  Returns 1
 * when the region returned, 0 otherwise (the reason is reported on stderr). */
int i386_probe(uint32_t offset);

#endif /* SLIPSTREAM_I386_H */
