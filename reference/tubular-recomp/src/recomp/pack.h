/*
 * pack.h - the data archive of a distribution build.
 *
 * Everything the game reads - the original data tree (assets/install), the
 * recompiled program images (re/import: the .img image and its .layout.txt) and the
 * remastered soundtrack (assets/music, the .ogg tracks) - can be packed into one or
 * two files next to the executable, so a distribution is the .exe plus its data files
 * and nothing else.
 *
 * An archive holds entries in categories: "install" (the DOS files), "image" (the
 * program images and layouts) and "music" (the .OGG tracks).  Anything the archive
 * does not have is still looked up in the directories, so a development tree keeps
 * working unchanged and a distribution can drop the music file to fall back to the
 * AdLib music.
 */
#ifndef PACK_H
#define PACK_H

#include <stddef.h>

/* Opens an archive and parses its index.  Returns 1 on success; a missing or damaged
 * file is reported once and returns 0. */
int pack_add(const char *path);

/* The contents of <category>/<name>, compared case-insensitively, or NULL. */
const void *pack_find(const char *category, const char *name, size_t *size);

/* Index access, used by the DOS layer to list the packed install tree. */
int         pack_entry_count(void);
const char *pack_entry_category(int i);
const char *pack_entry_name(int i);
const void *pack_entry_data(int i, size_t *size);

/* Releases the archives (nothing else may use their contents afterwards). */
void pack_shutdown(void);

#endif /* PACK_H */
