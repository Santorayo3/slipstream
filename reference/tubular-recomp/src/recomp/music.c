/*
 * music.c - the remastered soundtrack: the original songs as .OGG files.
 *
 * The guest plays its music with its own AdLib player, one event stream at a time.
 * The port keeps that player running (it is the clock and the sound-effect driver),
 * but with [Sound] Music=Remaster it silences the OPL2 *music* notes (opl.c asks
 * music_silences_opl() before a key is keyed on) and plays the .OGG file of the same
 * name instead, mixed into the same stereo stream as the synthesised effects.
 *
 * Which song is current comes from the guest itself, not from a table:
 *   - dos.c passes every file the guest opens to music_note_file(); a "SONG00.ZMP"
 *     (or "INTRO.ZMP", ...) names the track <name>.ogg in the music directory;
 *   - the generated hooks report the player's events (patch-wide.py):
 *       0x00ae  a song is set up - the decoder is rewound (or replaced)
 *       0x0120  playback starts       - the .OGG starts from its beginning, unless the
 *                                       guest muted six tracks (its "fx only" mode has
 *                                       no music left to replace)
 *       0x0471  the per-frame player tick - the title and END screens never call
 *                                       0xf860, they set a song up and let the tick
 *                                       play it, so the first tick after 0x00ae also
 *                                       starts the .OGG
 *       0x0445  all channels silenced - the .OGG stops
 * The OGG is played once from its beginning and then looped at the end of the file
 * for as long as the player is running; the remastered tracks are longer than one
 * loop of the tracker song, so they are not restarted at the guest's loop point.
 *
 * Every track is optional: if the file is missing or unreadable the port says so once
 * and leaves the OPL2 music alone, so a copy without assets/music keeps working.
 *
 * The decoder is stb_vorbis (public domain, src/recomp/vendor/stb_vorbis.c).
 */
#include "cpu16.h"
#include "music.h"
#include "settings.h"
#include "pack.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <ctype.h>

#include "vendor/stb_vorbis.c"

/* Level of the remastered track against the synthesised effects.  The OPL2 mix is
 * scaled by 0.32 in opl_synth_render(); a full-scale track at this gain sits above
 * the effects without swamping them, and the sum is clamped below. */
#define MUSIC_GAIN   0.55

/* Frames decoded ahead of the mixer.  This is also the size the .OGG is read in, so
 * one stb_vorbis call fills it unless the file ends. */
#define SRC_FRAMES   4096

static char root[512] = "assets/music";
static char track[64];              /* the song the guest last loaded ("" = none) */
static int  playing;                /* the guest's player is running this song's music */
static int  started;                /* 0x0120 (or the first 0x0471) took this song */

static stb_vorbis *dec;             /* decoder for dec_track */
static char dec_track[64];
static int  dec_packed;             /* the decoder reads the track from the data file */
static int  dec_rate = 48000;
static int  dec_need_seek;
static char failed_track[64];       /* the file could not be opened; do not retry */

static int16_t dec_buf[SRC_FRAMES * 2];   /* interleaved stereo at dec_rate */
static int    dec_have;                   /* frames in dec_buf */
static int    dec_i;                      /* next source frame */
static double dec_frac;                   /* fraction between dec_i and dec_i + 1 */

static unsigned long long mixed_frames, loops;

/* TUBULAR_MUSIC_LOG: one line per player event and track change (diagnostics) */
static int music_log = -1;
static int logging(void)
{
    if (music_log < 0) {
        const char *e = getenv("TUBULAR_MUSIC_LOG");
        music_log = e && *e && *e != '0';
    }
    return music_log;
}

static int ci_ends_with(const char *s, const char *suffix)
{
    size_t n = strlen(s), m = strlen(suffix);
    if (n < m) return 0;
    for (size_t i = 0; i < m; i++)
        if (tolower((unsigned char)s[n - m + i]) != tolower((unsigned char)suffix[i]))
            return 0;
    return 1;
}

static void dec_reset(void)
{
    dec_i = dec_have = 0;
    dec_frac = 0.0;
}

static void dec_close(void)
{
    if (dec) stb_vorbis_close(dec);
    dec = NULL;
    dec_packed = 0;
    dec_track[0] = 0;
    dec_reset();
}

/* Opens <root>/<name>.ogg, or <name>.ogg from the data file.  A failure is remembered
 * for that track so the mixer does not retry (and warn) on every buffer. */
static int dec_open(const char *name)
{
    if (failed_track[0] && !strcmp(failed_track, name)) return 0;
    char file[96];
    snprintf(file, sizeof file, "%s.ogg", name);
    char path[700];
    snprintf(path, sizeof path, "%s/%s", root, file);
    int error = 0;
    stb_vorbis *v = stb_vorbis_open_filename(path, &error, NULL);
    int packed = 0;
    if (!v) {
        size_t size = 0;
        const void *data = pack_find("music", file, &size);
        if (data) {
            v = stb_vorbis_open_memory((const unsigned char *)data, (int)size, &error, NULL);
            packed = 1;
        }
    }
    if (!v) {
        fprintf(stderr, "music: %s is not usable (vorbis error %d) - "
                        "keeping the OPL2 music\n", path, error);
        snprintf(failed_track, sizeof failed_track, "%s", name);
        return 0;
    }
    dec_close();
    dec = v;
    dec_packed = packed;
    snprintf(dec_track, sizeof dec_track, "%s", name);
    stb_vorbis_info info = stb_vorbis_get_info(v);
    dec_rate = info.sample_rate > 0 ? (int)info.sample_rate : 48000;
    dec_need_seek = 0;
    dec_reset();
    if (info.channels != 2)
        printf("music: %s has %d channels, mixed to stereo\n",
               packed ? file : path, info.channels);
    return 1;
}

void music_set_root(const char *dir)
{
    snprintf(root, sizeof root, "%s", dir && *dir ? dir : "assets/music");
    dec_close();
    failed_track[0] = 0;
    track[0] = 0;
    playing = 0;
    started = 1;                       /* no song yet: a tick must not start one */
}

/* ------------------------------------------------------------- the guest --- */
void music_note_file(const char *dos_name)
{
    if (!dos_name) return;
    const char *base = dos_name;
    for (const char *p = dos_name; *p; p++)
        if (*p == '\\' || *p == '/' || *p == ':') base = p + 1;
    if (!ci_ends_with(base, ".zmp")) return;
    size_t n = strlen(base) - 4;
    if (n == 0 || n >= sizeof track) return;
    char name[64];
    memcpy(name, base, n);
    name[n] = 0;
    if (strcmp(name, track) != 0) {
        if (logging()) printf("music: file %s (frame %d)\n", name, machine_frames());
        track[0] = 0;
        snprintf(track, sizeof track, "%s", name);
        failed_track[0] = 0;         /* another song may well be there */
    }
}

void music_song_begin(void)
{
    playing = 0;
    started = 0;
    if (logging()) printf("music: begin track=%s (frame %d)\n", track[0] ? track : "-", machine_frames());
    if (!dec) return;
    if (!strcmp(dec_track, track)) dec_need_seek = 1;   /* the same song again */
    else dec_close();                                    /* a different one is coming */
}

/* 0xf860 clamps the mute count to 6 and 0x0120 mutes that many leading tracks.  With
 * six muted only the percussion tracks of the driver remain (they play through the
 * OPL2 rhythm register, which the synth ignores), which is what the guest's "fx only"
 * sound mode selects: there is no music left for the .OGG to replace then. */
#define MUSIC_GUEST_MUTED_ALL 6

void music_song_start(int guest_mutes)
{
    started = 1;
    playing = guest_mutes < MUSIC_GUEST_MUTED_ALL;
    if (logging()) printf("music: start track=%s (frame %d, %d tracks muted)\n",
                          track[0] ? track : "-", machine_frames(), guest_mutes);
    /* Load the file now rather than on the next sound buffer: music_silences_opl()
     * then already answers "yes" for the notes this frame keys on. */
    if (playing && settings_music() == SETTINGS_MUSIC_REMASTER && track[0] &&
        (!dec || strcmp(dec_track, track) != 0))
        dec_open(track);
    if (dec && !strcmp(dec_track, track)) dec_need_seek = 1;
}

/* The player's per-frame tick.  The title and END screens set a song up (0x00ae) and
 * then run the player through this call without ever going through 0xf860/0x0120, so
 * the first tick is what starts their music - the guest plays it too, its 0x0171 only
 * turns the per-track duration handler off. */
void music_song_tick(void)
{
    if (!started && track[0]) music_song_start(0);
}

void music_song_stop(void)
{
    if (playing && logging()) printf("music: stop track=%s (frame %d)\n", track[0] ? track : "-", machine_frames());
    playing = 0;
    started = 1;            /* the song had its run: a later tick must not restart it */
}

/* -------------------------------------------------------------- mixing ---- */
/* Moves the unconsumed frames to the front and decodes more; loops at the end of the
 * file.  Returns 1 when at least two frames are available for interpolation. */
static int src_refill(void)
{
    int seeks = 0;
    if (dec_i > 0) {
        int left = dec_have - dec_i;
        if (left > 0)
            memmove(dec_buf, dec_buf + (size_t)dec_i * 2,
                    (size_t)left * 2 * sizeof dec_buf[0]);
        dec_have = left > 0 ? left : 0;
        dec_i = 0;
    }
    while (dec_have < 2) {
        int want = SRC_FRAMES - dec_have;
        int got = stb_vorbis_get_samples_short_interleaved(
                      dec, 2, dec_buf + (size_t)dec_have * 2, want * 2);
        if (got > 0) {
            dec_have += got;
            continue;
        }
        if (!stb_vorbis_seek_start(dec)) return 0;
        if (++seeks > 4) return 0;      /* an empty stream: do not spin on it */
        if (logging()) printf("music: end of %s at %.1fs (frame %d), looping\n",
                              dec_track, (double)mixed_frames / (double)OPL_SAMPLE_RATE,
                              machine_frames());
        loops++;
    }
    return 1;
}

int music_silences_opl(void)
{
    if (!playing || !track[0]) return 0;
    if (settings_music() != SETTINGS_MUSIC_REMASTER) return 0;
    return dec != NULL && !strcmp(dec_track, track);
}

void music_tick(void)
{
    if (!playing || !track[0]) return;
    if (settings_music() != SETTINGS_MUSIC_REMASTER) return;
    if (!dec || strcmp(dec_track, track) != 0) {
        if (!dec_open(track)) return;
    }
    if (dec_need_seek) {
        /* 0x0120 rewinds the guest's streams; start the track over with them */
        stb_vorbis_seek_start(dec);
        dec_reset();
        dec_need_seek = 0;
    }
}

void music_mix(int16_t *dst, int frames)
{
    if (!dec || !playing) return;
    if (settings_music() != SETTINGS_MUSIC_REMASTER) return;
    if (strcmp(dec_track, track) != 0) return;

    double gain = MUSIC_GAIN * settings_volume_gain(settings_music_volume());
    double step = (double)dec_rate / (double)OPL_SAMPLE_RATE;
    for (int n = 0; n < frames; n++) {
        if (dec_i + 1 >= dec_have && !src_refill()) return;
        int i0 = dec_i * 2, i1 = i0 + 2;
        double f = dec_frac;
        double l = dec_buf[i0]     + (dec_buf[i1]     - dec_buf[i0])     * f;
        double r = dec_buf[i0 + 1] + (dec_buf[i1 + 1] - dec_buf[i0 + 1]) * f;
        int sl = dst[n * 2]     + (int)(l * gain);
        int sr = dst[n * 2 + 1] + (int)(r * gain);
        if (sl > 32767) sl = 32767; else if (sl < -32768) sl = -32768;
        if (sr > 32767) sr = 32767; else if (sr < -32768) sr = -32768;
        dst[n * 2]     = (int16_t)sl;
        dst[n * 2 + 1] = (int16_t)sr;
        mixed_frames++;

        dec_frac += step;
        while (dec_frac >= 1.0) {
            dec_frac -= 1.0;
            dec_i++;
        }
    }
}

void music_shutdown(void)
{
    dec_close();
    playing = 0;
}

void music_print(void)
{
    const char *mode = settings_music() == SETTINGS_MUSIC_REMASTER ? "remaster" : "original";
    if (!track[0]) {
        printf("  music: %s track=(none)\n", mode);
        return;
    }
    printf("  music: %s track=%s", mode, track);
    if (dec && !strcmp(dec_track, track))
        printf(dec_packed ? " (%s.ogg in the data file)" : " (%s/%s.ogg)", track, track);
    printf(" mixed=%.1fs loops=%lu\n",
           (double)mixed_frames / (double)OPL_SAMPLE_RATE, loops);
}
