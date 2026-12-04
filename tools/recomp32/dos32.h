/*
 * dos32.h - the DOS, DPMI and BIOS services the recompiled program calls.
 *
 * The generated code turns every INT into dos_int(vector) with the argument registers
 * already loaded, so a service here is a function of g_regs and g_mem: it reads the
 * arguments, writes the results (and CF) back, and returns.  That is the same shape as
 * the interrupt handlers of the 16-bit project's dos.c/bios.c, minus real mode.
 *
 * Addresses inside the guest are linear unless a call documents a real-mode pointer
 * (DS:DX on the DOS file calls, ES:EDI on the DPMI calls).  The flat image puts every
 * object at its linear address, so a "segment" in this model is just the top 16 bits of
 * a real-mode linear address: real-mode pointers are evaluated as sel*16 + offset, which
 * is also what Ghidra's p-code computes for a segment override.
 */
#ifndef SLIPSTREAM_DOS32_H
#define SLIPSTREAM_DOS32_H

#include "recomp32.h"

/* Builds the synthetic PSP, environment and IVT shadow the startup reads.  Called once
 * from the boot path (runtime32.c), before RECOMP_ENTRY. */
void dos32_init(void);

/* The service dispatcher: INT 21h/2Fh/31h/10h/11h/16h/33h/67h.  Returns 0 when the
 * vector is not modelled (the caller reports it). */
int dos32_int(uint8_t vector);

/* True while the guest has asked to terminate (INT 21h AH=4Ch, or a fatal DOS error). */
int  dos32_exited(void);

/* Where DOS file names are looked up (default: res/game). */
void dos32_set_root(const char *dir);

#endif /* SLIPSTREAM_DOS32_H */
