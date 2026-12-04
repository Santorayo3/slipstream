/*
 * state.c - the fixture container and the state diff of the per-function harness.
 * See state.h for the format and docs/oracle.md for how the harness uses it.
 */
#include "state.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define STATE_MAGIC   "TWSTATE1"
#define STATE_VERSION 2u
#define MAX_FIELDS    256

struct rec {
    char    *name;
    int      rle;
    uint32_t len;
    uint8_t *data;
};

struct StateOut {
    FILE    *f;
    uint32_t nfields;
    long     count_pos;
    int      failed;
};

struct StateIn {
    uint32_t     target, entry_sp, frame;
    struct rec  *recs;
    uint32_t     n;
    uint8_t      used[MAX_FIELDS];
};

/* ------------------------------------------------------------------ rle --- */
static uint8_t *rle_encode(const uint8_t *p, uint32_t n, uint32_t *out_len)
{
    uint8_t *buf = (uint8_t *)malloc((size_t)n * 2 + 2);
    if (!buf) return NULL;
    uint32_t o = 0, i = 0;
    while (i < n) {
        uint8_t v = p[i];
        uint32_t run = 1;
        while (i + run < n && p[i + run] == v && run < 255) run++;
        buf[o++] = (uint8_t)run;
        buf[o++] = v;
        i += run;
    }
    *out_len = o;
    return buf;
}

static int rle_decode(const uint8_t *p, uint32_t n, uint8_t *out, uint32_t out_len)
{
    uint32_t o = 0, i = 0;
    while (i + 1 < n) {
        uint32_t run = p[i], v = p[i + 1];
        i += 2;
        if (o + run > out_len) return -1;
        memset(out + o, (int)v, run);
        o += run;
    }
    return o == out_len ? 0 : -1;
}

/* ----------------------------------------------------------------- out --- */
StateOut *state_out_open(const char *path, uint32_t target_ip, uint32_t entry_sp, uint32_t frame)
{
    FILE *f = fopen(path, "wb");
    if (!f) { fprintf(stderr, "state: cannot write %s\n", path); return NULL; }
    StateOut *s = (StateOut *)calloc(1, sizeof *s);
    if (!s) { fclose(f); return NULL; }
    s->f = f;
    fwrite(STATE_MAGIC, 1, 8, f);
    uint32_t version = STATE_VERSION;
    fwrite(&version, 4, 1, f);
    fwrite(&target_ip, 4, 1, f);
    fwrite(&entry_sp, 4, 1, f);
    fwrite(&frame, 4, 1, f);
    s->count_pos = ftell(f);
    uint32_t n = 0;
    fwrite(&n, 4, 1, f);
    return s;
}

void state_out_field(StateOut *s, const char *name, int rle, const void *data, uint32_t len)
{
    if (!s || s->failed) return;
    uint8_t *packed = NULL;
    uint32_t n = len;
    const void *src = data;
    if (rle) {
        packed = rle_encode((const uint8_t *)data, len, &n);
        if (!packed) { s->failed = 1; return; }
        src = packed;
    }
    uint32_t name_len = (uint32_t)strlen(name);
    fwrite(&name_len, 4, 1, s->f);
    fwrite(name, 1, name_len, s->f);
    fputc(rle ? 1 : 0, s->f);
    fwrite(&n, 4, 1, s->f);
    fwrite(src, 1, n, s->f);
    free(packed);
    s->nfields++;
}

int state_out_close(StateOut *s)
{
    if (!s) return -1;
    int failed = s->failed;
    if (!failed) {
        if (fseek(s->f, s->count_pos, SEEK_SET) != 0) failed = 1;
        else fwrite(&s->nfields, 4, 1, s->f);
    }
    if (fclose(s->f) != 0) failed = 1;
    free(s);
    return failed ? -1 : 0;
}

/* ------------------------------------------------------------------ in --- */
StateIn *state_in_open(const char *path)
{
    FILE *f = fopen(path, "rb");
    if (!f) { fprintf(stderr, "state: cannot read %s\n", path); return NULL; }
    char magic[8];
    uint32_t version = 0, n = 0;
    if (fread(magic, 1, 8, f) != 8 || memcmp(magic, STATE_MAGIC, 8) != 0) {
        fprintf(stderr, "state: %s is not a state fixture\n", path);
        fclose(f);
        return NULL;
    }
    if (fread(&version, 4, 1, f) != 1 || version != STATE_VERSION) {
        fprintf(stderr, "state: %s has version %u, expected %u\n", path, version, STATE_VERSION);
        fclose(f);
        return NULL;
    }
    StateIn *s = (StateIn *)calloc(1, sizeof *s);
    if (!s) { fclose(f); return NULL; }
    s->recs = (struct rec *)calloc(MAX_FIELDS, sizeof *s->recs);
    if (!s->recs) { free(s); fclose(f); return NULL; }
    if (fread(&s->target, 4, 1, f) != 1 || fread(&s->entry_sp, 4, 1, f) != 1
        || fread(&s->frame, 4, 1, f) != 1 || fread(&n, 4, 1, f) != 1) {
        fprintf(stderr, "state: %s is truncated\n", path);
        free(s->recs); free(s); fclose(f);
        return NULL;
    }
    if (n > MAX_FIELDS) { fprintf(stderr, "state: %s has %u fields\n", path, n); n = MAX_FIELDS; }
    for (uint32_t i = 0; i < n; i++) {
        uint32_t name_len = 0, data_len = 0;
        int rle = 0;
        if (fread(&name_len, 4, 1, f) != 1) break;
        s->recs[i].name = (char *)calloc(name_len + 1, 1);
        if (!s->recs[i].name || fread(s->recs[i].name, 1, name_len, f) != name_len) break;
        rle = fgetc(f);
        if (rle == EOF) break;
        if (fread(&data_len, 4, 1, f) != 1) break;
        s->recs[i].data = (uint8_t *)malloc(data_len ? data_len : 1);
        if (!s->recs[i].data || fread(s->recs[i].data, 1, data_len, f) != data_len) break;
        s->recs[i].rle = rle & 1;
        s->recs[i].len = data_len;
        s->n = i + 1;
    }
    fclose(f);
    return s;
}

uint32_t state_in_target(StateIn *s)   { return s ? s->target : 0; }
uint32_t state_in_entry_sp(StateIn *s) { return s ? s->entry_sp : 0; }
uint32_t state_in_frame(StateIn *s)    { return s ? s->frame : 0; }

static struct rec *find_rec(StateIn *s, const char *name)
{
    for (uint32_t i = 0; i < s->n; i++) {
        if (s->used[i]) continue;
        if (s->recs[i].name && strcmp(s->recs[i].name, name) == 0) return &s->recs[i];
    }
    return NULL;
}

int state_in_field(StateIn *s, const char *name, void *out, uint32_t len)
{
    if (!s) return -1;
    for (uint32_t i = 0; i < s->n; i++) {
        if (s->used[i] || !s->recs[i].name || strcmp(s->recs[i].name, name) != 0) continue;
        struct rec *r = &s->recs[i];
        s->used[i] = 1;
        if (r->rle) {
            if (rle_decode(r->data, r->len, (uint8_t *)out, len) != 0) {
                fprintf(stderr, "state: field %s does not decode to %u bytes\n", name, len);
                return -1;
            }
            return 0;
        }
        if (r->len != len) {
            fprintf(stderr, "state: field %s is %u bytes, expected %u\n", name, r->len, len);
            return -1;
        }
        memcpy(out, r->data, len);
        return 0;
    }
    fprintf(stderr, "state: field %s is missing\n", name);
    return -1;
}

int state_in_has(StateIn *s, const char *name)
{
    if (!s) return -1;
    for (uint32_t i = 0; i < s->n; i++) {
        if (!s->recs[i].name || strcmp(s->recs[i].name, name) != 0) continue;
        return 0;
    }
    return 1;
}

const char *state_in_pending(StateIn *s)
{
    if (!s) return NULL;
    for (uint32_t i = 0; i < s->n; i++)
        if (!s->used[i]) return s->recs[i].name;
    return NULL;
}

void state_in_close(StateIn *s)
{
    if (!s) return;
    for (uint32_t i = 0; i < s->n; i++) {
        free(s->recs[i].name);
        free(s->recs[i].data);
    }
    free(s->recs);
    free(s);
}

/* ----------------------------------------------------------------- diff --- */
static const struct { const char *name; uint32_t off, size; } reg_names[] = {
    { "AX", 0x000, 2 }, { "CX", 0x004, 2 }, { "DX", 0x008, 2 }, { "BX", 0x00c, 2 },
    { "SP", 0x010, 2 }, { "BP", 0x014, 2 }, { "SI", 0x018, 2 }, { "DI", 0x01c, 2 },
    { "AL", 0x000, 1 }, { "AH", 0x001, 1 }, { "CL", 0x004, 1 }, { "CH", 0x005, 1 },
    { "DL", 0x008, 1 }, { "DH", 0x009, 1 }, { "BL", 0x00c, 1 }, { "BH", 0x00d, 1 },
    { "ES", 0x100, 2 }, { "CS", 0x102, 2 }, { "SS", 0x104, 2 }, { "DS", 0x106, 2 },
    { "CF", 0x200, 1 }, { "PF", 0x202, 1 }, { "AF", 0x204, 1 }, { "ZF", 0x206, 1 },
    { "SF", 0x207, 1 }, { "DF", 0x20a, 1 }, { "OF", 0x20b, 1 },
};

static uint32_t get_le(const uint8_t *p, uint32_t size)
{
    uint32_t v = 0;
    for (uint32_t i = 0; i < size; i++) v |= (uint32_t)p[i] << (8 * i);
    return v;
}

static int diff_regs(const uint8_t *a, const uint8_t *b, uint32_t len)
{
    int shown = 0, n = 0;
    for (size_t i = 0; i < sizeof reg_names / sizeof reg_names[0]; i++) {
        uint32_t off = reg_names[i].off, size = reg_names[i].size;
        if (off + size > len) continue;
        uint32_t va = get_le(a + off, size), vb = get_le(b + off, size);
        if (va == vb) continue;
        n++;
        if (shown++ < 24) printf("    %-3s %0*x != %0*x\n", reg_names[i].name, size * 2, va, size * 2, vb);
    }
    if (n > shown) printf("    ... %d more registers differ\n", n - shown);
    return n;
}

/* print the differing byte runs of a flat region, with the field-specific unit */
static int diff_bytes(const char *what, uint32_t unit, const uint8_t *a, const uint8_t *b,
                      uint32_t len, int max_lines)
{
    int n = 0, shown = 0;
    for (uint32_t off = 0; off < len; off++) {
        if (a[off] == b[off]) continue;
        uint32_t end = off;
        while (end + 1 < len && a[end + 1] != b[end + 1]) end++;
        n += (int)(end - off + 1);
        if (shown++ < max_lines) {
            if (unit > 1)
                printf("    %s[%u]:%05x %02x != %02x (%u bytes)\n", what, off / unit, off % unit,
                       a[off], b[off], end - off + 1);
            else
                printf("    %s:%06x %02x != %02x (%u bytes)\n", what, off, a[off], b[off],
                       end - off + 1);
        }
        off = end;
    }
    if (n) printf("    %s: %d differing bytes%s\n", what, n,
                  shown > max_lines ? " (further runs not printed)" : "");
    return n;
}

static int diff_field(const char *name, const struct rec *ra, const struct rec *rb)
{
    uint32_t len = ra->len;
    uint8_t *a = NULL, *b = NULL;
    int r = 0;
    if (ra->rle) {
        /* both sides must decode to the same size: take the wider one as the truth */
        uint32_t la = 0, lb = 0;
        for (uint32_t i = 0; i < ra->len; i += 2) la += ra->data[i];
        for (uint32_t i = 0; i < rb->len; i += 2) lb += rb->data[i];
        len = la > lb ? la : lb;
    }
    else if (ra->len != rb->len) {
        printf("  %s: sizes differ (%u vs %u)\n", name, ra->len, rb->len);
        return 1;
    }
    a = (uint8_t *)calloc(len ? len : 1, 1);
    b = (uint8_t *)calloc(len ? len : 1, 1);
    if (!a || !b) { free(a); free(b); return 1; }
    if (ra->rle) rle_decode(ra->data, ra->len, a, len);
    else memcpy(a, ra->data, len);
    if (rb->rle) rle_decode(rb->data, rb->len, b, len);
    else memcpy(b, rb->data, len);

    if (memcmp(a, b, len) != 0) {
        printf("  %s differs:\n", name);
        if (strcmp(name, "regs") == 0) r = diff_regs(a, b, len);
        else if (strcmp(name, "mem") == 0) r = diff_bytes("mem", 1, a, b, len, 8);
        else if (strncmp(name, "vga.plane", 9) == 0) r = diff_bytes(name, 0x10000, a, b, len, 4);
        else if (len <= 8) {
            printf("    %u/%u: ", len, len);
            for (uint32_t i = 0; i < len; i++) printf("%02x", a[i]);
            printf(" != ");
            for (uint32_t i = 0; i < len; i++) printf("%02x", b[i]);
            printf("\n");
            r = 1;
        }
        else r = diff_bytes(name, 1, a, b, len, 8);
        if (r == 0) r = 1;
    }
    free(a);
    free(b);
    return r;
}

int state_diff(const char *path_a, const char *path_b)
{
    StateIn *A = state_in_open(path_a);
    StateIn *B = state_in_open(path_b);
    if (!A || !B) { state_in_close(A); state_in_close(B); return -1; }
    int bad = 0;
    if (A->target != B->target || A->entry_sp != B->entry_sp) {
        printf("  fixture header differs: fn %06x/%06x entry_sp %04x/%04x\n",
               A->target, B->target, A->entry_sp, B->entry_sp);
        bad = 1;
    }
    for (uint32_t i = 0; i < A->n; i++) {
        const struct rec *ra = &A->recs[i];
        const struct rec *rb = find_rec(B, ra->name);
        if (!rb) { printf("  %s: only in %s\n", ra->name, path_a); bad = 1; continue; }
        B->used[(uint32_t)(rb - B->recs)] = 1;
        if (diff_field(ra->name, ra, rb) != 0) bad = 1;
    }
    for (uint32_t i = 0; i < B->n; i++)
        if (!B->used[i]) { printf("  %s: only in %s\n", B->recs[i].name, path_b); bad = 1; }
    state_in_close(A);
    state_in_close(B);
    return bad ? 1 : 0;
}
