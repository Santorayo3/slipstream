// .SMP - the sound samples (980 entries, 2439..379315 bytes).  See docs/formats/smp.md.
//
// A .SMP is **raw 8-bit unsigned mono PCM**: there is no header, no length word and no loop
// point, and the entry's size is the sample's size.  Silence is 0x80 (the middle of the unsigned
// range) - the 1024-byte block the sound driver keeps on the card when nothing plays is all
// 0x80, and every sample is centred on it.
//
// The rate is not in the file: the game's own mixer produces 1024-byte blocks at 11025 Hz and
// hands them to the driver verbatim (the DSP is told 0x41 = 0x2B11 = 11025 and the play service
// takes no rate of its own), so a decoded sample plays at <see cref="GameSampleRate"/>.
//
// Proved against the running program (docs/formats/smp.md, "What is proved"): the game's own
// in-RAM copies of BLASTER.SMP and MINEDROP.SMP are byte-identical to the archive entries at
// exactly the entry length, and the driver hands the card the buffer it is given - address from
// the pointer, count from the length.
//
// Engine-free like the other readers: the Unity side turns <see cref="Pcm"/> into an AudioClip
// (SoundHydrator, docs/asset-pipeline.md), this class only decodes.
using System;

namespace Slipstream.Content
{
    public sealed class SoundSample
    {
        /// <summary>
        /// The rate the game's mixer and card run at, measured from the guest: the SOS driver sends
        /// the SB16 `0x41` command with 0x2B11 (11025) and the play service has no rate parameter,
        /// so every entry plays at this rate.  It is a property of the program, not of the entry.
        /// </summary>
        public const int GameSampleRate = 11025;

        /// <summary>The value of an unsigned 8-bit PCM sample that means silence.</summary>
        public const byte Silence = 0x80;

        /// <summary>Shorter than this is not a sample (the shortest shipped entry is 2439 bytes).</summary>
        public const int MinimumBytes = 16;

        SoundSample(byte[] pcm)
        {
            Pcm = pcm;
        }

        /// <summary>The entry's bytes, verbatim: one unsigned sample per byte.</summary>
        public byte[] Pcm { get; }

        public int Length => Pcm.Length;

        public float Duration => Pcm.Length / (float)GameSampleRate;

        /// <summary>The sample as Unity's float range (-1..1), the conversion an AudioClip needs.</summary>
        public float[] ToFloatSamples()
        {
            var floats = new float[Pcm.Length];
            for (int i = 0; i < Pcm.Length; i++)
                floats[i] = (Pcm[i] - Silence) / (float)Silence;
            return floats;
        }

        public static ContentResult<SoundSample> Parse(byte[] bytes, string label = "sample")
        {
            if (bytes == null)
                return ContentResult<SoundSample>.Fail(ContentError.TooShort, "no bytes", label);
            if (bytes.Length < MinimumBytes)
                return ContentResult<SoundSample>.Fail(ContentError.TooShort,
                    "a .SMP is raw PCM with no header; " + bytes.Length + " bytes is too short to be one",
                    label);

            var pcm = new byte[bytes.Length];
            Array.Copy(bytes, pcm, bytes.Length);
            return ContentResult<SoundSample>.Success(new SoundSample(pcm));
        }
    }
}
