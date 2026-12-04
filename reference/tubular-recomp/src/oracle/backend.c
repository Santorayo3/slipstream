/* Backend for the interpreter: the original bytes are the program. */
#include "cpu16.h"
#include "cpu86.h"

void guest_start(void)
{
    cpu86_run();
}

void guest_call(uint16_t offset)
{
    cpu86_inject_call(offset);
}

void guest_replay(uint16_t offset)
{
    cpu86_replay(offset);
}

void guest_reset(uint16_t entry_ip)
{
    cpu86_set_poll_map(guest_poll_sites);
    cpu86_set_entry(entry_ip);
}
