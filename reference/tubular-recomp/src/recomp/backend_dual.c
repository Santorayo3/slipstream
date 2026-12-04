/*
 * backend_dual.c - the program side of the machine for the windowed build.
 *
 * TUBWORLD.BAT ran PART1 (the publisher's logo screen) and then PART2 (the game), so
 * the window does the same, but in one process: both translations are linked into
 * tubular.exe and the machine boots one after the other (machine_reboot()).
 *
 * The dispatchers below forward to the translation of the program that was booted
 * last.  PART1's generated C is built with its symbols prefixed (`p1_`, see
 * tools\recomp\build.ps1), so the two translations can live side by side; PART2 keeps
 * the plain names, exactly as in the headless build.
 *
 * A build without PART1's translation still links: the `p1_` dispatcher is weak and
 * guest_program_available(1) then reports 0, so the frontend starts with the game.
 */
#include "cpu16.h"

void call_near(uint16_t offset);                        /* PART2 */
extern void p1_call_near(uint16_t offset) __attribute__((weak));   /* PART1 */

static int      active_part = 2;
static uint16_t entry_ip = 0x10;

void guest_program_select(int part)
{
    if (part == 1 && !p1_call_near) part = 2;
    active_part = part;
}

int guest_program_available(int part)
{
    return part == 1 ? p1_call_near != 0 : 1;
}

void guest_start(void)
{
    if (active_part == 1) { if (p1_call_near) p1_call_near(entry_ip); }
    else call_near(entry_ip);
}

void guest_call(uint16_t offset)
{
    if (active_part == 1) { if (p1_call_near) p1_call_near(offset); }
    else call_near(offset);
}

void guest_replay(uint16_t offset)
{
    /* the generated function returns to C after its RET, so a plain call is the
     * whole replay; the guest stack frame it was entered with is left as it was */
    guest_call(offset);
}

void guest_reset(uint16_t entry)
{
    entry_ip = entry ? entry : 0x10;
}
