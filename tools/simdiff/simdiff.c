/* simdiff - compare two simulation-state snapshot streams by field name.
 *
 *   simdiff A.simrec B.simrec [-q] [-max N] [-from POLL]
 *
 * Both files must carry the same format version and the same field table; then every record
 * pair is compared field by field, except the fields the writer marked SIM_F_CONTEXT (the
 * harness clock and the guest pc, which a reimplementation cannot reproduce).  A difference is
 * printed as
 *
 *   step 12: track 0x0006 -> 0x0007
 *   step 40: driver_records first differs at +0x02e (A +02e:00 | B +02e:01)
 *
 * and the tool exits 1.  The format is tools/recomp32/simstate.h; the semantics are in
 * docs/sim-contract.md.
 *
 * -from POLL aligns two runs that start at different points (a recorded front end versus a
 * replay from a fixture): each stream is advanced to its first record whose `polls` is at
 * least POLL, so the pair compared at every step is the same guest instant.  Records are
 * paired by index afterwards - two runs that agree are then record-for-record the same.
 */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "../recomp32/simstate.h"

typedef struct {
    uint16_t kind, count, name_len, flags;
    uint32_t off;
    char     name[64];
} field;

typedef struct {
    FILE    *fp;
    uint32_t version, record_size, nfields;
    field    f[32];
    uint8_t  pending[8192];             /* a record read while seeking, not yet compared */
    int      has_pending;
} stream;

static int read_header(stream *s, const char *path)
{
    uint8_t hdr[SIM_HDR_SIZE], d[12];
    s->fp = fopen(path, "rb");
    if (!s->fp) { fprintf(stderr, "simdiff: cannot open %s\n", path); return 0; }
    if (fread(hdr, 1, sizeof hdr, s->fp) != sizeof hdr) { fprintf(stderr, "simdiff: %s is too short\n", path); return 0; }
    if (memcmp(hdr, SIM_MAGIC, SIM_MAGIC_LEN) != 0) { fprintf(stderr, "simdiff: %s is not a SLIPSIM stream\n", path); return 0; }
    memcpy(&s->version, hdr + 8, 4);
    memcpy(&s->record_size, hdr + 12, 4);
    memcpy(&s->nfields, hdr + 16, 4);
    if (s->version != SIM_VERSION) {
        fprintf(stderr, "simdiff: %s has version %u, this tool speaks %u\n", path, s->version, SIM_VERSION);
        return 0;
    }
    if (s->nfields > 32) { fprintf(stderr, "simdiff: %s declares %u fields\n", path, s->nfields); return 0; }
    for (uint32_t i = 0; i < s->nfields; i++) {
        field *fl = &s->f[i];
        if (fread(d, 1, sizeof d, s->fp) != sizeof d) { fprintf(stderr, "simdiff: %s ends inside the field table\n", path); return 0; }
        fl->kind  = (uint16_t)(d[0] | (d[1] << 8));
        fl->count = (uint16_t)(d[2] | (d[3] << 8));
        memcpy(&fl->off, d + 4, 4);
        fl->name_len = (uint16_t)(d[8] | (d[9] << 8));
        fl->flags    = (uint16_t)(d[10] | (d[11] << 8));
        if (fl->name_len >= sizeof fl->name) { fprintf(stderr, "simdiff: field name too long\n"); return 0; }
        if (fread(fl->name, 1, fl->name_len, s->fp) != fl->name_len) { fprintf(stderr, "simdiff: %s ends inside a field name\n", path); return 0; }
        fl->name[fl->name_len] = 0;
        if (fl->name_len & 3) { uint8_t pad[3]; if (fread(pad, 1, 4 - (fl->name_len & 3), s->fp) != (size_t)(4 - (fl->name_len & 3))) return 0; }
    }
    return 1;
}

static int same_table(stream *a, stream *b)
{
    if (a->nfields != b->nfields || a->record_size != b->record_size) {
        fprintf(stderr, "simdiff: different shape (fields %u/%u, record %u/%u bytes)\n",
                a->nfields, b->nfields, a->record_size, b->record_size);
        return 0;
    }
    for (uint32_t i = 0; i < a->nfields; i++) {
        field *x = &a->f[i], *y = &b->f[i];
        if (x->kind != y->kind || x->count != y->count || x->off != y->off || strcmp(x->name, y->name)) {
            fprintf(stderr, "simdiff: field %u differs in the table ('%s' vs '%s')\n", i, x->name, y->name);
            return 0;
        }
    }
    return 1;
}

static size_t field_width(const field *f)
{
    switch (f->kind) {
    case SIM_U8:  return 1;
    case SIM_U16: case SIM_I16: return 2;
    case SIM_U32: case SIM_I32: return 4;
    case SIM_U64: return 8;
    default:      return f->count;
    }
}

/* The guest instant a record belongs to, by the field's name so no offset is guessed. */
static uint64_t rec_polls(const stream *s, const uint8_t *rec)
{
    for (uint32_t i = 0; i < s->nfields; i++)
        if (s->f[i].kind == SIM_U64 && !strcmp(s->f[i].name, "polls")) {
            uint64_t v;
            memcpy(&v, rec + s->f[i].off, 8);
            return v;
        }
    return 0;
}

static int next_record(stream *s, uint8_t *rec)
{
    if (s->has_pending) {
        memcpy(rec, s->pending, s->record_size);
        s->has_pending = 0;
        return 1;
    }
    return fread(rec, 1, s->record_size, s->fp) == s->record_size;
}

/* --from POLL: advance to the first record at or after that poll, keeping it for the
 * comparison.  Returns how many records were skipped. */
static long skip_to(stream *s, uint8_t *rec, uint64_t from)
{
    long n = 0;
    if (from == 0) return 0;
    for (;;) {
        if (!next_record(s, rec)) return n;
        if (rec_polls(s, rec) >= from) {
            memcpy(s->pending, rec, s->record_size);
            s->has_pending = 1;
            return n;
        }
        n++;
    }
}

static void format_value(const field *f, const uint8_t *rec, char *out, size_t n)
{
    switch (f->kind) {
    case SIM_U8:  snprintf(out, n, "0x%02x", *(const uint8_t *)(rec + f->off)); break;
    case SIM_U16: { uint16_t v; memcpy(&v, rec + f->off, 2); snprintf(out, n, "0x%04x", v); break; }
    case SIM_U32: { uint32_t v; memcpy(&v, rec + f->off, 4); snprintf(out, n, "0x%08x", v); break; }
    case SIM_I16: { int16_t v; memcpy(&v, rec + f->off, 2); snprintf(out, n, "%d", v); break; }
    case SIM_I32: { int32_t v; memcpy(&v, rec + f->off, 4); snprintf(out, n, "%d", v); break; }
    case SIM_U64: { uint64_t v; memcpy(&v, rec + f->off, 8); snprintf(out, n, "%llu", (unsigned long long)v); break; }
    default: {
        const uint8_t *p = rec + f->off;
        size_t bytes = f->count, shown = 0, i;
        out[0] = 0;
        for (i = 0; i < bytes && shown < n - 24; i++) {
            if (p[i]) {
                int k = snprintf(out + shown, n - shown, "%s+%03x:%02x", shown ? " " : "", (unsigned)i, p[i]);
                if (k <= 0) break;
                shown += (size_t)k;
            }
        }
        if (!shown) snprintf(out, n, "(all zero)");
        else if (i < bytes) { snprintf(out + shown, n - shown, " ..."); }
        break;
    }
    }
}

int main(int argc, char **argv)
{
    stream a, b;
    uint8_t *ra, *rb;
    long diffs = 0, max = 5, steps = 0, first = -1;
    int quiet = 0;
    unsigned long long skip_from = 0;
    const char *pa = NULL, *pb = NULL;

    for (int i = 1; i < argc; i++) {
        if (!strcmp(argv[i], "-q")) quiet = 1;
        else if (!strcmp(argv[i], "-max") && i + 1 < argc) max = strtol(argv[++i], NULL, 0);
        else if ((!strcmp(argv[i], "-from") || !strcmp(argv[i], "--from")) && i + 1 < argc)
            skip_from = strtoull(argv[++i], NULL, 0);
        else if (!pa) pa = argv[i];
        else if (!pb) pb = argv[i];
    }
    if (!pa || !pb) { fprintf(stderr, "usage: simdiff A.simrec B.simrec [-q] [-max N] [-from POLL]\n"); return 2; }
    memset(&a, 0, sizeof a);
    memset(&b, 0, sizeof b);
    if (!read_header(&a, pa) || !read_header(&b, pb)) return 2;
    if (!same_table(&a, &b)) return 2;
    ra = (uint8_t *)malloc(a.record_size);
    rb = (uint8_t *)malloc(b.record_size);
    if (!ra || !rb) { fprintf(stderr, "simdiff: out of memory\n"); return 2; }
    if (skip_from) {
        long sa = skip_to(&a, ra, skip_from);
        long sb = skip_to(&b, rb, skip_from);
        printf("simdiff: from poll %llu (skipped %ld + %ld record(s))\n", skip_from, sa, sb);
    }
    for (;;) {
        size_t na = next_record(&a, ra) ? a.record_size : 0;
        size_t nb = next_record(&b, rb) ? b.record_size : 0;
        if (na != a.record_size || nb != b.record_size) {
            if (na != nb) {
                printf("simdiff: the streams have different lengths (A %ld, B %ld record(s))\n",
                       steps, steps + ((nb == b.record_size) ? 1 : 0));
                return 1;
            }
            break;
        }
        steps++;
        for (uint32_t i = 0; i < a.nfields; i++) {
            field *f = &a.f[i];
            size_t w;
            if (f->flags & SIM_F_CONTEXT) continue;
            w = field_width(f);
            if (f->off + w > a.record_size) { fprintf(stderr, "simdiff: field %s is outside the record\n", f->name); return 2; }
            if (memcmp(ra + f->off, rb + f->off, w) == 0) continue;
            diffs++;
            if (first < 0) first = steps - 1;
            if (!quiet && diffs <= max) {
                char va[160], vb[160];
                format_value(f, ra, va, sizeof va);
                format_value(f, rb, vb, sizeof vb);
                if (f->kind == SIM_BYTES) {
                    size_t k = 0;
                    while (k < w && ra[f->off + k] == rb[f->off + k]) k++;
                    printf("step %ld: %s first differs at +0x%03x (A %s | B %s)\n", steps - 1, f->name, (unsigned)k, va, vb);
                } else {
                    printf("step %ld: %s %s -> %s\n", steps - 1, f->name, va, vb);
                }
            }
        }
    }
    if (diffs) {
        printf("simdiff: %ld field difference(s) over %ld step(s), first at step %ld\n", diffs, steps, first);
        return 1;
    }
    printf("simdiff: identical - %ld step(s), %u field(s) in the table\n", steps, a.nfields);
    return 0;
}
