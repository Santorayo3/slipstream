/*
 * dos32.h - the DOS, DPMI and BIOS services the recompiled program calls.
 *
 * The generated code turns every INT into dos_int(vector) with the argument registers
 * already loaded, so a service here is a function of g_regs and g_mem: it reads the
 * arguments, writes the results (and CF) back, and returns.  That is the same shape as
 * the interrupt handlers of the 16-bit project's dos.c/bios.c, minus real mode.
 *
 * Addresses inside the guest are linear.  A DOS call that takes a pointer takes a
 * *flat* one: the Watcom runtime loads a linear address into EDX and the extender
 * resolves it, so the pointer is `base(DS) + the full 32-bit register`.  DS is a
 * selector, and its base is 0 for every selector the loader built (the program's data
 * references are absolute linear addresses) unless the guest allocated a descriptor
 * itself - the SOS driver loader does, to give a DPMI block a base of its own.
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

/* Bind the DS selector model to the pointer arithmetic the machine needs: the base a
 * selector was given through INT 31h (0 for the program's own flat selectors). */
uint32_t dos32_seg_base(uint16_t selector);

/* The interrupt vector table the program builds through INT 21h 25h/35h and INT 31h
 * 0204h/0205h.  A vector is a linear address (every selector the loader built has base
 * 0), which is exactly what the delivery path in runtime32.c needs. */
uint32_t dos32_vector(uint8_t n);
/* The code selector the installed far pointer named (0 for a flat client vector). */
uint16_t dos32_vector_sel(uint8_t n);
void     dos32_set_vector(uint8_t n, uint32_t off);

/* The *real-mode* vector table: INT 31h 0200h/0201h are a separate namespace from the
 * protected-mode one above (DOS/4GW's INT 21h 25h/35h are extended to the protected-mode
 * table, so they stay in it).  A real-mode vector is a segment:offset pair, which is how
 * it has to be run - the input module the program installs on INT 15h is 16-bit code in
 * a DOS block, and its `JMP FAR` chain goes through the segment. */
uint32_t dos32_rm_vector(uint8_t n);      /* (segment << 16) | offset, 0 when none */
void     dos32_set_rm_vector(uint8_t n, uint16_t seg, uint16_t off);

/* A selector whose base is `seg * 16` (the DPMI "segment to descriptor" mapping), so the
 * interpreter can run real-mode code with the segment base the machine gave it. */
uint16_t dos32_rm_alias(uint16_t seg);
uint16_t dos32_flat_selector(void);
int dos32_is_our_selector(uint16_t sel);

/* ---- the mouse (INT 33h) -------------------------------------------------------
 * The machine has one, and the program's input module polls it for motion and takes its
 * buttons through the event handler it installs with 000Ch.  These are the hooks a
 * scripted event (or the windowed front end later) needs. */
uint32_t dos32_mouse_handler(uint16_t *mask);   /* linear address of the handler, 0 if none */
void     dos32_mouse_move(int dx, int dy);
void     dos32_mouse_buttons(int b);
void     dos32_mouse_state(int *bx, int *cx, int *dy);

/* ---- the BIOS keyboard buffer (0040:001A..003D) --------------------------------
 * What INT 16h reads and the machine's key delivery writes when the program's own
 * INT 15h/AH=4F hook does not consume a scan code. */
void dos32_kbd_flush(void);
int  dos32_kbd_empty(void);
int  dos32_kbd_push(uint8_t scan, uint8_t ascii);
int  dos32_kbd_peek(uint8_t *scan, uint8_t *ascii);   /* without removing */
void dos32_kbd_pop(void);

#endif /* SLIPSTREAM_DOS32_H */
