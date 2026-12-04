/*
 * dos.c - the DOS services the game uses (int 21h) on top of the host file system.
 *
 * Files are opened by their DOS name ("SCON/VGA/LEVEL0.SHP") but resolved against the
 * install directory case-insensitively, because the original data is shipped in the
 * case the game expects and Windows would match it only by accident.
 *
 * The install directory is read-only: `assets/install` holds the original game data and
 * must stay pristine.  The game does write (the menu rewrites HOF.DAT, the hall of
 * fame, through int 21h AH=3Dh with write access and AH=3Ch/40h when that fails), so
 * every write goes to a save directory that shadows the install tree; a read prefers
 * the saved copy.
 *
 * A distribution build carries the same tree inside its data file (pack.h): the
 * packed files are indexed beside the directory's, read from memory, and still
 * shadowed by the save directory, so the guest cannot tell the difference.
 */
#include "cpu16.h"
#include "state.h"
#include "music.h"
#include "pack.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <dirent.h>
#include <sys/stat.h>
#include <setjmp.h>

extern jmp_buf g_exit_jmp;
extern int g_exit_code;

#define MAX_FILES 1024
typedef struct {
    char dos[96];
    char host[512];                     /* the directory's file, "" when packed */
    const unsigned char *data;          /* the packed contents, NULL when on disk */
    size_t size;
} FileEntry;
static FileEntry files[MAX_FILES];
static int nfiles;
static int scanned;
static char install_root[512] = "assets/install";
static char save_root[512] = "saves";

#define MAX_HANDLES 64
typedef struct {
    FILE *f;                            /* the host file, NULL for a packed file */
    const unsigned char *data;          /* packed contents (read-only) */
    size_t size, pos;
    int used, writing;
    char dos[96];
} Handle;
static Handle handles[MAX_HANDLES];

static void upcase(char *s)
{
    for (; *s; s++) if (*s >= 'a' && *s <= 'z') *s = (char)(*s - 32);
}

/* DOS name -> upper-case key with '/' separators, no leading slash */
static void dos_key(const char *dosname, char *key, size_t n)
{
    size_t k = 0;
    while (*dosname && k + 1 < n) {
        char c = *dosname++;
        if (c == '\\' || c == '/') c = '/';
        key[k++] = c;
    }
    key[k] = 0;
    upcase(key);
    while (key[0] == '/') memmove(key, key + 1, strlen(key));
}

/* where the writable copy of a file lives (lower-case, so the host finds it) */
static void save_rel(const char *key, char *out, size_t n)
{
    size_t r = 0;
    for (size_t i = 0; key[i] && r + 1 < n; i++)
        out[r++] = (key[i] >= 'A' && key[i] <= 'Z') ? (char)(key[i] + 32) : key[i];
    out[r] = 0;
}

static void save_path_of(const char *key, char *out, size_t n)
{
    char rel[256];
    save_rel(key, rel, sizeof rel);
    snprintf(out, n, "%s/%s", save_root, rel);
}

/* create a directory if it does not exist (mkdir() differs between Windows and POSIX) */
static void make_dir(const char *path)
{
#ifdef _WIN32
    mkdir(path);
#else
    mkdir(path, 0777);
#endif
}

/* create the directories a saved file needs */
static void save_prepare(const char *key)
{
    char dir[512];
    char rel[256];
    save_rel(key, rel, sizeof rel);
    snprintf(dir, sizeof dir, "%s", save_root);
    make_dir(dir);
    for (char *p = rel; *p; p++) {
        if (*p != '/') continue;
        *p = 0;
        snprintf(dir, sizeof dir, "%s/%s", save_root, rel);
        make_dir(dir);
        *p = '/';
    }
}

static int exists(const char *path)
{
    FILE *f = fopen(path, "rb");
    if (!f) return 0;
    fclose(f);
    return 1;
}

static int copy_file(const char *from, const char *to)
{
    FILE *in = fopen(from, "rb");
    if (!in) return -1;
    FILE *out = fopen(to, "wb");
    if (!out) { fclose(in); return -1; }
    char buf[4096];
    size_t n;
    while ((n = fread(buf, 1, sizeof buf, in)) > 0)
        if (fwrite(buf, 1, n, out) != n) { fclose(in); fclose(out); return -1; }
    fclose(in);
    return fclose(out);
}

/* the same, for a file that comes out of the data archive */
static int copy_data(const unsigned char *data, size_t size, const char *to)
{
    FILE *out = fopen(to, "wb");
    if (!out) return -1;
    if (size && fwrite(data, 1, size, out) != size) { fclose(out); return -1; }
    return fclose(out);
}

static void scan_dir(const char *sub)
{
    char dirpath[512];
    snprintf(dirpath, sizeof dirpath, "%s/%s", install_root, sub);
    DIR *d = opendir(dirpath);
    if (!d) return;
    struct dirent *e;
    while ((e = readdir(d)) != NULL) {
        if (e->d_name[0] == '.') continue;
        char rel[256];
        if (sub[0]) snprintf(rel, sizeof rel, "%s/%s", sub, e->d_name);
        else snprintf(rel, sizeof rel, "%s", e->d_name);
        char full[512];
        snprintf(full, sizeof full, "%s/%s", install_root, rel);
        struct stat st;
        if (stat(full, &st) == 0 && S_ISDIR(st.st_mode)) {
            scan_dir(rel);
            continue;
        }
        if (nfiles < MAX_FILES) {
            snprintf(files[nfiles].dos, sizeof files[nfiles].dos, "%s", rel);
            upcase(files[nfiles].dos);
            snprintf(files[nfiles].host, sizeof files[nfiles].host, "%s", full);
            nfiles++;
        }
    }
    closedir(d);
}

static void index_files(void)
{
    if (scanned) return;
    scanned = 1;
    memset(files, 0, sizeof files);
    nfiles = 0;
    scan_dir("");
    int on_disk = nfiles;
    for (int i = 0; i < pack_entry_count() && nfiles < MAX_FILES; i++) {
        if (strcmp(pack_entry_category(i), "install") != 0) continue;
        size_t size = 0;
        const void *data = pack_entry_data(i, &size);
        if (!data) continue;
        snprintf(files[nfiles].dos, sizeof files[nfiles].dos, "%s", pack_entry_name(i));
        upcase(files[nfiles].dos);
        files[nfiles].data = data;
        files[nfiles].size = size;
        nfiles++;
    }
    if (nfiles > on_disk)
        fprintf(stderr, "dos: indexed %d files under %s and %d in the data file\n",
                on_disk, install_root, nfiles - on_disk);
    else
        fprintf(stderr, "dos: indexed %d files under %s\n", nfiles, install_root);
}

void dos_set_install_root(const char *path) { install_root[0] = 0; snprintf(install_root, sizeof install_root, "%s", path); scanned = 0; }
void dos_set_save_root(const char *path) { save_root[0] = 0; snprintf(save_root, sizeof save_root, "%s", path); }

/* what a DOS name refers to for reading: the saved copy wins, then the install
 * tree (case-insensitively), then the data file */
typedef struct { const char *host; const unsigned char *data; size_t size; } Resolved;

static Resolved resolve(const char *dosname)
{
    static char overlay[4][512];
    static int slot;
    Resolved r;
    memset(&r, 0, sizeof r);
    index_files();
    char key[96];
    dos_key(dosname, key, sizeof key);
    char *ov = overlay[slot = (slot + 1) & 3];
    save_path_of(key, ov, sizeof overlay[0]);
    if (exists(ov)) { r.host = ov; return r; }
    for (int i = 0; i < nfiles; i++)
        if (strcmp(files[i].dos, key) == 0) {
            if (files[i].host[0]) r.host = files[i].host;
            else { r.data = files[i].data; r.size = files[i].size; }
            return r;
        }
    return r;
}

static char *dos_string(uint16_t segment, uint16_t offset)
{
    static char buf[512];
    uint32_t a = (uint32_t)segment * 16 + offset;
    size_t i = 0;
    for (; i + 1 < sizeof buf; i++) {
        uint8_t c = MEM8(a + i);
        if (!c) break;
        buf[i] = (char)c;
    }
    buf[i] = 0;
    return buf;
}

static int alloc_handle(FILE *f, const unsigned char *data, size_t size,
                        const char *dosname, int writing)
{
    for (int i = 5; i < MAX_HANDLES; i++)
        if (!handles[i].used) {
            memset(&handles[i], 0, sizeof handles[i]);
            handles[i].used = 1;
            handles[i].f = f;
            handles[i].data = data;
            handles[i].size = size;
            handles[i].writing = writing;
            snprintf(handles[i].dos, sizeof handles[i].dos, "%s", dosname ? dosname : "");
            return i;
        }
    return -1;
}

/* the file position of a DOS handle, whether it reads a host file or a packed one */
static long handle_pos(const Handle *h)
{
    return h->f ? ftell(h->f) : (long)h->pos;
}

/* --------------------------------------------------------- memory blocks --- */
#define HEAP_FIRST 0x3000u
#define HEAP_LAST  0x9fffu
typedef struct { uint16_t start, paras; int used; } Block;
static Block blocks[64];
static int nblocks;

static void heap_init(void)
{
    nblocks = 1;
    blocks[0].start = HEAP_FIRST;
    blocks[0].paras = (uint16_t)(HEAP_LAST - HEAP_FIRST);
    blocks[0].used = 0;
}

static uint16_t heap_alloc(uint16_t paras)
{
    if (nblocks == 0) heap_init();
    for (int i = 0; i < nblocks; i++) {
        if (blocks[i].used || blocks[i].paras < paras) continue;
        if (blocks[i].paras > paras) {
            if (nblocks >= 64) continue;
            memmove(&blocks[i + 2], &blocks[i + 1], (size_t)(nblocks - i - 1) * sizeof(Block));
            blocks[i + 1].start = (uint16_t)(blocks[i].start + paras);
            blocks[i + 1].paras = (uint16_t)(blocks[i].paras - paras);
            blocks[i + 1].used = 0;
            nblocks++;
            blocks[i].paras = paras;
        }
        blocks[i].used = 1;
        return blocks[i].start;
    }
    return 0;
}

static void heap_free(uint16_t segment)
{
    for (int i = 0; i < nblocks; i++) {
        if (blocks[i].used && blocks[i].start == segment) {
            blocks[i].used = 0;
            /* merge with the next free block */
            if (i + 1 < nblocks && !blocks[i + 1].used) {
                blocks[i].paras = (uint16_t)(blocks[i].paras + blocks[i + 1].paras);
                memmove(&blocks[i + 1], &blocks[i + 2], (size_t)(nblocks - i - 2) * sizeof(Block));
                nblocks--;
            }
            return;
        }
    }
}

/* A reboot (PART1's logo screen, then the game, in the same process): DOS starts the
 * next program with no open handles, a freshly indexed directory and a free heap. */
void dos_reset(void)
{
    for (int i = 0; i < MAX_HANDLES; i++) {
        if (handles[i].used && handles[i].f) fclose(handles[i].f);
        memset(&handles[i], 0, sizeof handles[i]);
    }
    nfiles = 0;
    scanned = 0;                            /* re-indexed on the next open */
    nblocks = 0;                            /* heap_init() on the first allocation */
}

/* -------------------------------------------------------------- services --- */
static void set_cf(int on) { R8(0x200) = (uint8_t)(on ? 1 : 0); }

static void dos_int21(void)
{
    uint8_t ah = R8(0x001);
    uint16_t ax = R16(0x000), bx = R16(0x00c), cx = R16(0x004), dx = R16(0x008);
    uint16_t ds = R16(0x106);
    if (g_trace)
        fprintf(stderr, "int21 ah=%02x ax=%04x bx=%04x cx=%04x dx=%04x ds=%04x\n",
                ah, ax, bx, cx, dx, ds);
    switch (ah) {
    case 0x09: {
        fputs(dos_string(ds, dx), stderr);
        break;
    }
    case 0x0b:
        R16(0x000) = 0;
        break;
    case 0x19:
        R16(0x000) = 2;                    /* current drive C: */
        break;
    case 0x25:
    case 0x35:
        break;
    case 0x2a: /* date */ {
        R16(0x004) = 2026;                 /* CX = year */
        R8(0x009) = 1; R8(0x00d) = 1;      /* DH = month, DL = day */
        break;
    }
    case 0x2c: /* time: CH:CL hours/min, DH:DL sec/100 */
        R8(0x004) = 12; R8(0x005) = 0; R8(0x008) = 0; R8(0x009) = 0;
        break;
    case 0x30:
        R16(0x000) = 0x0005;               /* DOS 5.0 */
        R16(0x00c) = 0;
        break;
    case 0x33:
        break;
    case 0x3c: { /* create: always in the save directory */
        char key[96], host[512];
        dos_key(dos_string(ds, dx), key, sizeof key);
        save_prepare(key);
        save_path_of(key, host, sizeof host);
        if (g_trace) fprintf(stderr, "  create %s -> %s\n", key, host);
        FILE *f = fopen(host, "w+b");
        int h = f ? alloc_handle(f, NULL, 0, key, 1) : -1;
        if (h < 0) { if (f) fclose(f); set_cf(1); R16(0x000) = 4; break; }
        R16(0x000) = (uint16_t)h;
        set_cf(0);
        break;
    }
    case 0x3d: { /* open */
        const char *name = dos_string(ds, dx);
        int writing = (R8(0x000) & 3) != 0;
        FILE *f = NULL;
        const unsigned char *data = NULL;
        size_t size = 0;
        if (writing) {
            /* DOS opened it for update: the host copy has to be writable, so it is
             * created in the save directory (seeded from the install copy or the data
             * file) and the installed file is never touched */
            char key[96], host[512];
            dos_key(name, key, sizeof key);
            save_prepare(key);
            save_path_of(key, host, sizeof host);
            if (exists(host)) f = fopen(host, "r+b");
            else {
                Resolved src = resolve(name);
                if (!src.host && !src.data) { set_cf(1); R16(0x000) = 2; break; }
                int copied = src.host ? copy_file(src.host, host)
                                      : copy_data(src.data, src.size, host);
                if (copied != 0) { set_cf(1); R16(0x000) = 5; break; }
                f = fopen(host, "r+b");
            }
            if (g_trace) fprintf(stderr, "  open %s -> %s (write)\n", name, host);
            if (!f) { set_cf(1); R16(0x000) = 2; break; }
        }
        else {
            Resolved r = resolve(name);
            if (g_trace)
                fprintf(stderr, "  open %s -> %s\n", name,
                        r.host ? r.host : r.data ? "(data file)" : "MISSING");
            if (!r.host && !r.data) { set_cf(1); R16(0x000) = 2; break; }
            /* a *.ZMP open names the song the guest is about to play; the remastered
             * .OGG of the same name is what a Music=Remaster run hears (music.c) */
            music_note_file(name);
            if (r.host) {
                f = fopen(r.host, "rb");
                if (!f) { set_cf(1); R16(0x000) = 4; break; }
            }
            else { data = r.data; size = r.size; }
        }
        int h = alloc_handle(f, data, size, name, writing);
        if (h < 0) { if (f) fclose(f); set_cf(1); R16(0x000) = 4; break; }
        R16(0x000) = (uint16_t)h;
        set_cf(0);
        break;
    }
    case 0x3e:
        if (bx < MAX_HANDLES && handles[bx].used) {
            if (handles[bx].f) fclose(handles[bx].f);
            memset(&handles[bx], 0, sizeof handles[bx]);
            set_cf(0);
        }
        else set_cf(1);
        break;
    case 0x3f: { /* read */
        if (bx >= MAX_HANDLES || !handles[bx].used) { set_cf(1); R16(0x000) = 6; break; }
        Handle *h = &handles[bx];
        uint8_t *dst = g_mem + ((uint32_t)ds * 16 + dx);
        size_t n;
        if (h->f) {
            n = fread(dst, 1, cx, h->f);
            set_cf((int)(n != cx && ferror(h->f)));
        }
        else {
            size_t avail = h->pos < h->size ? h->size - h->pos : 0;
            n = cx < avail ? cx : avail;
            if (n) memcpy(dst, h->data + h->pos, n);
            h->pos += n;
            set_cf(0);
        }
        R16(0x000) = (uint16_t)n;
        break;
    }
    case 0x40: { /* write */
        if (bx >= MAX_HANDLES || !handles[bx].used) { set_cf(1); R16(0x000) = 6; break; }
        if (!handles[bx].f) { set_cf(1); R16(0x000) = 5; break; }
        const uint8_t *src = g_mem + ((uint32_t)ds * 16 + dx);
        size_t n = fwrite(src, 1, cx, handles[bx].f);
        fflush(handles[bx].f);
        R16(0x000) = (uint16_t)n;
        set_cf((int)(n != cx));
        break;
    }
    case 0x41: { /* delete: only a saved copy, never the installed data */
        char key[96], host[512];
        dos_key(dos_string(ds, dx), key, sizeof key);
        save_path_of(key, host, sizeof host);
        if (exists(host)) remove(host);
        set_cf(0);
        break;
    }
    case 0x42: { /* seek */
        if (bx >= MAX_HANDLES || !handles[bx].used) { set_cf(1); R16(0x000) = 6; break; }
        Handle *h = &handles[bx];
        long off = (long)(int16_t)cx * 65536L + (long)dx;
        int whence = R8(0x000) == 0 ? SEEK_SET : R8(0x000) == 1 ? SEEK_CUR : SEEK_END;
        long pos;
        if (h->f) {
            fseek(h->f, off, whence);
            pos = ftell(h->f);
        }
        else {
            long base = whence == SEEK_SET ? 0 : whence == SEEK_CUR ? (long)h->pos : (long)h->size;
            pos = base + off;
            if (pos < 0) pos = 0;
            h->pos = (size_t)pos;
        }
        R16(0x000) = (uint16_t)(pos & 0xffff);
        R16(0x008) = (uint16_t)((unsigned long)pos >> 16);
        set_cf(0);
        break;
    }
    case 0x44: /* ioctl */
        if (R8(0x000) == 0) { R16(0x008) = 0x0080; set_cf(0); }
        break;
    case 0x47: { /* get current directory */
        uint8_t *dst = g_mem + ((uint32_t)ds * 16 + R16(0x018));
        dst[0] = 0;
        set_cf(0);
        break;
    }
    case 0x48: { /* allocate */
        uint16_t seg = heap_alloc(bx);
        if (!seg) { set_cf(1); R16(0x000) = 8; R16(0x00c) = (uint16_t)(HEAP_LAST - HEAP_FIRST); }
        else { R16(0x000) = seg; set_cf(0); }
        break;
    }
    case 0x49: /* free */
        heap_free(R16(0x100));
        set_cf(0);
        break;
    case 0x4a: /* setblock: accept whatever is asked */
        set_cf(0);
        break;
    case 0x4c:
    case 0x00:
        g_exit_code = R8(0x000);
        longjmp(g_exit_jmp, 1);
        break;
    case 0x4d:
        R16(0x000) = 0;
        break;
    default:
        fprintf(stderr, "dos: int21 ah=%02x (ax=%04x bx=%04x cx=%04x dx=%04x) unhandled\n",
                ah, ax, bx, cx, dx);
        break;
    }
}

void dos_int(uint8_t vector)
{
    switch (vector) {
    case 0x21: dos_int21(); break;
    case 0x20:
        g_exit_code = 0;
        longjmp(g_exit_jmp, 1);
        break;
    case 0x10: bios_int10(); break;
    case 0x11: R16(0x000) = 0x0021; break;             /* equipment */
    case 0x12: R16(0x000) = 640; break;                /* conventional memory */
    case 0x16: bios_int16(); break;
    case 0x1a: R16(0x004) = 0; R16(0x008) = 0; break;  /* time */
    case 0x33: mouse_int33(); break;
    default:
        break;
    }
}

/* ------------------------------------------------- state fixture (state.c) ---
 * A function that reads or writes a file needs the DOS side of the machine: the
 * allocation blocks (int 21h AH=48/49) and the open handles with their positions.
 * The handle is reopened by the DOS name it was opened with, so a replayed call
 * reads the same bytes out of the same file.  Only the *position* is part of the
 * fixture, not the file contents - a replay that writes is expected to use its own
 * --saves directory. */
void dos_state_write(struct StateOut *s)
{
    char buf[8192];
    memset(buf, 0, sizeof buf);
    size_t o = 0;
    for (int i = 0; i < MAX_HANDLES; i++) {
        if (!handles[i].used) continue;
        long pos = handle_pos(&handles[i]);
        int n = snprintf(buf + o, sizeof buf - o, "%d,%d,%ld,%s\n",
                         i, handles[i].writing, pos, handles[i].dos);
        if (n < 0 || (size_t)n >= sizeof buf - o) break;
        o += (size_t)n;
    }
    state_out_field(s, "dos.nblocks", 0, &nblocks, (uint32_t)sizeof nblocks);
    state_out_field(s, "dos.blocks", 0, blocks, (uint32_t)sizeof blocks);
    state_out_field(s, "dos.handles", 0, buf, (uint32_t)sizeof buf);
}

int dos_state_read(struct StateIn *s)
{
    static char buf[8192];
    if (state_in_field(s, "dos.nblocks", &nblocks, (uint32_t)sizeof nblocks) != 0) return -1;
    if (state_in_field(s, "dos.blocks", blocks, (uint32_t)sizeof blocks) != 0) return -1;
    if (state_in_field(s, "dos.handles", buf, (uint32_t)sizeof buf) != 0) return -1;
    for (int i = 0; i < MAX_HANDLES; i++) {
        if (!handles[i].used) continue;
        if (handles[i].f) fclose(handles[i].f);
        memset(&handles[i], 0, sizeof handles[i]);
    }
    for (char *p = buf; *p; ) {
        int idx = -1, writing = 0;
        long pos = 0;
        char name[96] = "";
        if (sscanf(p, "%d,%d,%ld,%95[^\n]", &idx, &writing, &pos, name) != 4) break;
        char *nl = strchr(p, '\n');
        p = nl ? nl + 1 : p + strlen(p);
        if (idx < 0 || idx >= MAX_HANDLES) continue;
        FILE *f = NULL;
        const unsigned char *data = NULL;
        size_t size = 0;
        if (writing) {
            char key[96], host[512];
            dos_key(name, key, sizeof key);
            save_path_of(key, host, sizeof host);
            f = fopen(host, "r+b");
            if (f) fseek(f, pos, SEEK_SET);
        }
        else {
            Resolved r = resolve(name);
            if (r.host) {
                f = fopen(r.host, "rb");
                if (f) fseek(f, pos, SEEK_SET);
            }
            else { data = r.data; size = r.size; }
        }
        if (!f && !data) {
            fprintf(stderr, "state: cannot reopen handle %d (%s)\n", idx, name);
            return -1;
        }
        handles[idx].f = f;
        handles[idx].data = data;
        handles[idx].size = size;
        handles[idx].pos = (size_t)(pos > 0 ? pos : 0);
        handles[idx].used = 1;
        handles[idx].writing = writing;
        snprintf(handles[idx].dos, sizeof handles[idx].dos, "%s", name);
    }
    return 0;
}
