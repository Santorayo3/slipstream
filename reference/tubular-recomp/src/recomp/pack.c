/*
 * pack.c - reads a distribution data archive (tools\recomp\make-pack.py writes it).
 *
 * File layout, little endian:
 *
 *   char     magic[8]   "TWCPACK1"
 *   uint32   count
 *   records, count times:
 *     uint8  cat_len
 *     uint8  name_len
 *     uint16 reserved
 *     uint64 offset
 *     uint64 size
 *     char   category[cat_len]
 *     char   name[name_len]
 *   data
 *
 * The whole archive is read into memory once: together the game data, the program
 * images and the soundtrack are a few tens of megabytes, and every lookup is then a
 * string compare instead of a seek.
 */
#include "pack.h"
#include <ctype.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define PACK_MAGIC   "TWCPACK1"
#define MAX_PACKS    4
#define MAX_ENTRIES  2048

typedef struct {
    char cat[32];
    char name[256];
    const unsigned char *data;
    size_t size;
} Entry;

static Entry entries[MAX_ENTRIES];
static int   nentries;
static unsigned char *images[MAX_PACKS];    /* keep the mapped contents alive */
static int   nimages;

static unsigned long le32(const unsigned char *p)
{
    return (unsigned long)p[0] | ((unsigned long)p[1] << 8) |
           ((unsigned long)p[2] << 16) | ((unsigned long)p[3] << 24);
}

static unsigned long long le64(const unsigned char *p)
{
    return (unsigned long long)le32(p) | ((unsigned long long)le32(p + 4) << 32);
}

static int ci_eq(const char *a, const char *b)
{
    for (; *a && *b; a++, b++)
        if (tolower((unsigned char)*a) != tolower((unsigned char)*b)) return 0;
    return *a == *b;
}

int pack_add(const char *path)
{
    if (!path || !*path) return 0;
    FILE *f = fopen(path, "rb");
    if (!f) return 0;
    if (fseek(f, 0, SEEK_END) != 0) { fclose(f); return 0; }
    long len = ftell(f);
    if (len < 16 || fseek(f, 0, SEEK_SET) != 0) { fclose(f); return 0; }
    unsigned char *buf = malloc((size_t)len);
    if (!buf) { fclose(f); return 0; }
    if (fread(buf, 1, (size_t)len, f) != (size_t)len) { free(buf); fclose(f); return 0; }
    fclose(f);

    if (memcmp(buf, PACK_MAGIC, 8) != 0) {
        fprintf(stderr, "pack: %s is not a Tubular Worlds data file\n", path);
        free(buf);
        return 0;
    }
    unsigned long count = le32(buf + 8);
    size_t pos = 12, total = (size_t)len;
    int first = nentries;
    for (unsigned long i = 0; i < count; i++) {
        if (pos + 20 > total) goto damaged;
        unsigned cat_len = buf[pos];
        unsigned name_len = buf[pos + 1];
        unsigned long long off = le64(buf + pos + 4);
        unsigned long long size = le64(buf + pos + 12);
        pos += 20;
        if (pos + cat_len + name_len > total) goto damaged;
        if (nentries >= MAX_ENTRIES || cat_len >= sizeof entries[0].cat ||
            name_len >= sizeof entries[0].name) goto damaged;
        if (off + size > (unsigned long long)total) goto damaged;
        Entry *e = &entries[nentries++];
        memcpy(e->cat, buf + pos, cat_len);
        e->cat[cat_len] = 0;
        memcpy(e->name, buf + pos + cat_len, name_len);
        e->name[name_len] = 0;
        pos += cat_len + name_len;
        e->data = buf + (size_t)off;
        e->size = (size_t)size;
    }
    if (nimages >= MAX_PACKS) goto damaged;
    images[nimages++] = buf;
    printf("pack: %s: %lu entries\n", path, count);
    return 1;

damaged:
    fprintf(stderr, "pack: %s is damaged\n", path);
    nentries = first;                    /* drop what this file had added */
    free(buf);
    return 0;
}

const void *pack_find(const char *category, const char *name, size_t *size)
{
    if (!category || !name) return NULL;
    for (int i = 0; i < nentries; i++) {
        if (!ci_eq(entries[i].cat, category) || !ci_eq(entries[i].name, name)) continue;
        if (size) *size = entries[i].size;
        return entries[i].data;
    }
    return NULL;
}

int pack_entry_count(void) { return nentries; }
const char *pack_entry_category(int i)
{
    return i >= 0 && i < nentries ? entries[i].cat : "";
}
const char *pack_entry_name(int i)
{
    return i >= 0 && i < nentries ? entries[i].name : "";
}
const void *pack_entry_data(int i, size_t *size)
{
    if (i < 0 || i >= nentries) return NULL;
    if (size) *size = entries[i].size;
    return entries[i].data;
}

void pack_shutdown(void)
{
    for (int i = 0; i < nimages; i++) free(images[i]);
    nimages = 0;
    nentries = 0;
}
