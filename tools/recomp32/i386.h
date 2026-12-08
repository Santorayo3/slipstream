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

/* ---- the differential oracle ---------------------------------------------------
 * The same interpreter, promoted from "runs the driver modules" to "runs the whole
 * program": the machine boots it exactly as it boots the translation (flat CS, ESP from
 * the LE header, the entry thunk), it polls where the emitter polls and logs the body
 * entries the emitter's ENTRY() logs, so the two builds can be compared byte for byte.
 * --oracle selects it. */
int  i386_run_program(uint32_t entry);   /* the whole program; returns only on a fault */

/* The same machine, running an image the translation does not know (PLAYGDV.EXE, the .GDV
 * player): no body table, so no entry tracking - guest time advances at every backward
 * branch instead of at the emitter's poll sites.  SLIP_ENTRY naming an entry other than the
 * translated program's selects it. */
int  i386_run_foreign(uint32_t entry);

/* One function or one interrupt handler, from the machine state as it stands: runs until
 * the body it was entered at returns (the emitted body's RET/IRET).  Deliveries use it
 * instead of call_near().  Returns 1 when it returned. */
int  i386_enter(uint32_t entry);
/* The same, under a selector the caller names: a module's interrupt handler runs with the
 * module's CS while the pushed frame keeps the interrupted one. */
int  i386_enter_seg(uint32_t entry, uint16_t selector);
/* A hardware interrupt into module code (the SOS driver's IRQ handler). */
int  i386_call_handler(uint32_t offset, uint16_t selector);

#endif /* SLIPSTREAM_I386_H */
