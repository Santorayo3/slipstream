/*
 * oracle32.c - the differential oracle's harness side.
 *
 * The machine is one binary: the translation (re\recomp32, generated) and this
 * interpreter are two implementations of the ISA over the *same* g_mem, register file,
 * device models, virtual clock and input scripts.  So any difference between a run in
 * one and the same run in the other is a translation or analysis bug by construction -
 * that is the whole point (see tools/README.md, "The differential oracle for this
 * port").
 *
 * This file holds what only the oracle needs:
 *
 *   - the two tables shared with the emitter (build32\oracle_tables.c): poll sites and
 *     translated body ranges, so the interpreter spends guest time and logs entries at
 *     exactly the addresses the translation does;
 *   - the recording and replay plumbing for the per-function harness: --state-dir
 *     writes a fixture at the first entry of every function, --state/--state-out/
 *     --diff-state replay and compare one.
 *
 * The interpreter itself is i386.c; the fixture container is state32.c.
 */
#include "recomp32.h"
#include "oracle32.h"
#include "state32.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

/* ---- the tables ---------------------------------------------------------------- */
int oracle_is_poll_site(uint32_t addr)
{
    unsigned lo = 0, hi = g_poll_site_count;
    while (lo < hi) {
        unsigned mid = (lo + hi) / 2;
        if (g_poll_sites[mid] < addr) lo = mid + 1;
        else hi = mid;
    }
    return lo < g_poll_site_count && g_poll_sites[lo] == addr;
}

const oracle_body *oracle_body_for(uint32_t addr)
{
    /* exact body starts win (find_entry), otherwise the range that covers the address
     * (find_insn): the table is sorted by start, so walk back over the few starts that
     * could still cover it */
    unsigned lo = 0, hi = g_oracle_body_count;
    while (lo < hi) {
        unsigned mid = (lo + hi) / 2;
        if (g_oracle_bodies[mid].start < addr) lo = mid + 1;
        else hi = mid;
    }
    if (lo < g_oracle_body_count && g_oracle_bodies[lo].start == addr)
        return &g_oracle_bodies[lo];
    for (unsigned i = lo; i > 0; i--) {
        const oracle_body *b = &g_oracle_bodies[i - 1];
        if (b->start <= addr && addr <= b->end) return b;
    }
    return 0;
}

/* ---- which implementation is the program --------------------------------------- */
static int g_oracle_active;

int  oracle_active(void) { return g_oracle_active; }
void oracle_set_active(int on) { g_oracle_active = on; }

/* ---- the per-function harness ---------------------------------------------------
 * --state-dir DIR   record a fixture at the first entry of every function
 * --state FILE      replay that fixture instead of booting
 * --call ADDR       ... entering ADDR instead of the recorded entry
 * --state-out FILE  write the state the replay produced
 * --state-entry ADDR:FILE  record the machine at the first entry of one body
 * --diff-state A --diff-state B   compare two fixtures
 * --bodies-report   count the distinct bodies the run enters (coverage, no fixtures)
 *
 * A fixture is never overwritten, so several runs (the logo, a scripted menu walk, a
 * race start) accumulate coverage in one directory.
 */
static const char *g_state_dir;
static const char *g_state_in;
static const char *g_state_out;
static long long    g_state_at = -1;      /* --state-at N:FILE: capture at entry N */
static const char  *g_state_at_path;
static uint32_t     g_state_entry;        /* --state-entry ADDR:FILE: capture there */
static const char  *g_state_entry_path;
static char         g_state_entry_buf[1024];
static int          g_state_entry_taken;
static const char *g_diff_a, *g_diff_b;
static uint32_t    g_call_addr;
static uint32_t    g_replay_entry, g_replay_target;
static int         g_replay_active;
static int         g_body_report;
unsigned           g_body_seen_n;      /* bodies entered so far (i386.c counts them) */

void oracle_option(int argc, char **argv)
{
    for (int i = 1; i < argc; i++) {
        if (!strcmp(argv[i], "--state-dir") && i + 1 < argc) g_state_dir = argv[++i];
        else if (!strcmp(argv[i], "--state") && i + 1 < argc) g_state_in = argv[++i];
        else if (!strcmp(argv[i], "--state-out") && i + 1 < argc) g_state_out = argv[++i];
        else if (!strcmp(argv[i], "--state-at") && i + 1 < argc) {
            const char *v = argv[++i];
            const char *c = strchr(v, ':');
            if (c) { g_state_at = atoll(v); g_state_at_path = c + 1; }
        }
        else if (!strcmp(argv[i], "--state-entry") && i + 1 < argc) {
            const char *v = argv[++i];
            const char *c = strchr(v, ':');
            if (c) { g_state_entry = (uint32_t)strtoul(v, 0, 16); g_state_entry_path = c + 1; }
        }
        else if (!strcmp(argv[i], "--bodies-report")) g_body_report = 1;
        else if (!strcmp(argv[i], "--call") && i + 1 < argc)
            g_call_addr = (uint32_t)strtoul(argv[++i], 0, 16);
        else if (!strcmp(argv[i], "--diff-state") && i + 1 < argc) {
            if (!g_diff_a) g_diff_a = argv[++i];
            else g_diff_b = argv[++i];
        }
    }
}

int oracle_wants_body_report(void) { return g_body_report; }

void oracle_body_report(void)
{
    if (g_body_report)
        fprintf(stderr, "bodies: %u of %u entered (%.1f %%), polls=%llu\n",
                g_body_seen_n, g_oracle_body_count,
                g_oracle_body_count ? 100.0 * g_body_seen_n / g_oracle_body_count : 0.0,
                host_polls());
}

/* --diff-state A --diff-state B: run the comparison and exit with 0 when the two
 * fixtures are identical, 1 when they differ (what function-diff32.ps1 tests). */
int oracle_diff_and_exit(void)
{
    guest_state a, b;
    long n;
    if (!g_diff_a || !g_diff_b) {
        fprintf(stderr, "--diff-state wants two files\n");
        return 2;
    }
    if (!state_load_file(g_diff_a, &a)) return 2;
    if (!state_load_file(g_diff_b, &b)) { state_free(&a); return 2; }
    n = state_diff(&a, &b);
    state_free(&a);
    state_free(&b);
    fprintf(stderr, "state diff: %s\n", n ? "DIFFER" : "identical");
    exit(n ? 1 : 0);
}

int  oracle_want_replay(void) { return g_state_in != NULL; }
uint32_t oracle_replay_entry(void) { return g_call_addr; }

/* Restore the fixture (and call the requested entry).  Returns the address to enter. */
int oracle_replay_begin(void)
{
    guest_state st;
    if (!g_state_in) return 0;
    if (!state_load_file(g_state_in, &st)) exit(2);
    g_replay_entry = st.entry;
    g_replay_target = g_call_addr ? g_call_addr : st.target;
    fprintf(stderr, "state: replay %s fn=%08x target=%08x polls=%llu esp=%08x\n",
            g_state_in, g_replay_entry, g_replay_target, (unsigned long long)st.polls,
            st.entry_esp);
    if (!state_apply(&st)) fprintf(stderr, "state: the fixture did not apply completely\n");
    state_free(&st);
    input_skip_before(host_polls());
    g_replay_active = 1;
    return (int)g_replay_target;
}

void oracle_replay_end(const char *cause)
{
    static int done;
    if (!g_replay_active || done) return;
    done = 1;
    oracle_flush_state();
    if (g_state_out) {
        if (!state_save_file(g_state_out, g_replay_entry, g_replay_target))
            fprintf(stderr, "state: could not write %s\n", g_state_out);
    }
    fprintf(stderr, "replay: fn=%08x target=%08x cause=%s polls=%llu esp=%08x\n",
            g_replay_entry, g_replay_target, cause, host_polls(), R32(0x010));
}

int oracle_diff_requested(void) { return g_diff_a != NULL; }

/* True when any oracle state option is active.  runtime32.c uses this to keep the full
 * entry/state bookkeeping when a fixture is being recorded or replayed. */
int oracle_diag_active(void)
{
    return g_state_dir != NULL || g_state_in != NULL || g_state_out != NULL ||
           (g_state_at >= 0 && g_state_at_path != NULL) ||
           g_state_entry_path != NULL || g_body_report;
}

/* A fixture at every first entry.  The machine state is captured before the body runs,
 * so the fixture is exactly the state the recorded run entered it with. */
void oracle_record_entry(uint32_t entry)
{
    char path[512];
    FILE *f;
    if (!g_state_dir) return;
    snprintf(path, sizeof path, "%s/fn_%08x.bin", g_state_dir, entry);
    f = fopen(path, "rb");
    if (f) { fclose(f); return; }                /* never overwrite: coverage accumulates */
    oracle_flush_state();
    if (state_save_file(path, entry, entry))
        fprintf(stderr, "state: recorded %s\n", path);
}

/* --state-entry ADDR:FILE: a fixture at the first entry of one named body.  A race boot
 * wants the machine *before* the loader runs, and the caller cannot say which entry
 * number that is - the count depends on the menu walk.  The body's address can. */
void oracle_arm_state_entry(uint32_t entry, const char *path)
{
    g_state_entry_taken = 0;
    if (!path || !*path) {
        g_state_entry_path = NULL;
        return;
    }
    snprintf(g_state_entry_buf, sizeof g_state_entry_buf, "%s", path);
    g_state_entry = entry;
    g_state_entry_path = g_state_entry_buf;
}

void oracle_disarm_state_entry(void)
{
    g_state_entry_path = NULL;
}

int oracle_state_entry_taken(void)
{
    return g_state_entry_taken;
}

void oracle_state_entry(uint32_t entry)
{
    if (!g_state_entry_path || entry != g_state_entry) return;
    oracle_flush_state();
    if (state_save_file(g_state_entry_path, entry, entry))
        fprintf(stderr, "state: wrote %s at the first entry of %08x (poll %llu)\n",
                g_state_entry_path, entry, host_polls());
    g_state_entry_path = 0;                      /* once */
    g_state_entry_taken = 1;
}

/* --state-at N:FILE: the same container, but taken at the Nth entry of the run - the
 * state the body at that entry was handed, whatever its entry number.  A body's *first*
 * entry is often long before the state that matters (a helper called in a loop), and a
 * divergence found by hashing polls is a specific call: this is how its state is lifted
 * out and replayed in both builds. */
void oracle_state_at(uint32_t entry, unsigned long long n)
{
    if (g_state_at < 0 || !g_state_at_path) return;
    if (n < (unsigned long long)g_state_at) return;
    oracle_flush_state();
    if (state_save_file(g_state_at_path, entry, entry))
        fprintf(stderr, "state: wrote %s at entry %llu (%08x)\n", g_state_at_path, n, entry);
    g_state_at = -1;                             /* once */
}
