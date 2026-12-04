/*
 * opl.c - OPL2 (YM3812) register model and a two-operator FM synthesiser.
 *
 * The game drives a standard nine-channel AdLib player (FUN_0000_0205 and its
 * helpers): F-number/block in 0xa0/0xb0, modulator and carrier parameters in
 * 0x20/0x40/0x60/0x80/0xe0, feedback and connection in 0xc0, and the tremolo and
 * vibrato depth bits in 0xbd.  The register image itself lives in machine.c
 * (opl[256]) because the guest reads it back through the ports; this file latches
 * the writes into operator state and renders the sound.
 *
 * Pitch and envelope times are physical (Hz and seconds), so the output rate does
 * not affect the tuning.  The chip's own rate is 49716 Hz; the runtime asks for
 * OPL_SAMPLE_RATE and gets the same music.
 */
#include "cpu16.h"
#include "settings.h"
#include "music.h"
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#ifndef M_PI
#define M_PI 3.14159265358979323846
#endif

#define CH   9
#define OPS  18

/* operator index -> low part of its register number in every register group.
 * The OPL2 numbers an operator by channel: channels 0-2 own slots 0x00-0x02
 * (modulator) and 0x03-0x05 (carrier), channels 3-5 own 0x08-0x0a / 0x0b-0x0d,
 * channels 6-8 own 0x10-0x12 / 0x13-0x15.  `mod = c + (c/3)*3` indexes the
 * modulators, `mod + 3` their carriers. */
static const uint8_t slot_offset[OPS] = {
    0x00, 0x01, 0x02, 0x03, 0x04, 0x05,
    0x08, 0x09, 0x0a, 0x0b, 0x0c, 0x0d,
    0x10, 0x11, 0x12, 0x13, 0x14, 0x15
};

static const double mult_table[16] = {
    0.5, 1.0, 2.0, 3.0, 4.0, 5.0, 6.0, 7.0, 8.0, 9.0, 10.0, 10.0, 12.0, 12.0, 15.0, 15.0
};

/* key scale level: dB per octave above the bottom of the keyboard */
static const double ksl_per_oct[4] = { 0.0, 3.0, 1.5, 6.0 };

enum { ENV_OFF, ENV_ATTACK, ENV_DECAY, ENV_SUSTAIN, ENV_RELEASE };

typedef struct {
    /* register image */
    uint8_t am, vib, egt, ksr, mult;
    uint8_t ksl, tl;
    uint8_t ar, dr, sl, rr;
    uint8_t wave;
    /* running state */
    double  phase;
    double  att;                        /* attenuation in dB, 0 = full volume */
    double  gain;                       /* linear gain for the current block */
    double  prev[2];                    /* last two outputs, for feedback */
    int     stage;
} op_t;

typedef struct {
    uint16_t fnum;
    uint8_t  block, key;
    uint8_t  fb, cnt;
} ch_t;

/* ------------------------------------------------- extra effect voices --- */
/* The AdLib driver has a single effect slot: every new effect is installed on track 0
 * (OPL channel 0) and overwrites the one before it, so in the original two effects can
 * never be heard at once.  With [Sound] SFXFix (the default, docs/enhancements.md #11)
 * the synthesiser keeps the interrupted note alive on one of these virtual voices:
 * it copies the note's own register image (saved at its key-on), its oscillator phases
 * and its envelope level, puts it into release, and renders it as a tenth, eleventh,
 * ... channel.  Only the effect slot is treated this way - the music keeps the nine
 * channels the chip has, so its sound stays exactly the original. */
#define VOICES 12

typedef struct {
    op_t     m, car;
    uint16_t fnum;
    uint8_t  block, fb, cnt;
    int      active;
    double   die_at;                    /* replica voices: force release at this time */
} voice_t;

/* the register image of the last note keyed on each channel, plus the pitch it was
 * keyed at; a collision replays that note rather than the parameters that arrived
 * with the new one (the driver writes the new patch before it keys it) */
typedef struct {
    op_t     m, car;
    uint16_t fnum;
    uint8_t  block, fb, cnt;
    int      valid;
} note_t;

/* One entry per effect id: the register image of the note that id sounds like, and the
 * voice that keeps it going while the game keeps asking for it. */
#define FX_IDS 32
typedef struct {
    note_t  img;                        /* what the effect sounds like (captured) */
    int     have;
    int     rapid;                      /* asked for again and again */
    int     count;                      /* requests inside the current window */
    double  last_req;                   /* when it was last asked for */
    double  last_copy;                  /* when a copy was last started for it */
} fx_t;

static op_t    ops[OPS];
static ch_t    chs[CH];
static voice_t voices[VOICES];
static note_t  last_note[CH];
static fx_t    fx[FX_IDS];
static int     fx_current = -1;         /* id installed on the effect slot last */
static int     fx_pending = -1;         /* its note image is not captured yet */
static double  sine_tab[1025];
static double  synth_time;
static int     synth_ready;

/* TUBULAR_SFX_LOG: one line per kept note and per effect copy (diagnostics).
 * "1" writes to stderr, any other value names the file the lines are written to. */
static FILE *sfx_log;
static int   sfx_log_ready;
static FILE *sfx_out(void)
{
    if (!sfx_log_ready) {
        sfx_log_ready = 1;
        const char *e = getenv("TUBULAR_SFX_LOG");
        if (e && *e && *e != '0')
            sfx_log = !strcmp(e, "1") ? stderr : fopen(e, "w");
    }
    return sfx_log;
}
#define SFX_LOG(...) do { FILE *f_ = sfx_out(); \
    if (f_) { fprintf(f_, __VA_ARGS__); fflush(f_); } } while (0)

/* ------------------------------------------------------------- waveforms --- */
static double waveform(int wave, double phase)
{
    phase -= floor(phase);
    switch (wave & 3) {
    case 0:                              /* full sine */
        return sine_tab[(int)(phase * 1024.0) & 1023];
    case 1:                              /* the negative half is clipped */
        if (phase >= 0.5) return 0.0;
        return sine_tab[(int)(phase * 1024.0) & 1023];
    case 2:                              /* both halves rectified */
        return fabs(sine_tab[(int)(phase * 1024.0) & 1023]);
    default:                             /* positive quarters only, twice per cycle */
        phase = fmod(phase, 0.5) * 2.0;
        if (phase >= 0.5) return 0.0;
        return sine_tab[(int)(phase * 1024.0) & 1023];
    }
}

/* seconds of the whole 96 dB envelope range at a rate of 0..75
 * (four times the register nibble plus the key-scale offset) */
static double rate_time(int rate)
{
    if (rate <= 0) return 1e9;
    return 46.4 / pow(2.0, (double)rate / 4.0);
}

static double ksl_db(int ksl, int block, int fnum)
{
    if (!ksl) return 0.0;
    double oct = (double)block + log2((double)fnum / 1024.0 + 1.0 / 1024.0);
    if (oct < 0.0) oct = 0.0;
    return ksl_per_oct[ksl] * oct;
}

static void synth_init(void)
{
    if (synth_ready) return;
    for (int i = 0; i <= 1024; i++) sine_tab[i] = sin(2.0 * M_PI * (double)i / 1024.0);
    for (int i = 0; i < OPS; i++) ops[i].att = 96.0;
    synth_ready = 1;
}

/* --------------------------------------------------------------- writing --- */
static int slot_of(int low)
{
    for (int i = 0; i < OPS; i++) if (slot_offset[i] == low) return i;
    return -1;
}

/* The register image of the note that is sounding on `c`, saved at its key-on (the
 * driver writes the next note's patch to the same registers before it keys it). */
static void note_save(int c, int mod)
{
    last_note[c].m     = ops[mod];
    last_note[c].car   = ops[mod + 3];
    last_note[c].fnum  = chs[c].fnum;
    last_note[c].block = chs[c].block;
    last_note[c].fb    = chs[c].fb;
    last_note[c].cnt   = chs[c].cnt;
    last_note[c].valid = 1;
}

/* Keep the note that is about to be replaced by the new key-on: same patch and pitch it
 * was started with, own oscillator phases and envelope level, released so it fades out. */
static void voice_spawn(int c)
{
    int mod = c + (c / 3) * 3;
    op_t *lm = &ops[mod], *lc = &ops[mod + 3];
    if (c != 0) return;                          /* the effect slot is the only one */
    if (!settings_sfxfix() || !snd_effect_live() || !last_note[c].valid) return;
    if (lm->stage == ENV_OFF && lc->stage == ENV_OFF) return;

    int v = -1;
    double worst = -1.0;
    for (int i = 0; i < VOICES; i++) {
        if (!voices[i].active) { v = i; break; }
        double quiet = voices[i].m.att + voices[i].car.att;
        if (!voices[i].m.egt && !voices[i].car.egt) quiet -= 48.0;   /* prefer decaying */
        if (quiet > worst) { worst = quiet; v = i; }
    }
    if (v < 0) return;

    voice_t *vo = &voices[v];
    vo->m   = last_note[c].m;
    vo->car = last_note[c].car;
    vo->fnum  = last_note[c].fnum;
    vo->block = last_note[c].block;
    vo->fb    = last_note[c].fb;
    vo->cnt   = last_note[c].cnt;
    vo->m.phase = lm->phase;   vo->m.att   = lm->att;
    vo->car.phase = lc->phase; vo->car.att = lc->att;
    vo->m.prev[0] = lm->prev[0]; vo->m.prev[1] = lm->prev[1];
    vo->car.prev[0] = lc->prev[0]; vo->car.prev[1] = lc->prev[1];
    vo->m.stage   = (lm->stage == ENV_OFF) ? ENV_OFF : ENV_RELEASE;
    vo->car.stage = (lc->stage == ENV_OFF) ? ENV_OFF : ENV_RELEASE;
    if (!vo->m.rr) vo->m.rr = 7;                 /* a release must end: no stuck voice */
    if (!vo->car.rr) vo->car.rr = 7;
    vo->active = 1;
    vo->die_at = 0.0;
    SFX_LOG("sfx: keep ch=%d on voice %d att=%.1f/%.1f rr=%d/%d (frame %d)\n",
            c, v, vo->m.att, vo->car.att, vo->m.rr, vo->car.rr, machine_frames());
}

/* ------------------------------------------------- effect voices --- */
/* The game re-triggers some effects while they are "on" - the player's weapon, the
 * arena's laser - and the driver can only play one effect at a time: a pickup or an
 * explosion takes the single effect slot and the weapon sound stops until it gets the
 * slot back.  Such an effect (one that is asked for again and again in quick
 * succession) is replicated here: while the game keeps asking and the slot is held by
 * something else, a copy of the effect's note is started on a free voice at the rate
 * the driver itself plays it, so it is heard *alongside* the other effect.  The note
 * image is captured from the first note the driver plays for that effect, and copies
 * are only made while the slot is somebody else's, so nothing is ever doubled. */
static void fx_copy_start(int id, double now)
{
    fx_t *f = &fx[id];
    int v = -1;
    for (int i = 0; i < VOICES; i++) if (!voices[i].active) { v = i; break; }
    if (v < 0) {                            /* steal the quietest voice */
        double worst = -1.0;
        for (int i = 0; i < VOICES; i++) {
            double quiet = voices[i].m.att + voices[i].car.att;
            if (quiet > worst) { worst = quiet; v = i; }
        }
    }
    if (v < 0) return;
    voice_t *vo = &voices[v];
    vo->m = f->img.m;
    vo->car = f->img.car;
    vo->fnum = f->img.fnum;
    vo->block = f->img.block;
    vo->fb = f->img.fb;
    vo->cnt = f->img.cnt;
    vo->m.phase = vo->car.phase = 0.0;
    vo->m.prev[0] = vo->m.prev[1] = vo->car.prev[0] = vo->car.prev[1] = 0.0;
    vo->m.stage = vo->car.stage = ENV_ATTACK;
    vo->m.att = vo->car.att = 96.0;
    if (!vo->m.rr) vo->m.rr = 7;
    if (!vo->car.rr) vo->car.rr = 7;
    /* The deadline belongs to the synthesiser's own audio clock: synth_time is what the
     * render loop compares against, and unlike g_vtime it keeps running across the
     * frontend's reboot out of PART1 (the logo screen), which resets the guest clock. */
    vo->die_at = synth_time + 0.25;         /* a copy lives at most a quarter second */
    vo->active = 1;
    f->last_copy = now;
    SFX_LOG("sfx: copy id=%d onto voice %d (slot=%d, frame %d, die=%.3f synth=%.3f gv=%.3f)\n",
            id, v, fx_current, machine_frames(), vo->die_at, synth_time, g_vtime);
}

void opl_effect_request(uint16_t id, double t)
{
    if (!settings_sfxfix() || id >= FX_IDS) return;
    if (snd_effect_muted(id)) return;               /* muted for this level (#10) */
    fx_t *f = &fx[id];
    if (f->count && t - f->last_req > 0.35) f->count = 0;
    if (f->count < 1000) f->count++;
    double since = t - f->last_req;
    f->last_req = t;
    f->rapid = f->count >= 4;
    if (!f->rapid || !f->have || !snd_effect_live()) return;
    if (fx_current == (int)id) return;              /* the driver plays it itself */
    if (t - f->last_copy < 0.06) return;            /* one copy per driver tick */
    (void)since;
    fx_copy_start((int)id, t);
}

/* how often the effect was asked for inside the current 0.35 s window (0 for ids the
 * port does not track): the port plays an effect itself only when the game asks for it
 * over and over, like the weapon does. */
int opl_effect_requests(uint16_t id)
{
    return id < FX_IDS ? fx[id].count : 0;
}

void opl_effect_installed(uint16_t id)
{
    fx_current = (id < FX_IDS) ? (int)id : -1;
    fx_pending = fx_current;
}

void opl_effect_reset(void)
{
    for (int i = 0; i < VOICES; i++) { voices[i].active = 0; voices[i].die_at = 0.0; }
    for (int i = 0; i < FX_IDS; i++) {
        fx[i].have = 0; fx[i].rapid = 0; fx[i].count = 0; fx[i].last_copy = 0.0;
    }
    for (int c = 0; c < CH; c++) last_note[c].valid = 0;
    fx_current = fx_pending = -1;
}

void opl_synth_write(uint8_t reg, uint8_t value)
{
    synth_init();
    int group = reg & 0xe0;
    int low = reg & 0x1f;
    int slot = slot_of(low);

    if (reg == 0xbd) return;              /* depth bits are read while rendering */
    if (reg == 0x01 || reg == 0x08) {     /* the driver's chip reset: drop every voice */
        for (int i = 0; i < VOICES; i++) voices[i].active = 0;
        for (int c = 0; c < CH; c++) last_note[c].valid = 0;
    }
    switch (group) {
    case 0x20:
        if (slot < 0) return;
        ops[slot].am = (value >> 7) & 1;
        ops[slot].vib = (value >> 6) & 1;
        ops[slot].egt = (value >> 5) & 1;
        ops[slot].ksr = (value >> 4) & 1;
        ops[slot].mult = value & 15;
        break;
    case 0x40:
        if (slot < 0) return;
        ops[slot].ksl = (value >> 6) & 3;
        ops[slot].tl = value & 0x3f;
        break;
    case 0x60:
        if (slot < 0) return;
        ops[slot].ar = (value >> 4) & 15;
        ops[slot].dr = value & 15;
        break;
    case 0x80:
        if (slot < 0) return;
        ops[slot].sl = (value >> 4) & 15;
        ops[slot].rr = value & 15;
        if (!ops[slot].rr && ops[slot].stage == ENV_RELEASE) ops[slot].stage = ENV_OFF;
        break;
    case 0xa0:
        if (low < CH) chs[low].fnum = (uint16_t)((chs[low].fnum & 0x300) | value);
        break;
    case 0xc0:
        if (low < CH) {
            chs[low].fb = (value >> 1) & 7;
            chs[low].cnt = value & 1;
        }
        break;
    case 0xe0:
        if (slot < 0) return;
        ops[slot].wave = value & 3;
        break;
    }
    /* 0xb0 also carries the block, the top F-number bits and the key-on bit */
    if (reg >= 0xb0 && reg < 0xb9) {
        int c = reg - 0xb0;
        ch_t *ch = &chs[c];
        int keyon = (value >> 5) & 1;
        int mod = c + (c / 3) * 3;
        ch->fnum = (uint16_t)((ch->fnum & 0xff) | ((value & 3) << 8));
        ch->block = (value >> 2) & 7;
        /* With [Sound] Music=Remaster the .OGG track replaces the music (music.c).
         * The driver's only effect slot is track 0, which is OPL channel 0, so a
         * key-on there while an effect owns the slot is still the guest's sound
         * effect and stays; every other key-on is a music note and is dropped.  What
         * the music had running on that channel is released, so no note is left
         * hanging behind the track. */
        if (keyon && !ch->key) {
            int muted = music_silences_opl();
            int blocked = muted && !(c == 0 && snd_effect_live());
            if (muted) {
                static int gate_log = -1;
                if (gate_log < 0) {
                    const char *e = getenv("TUBULAR_MUSIC_LOG");
                    gate_log = e && *e && *e != '0';
                }
                if (gate_log)
                    printf("opl: key-on ch=%d effect_live=%d %s (frame %d)\n",
                           c, snd_effect_live(), blocked ? "dropped" : "kept",
                           machine_frames());
            }
            if (blocked) {
                for (int k = 0; k < 2; k++) {
                    op_t *o = &ops[mod + k * 3];
                    if (o->stage != ENV_OFF) o->stage = ENV_RELEASE;
                }
            } else {
                voice_spawn(c);               /* keep the note this one replaces */
                for (int k = 0; k < 2; k++) {
                    op_t *o = &ops[mod + k * 3];
                    o->phase = 0.0;
                    o->prev[0] = o->prev[1] = 0.0;
                    o->stage = ENV_ATTACK;
                }
                note_save(c, mod);
                if (c == 0 && fx_pending >= 0) {  /* what that effect sounds like */
                    fx[fx_pending].img = last_note[c];
                    fx[fx_pending].have = 1;
                    fx_pending = -1;
                }
            }
        } else if (!keyon && ch->key) {
            for (int k = 0; k < 2; k++) {
                op_t *o = &ops[mod + k * 3];
                if (o->stage != ENV_OFF) o->stage = ENV_RELEASE;
            }
        }
        ch->key = (uint8_t)keyon;
    }
}

/* ------------------------------------------------------------- rendering --- */
static int rate_offset(const op_t *o, int block, int fnum)
{
    return o->ksr ? ((block << 1) | ((fnum >> 9) & 1)) : (block >> 1);
}

static void env_step(op_t *o, int block, int fnum, double dt)
{
    int rof = rate_offset(o, block, fnum);
    switch (o->stage) {
    case ENV_ATTACK: {
        int rate = o->ar * 4 + rof;
        o->att -= 96.0 * dt / rate_time(rate);
        if (o->att <= 0.0 || o->ar == 15) { o->att = 0.0; o->stage = ENV_DECAY; }
        break;
    }
    case ENV_DECAY: {
        int rate = o->dr * 4 + rof;
        if (!rate) break;
        o->att += 96.0 * dt / rate_time(rate);
        if (o->att >= o->sl * 3.0) {
            o->att = o->sl * 3.0;
            o->stage = o->egt ? ENV_SUSTAIN : ENV_RELEASE;
        }
        break;
    }
    case ENV_RELEASE: {
        int rate = o->rr * 4 + rof;
        if (!rate) break;
        o->att += 96.0 * dt / rate_time(rate);
        if (o->att >= 96.0) { o->att = 96.0; o->stage = ENV_OFF; }
        break;
    }
    default:
        break;
    }
}

static double op_gain(const op_t *o, int block, int fnum, double trem_db)
{
    double db = o->att + (double)o->tl * 0.75 + ksl_db(o->ksl, block, fnum) + trem_db;
    if (db > 96.0) db = 96.0;
    return pow(10.0, -db / 20.0);
}

void opl_synth_render(int16_t *dst, int frames)
{
    static const double kBase = 49716.0;
    synth_init();
    int done = 0;
    /* [Sound] SFXVolume and MusicVolume.  The driver's effect slot is channel 0 while
     * snd_effect_live() is set and the extra voices (SFXFix) hold interrupted effects;
     * those are the sound effects, every other channel is the music. */
    int fx_live = snd_effect_live();
    double music_gain = settings_volume_gain(settings_music_volume());
    double sfx_gain = settings_volume_gain(settings_sfx_volume());
    double depth_am = (opl[0xbd] & 0x80) ? 4.8 : 1.0;
    double depth_vib = (opl[0xbd] & 0x40) ? 0.0116 : 0.0058;   /* about 14 / 7 cents */

    while (done < frames) {
        int n = frames - done;
        if (n > 32) n = 32;
        double dt = (double)n / OPL_SAMPLE_RATE;

        /* LFOs: tremolo is a 3.7 Hz triangle (as 0..depth dB of attenuation),
         * vibrato a 6.1 Hz sine on the F-number */
        double tremp = 0.5 + 0.5 * sin(2.0 * M_PI * 3.7 * synth_time);
        double trem_db = depth_am * tremp;
        double vib = sin(2.0 * M_PI * 6.1 * synth_time) * depth_vib;
        synth_time += dt;

        double inc_m[CH], inc_c[CH], gain_m[CH], gain_c[CH], fbg[CH];
        int    active[CH];
        double v_inc_m[VOICES], v_inc_c[VOICES], v_gain_m[VOICES], v_gain_c[VOICES], v_fbg[VOICES];
        int    v_active[VOICES];
        for (int c = 0; c < CH; c++) {
            int mod = c + (c / 3) * 3;
            op_t *m = &ops[mod], *car = &ops[mod + 3];
            active[c] = (m->stage != ENV_OFF) || (car->stage != ENV_OFF);
            if (!active[c]) continue;
            env_step(m, chs[c].block, chs[c].fnum, dt);
            env_step(car, chs[c].block, chs[c].fnum, dt);
            double fnum = (double)chs[c].fnum * (1.0 + (m->vib ? vib : 0.0));
            double base = fnum * kBase / (double)(1u << (20 - chs[c].block));
            double fnum_c = (double)chs[c].fnum * (1.0 + (car->vib ? vib : 0.0));
            double base_c = fnum_c * kBase / (double)(1u << (20 - chs[c].block));
            inc_m[c] = base * mult_table[m->mult] / OPL_SAMPLE_RATE;
            inc_c[c] = base_c * mult_table[car->mult] / OPL_SAMPLE_RATE;
            gain_m[c] = op_gain(m, chs[c].block, chs[c].fnum, m->am ? trem_db : 0.0);
            gain_c[c] = op_gain(car, chs[c].block, chs[c].fnum, car->am ? trem_db : 0.0);
            fbg[c] = chs[c].fb ? ldexp(1.0, chs[c].fb) / 128.0 : 0.0;
        }
        for (int v = 0; v < VOICES; v++) {
            voice_t *vo = &voices[v];
            op_t *m = &vo->m, *car = &vo->car;
            if (vo->active) {
                if (vo->die_at > 0.0 && synth_time > vo->die_at) {
                    SFX_LOG("sfx: voice %d deadline die=%.3f synth=%.3f gv=%.3f (frame %d)\n",
                            v, vo->die_at, synth_time, g_vtime, machine_frames());
                    if (m->stage != ENV_OFF && m->stage != ENV_RELEASE) m->stage = ENV_RELEASE;
                    if (car->stage != ENV_OFF && car->stage != ENV_RELEASE) car->stage = ENV_RELEASE;
                    vo->die_at = 0.0;
                }
                env_step(m, vo->block, vo->fnum, dt);
                env_step(car, vo->block, vo->fnum, dt);
                if (m->stage == ENV_OFF && car->stage == ENV_OFF) vo->active = 0;
            }
            v_active[v] = vo->active;
            if (!v_active[v]) continue;
            double fnum = (double)vo->fnum * (1.0 + (m->vib ? vib : 0.0));
            double base = fnum * kBase / (double)(1u << (20 - vo->block));
            double fnum_c = (double)vo->fnum * (1.0 + (car->vib ? vib : 0.0));
            double base_c = fnum_c * kBase / (double)(1u << (20 - vo->block));
            v_inc_m[v] = base * mult_table[m->mult] / OPL_SAMPLE_RATE;
            v_inc_c[v] = base_c * mult_table[car->mult] / OPL_SAMPLE_RATE;
            v_gain_m[v] = op_gain(m, vo->block, vo->fnum, m->am ? trem_db : 0.0);
            v_gain_c[v] = op_gain(car, vo->block, vo->fnum, car->am ? trem_db : 0.0);
            v_fbg[v] = vo->fb ? ldexp(1.0, vo->fb) / 128.0 : 0.0;
        }

        int16_t *out = dst + done * 2;
        for (int i = 0; i < n; i++) {
            double mix = 0.0, sfx = 0.0;
            for (int c = 0; c < CH; c++) {
                if (!active[c]) continue;
                int mod = c + (c / 3) * 3;
                op_t *m = &ops[mod], *car = &ops[mod + 3];
                double fb = fbg[c] * (m->prev[0] + m->prev[1]) * 0.5;
                double om = waveform(m->wave, m->phase + fb) * gain_m[c];
                double oc = waveform(car->wave,
                                     car->phase + (chs[c].cnt ? 0.0 : om * 4.0)) * gain_c[c];
                double s = chs[c].cnt ? (om + oc) * 0.5 : oc;
                if (c == 0 && fx_live) sfx += s;
                else mix += s;
                m->prev[1] = m->prev[0];
                m->prev[0] = om;
                m->phase += inc_m[c];
                car->phase += inc_c[c];
            }
            for (int v = 0; v < VOICES; v++) {
                if (!v_active[v]) continue;
                voice_t *vo = &voices[v];
                op_t *m = &vo->m, *car = &vo->car;
                double fb = v_fbg[v] * (m->prev[0] + m->prev[1]) * 0.5;
                double om = waveform(m->wave, m->phase + fb) * v_gain_m[v];
                double oc = waveform(car->wave,
                                     car->phase + (vo->cnt ? 0.0 : om * 4.0)) * v_gain_c[v];
                sfx += vo->cnt ? (om + oc) * 0.5 : oc;
                m->prev[1] = m->prev[0];
                m->prev[0] = om;
                m->phase += v_inc_m[v];
                car->phase += v_inc_c[v];
            }
            mix = (mix * music_gain + sfx * sfx_gain) * 0.32;
            if (mix > 1.0) mix = 1.0;
            if (mix < -1.0) mix = -1.0;
            out[i * 2 + 0] = (int16_t)(mix * 32767.0);
            out[i * 2 + 1] = (int16_t)(mix * 32767.0);
        }
        done += n;
    }
}
