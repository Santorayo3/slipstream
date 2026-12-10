/*
 * le32.c - the DOS/4GW Linear Executable loader (see le32.h).
 *
 * Every rule here is le-image.ps1's, in the same order, because that script is verified:
 * its output is byte-identical to a memory dump of the running game, and every disassembly
 * address in tools/README.md is an offset into it.  The parser covers what the file uses:
 * offset32 (type 7) and 32-bit self-relative (type 8) fixups on internal targets, no
 * chains, no imports, no addends beyond the one field.
 */
#include "le32.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

const uint32_t le_slipstrm_bases[3] = { 0x10000u, 0x6F000u, 0x70000u };

typedef struct {
    uint32_t vsize, base, flags, first_page, page_count;
} le_object;

typedef struct {
    uint32_t map_index, page, flags, file_page, size, object;
} le_page;

typedef struct {
    uint32_t page;              /* the fixup page (map index) */
    int32_t  source;            /* signed 16-bit displacement from the page start */
    uint32_t target_object;     /* 1-based */
    uint32_t target_offset;
    uint32_t addend;
    uint32_t kind;              /* 7 = offset32, 8 = self-relative 32 */
} le_fixup;

static int rd32(const uint8_t *b, size_t n, size_t at, uint32_t *v)
{
    if (at + 4 > n) return 0;
    *v = (uint32_t)b[at] | ((uint32_t)b[at + 1] << 8) | ((uint32_t)b[at + 2] << 16) |
         ((uint32_t)b[at + 3] << 24);
    return 1;
}

static int rd16(const uint8_t *b, size_t n, size_t at, uint32_t *v)
{
    if (at + 2 > n) return 0;
    *v = (uint16_t)(b[at] | (b[at + 1] << 8));
    return 1;
}

static void fail(char *err, size_t err_len, const char *what)
{
    if (err && err_len) snprintf(err, err_len, "%s", what);
}

/* Does `candidate` explain the offset32 records?  `sample` 0 means every record.  Only the
 * offset32 records are evidence: their field *is* the target's offset in the file, so it
 * must equal what the record names; a self-relative field holds a displacement the linker
 * never wrote. */
static void test_page_base(const uint8_t *b, size_t n, size_t le,
                           const le_fixup *fixups, size_t fixup_n,
                           uint32_t page_size, long candidate, size_t sample,
                           size_t *ok_count, size_t *seen)
{
    size_t step = 1;
    *ok_count = 0;
    *seen = 0;
    if (sample && fixup_n > sample) step = fixup_n / sample;
    for (size_t i = 0; i < fixup_n; i += step) {
        const le_fixup *r = &fixups[i];
        size_t fo;
        uint32_t v;
        if (r->kind != 7) continue;
        if (r->source < 0) continue;
        fo = (size_t)((int64_t)le + candidate + (int64_t)r->page * page_size + r->source);
        (*seen)++;
        if (fo + 4 > n) continue;
        if (!rd32(b, n, fo, &v)) continue;
        if (v == r->target_offset) (*ok_count)++;
    }
}

int le_build_image(const uint8_t *b, size_t n, const uint32_t *bases,
                   uint8_t **out, size_t *out_len,
                   uint32_t *entry, uint32_t *stack,
                   char *err, size_t err_len)
{
    size_t le = (size_t)-1;
    uint32_t page_size = 0, last_page_size = 0, page_count = 0;
    uint32_t eip_object = 0, eip = 0, esp_object = 0, esp = 0;
    uint32_t object_table = 0, object_count = 0, page_map = 0;
    uint32_t fix_page_table = 0, fix_rec_table = 0, fixup_size = 0;
    le_object *objects = NULL;
    le_page *pages = NULL;
    le_fixup *fixups = NULL;
    size_t fixup_n = 0, fixup_cap = 0, page_n = 0;
    uint32_t *owner = NULL;
    long page_base = -1;
    uint8_t *image = NULL, *patched = NULL;
    size_t image_len = 0;
    int result = 0;

    if (out) *out = NULL;
    if (out_len) *out_len = 0;
    if (!b || n < 0x40 || b[0] != 0x4D || b[1] != 0x5A) {
        fail(err, err_len, "not an MZ file");
        return 0;
    }

    /* e_lfanew is unusable in a DOS/4GW program (the stub leaves other data at 0x3C), so the
     * LE header is found by scanning for "LE\0\0" - le-image.ps1 does the same. */
    for (size_t i = 0; i + 4 <= n; i++) {
        if (b[i] == 'L' && b[i + 1] == 'E' && b[i + 2] == 0 && b[i + 3] == 0) { le = i; break; }
    }
    if (le == (size_t)-1) { fail(err, err_len, "no LE header"); return 0; }

    if (!rd32(b, n, le + 0x28, &page_size) || !rd32(b, n, le + 0x2C, &last_page_size) ||
        !rd32(b, n, le + 0x14, &page_count) || !rd32(b, n, le + 0x30, &fixup_size) ||
        !rd32(b, n, le + 0x18, &eip_object) || !rd32(b, n, le + 0x1C, &eip) ||
        !rd32(b, n, le + 0x20, &esp_object) || !rd32(b, n, le + 0x24, &esp) ||
        !rd32(b, n, le + 0x40, &object_table) || !rd32(b, n, le + 0x44, &object_count) ||
        !rd32(b, n, le + 0x48, &page_map) || !rd32(b, n, le + 0x68, &fix_page_table) ||
        !rd32(b, n, le + 0x6C, &fix_rec_table)) {
        fail(err, err_len, "the LE header runs past the end of the file");
        return 0;
    }
    if (!page_size) { fail(err, err_len, "LE header has a zero page size"); return 0; }
    if (!page_count || !object_count || object_count > 64) {
        fail(err, err_len, "implausible object or page count");
        return 0;
    }

    /* ---- objects ------------------------------------------------------------------ */
    objects = (le_object *)calloc(object_count, sizeof *objects);
    if (!objects) { fail(err, err_len, "out of memory"); goto done; }
    for (uint32_t k = 0; k < object_count; k++) {
        size_t e = le + object_table + (size_t)k * 24;
        if (!rd32(b, n, e + 0, &objects[k].vsize) || !rd32(b, n, e + 4, &objects[k].base) ||
            !rd32(b, n, e + 8, &objects[k].flags) || !rd32(b, n, e + 12, &objects[k].first_page) ||
            !rd32(b, n, e + 16, &objects[k].page_count)) {
            fail(err, err_len, "the object table runs past the end of the file");
            goto done;
        }
    }
    if (bases) {
        for (uint32_t k = 0; k < object_count; k++) objects[k].base = bases[k];
    }

    /* ---- page map: flags byte + 24-bit big-endian file page number ----------------- */
    for (uint32_t k = 0; k < object_count; k++) page_n += objects[k].page_count;
    pages = (le_page *)calloc(page_n ? page_n : 1, sizeof *pages);
    owner = (uint32_t *)calloc(page_count ? page_count : 1, sizeof *owner);
    if (!pages || !owner) { fail(err, err_len, "out of memory"); goto done; }
    for (uint32_t p = 0; p < page_count; p++) owner[p] = ~0u;

    {
        size_t at = 0;
        for (uint32_t k = 0; k < object_count; k++) {
            for (uint32_t p = 0; p < objects[k].page_count; p++) {
                uint32_t map_index = objects[k].first_page - 1u + p;
                size_t o;
                uint32_t flags, file_page, size, left;
                if (map_index >= page_count) {
                    fail(err, err_len, "an object page is outside the page map");
                    goto done;
                }
                o = le + page_map + (size_t)map_index * 4;
                if (o + 4 > n) { fail(err, err_len, "the page map runs past the end"); goto done; }
                flags = b[o + 3];
                file_page = ((uint32_t)b[o] << 16) | ((uint32_t)b[o + 1] << 8) | (uint32_t)b[o + 2];
                size = (file_page == page_count && last_page_size > 0) ? last_page_size : page_size;
                left = objects[k].vsize - p * page_size;
                if (size > left) size = left;
                pages[at].map_index = map_index;
                pages[at].object = k + 1;
                pages[at].page = p;
                pages[at].flags = flags;
                pages[at].file_page = file_page;
                pages[at].size = size;
                owner[map_index] = (uint32_t)at;
                at++;
            }
        }
        page_n = at;
    }

    /* ---- fixup records ------------------------------------------------------------ */
    for (uint32_t p = 0; p < page_count; p++) {
        size_t q, stop;
        uint32_t rel_begin, rel_end;
        if (!rd32(b, n, le + fix_page_table + (size_t)p * 4, &rel_begin) ||
            !rd32(b, n, le + fix_page_table + (size_t)(p + 1) * 4, &rel_end)) {
            fail(err, err_len, "the fixup page table runs past the end");
            goto done;
        }
        q = le + fix_rec_table + rel_begin;
        stop = le + fix_rec_table + rel_end;
        while (q < stop) {
            uint8_t src, tgt;
            uint32_t repeat = 0, source = 0, obj = 0, target = 0, addend = 0;
            int have_source = 0, have_target = 0;
            uint32_t targets[256];
            uint32_t target_n = 0;
            if (q + 2 > n) { fail(err, err_len, "a fixup record runs past the end"); goto done; }
            src = b[q];
            tgt = b[q + 1];
            q += 2;
            if (src & 0x20) {
                if (q + 1 > n) { fail(err, err_len, "a fixup record runs past the end"); goto done; }
                repeat = b[q];
                q += 1;
            } else {
                if (!rd16(b, n, q, &source)) { fail(err, err_len, "a fixup record runs past the end"); goto done; }
                q += 2;
                have_source = 1;
            }
            if (tgt & 0x40) {
                if (!rd16(b, n, q, &obj)) { fail(err, err_len, "a fixup record runs past the end"); goto done; }
                q += 2;
            } else {
                if (q + 1 > n) { fail(err, err_len, "a fixup record runs past the end"); goto done; }
                obj = b[q];
                q += 1;
            }
            if ((tgt & 0x3) == 0 && (src & 0xF) != 2) {
                if (tgt & 0x10) {
                    if (!rd32(b, n, q, &target)) { fail(err, err_len, "a fixup record runs past the end"); goto done; }
                    q += 4;
                } else {
                    if (!rd16(b, n, q, &target)) { fail(err, err_len, "a fixup record runs past the end"); goto done; }
                    q += 2;
                }
                have_target = 1;
            }
            if (tgt & 0x4) {
                if (tgt & 0x20) {
                    if (!rd32(b, n, q, &addend)) { fail(err, err_len, "a fixup record runs past the end"); goto done; }
                    q += 4;
                } else {
                    if (!rd16(b, n, q, &addend)) { fail(err, err_len, "a fixup record runs past the end"); goto done; }
                    q += 2;
                }
            }
            if (repeat) {
                for (uint32_t r = 0; r < repeat; r++) {
                    uint32_t s;
                    if (!rd16(b, n, q, &s)) { fail(err, err_len, "a fixup record runs past the end"); goto done; }
                    q += 2;
                    if (target_n < sizeof targets / sizeof targets[0]) targets[target_n++] = s;
                }
            } else if (have_source) {
                targets[target_n++] = source;
            }
            {
                uint32_t kind = src & 0xF;
                int simple = (kind == 7 || kind == 8) && (tgt & 0xF) == 0 && have_target;
                for (uint32_t t = 0; t < target_n; t++) {
                    if (!simple) continue;          /* counted, never patched */
                    if (fixup_n == fixup_cap) {
                        size_t cap = fixup_cap ? fixup_cap * 2 : 4096;
                        le_fixup *grown = (le_fixup *)realloc(fixups, cap * sizeof *grown);
                        if (!grown) { fail(err, err_len, "out of memory"); goto done; }
                        fixups = grown;
                        fixup_cap = cap;
                    }
                    fixups[fixup_n].page = p;
                    fixups[fixup_n].source = (int16_t)targets[t];
                    fixups[fixup_n].target_object = obj;
                    fixups[fixup_n].target_offset = target;
                    fixups[fixup_n].addend = addend;
                    fixups[fixup_n].kind = kind;
                    fixup_n++;
                }
            }
        }
    }
    if (!fixup_n) { fail(err, err_len, "no fixups: the file is not an executable image"); goto done; }

    /* ---- the page area: the offset every offset32 record agrees with ---------------- */
    {
        int64_t min_base = (int64_t)fix_page_table + (int64_t)fixup_size;
        int64_t page_bytes = (int64_t)(page_count - 1) * page_size + last_page_size;
        int64_t direct = (int64_t)n - page_bytes - (int64_t)le;
        size_t okc = 0, seen = 0;
        if (direct >= min_base && direct <= (int64_t)n) {
            test_page_base(b, n, le, fixups, fixup_n, page_size, (long)direct, 0, &okc, &seen);
            if (seen && okc == seen) page_base = (long)direct;
        }
        if (page_base < 0) {
            int64_t scan_start = (min_base / 4) * 4;
            for (int64_t cand = scan_start;
                 cand < min_base + 0x10000 && cand + 0x1000 < (int64_t)n - (int64_t)le;
                 cand += 4) {
                if (cand < min_base) continue;
                test_page_base(b, n, le, fixups, fixup_n, page_size, (long)cand, 400, &okc, &seen);
                if (seen && (double)okc >= 0.98 * (double)seen) { page_base = (long)cand; break; }
            }
        }
        if (page_base < 0) { fail(err, err_len, "cannot locate the page area"); goto done; }
        test_page_base(b, n, le, fixups, fixup_n, page_size, page_base, 0, &okc, &seen);
        if (!seen || (double)okc < 0.98 * (double)seen) {
            fail(err, err_len, "the page area does not explain the fixup records");
            goto done;
        }
    }

    /* ---- image --------------------------------------------------------------------- */
    for (uint32_t k = 0; k < object_count; k++) {
        size_t end = (size_t)objects[k].base + objects[k].vsize;
        if (end > image_len) image_len = end;
    }
    if (!image_len || image_len > (1u << 28)) { fail(err, err_len, "implausible image size"); goto done; }
    image = (uint8_t *)calloc(image_len ? image_len : 1, 1);
    if (!image) { fail(err, err_len, "out of memory"); goto done; }

    for (size_t i = 0; i < page_n; i++) {
        const le_page *pg = &pages[i];
        size_t file_off, dst;
        if (pg->flags != 0) continue;                    /* zero-filled / invalid: leave zeros */
        if (pg->file_page < 1 || pg->file_page > page_count) {
            fail(err, err_len, "the page map names a file page outside the file");
            goto done;
        }
        if (!pg->size) continue;
        file_off = le + (size_t)page_base + (size_t)(pg->file_page - 1) * page_size;
        if (file_off + pg->size > n) { fail(err, err_len, "a page runs past the end of the file - truncated?"); goto done; }
        dst = (size_t)objects[pg->object - 1].base + (size_t)pg->page * page_size;
        if (dst + pg->size > image_len) { fail(err, err_len, "a page falls outside the image"); goto done; }
        memcpy(image + dst, b + file_off, pg->size);
    }

    /* ---- the fixups (module load address 0) ---------------------------------------- */
    patched = (uint8_t *)calloc(image_len ? image_len : 1, 1);
    if (!patched) { fail(err, err_len, "out of memory"); goto done; }
    for (size_t i = 0; i < fixup_n; i++) {
        const le_fixup *r = &fixups[i];
        const le_page *pg;
        int64_t lin, addr;
        uint32_t delta, v;
        if (r->target_object < 1 || r->target_object > object_count) continue;
        if (owner[r->page] == ~0u) { fail(err, err_len, "a fixup names a page with no owner"); goto done; }
        pg = &pages[owner[r->page]];
        lin = (int64_t)pg->page * page_size + r->source;
        if (lin < 0) continue;
        addr = (int64_t)objects[pg->object - 1].base + lin;
        if (addr + 4 > (int64_t)image_len) continue;
        if (patched[addr]) continue;                     /* a straddling field is recorded twice */
        patched[addr] = 1;
        delta = objects[r->target_object - 1].base + r->addend;
        if (r->kind == 8) {
            v = (uint32_t)((int64_t)delta + (int64_t)r->target_offset - (addr + 4));
        } else {
            if (!rd32(image, image_len, (size_t)addr, &v)) { fail(err, err_len, "a fixup field is outside the image"); goto done; }
            v = v + delta;
        }
        image[addr + 0] = (uint8_t)v;
        image[addr + 1] = (uint8_t)(v >> 8);
        image[addr + 2] = (uint8_t)(v >> 16);
        image[addr + 3] = (uint8_t)(v >> 24);
    }

    if (eip_object < 1 || eip_object > object_count || esp_object < 1 || esp_object > object_count) {
        fail(err, err_len, "the entry or stack names an object the file does not have");
        goto done;
    }
    if (entry) *entry = objects[eip_object - 1].base + eip;
    if (stack) *stack = objects[esp_object - 1].base + esp;
    if (out) *out = image;
    if (out_len) *out_len = image_len;
    image = NULL;               /* ownership passes to the caller */
    result = 1;

done:
    free(objects);
    free(pages);
    free(owner);
    free(fixups);
    free(patched);
    free(image);
    return result;
}
