/*
 * sound.c - audio output for the recompiled game.
 *
 * The synthesiser is driven from the guest clock: whenever the runtime advances
 * virtual time it asks for the samples that belong to the elapsed interval, so the
 * register writes of the music player line up with the sound they produce.  Doing
 * the rendering on the guest thread keeps the register state consistent - a sound
 * card callback would race with it.
 *
 * Two consumers exist:
 *   - a WAV recorder for the headless frontend (--record), which is how the sound
 *     path is verified without a sound card, and
 *   - a waveOut ring that the windowed frontend plays back in real time.
 */
#include "cpu16.h"
#include "settings.h"
#include "music.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

/* ------------------------------------------------------- sound-effect fix --- */
/* The song's sound-effect records (song offset 0x16, ten bytes each) give four
 * event-stream pointers: key, instrument, volume and pitch.  Records 1 and up leave
 * the volume and the pitch pointer at 0 ("no stream").  0x0180 copies those pointers
 * into a track record without checking them, and 0x04da then compares the word at
 * song+0x8b4+pointer against the current song tick - so a zero volume pointer aliases
 * the first event of the music's own event table, whose value is 0x00.  The effect
 * slot's volume (track+0x14) is thus set to 0, 0x0307 turns that into a carrier TL of
 * 0x3f (-47 dB), and the effect is inaudible until a later aliased tick happens to
 * deliver a nonzero byte.  The final battle starts an effect before the first music
 * tick, so all of its effects are silent from the beginning; whether an effect is hit
 * at all depends on where it sits relative to the music's ticks.
 *
 * A zero pointer means "no volume stream", so the scan skips that stream: the volume
 * event is not queued and the slot keeps the effect's own level (0x7f, full).  This
 * only ever affects effect slots, because every music track in every song file has a
 * nonzero volume pointer.  0xffff is left alone: 0x0120 uses it to mute a track, and
 * there the aliased zero volume is exactly what silences it.
 *
 * Parity runs leave this off: the comparison is defined against the original bytes,
 * which do alias the music events. */
int snd_volume_stream_active(uint16_t ptr)
{
    if (settings_parity()) return 1;
    return ptr != 0;
}

/* -------------------------------------------------- the loud effect noise --- */
/* The effect driver has a single effect slot (track 0), so whichever effect the game
 * retriggers most often owns that slot.  World 7's arena is the only level in which the
 * game calls the "play effect" entry 0xf887 for the same effect every frame, from the
 * first frame on: effect 0x05, the arena's laser, which the driver can only repeat as a
 * constant ~5 Hz zap that sits over the music and the other effects.
 *
 * The port turns that one effect silent in that one level (an enhancement; parity runs
 * keep the original).  fn_00f887 installs the effect as usual and then asks us for the
 * slot's volume byte: a muted effect gets 0, which 0x0307 renders as the carrier's
 * total level 0x3f, and the byte is restored for the next effect so nothing else gets
 * quieter.  See docs/enhancements.md #10. */
#ifndef SND_MUTE_FX
#define SND_MUTE_FX 0x0020u                 /* one bit per effect id: 0x05 */
#endif

int snd_effect_muted(uint16_t id)
{
    if (settings_parity()) return 0;
    if (id > 31 || !(SND_MUTE_FX & (1u << id))) return 0;
    return MEM8(DG_AT(0x103)) == 7;         /* the guest's world counter */
}

/* The mute itself: the effect slot's volume byte is zeroed while a muted effect owns
 * the slot and restored for the next one, so the other effects keep exactly the level
 * the driver gave them. */
static int      effect_mute_on;
static uint8_t  effect_mute_saved;

/* 1 from the moment an effect is installed on the slot until the driver hands the slot
 * back to the music (0x06ad, i.e. song start and loop).  While it is set, OPL channel 0
 * carries effects and not music, which is how opl.c knows that a key-on there is a
 * sound effect and worth keeping on a virtual voice (docs/enhancements.md #11). */
static int      effect_slot_live;

int  snd_effect_live(void) { return effect_slot_live; }


void snd_effect_slot_clear(void)
{
    effect_slot_live = 0;
    opl_effect_reset();
}

void snd_effect_volume(uint16_t id, uint32_t slot)
{
    effect_slot_live = 1;
    opl_effect_installed(id);
    if (settings_parity()) return;
    if (snd_effect_muted(id)) {
        if (!effect_mute_on) {
            effect_mute_saved = MEM8(slot);
            effect_mute_on = 1;
        }
        MEMW8(slot, 0x00);
    }
    else if (effect_mute_on) {
        MEMW8(slot, effect_mute_saved);
        effect_mute_on = 0;
    }
}

#ifdef _WIN32
#include <windows.h>
#endif

#define MAX_RENDER 2048

static int    sound_on;
static double sound_frac;

/* ------------------------------------------------------------------ WAV --- */
static FILE *wav;
static long  wav_frames;

static void wav_header(FILE *f, int rate, long frames)
{
    uint8_t h[44];
    uint32_t data = (uint32_t)(frames * 4);
    uint32_t riff = 36 + data;
    uint32_t u32rate = (uint32_t)rate;
    uint32_t byte_rate = (uint32_t)rate * 4;
    uint32_t fmt_len = 16, four = 4, one = 1, two = 2, sixteen = 16;
    memset(h, 0, sizeof h);
    memcpy(h + 0, "RIFF", 4);
    memcpy(h + 4, &riff, 4);
    memcpy(h + 8, "WAVEfmt ", 8);
    memcpy(h + 16, &fmt_len, 4);
    memcpy(h + 20, &one, 2);                 /* PCM */
    memcpy(h + 22, &two, 2);                 /* stereo */
    memcpy(h + 24, &u32rate, 4);
    memcpy(h + 28, &byte_rate, 4);
    memcpy(h + 32, &four, 4);                /* block align */
    memcpy(h + 34, &sixteen, 2);             /* bits per sample */
    memcpy(h + 36, "data", 4);
    memcpy(h + 40, &data, 4);
    fwrite(h, 1, 44, f);
}

/* ------------------------------------------------------------ waveOut ----- */
#ifdef _WIN32
#define RING_FRAMES  (OPL_SAMPLE_RATE * 2)   /* two seconds */
#define WAVE_BUFFERS 4
#define WAVE_CHUNK   (OPL_SAMPLE_RATE / 25)  /* 40 ms each */
/* audio the ring must hold before the device is fed, so playback starts with a
 * lead instead of a burst of silence and does not starve on the first buffers */
#define WAVE_PRIME   (WAVE_CHUNK * WAVE_BUFFERS)

static int16_t *ring;
static unsigned ring_head, ring_tail;
static HWAVEOUT wave;
static int16_t *wave_buf[WAVE_BUFFERS];
static WAVEHDR  wave_hdr[WAVE_BUFFERS];
static int      wave_free[WAVE_BUFFERS];     /* buffer may be filled again */
static int      wave_primed;
static unsigned long wave_writes, wave_errors, wave_starved, wave_frames_out;

static void ring_put(const int16_t *src, int frames)
{
    for (int i = 0; i < frames; i++) {
        if (ring_head - ring_tail >= RING_FRAMES) ring_tail++;   /* overrun: drop oldest */
        unsigned idx = ring_head % RING_FRAMES;
        ring[idx * 2 + 0] = src[i * 2 + 0];
        ring[idx * 2 + 1] = src[i * 2 + 1];
        ring_head++;
    }
}

static void wave_fill(int b)
{
    int16_t *dst = wave_buf[b];
    int avail = (int)(ring_head - ring_tail);
    if (avail > WAVE_CHUNK) avail = WAVE_CHUNK;
    if (avail < WAVE_CHUNK) wave_starved++;   /* the ring ran dry: silence padding */
    for (int i = 0; i < avail; i++) {
        unsigned idx = ring_tail % RING_FRAMES;
        dst[i * 2 + 0] = ring[idx * 2 + 0];
        dst[i * 2 + 1] = ring[idx * 2 + 1];
        ring_tail++;
    }
    for (int i = avail; i < WAVE_CHUNK; i++)
        dst[i * 2 + 0] = dst[i * 2 + 1] = 0;
    /* the header was prepared once at open; waveOutWrite needs WHDR_PREPARED to
     * stay set and only clears WHDR_DONE, so don't touch dwFlags here */
    if (waveOutWrite(wave, &wave_hdr[b], sizeof wave_hdr[b]) != MMSYSERR_NOERROR) {
        wave_errors++;
        return;                          /* keep it free, retry on the next call */
    }
    wave_free[b] = 0;
    wave_writes++;
    wave_frames_out += (unsigned long)WAVE_CHUNK;
}

static void wave_reap(void)
{
    for (int i = 0; i < WAVE_BUFFERS; i++)
        if (!wave_free[i] && (wave_hdr[i].dwFlags & WHDR_DONE)) wave_free[i] = 1;
}
#endif

/* --------------------------------------------------------------- public --- */
int sound_init(const char *record_path)
{
    sound_on = 0;
    sound_frac = 0.0;
    if (record_path && *record_path) {
        wav = fopen(record_path, "wb");
        if (!wav) { fprintf(stderr, "sound: cannot write %s\n", record_path); return -1; }
        wav_header(wav, OPL_SAMPLE_RATE, 0);    /* sizes are patched at shutdown */
        wav_frames = 0;
        sound_on = 1;
    }
    return 0;
}

int sound_start_playback(void)
{
#ifdef _WIN32
    if (ring) return 0;
    ring = (int16_t *)calloc((size_t)RING_FRAMES * 2, sizeof(int16_t));
    if (!ring) return -1;
    WAVEFORMATEX fmt;
    memset(&fmt, 0, sizeof fmt);
    fmt.wFormatTag = WAVE_FORMAT_PCM;
    fmt.nChannels = 2;
    fmt.nSamplesPerSec = OPL_SAMPLE_RATE;
    fmt.wBitsPerSample = 16;
    fmt.nBlockAlign = 4;
    fmt.nAvgBytesPerSec = OPL_SAMPLE_RATE * 4;
    if (waveOutOpen(&wave, WAVE_MAPPER, &fmt, 0, 0, CALLBACK_NULL) != MMSYSERR_NOERROR) {
        fprintf(stderr, "sound: no waveOut device, continuing without audio\n");
        free(ring);
        ring = NULL;
        return -1;
    }
    ring_head = ring_tail = 0;
    wave_primed = 0;
    wave_writes = wave_errors = wave_starved = wave_frames_out = 0;
    for (int i = 0; i < WAVE_BUFFERS; i++) {
        wave_buf[i] = (int16_t *)calloc(WAVE_CHUNK * 2, sizeof(int16_t));
        memset(&wave_hdr[i], 0, sizeof wave_hdr[i]);
        wave_hdr[i].lpData = (LPSTR)wave_buf[i];
        wave_hdr[i].dwBufferLength = WAVE_CHUNK * 4;
        /* every buffer has to be prepared before waveOutWrite accepts it -
         * without this the device rejects the audio with WAVERR_UNPREPARED and
         * the frontend stays silent */
        if (waveOutPrepareHeader(wave, &wave_hdr[i], sizeof wave_hdr[i]) != MMSYSERR_NOERROR) {
            fprintf(stderr, "sound: waveOutPrepareHeader failed, continuing without audio\n");
            for (int k = 0; k < i; k++)
                waveOutUnprepareHeader(wave, &wave_hdr[k], sizeof wave_hdr[k]);
            for (int k = 0; k < WAVE_BUFFERS; k++) { free(wave_buf[k]); wave_buf[k] = NULL; }
            waveOutClose(wave);
            wave = NULL;
            free(ring);
            ring = NULL;
            return -1;
        }
        wave_free[i] = 1;
    }
    sound_on = 1;
    return 0;
#else
    return -1;
#endif
}

/* Called whenever the guest clock advances by dt seconds. */
void sound_advance(double dt)
{
    int16_t buf[MAX_RENDER * 2];
    /* the soundtrack decision is made even when no device is open, so the OPL2 music
     * is silenced/un-silenced with the setting (see music.c) */
    music_tick();
    if (!sound_on || dt <= 0.0) return;
    sound_frac += dt * (double)OPL_SAMPLE_RATE;
    int n = (int)sound_frac;
    sound_frac -= n;
    while (n > 0) {
        int chunk = n > MAX_RENDER ? MAX_RENDER : n;
        opl_synth_render(buf, chunk);
        music_mix(buf, chunk);          /* the remastered track, if it is on */
        if (wav) {
            fwrite(buf, sizeof(int16_t) * 2, (size_t)chunk, wav);
            wav_frames += chunk;
        }
#ifdef _WIN32
        if (ring) {
            ring_put(buf, chunk);
            if (!wave_primed && (int)(ring_head - ring_tail) >= WAVE_PRIME) wave_primed = 1;
            if (wave_primed) {
                wave_reap();
                for (int i = 0; i < WAVE_BUFFERS; i++)
                    if (wave_free[i]) wave_fill(i);
            }
        }
#endif
        n -= chunk;
    }
}

void sound_shutdown(void)
{
    music_shutdown();
    if (wav) {
        fseek(wav, 0, SEEK_SET);
        wav_header(wav, OPL_SAMPLE_RATE, wav_frames);
        fclose(wav);
        wav = NULL;
    }
#ifdef _WIN32
    if (wave) {
        waveOutReset(wave);                 /* returns every queued buffer as done */
        for (int i = 0; i < WAVE_BUFFERS; i++)
            if (wave_hdr[i].dwFlags & WHDR_PREPARED)
                waveOutUnprepareHeader(wave, &wave_hdr[i], sizeof wave_hdr[i]);
        waveOutClose(wave);
        wave = NULL;
    }
    for (int i = 0; i < WAVE_BUFFERS; i++) { free(wave_buf[i]); wave_buf[i] = NULL; }
    free(ring);
    ring = NULL;
#endif
}

long sound_frames(void) { return wav_frames; }

void sound_playback_stats(int *open, unsigned long *writes, unsigned long *errors,
                          unsigned long *starved, double *seconds)
{
    if (open) *open = 0;
    if (writes) *writes = 0;
    if (errors) *errors = 0;
    if (starved) *starved = 0;
    if (seconds) *seconds = 0.0;
#ifdef _WIN32
    if (open) *open = wave ? 1 : 0;
    if (writes) *writes = wave_writes;
    if (errors) *errors = wave_errors;
    if (starved) *starved = wave_starved;
    if (seconds) *seconds = (double)wave_frames_out / (double)OPL_SAMPLE_RATE;
#endif
}
