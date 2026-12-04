/*
 * winres.h - the ids of the Windows resources build\tubular.exe carries.
 *
 * src\recomp\tubular.rc (compiled by llvm-rc in tools\recomp\build.ps1) and the
 * windowed frontend share this header, so the icon the resource file embeds is the one
 * LoadImage() below fetches.
 */
#ifndef TUBULAR_WINRES_H
#define TUBULAR_WINRES_H

/* The game's icon (assets\custom\app_icon.png, turned into a multi-size .ico by
 * tools\recomp\make-icon.py): the executable's icon in Explorer and the icon of the
 * window (title bar, taskbar, Alt-Tab). */
#define TUBULAR_ICON_ID 101

/* The port's own artwork, embedded as PNG so a distribution needs no assets/custom
 * directory beside the executable (the frontend still prefers a file when there is
 * one, which is what a development tree uses). */
#define TUBULAR_CURSOR_ID 102
#define TUBULAR_SHIELD_ID 103
#define TUBULAR_TITLE_ID  104      /* the 16:9 title background (assets\custom\title_16_9.png) */
#define TUBULAR_TITLE_REF_ID 105   /* the 320x200 backdrop it was made from, for the key */

#endif /* TUBULAR_WINRES_H */
