/*
 * cpu86.h - a real-mode 8086/186 interpreter: the ground truth for the recompiled code.
 *
 * It executes the original bytes of the game on the same machine (the mem_read and
 * mem_write accessors, port_in/out, dos_int, the virtual clock and every video/OPL
 * model) that the generated C runs on.  A difference between the two is therefore a
 * translation or analysis bug, not a model difference: that is what the per-function
 * differential compares.
 *
 * Registers live in g_regs with exactly the layout of cpu16.h (the Ghidra one), so a
 * machine state can be dumped and compared byte for byte.
 */
#ifndef TUBULAR_CPU86_H
#define TUBULAR_CPU86_H

#include <stdint.h>

/* Execute until the guest exits (dos_int longjmps out), a frame limit is hit or the
 * decoder meets an instruction the game is not supposed to use. */
void cpu86_run(void);

/* One instruction.  Returns 0, or -1 with cpu86_error() set.  The run loop adds the
 * host_poll() call at the exported loop heads; a harness that wants raw instruction
 * semantics calls this directly. */
int cpu86_step(void);
const char *cpu86_error(void);

/* Deliver a hardware interrupt the way the runtime does for the generated code:
 * run the handler at CS:offset as if it had been called near, and let its IRET return
 * here.  Nothing is pushed on the guest stack (the runtime models int 8/9 that way). */
void cpu86_inject_call(uint16_t offset);

/* Run one function alone until it leaves its stack frame, for the per-function
 * harness (the state was restored from a fixture first). */
void cpu86_replay(uint16_t offset);

/* The generated code polls at the branch targets EmitC marked; the interpreter must poll
 * at the same guest instruction boundaries or timer interrupts arrive at different
 * places.  The map is 8192 bytes, one bit per 64 KiB code offset. */
void cpu86_set_poll_map(const unsigned char *map);

/* Start address inside the code segment (the MZ entry point, normally 0x10). */
void cpu86_set_entry(uint16_t ip);

extern uint16_t cpu86_ip;
extern unsigned long cpu86_insns;

#endif
