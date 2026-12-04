/*
 * music.h - the remastered soundtrack.
 *
 * The game plays its music with its own AdLib player: the .ZMP files are a tracker
 * format that the guest turns into OPL2 register writes.  With [Sound] Music=Remaster
 * (the default) the port plays the .OGG file of the same name instead and keeps the
 * OPL2 music silent; the sound effects stay exactly the guest's own, and Music=Original
 * brings the OPL2 music back (docs/enhancements.md #12).
 *
 * The .OGG of a song is named like the .ZMP the guest loads ("SONG00.ZMP" ->
 * "assets/music/SONG00.ogg", case-insensitively).  The guest's own player is the clock:
 * the DOS layer reports every *.ZMP the guest opens and the generated hooks report when
 * the player sets a song up and starts it (0x00ae, 0x0120 or the first 0x0471 tick)
 * and when it is silenced (0x0445), so a Remaster run hears the track exactly while the
 * guest plays it.
 */
#ifndef MUSIC_H
#define MUSIC_H

/* Directory the .OGG files live in (default "assets/music"). */
void music_set_root(const char *dir);

/* Every file the guest opens goes through here; a "*.ZMP" names the song the guest is
 * about to play.  Only the name is remembered - playback starts with the guest's
 * player (music_song_start). */
void music_note_file(const char *dos_name);

/* The music player's own events, called from the generated code:
 *   0x00ae  a song is set up (its file was just loaded)
 *   0x0120  playback starts (called by 0xf860); guest_mutes is the number of leading
 *           tracks the caller muted (0xf860 clamps it to 6, and the world start uses
 *           6 for its "fx only" sound mode, where only the percussion tracks are left)
 *   0x0471  the player's per-frame tick.  The title and END screens never call 0xf860:
 *           they set a song up and let the tick play it, so the first tick after
 *           0x00ae starts the track there (music_song_tick)
 *   0x0445  every channel is silenced (end of a song, leaving a screen) */
void music_song_begin(void);
void music_song_start(int guest_mutes);
void music_song_tick(void);
void music_song_stop(void);

/* Once per sound buffer: open/release the decoder for the current song according to
 * the Music setting, so switching the option in CUSTOM OPTIONS takes effect at once. */
void music_tick(void);

/* 1 while the remastered track is what the player hears: the OPL2 music must then stay
 * silent (opl.c asks before a note is keyed on).  Sound effects are never affected. */
int music_silences_opl(void);

/* Adds the current remastered track into the stereo OPL_SAMPLE_RATE buffer, looping at
 * the end of the file.  Does nothing while Music=Original or no track is playing. */
void music_mix(int16_t *dst, int frames);

void music_shutdown(void);

/* One line for the exit report. */
void music_print(void);

#endif /* MUSIC_H */
