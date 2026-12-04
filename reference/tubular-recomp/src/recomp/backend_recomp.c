/* Backend for the static recompilation: the generated C is the program. */
#include "recomp.h"

void guest_start(void)
{
    RECOMP_ENTRY();
}

void guest_call(uint16_t offset)
{
    call_near(offset);
}

void guest_replay(uint16_t offset)
{
    /* the generated function returns to C after its RET, so a plain call is the
     * whole replay; the guest stack frame it was entered with is left as it was */
    call_near(offset);
}

void guest_reset(uint16_t entry_ip)
{
    (void)entry_ip;
}
