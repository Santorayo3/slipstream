/*
 * le32.h - the DOS/4GW Linear Executable loader, in C.
 *
 * tools/ghidra/le-image.ps1 is the measured, documented loader and stays the reference for
 * the analysis: it writes the flat image Ghidra imports and the layout file that names the
 * entry and the stack.  This is the same algorithm in C, so the machine the Unity plugin
 * runs can build its image from the user's own SLIPSTRM.EXE at run time instead of reading
 * a derived file that may not ship (docs/unity-plan.md section 3).
 *
 * The two are checked against each other: `tools/machinecheck` builds the image from
 * res/game/SLIPSTRM.EXE with this loader and compares it byte for byte with
 * re/import/slipstrm.img, the file le-image.ps1 produced and every run since used.
 */
#ifndef SLIPSTREAM_LE32_H
#define SLIPSTREAM_LE32_H

#include <stddef.h>
#include <stdint.h>

/* The object bases DOS/4GW gives SLIPSTRM.EXE.  The linker's e32_vbase fields say
 * 0x10000 / 0x70000 / 0x80000; DOS/4GW places the automatic-data object (3) at the next
 * 64 KiB boundary after the code object (0x10000 + 0x5D4C4 -> 0x70000) and the small
 * object (2) just below it (0x6F000).  Measured - the reason is in le-image.ps1's header
 * and re/import/slipstrm.layout.txt records the result. */
extern const uint32_t le_slipstrm_bases[3];

/* Builds the flat image from the bytes of an LE file.  `bases` may be NULL (e32_vbase is
 * then used), or the per-object bases in object order.  `*out` is malloc'd and the caller
 * frees it.  Returns 1 on success, 0 with `err` filled in. */
int le_build_image(const uint8_t *file, size_t file_len, const uint32_t *bases,
                   uint8_t **out, size_t *out_len,
                   uint32_t *entry, uint32_t *stack,
                   char *err, size_t err_len);

#endif /* SLIPSTREAM_LE32_H */
