/*
 * overlay.h - the port's additions to the original main menu.
 *
 * The original menu keeps its own look, animation and navigation; the port only
 * rewrites the glyph list the guest draws (adding one row), points the selection marker
 * at a table of its own and takes over the confirm ("CUSTOM OPTIONS").
 *
 * On every screen where the original selects menu entries with the mouse's motion -
 * its own main menu, the options page and the port's CUSTOM OPTIONS pages - the port
 * replaces that with a real cursor: the window forwards the pointer's motion, the port
 * turns it into hover/click on the marked rows, and the guest never sees the motion.
 */
#ifndef OVERLAY_H
#define OVERLAY_H

/* Once per guest frame, after the guest's own work for that frame. */
void overlay_tick(void);

/* 1 while the port also owns the confirm (its list is up and has stopped animating). */
int  overlay_owns_input(void);
/* 1 while the guest must not see the mouse/gameport buttons. */
int  overlay_owns_buttons(void);
/* 1 while the guest must not see the mouse's motion (int 33h fn 0Bh) either: one of
 * the menu screens above is up and the cursor has taken over the selection. */
int  overlay_hides_motion(void);
/* 1 while one of the guest's menu screens is up - the title picture with the main
 * menu, its options pages and the port's CUSTOM OPTIONS pages.  The windowed frontend
 * uses this to put the wide title background behind the 4:3 menu picture in 16:9. */
int  overlay_title_screen(void);

/* The menu cursor.  overlay_pointer_move() is called from the window thread with the
 * pointer's motion in 1/16 guest pixels (a captured relative device); in a released
 * window, where the system pointer's position is known, overlay_pointer_set() places it
 * there instead.  The position is published for the frontend (overlay_cursor_active /
 * overlay_cursor_pos) once per frame by overlay_tick(). */
void overlay_pointer_move(int dx16, int dy16);
void overlay_pointer_set(int x16, int y16);
int  overlay_cursor_active(void);
int  overlay_cursor_pos(int *x16, int *y16);

/* Called for every keyboard scancode the runtime would deliver (make or break).
 * Returns 1 when the port consumed it. */
int  overlay_key(uint8_t scancode);

/* Called from the window thread for every key *down*, before the key becomes game
 * input.  While a KEYBINDINGS row waits for a key (CUSTOM OPTIONS, docs/enhancements.md
 * #17) this stores the virtual-key code and returns 1 - the guest thread applies the
 * binding.  Returns 0 when nothing is waiting, so the key goes to the game. */
int  overlay_key_capture(unsigned vk);

/* One line for the exit report. */
void overlay_print(void);

#endif /* OVERLAY_H */
