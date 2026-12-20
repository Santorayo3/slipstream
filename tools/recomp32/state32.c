/*
 * state32.c - the fixture container of the per-function harness (see state32.h).
 *
 * Layout (little endian, no padding):
 *
 *   "SLIPST32" | version | entry | target | entry_esp | polls | vt_us |
 *   fpu_len | iflag | ram_len | nblk | regs[0x1400] | fpu[fpu_len] |
 *   <ram, run-length coded> | nblk x { id[4] | len | bytes }
 *
 * Guest RAM is 64 MiB here (the guest allocates 56 MiB of it through INT 31h 0501h), so
 * the RAM block is run-length coded: a token is a 32-bit count whose top bit means
 * "count literal bytes follow", otherwise "the next byte repeated count times".  The
 * scan that finds the runs treats 8 zero bytes at a time, which is what keeps recording
 * a fixture at every first entry affordable.
 */
#include "state32.h"
#include "recomp32.h"
#include "oracle32.h"
#include "dma32.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define STATE_MAGIC   "SLIPST32"
#define STATE_VERSION 2u
#define STATE_REGS    0x1400u
/* The fixture's x87 stack is always eight IEEE doubles (the MSVC `fpu_t` layout), so a
 * fixture written by a clang build (where long double is 16 bytes) is still readable by
 * the MSVC harness and by fixtures captured earlier. */
#define STATE_FPU_BYTES 64u

/* the RAM block of a fixture: 64 MiB of zeros is a handful of tokens */
static int rle_pack(FILE *f, const uint8_t *p, uint32_t n)
{
    uint32_t i = 0;
    while (i < n) {
        uint32_t run = 1;
        while (i + run < n && p[i + run] == p[i]) run++;
        if (run >= 4) {
            uint32_t tok = run;
            fwrite(&tok, 4, 1, f);
            fwrite(p + i, 1, 1, f);
            i += run;
            continue;
        }
        /* a literal run: collect until a run of four identical bytes starts */
        uint32_t start = i, len = 0;
        while (i < n) {
            uint32_t r = 1;
            while (i + r < n && p[i + r] == p[i]) r++;
            if (r >= 4) break;
            i += r;
            len += r;
            if (len >= 0x00FFFFFFu) break;
        }
        uint32_t tok = 0x80000000u | len;
        fwrite(&tok, 4, 1, f);
        fwrite(p + start, 1, len, f);
    }
    return 1;
}

/* ---- writing ------------------------------------------------------------------ */
int state_save_file(const char *path, uint32_t entry, uint32_t target)
{
    FILE *f;
    uint32_t version = STATE_VERSION, fpu_len = STATE_FPU_BYTES, iflag;
    uint32_t ram_len = GUEST_RAM_SIZE, nblk;
    unsigned long long polls = host_polls(), vt = host_virtual_us();
    uint32_t entry_esp = R32(0x010);
    static const char *ids[STATE_MAX_BLOCKS];
    static void (*savers[STATE_MAX_BLOCKS])(void *);
    static size_t (*sizes[STATE_MAX_BLOCKS])(void);
    int n = 0;

    if (path == NULL) path = "-";
    f = fopen(path, "wb");
    if (!f) { fprintf(stderr, "state: cannot write %s\n", path); return 0; }

    ids[n] = "PIT ";   sizes[n] = pit_state_size;  savers[n] = pit_state_save;  n++;
    ids[n] = "INTR";   sizes[n] = intr_state_size; savers[n] = intr_state_save; n++;
    ids[n] = "VGA ";   sizes[n] = vga_state_size;  savers[n] = vga_state_save;  n++;
    ids[n] = "OPL ";   sizes[n] = opl_state_size;  savers[n] = opl_state_save;  n++;
    ids[n] = "SB16";   sizes[n] = sb16_state_size; savers[n] = sb16_state_save; n++;
    ids[n] = "DMA ";   sizes[n] = dma_state_size;  savers[n] = dma_state_save;  n++;
    ids[n] = "DOS ";   sizes[n] = dos32_state_size; savers[n] = dos32_state_save; n++;
    nblk = (uint32_t)n;
    iflag = g_iflag ? 1u : 0u;

    fwrite(STATE_MAGIC, 1, 8, f);
    fwrite(&version, 4, 1, f);
    fwrite(&entry, 4, 1, f);
    fwrite(&target, 4, 1, f);
    fwrite(&entry_esp, 4, 1, f);
    fwrite(&polls, 8, 1, f);
    fwrite(&vt, 8, 1, f);
    fwrite(&fpu_len, 4, 1, f);
    fwrite(&iflag, 4, 1, f);
    fwrite(&ram_len, 4, 1, f);
    fwrite(&nblk, 4, 1, f);
    fwrite(g_regs, 1, STATE_REGS, f);
    {
        double fpu_pack[8];
        for (int i = 0; i < 8; i++) fpu_pack[i] = (double)g_st[i];
        fwrite(fpu_pack, 1, STATE_FPU_BYTES, f);
    }
    rle_pack(f, g_mem, ram_len);
    for (int i = 0; i < n; i++) {
        size_t len = sizes[i]();
        uint8_t *buf = (uint8_t *)calloc(1, len ? len : 1);
        if (!buf) { fclose(f); return 0; }
        savers[i](buf);
        fwrite(ids[i], 1, 4, f);
        uint32_t l = (uint32_t)len;
        fwrite(&l, 4, 1, f);
        fwrite(buf, 1, len, f);
        free(buf);
    }
    fclose(f);
    return 1;
}

/* ---- reading ------------------------------------------------------------------ */
int state_load_file(const char *path, guest_state *st)
{
    FILE *f;
    char magic[8];
    uint32_t version = 0, nblk = 0;
    long size;

    memset(st, 0, sizeof *st);
    f = fopen(path, "rb");
    if (!f) { fprintf(stderr, "state: cannot open %s\n", path); return 0; }
    fseek(f, 0, SEEK_END); size = ftell(f); fseek(f, 0, SEEK_SET);
    if (size < 64) { fclose(f); fprintf(stderr, "state: %s is too short\n", path); return 0; }

    if (fread(magic, 1, 8, f) != 8 || memcmp(magic, STATE_MAGIC, 8)) {
        fclose(f);
        fprintf(stderr, "state: %s is not a state fixture\n", path);
        return 0;
    }
    if (fread(&version, 4, 1, f) != 1 || version != STATE_VERSION) {
        fclose(f);
        fprintf(stderr, "state: %s has version %u, expected %u\n", path, version, STATE_VERSION);
        return 0;
    }
    if (fread(&st->entry, 4, 1, f) != 1 || fread(&st->target, 4, 1, f) != 1
        || fread(&st->entry_esp, 4, 1, f) != 1
        || fread(&st->polls, 8, 1, f) != 1 || fread(&st->vt_us, 8, 1, f) != 1
        || fread(&st->fpu_len, 4, 1, f) != 1 || fread(&st->iflag, 4, 1, f) != 1
        || fread(&st->ram_len, 4, 1, f) != 1 || fread(&nblk, 4, 1, f) != 1) {
        fclose(f); fprintf(stderr, "state: %s has a truncated header\n", path); return 0;
    }
    if (st->fpu_len > sizeof st->fpu || nblk > STATE_MAX_BLOCKS
        || st->ram_len == 0 || st->ram_len > GUEST_RAM_SIZE) {
        fclose(f); fprintf(stderr, "state: %s has impossible dimensions\n", path); return 0;
    }
    if (fread(st->regs, 1, STATE_REGS, f) != STATE_REGS
        || fread(st->fpu, 1, st->fpu_len, f) != st->fpu_len) {
        fclose(f); fprintf(stderr, "state: %s is truncated (registers)\n", path); return 0;
    }
    /* RAM: the coded stream is everything up to the first block header (4-char id) that
     * decodes; read the rest of the file and unpack it, then parse the blocks out of it */
    {
        long pos = ftell(f);
        long rest = size - pos;
        uint8_t *buf = (uint8_t *)malloc((size_t)rest);
        if (!buf || fread(buf, 1, (size_t)rest, f) != (size_t)rest) {
            fclose(f); free(buf);
            fprintf(stderr, "state: %s is truncated (ram)\n", path);
            return 0;
        }
        fclose(f);
        /* the RAM stream has no length of its own: unpack until ram_len, and the bytes
         * consumed are the start of the blocks */
        long used = 0;
        st->ram = (uint8_t *)malloc(st->ram_len);
        if (!st->ram) { free(buf); return 0; }
        {
            uint32_t di = 0, si = 0;
            while (di < st->ram_len) {
                uint32_t tok;
                if (si + 4 > (uint32_t)rest) { free(buf); return 0; }
                memcpy(&tok, buf + si, 4); si += 4;
                if (tok & 0x80000000u) {
                    uint32_t len = tok & 0x7FFFFFFFu;
                    if (si + len > (uint32_t)rest || di + len > st->ram_len) { free(buf); return 0; }
                    memcpy(st->ram + di, buf + si, len); si += len; di += len;
                } else {
                    if (si + 1 > (uint32_t)rest || di + tok > st->ram_len) { free(buf); return 0; }
                    memset(st->ram + di, buf[si], tok); si += 1; di += tok;
                }
            }
            used = (long)si;
        }
        {
            long p = used;
            for (uint32_t i = 0; i < nblk; i++) {
                uint32_t len;
                if (p + 8 > rest) { free(buf); fprintf(stderr, "state: %s is truncated (blocks)\n", path); return 0; }
                memcpy(st->blk[i].id, buf + p, 4);
                st->blk[i].id[4] = 0;
                memcpy(&len, buf + p + 4, 4);
                p += 8;
                if (p + (long)len > rest) { free(buf); fprintf(stderr, "state: %s is truncated (block %s)\n", path, st->blk[i].id); return 0; }
                st->blk[i].len = len;
                st->blk[i].data = (uint8_t *)malloc(len ? len : 1);
                if (!st->blk[i].data) { free(buf); return 0; }
                memcpy(st->blk[i].data, buf + p, len);
                p += len;
                st->nblk = (int)i + 1;
            }
        }
        free(buf);
    }
    return 1;
}

void state_free(guest_state *st)
{
    free(st->ram);
    st->ram = NULL;
    for (int i = 0; i < st->nblk; i++) { free(st->blk[i].data); st->blk[i].data = NULL; }
    st->nblk = 0;
}

/* ---- applying ------------------------------------------------------------------ */
static int blk_apply(const guest_state *st, const char *id,
                     size_t (*size)(void), void (*load)(const void *))
{
    for (int i = 0; i < st->nblk; i++)
        if (!memcmp(st->blk[i].id, id, 4)) {
            if (st->blk[i].len != size()) {
                fprintf(stderr, "state: block %s is %u bytes, this build expects %u\n",
                        id, st->blk[i].len, (unsigned)size());
                return 0;
            }
            load(st->blk[i].data);
            return 1;
        }
    return 0;
}

int state_apply(const guest_state *st)
{
    int ok = 1;
    memcpy(g_regs, st->regs, STATE_REGS);
    if (st->fpu_len == STATE_FPU_BYTES) {
        double fpu_pack[8];
        memcpy(fpu_pack, st->fpu, STATE_FPU_BYTES);
        for (int i = 0; i < 8; i++) g_st[i] = (fpu_t)fpu_pack[i];
    } else {
        memcpy(g_st, st->fpu, st->fpu_len);
    }
    g_iflag = st->iflag;
    memcpy(g_mem, st->ram, st->ram_len);
    host_set_clock(st->polls, st->vt_us);
    ok &= blk_apply(st, "PIT ", pit_state_size, pit_state_load);
    ok &= blk_apply(st, "INTR", intr_state_size, intr_state_load);
    ok &= blk_apply(st, "VGA ", vga_state_size, vga_state_load);
    ok &= blk_apply(st, "OPL ", opl_state_size, opl_state_load);
    ok &= blk_apply(st, "SB16", sb16_state_size, sb16_state_load);
    ok &= blk_apply(st, "DMA ", dma_state_size, dma_state_load);
    ok &= blk_apply(st, "DOS ", dos32_state_size, dos32_state_load);
    return ok;
}

/* ---- diffing ------------------------------------------------------------------- */
#define DIFF_PRINT 24

long state_diff(const guest_state *a, const guest_state *b)
{
    long diffs = 0, shown = 0;

#define FIELD(name, av, bv, fmt)                                            \
    do {                                                                    \
        if ((av) != (bv)) {                                                 \
            fprintf(stderr, "state diff: " name " " fmt " != " fmt "\n", (av), (bv)); \
            diffs++;                                                        \
        }                                                                   \
    } while (0)

    FIELD("entry", a->entry, b->entry, "%08x");
    FIELD("target", a->target, b->target, "%08x");
    FIELD("entry esp", a->entry_esp, b->entry_esp, "%08x");
    FIELD("iflag", a->iflag, b->iflag, "%u");

    /* registers: named so a difference points at one */
    {
        static const struct { const char *name; unsigned off, size; } regs[] = {
            { "eax", 0x000, 4 }, { "ecx", 0x004, 4 }, { "edx", 0x008, 4 }, { "ebx", 0x00c, 4 },
            { "esp", 0x010, 4 }, { "ebp", 0x014, 4 }, { "esi", 0x018, 4 }, { "edi", 0x01c, 4 },
            { "es", 0x100, 2 }, { "cs", 0x102, 2 }, { "ss", 0x104, 2 }, { "ds", 0x106, 2 },
            { "fs", 0x108, 2 }, { "gs", 0x10a, 2 },
            { "cf", 0x200, 1 }, { "pf", 0x202, 1 }, { "af", 0x204, 1 }, { "zf", 0x206, 1 },
            { "sf", 0x207, 1 }, { "tf", 0x208, 1 }, { "if", 0x209, 1 }, { "df", 0x20a, 1 },
            { "of", 0x20b, 1 }, { "eflags", 0x280, 4 }, { "eip", 0x284, 4 },
            { "fpu cw", 0x10a0, 2 }, { "fpu sw", 0x10a2, 2 }, { "fpu tag", 0x10a4, 2 },
        };
        for (unsigned i = 0; i < sizeof regs / sizeof regs[0]; i++) {
            const uint8_t *pa = a->regs + regs[i].off, *pb = b->regs + regs[i].off;
            if (memcmp(pa, pb, regs[i].size)) {
                uint32_t va = 0, vb = 0;
                memcpy(&va, pa, regs[i].size);
                memcpy(&vb, pb, regs[i].size);
                fprintf(stderr, "state diff: %s %0*x != %0*x\n", regs[i].name,
                        regs[i].size * 2, va, regs[i].size * 2, vb);
                diffs++;
            }
        }
        /* anything else in the register file (the p-code's own scratch) */
        for (unsigned off = 0; off + 4 <= STATE_REGS; off += 4) {
            uint32_t va, vb;
            int covered = 0;
            for (unsigned i = 0; i < sizeof regs / sizeof regs[0]; i++)
                if (off < regs[i].off + regs[i].size && off + 4 > regs[i].off) covered = 1;
            if (covered) continue;
            memcpy(&va, a->regs + off, 4);
            memcpy(&vb, b->regs + off, 4);
            if (va != vb) {
                if (shown++ < DIFF_PRINT)
                    fprintf(stderr, "state diff: regs[%04x] %08x != %08x\n", off, va, vb);
                diffs++;
            }
        }
    }

    /* the x87 stack */
    if (a->fpu_len != b->fpu_len) {
        fprintf(stderr, "state diff: x87 stack length %u != %u\n", a->fpu_len, b->fpu_len);
        diffs++;
    } else if (memcmp(a->fpu, b->fpu, a->fpu_len)) {
        for (uint32_t i = 0; i < a->fpu_len; i++)
            if (a->fpu[i] != b->fpu[i]) {
                if (shown++ < DIFF_PRINT)
                    fprintf(stderr, "state diff: x87 byte %u %02x != %02x\n", i, a->fpu[i], b->fpu[i]);
                diffs++;
            }
    }

    /* guest RAM: the first differences by address, and the total */
    if (a->ram_len != b->ram_len) {
        fprintf(stderr, "state diff: ram length %u != %u\n", a->ram_len, b->ram_len);
        diffs++;
    } else {
        long shown_ram = 0;
        for (uint32_t i = 0; i < a->ram_len; i++)
            if (a->ram[i] != b->ram[i]) {
                if (shown_ram++ < DIFF_PRINT)
                    fprintf(stderr, "state diff: ram %08x %02x != %02x\n", i, a->ram[i], b->ram[i]);
                diffs++;
            }
    }

    /* the device blocks */
    for (int i = 0; i < a->nblk; i++) {
        int found = 0;
        for (int j = 0; j < b->nblk; j++)
            if (!memcmp(a->blk[i].id, b->blk[j].id, 4)) {
                found = 1;
                if (a->blk[i].len != b->blk[j].len) {
                    fprintf(stderr, "state diff: %s length %u != %u\n", a->blk[i].id,
                            a->blk[i].len, b->blk[j].len);
                    diffs++;
                } else {
                    long shown_blk = 0;
                    for (uint32_t k = 0; k < a->blk[i].len; k++)
                        if (a->blk[i].data[k] != b->blk[j].data[k]) {
                            if (shown_blk++ < DIFF_PRINT)
                                fprintf(stderr, "state diff: %s %02x %02x != %02x\n",
                                        a->blk[i].id, k, a->blk[i].data[k], b->blk[j].data[k]);
                            diffs++;
                        }
                }
            }
        if (!found) {
            fprintf(stderr, "state diff: %s is missing from the second fixture\n", a->blk[i].id);
            diffs++;
        }
    }
#undef FIELD
    return diffs;
}
