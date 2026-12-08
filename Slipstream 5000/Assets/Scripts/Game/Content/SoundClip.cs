// A decoded .SMP as a Unity AudioClip and as the WAV the bake writes (docs/formats/smp.md,
// docs/asset-pipeline.md).
//
// The entry is raw 8-bit unsigned mono PCM at 11 025 Hz - the rate the game's own mixer and card
// run at - so the clip is one channel, no streaming, and the samples are (byte - 0x80) / 0x80.
// SoundClip.Build is the single conversion the Editor's clip and the player's clip both use, so
// the two cannot drift, exactly as ShpMeshBuilder keeps the meshes together.
//
// The bake writes a WAV rather than an AudioClip .asset: a clip made by AudioClip.Create is
// runtime-only and Unity serialises no sample data for it (the file lands at ~600 bytes).  A WAV
// imported with PCM/DecompressOnLoad is a real AudioClip asset whose samples are the decode, which
// is what the bake/strip test reads back and compares.
using System;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    public static class SoundClip
    {
        public static AudioClip Build(SoundSample sample, string clipName = null)
        {
            if (sample == null || sample.Length == 0) return null;

            var data = sample.ToFloatSamples();
            var clip = AudioClip.Create(string.IsNullOrEmpty(clipName) ? "sample" : clipName,
                                        data.Length, 1, SoundSample.GameSampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>The entry as a RIFF/WAVE file: PCM, 8-bit, mono, at the game's rate - no conversion.</summary>
        public static byte[] ToWave(SoundSample sample)
        {
            if (sample == null) return null;

            int pcm = sample.Length;
            var wav = new byte[44 + pcm];
            WriteAscii(wav, 0, "RIFF");
            WriteUInt32(wav, 4, (uint)(36 + pcm));
            WriteAscii(wav, 8, "WAVE");
            WriteAscii(wav, 12, "fmt ");
            WriteUInt32(wav, 16, 16);                                // fmt chunk size
            WriteUInt16(wav, 20, 1);                                 // PCM
            WriteUInt16(wav, 22, 1);                                 // mono
            WriteUInt32(wav, 24, SoundSample.GameSampleRate);
            WriteUInt32(wav, 28, SoundSample.GameSampleRate);        // byte rate: 1 byte per sample
            WriteUInt16(wav, 32, 1);                                 // block align
            WriteUInt16(wav, 34, 8);                                 // bits per sample
            WriteAscii(wav, 36, "data");
            WriteUInt32(wav, 40, (uint)pcm);
            Array.Copy(sample.Pcm, 0, wav, 44, pcm);
            return wav;
        }

        static void WriteAscii(byte[] target, int at, string text)
        {
            for (int i = 0; i < text.Length; i++) target[at + i] = (byte)text[i];
        }

        static void WriteUInt16(byte[] target, int at, int value)
        {
            target[at] = (byte)value;
            target[at + 1] = (byte)(value >> 8);
        }

        static void WriteUInt32(byte[] target, int at, uint value)
        {
            target[at] = (byte)value;
            target[at + 1] = (byte)(value >> 8);
            target[at + 2] = (byte)(value >> 16);
            target[at + 3] = (byte)(value >> 24);
        }
    }
}
