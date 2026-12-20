/*
 * oracle32.h - the tables the differential oracle shares with the translation.
 *
 * The oracle (i386.c running the whole program) and the generated C are the same
 * machine with two implementations of the ISA, so they must agree on the two things
 * that are *emitter* decisions rather than properties of the image:
 *
 *   - where guest time passes.  A poll is a host_poll() at a loop-head label, i.e. at
 *     the target of a backward branch inside one body.  The interpreter polls before
 *     the instruction at such an address, no more and no less; polling anywhere else
 *     moves the tick stream and every later hash differs for a model reason.
 *   - which address belongs to which body.  Every body invocation is an entry in the
 *     trace (ENTRY(0x...) at the top of the body), so the interpreter has to log the
 *     same address for the same transfer; that needs the emitter's (start, end) ranges.
 *
 * Both tables are generated from the emitted C by tools/recomp32/gen-oracle-tables.ps1
 * (build32\oracle_tables.c), so they cannot drift from what build32.ps1 compiles.
 */
#ifndef SLIPSTREAM_ORACLE32_H
#define SLIPSTREAM_ORACLE32_H

#include <stdint.h>

typedef struct { uint32_t start, end; } oracle_body;

extern const oracle_body g_oracle_bodies[];
extern const unsigned    g_oracle_body_count;
extern const uint32_t    g_poll_sites[];
extern const unsigned    g_poll_site_count;

/* Is the instruction at this linear address a poll site of the translation? */
int oracle_is_poll_site(uint32_t addr);

/* The translated body that covers this address, or 0 when the address is not part of
 * any body.  The table is sorted by start and is searched by start, exactly as the
 * translation's find_entry()/find_insn() do. */
const oracle_body *oracle_body_for(uint32_t addr);

/* 1 while the interpreter, and not the translation, is executing the program.  The
 * machine's delivery paths (deliver_vector, machine_mouse) ask this before they call
 * into the guest: call_near() enters the translation, i386_enter() the interpreter. */
int  oracle_active(void);
void oracle_set_active(int on);

/* ---- the per-function harness -------------------------------------------------- */
/* --state-dir DIR: record the machine state at the first entry of every function an
 * interpreted run enters (fn_XXXXXXXX.bin, never overwritten). */
void oracle_record_entry(uint32_t entry);

/* --state-at N:FILE: the same fixture, taken at the Nth entry of the run - a helper's
 * first entry is often far from the call whose state a poll divergence points at. */
void oracle_state_at(uint32_t entry, unsigned long long n);

/* --state-entry ADDR:FILE: the same fixture, taken at the first entry of one body.  This
 * is how a race boot's fixture is recorded: the entry address says *where* the machine
 * must be, without a menu walk's entry count. */
void oracle_state_entry(uint32_t entry);

/* The same capture armed from a host (plugin32.c) instead of the command line: the path
 * is copied so it outlives the caller, and `taken` becomes 1 once the entry has passed
 * (whether or not the file could be written). */
void oracle_arm_state_entry(uint32_t entry, const char *path);
void oracle_disarm_state_entry(void);
int  oracle_state_entry_taken(void);

/* --state FILE: restore that fixture and call --call ADDR (or the recorded entry)
 * instead of booting; --state-out FILE writes the state the replay produced. */
int  oracle_want_replay(void);          /* --state was given */
uint32_t oracle_replay_entry(void);
int  oracle_replay_begin(void);         /* restores the fixture; returns the address */
void oracle_replay_end(const char *cause);

/* --state-dir/--state/--state-out/--state-at/--state-entry/--call/--diff-state on the
 * command line. */
void oracle_option(int argc, char **argv);
int  oracle_diag_active(void);

/* --bodies-report: count the distinct translated bodies a run enters (the oracle's
 * coverage: a body it never enters is a body the per-function harness can only reach
 * through a synthetic entry).  Takes no fixture, so it costs a byte per body. */
int  oracle_wants_body_report(void);
void oracle_body_report(void);
extern unsigned g_body_seen_n;         /* bodies entered so far */

/* --diff-state A --diff-state B: compare and exit (1 when they differ). */
int  oracle_diff_and_exit(void);
int  oracle_diff_requested(void);

/* ---- the harness clock (runtime32.c) ------------------------------------------- */
unsigned long long host_polls(void);
unsigned long long host_virtual_us(void);
void host_set_clock(unsigned long long polls, unsigned long long vt_us);
/* Store the interpreter's register file into g_regs, so the state that is hashed and
 * written to a fixture is the CPU's: the interpreter keeps EIP and the condition codes
 * in its own variables between instructions. */
void oracle_flush_state(void);

#endif /* SLIPSTREAM_ORACLE32_H */
