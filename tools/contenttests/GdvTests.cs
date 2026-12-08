using System;
using System.Collections.Generic;
using System.IO;
using Slipstream.Content;
using Xunit;

namespace ContentTests
{
    /// <summary>
    /// The `.GDV` container and its frame codec (docs/formats/gdv.md).  The structural proof is the file
    /// itself: INTRO.GDV's 385 frames tile it exactly to the last byte, and every frame's payload accounts
    /// for the whole 320x180 picture - which only holds if all four operations of the codec are read the
    /// way the player reads them.  The state proof (a decoded frame against the player's own frame buffer)
    /// is still open and is described in the document; nothing here claims it.
    /// </summary>
    public class GdvTests
    {
        static byte[] Cutscene(string fileName)
        {
            string path = Path.Combine(TestContent.SourceDirectory(), fileName);
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }

        static GdvFile Open(string fileName)
        {
            var bytes = Cutscene(fileName);
            var parsed = GdvFile.Parse(bytes, fileName);
            Assert.True(parsed.Ok, parsed.Problem?.ToString());
            return parsed.Value;
        }

        [Theory]
        [InlineData("INTRO.GDV")]
        public void TheHeaderCarriesTheMeasuredFields(string fileName)
        {
            var bytes = Cutscene(fileName);
            if (TestContent.Skipped(bytes == null ? null : fileName)) return;

            var gdv = Open(fileName);
            int expectedTotal = 0;
            foreach (var frame in gdv.Frames) expectedTotal += frame.PayloadBytes;

            Assert.Equal(0, gdv.HeaderOffset);
            Assert.Equal(3, gdv.ModeIndex);
            Assert.Equal(320, gdv.Width);
            Assert.Equal(180, gdv.Height);
            Assert.Equal(385, gdv.FrameCount);
            Assert.Equal(341, gdv.PictureFrames);
            Assert.Equal(44, gdv.FrameCount - gdv.PictureFrames);
            Assert.Equal(12, gdv.Fps);
            Assert.Equal(22050, gdv.AudioBytesPerSecond);
            Assert.Equal(1837, gdv.AudioBytesPerFrame);
            Assert.Equal(1, gdv.Version);
            Assert.Equal(20608, gdv.VideoBytesPerFrame);
            Assert.Equal(0x04, gdv.VideoType);
            Assert.Equal(0x05, gdv.AudioType);
            Assert.Equal(3920923, expectedTotal);
            Assert.Equal(0, gdv.RecordAppendix);
            Assert.Equal(0, gdv.AudioGapDeviation);
            Assert.Equal(57600, gdv.ModeFrameSize);
            Assert.Equal(22044, gdv.AudioSampleRate);
        }

        /// <summary>
        /// The last 44 records of INTRO.GDV carry no picture: they are type 3, an 8-byte payload of zeros,
        /// and the player's record handler does nothing with them - the frame that is already on screen stays
        /// for another 1/12 s.  The header counts them as frames, which is why "385 frames" is 341 pictures.
        /// </summary>
        [Fact]
        public void TheLastFortyFourFramesAreRepeats()
        {
            var bytes = Cutscene("INTRO.GDV");
            if (TestContent.Skipped(bytes != null ? "INTRO.GDV" : null)) return;

            var gdv = Open("INTRO.GDV");
            for (int i = 0; i < gdv.Frames.Length; i++)
            {
                var frame = gdv.Frames[i];
                if (i < 341)
                {
                    Assert.False(frame.IsRepeat, "frame " + i + " should carry a picture");
                    Assert.True(frame.PayloadBytes > 0);
                    continue;
                }
                Assert.True(frame.IsRepeat, "frame " + i + " should be a repeat");
                Assert.Equal(GdvFile.RecordHeaderBytes, frame.PayloadBytes);
                for (int k = 0; k < 8; k++) Assert.Equal(0, bytes[frame.PayloadOffset + k]);
                int declaredLength = bytes[frame.PayloadOffset - 6] | (bytes[frame.PayloadOffset - 5] << 8);
                Assert.Equal(8, declaredLength);
                int declaredType = bytes[frame.PayloadOffset - 4] | (bytes[frame.PayloadOffset - 3] << 8);
                Assert.Equal(GdvFile.RepeatRecordType, declaredType);
            }
        }

        /// <summary>
        /// INTRO.GDV's frames tile the file: the last payload ends on its last byte.  This is the proof the
        /// container gets while the player cannot be run to a frame - a wrong audio size, record header or
        /// payload length would leave bytes over.
        /// </summary>
        [Fact]
        public void IntroTilesExactlyToTheEndOfTheFile()
        {
            var bytes = Cutscene("INTRO.GDV");
            if (TestContent.Skipped(bytes != null ? "INTRO.GDV" : null)) return;

            var gdv = Open("INTRO.GDV");
            Assert.Equal(385, gdv.Frames.Length);
            Assert.Equal(0, gdv.DeviatingFrames);

            var last = gdv.Frames[gdv.Frames.Length - 1];
            Assert.Equal(bytes.Length, last.PayloadOffset + last.PayloadBytes);

            for (int i = 1; i < gdv.Frames.Length; i++)
            {
                var previous = gdv.Frames[i - 1];
                var frame = gdv.Frames[i];
                Assert.Equal(previous.PayloadOffset + previous.PayloadBytes, frame.AudioOffset);
                Assert.Equal(gdv.AudioBytesPerFrame, frame.AudioBytes);
            }
            Assert.Equal(0x18 + GdvFile.PaletteBytes, gdv.Frames[0].AudioOffset);
        }

        /// <summary>
        /// LOGO_S.GDV is the second variant: the same header and the same codec, one extra per-record field
        /// (a u16 0x2800 after the 8-byte record header, the repeats included) and payloads that cover
        /// 64 000 bytes where its mode index would say 128 000.  With the field skipped the 82 records tile
        /// the file to its last byte and every audio block is exactly 2 450 bytes - the two "extra" audio
        /// bytes the first reading found are that field.
        /// </summary>
        [Fact]
        public void TheLogoCarriesAnExtraRecordFieldAndCoversThreeHundredTwentyByTwoHundred()
        {
            var bytes = Cutscene("LOGO_S.GDV");
            if (TestContent.Skipped(bytes != null ? "LOGO_S.GDV" : null)) return;

            var gdv = Open("LOGO_S.GDV");
            Assert.Equal(0x34, gdv.HeaderOffset);
            Assert.Equal(1, gdv.ModeIndex);
            Assert.Equal(82, gdv.FrameCount);
            Assert.Equal(64, gdv.PictureFrames);
            Assert.Equal(18, gdv.FrameCount - gdv.PictureFrames);
            Assert.Equal(9, gdv.Fps);
            Assert.Equal(22050, gdv.AudioBytesPerSecond);
            Assert.Equal(2450, gdv.AudioBytesPerFrame);
            Assert.Equal(1, gdv.Version);

            Assert.Equal(2, gdv.RecordAppendix);
            Assert.Equal(0, gdv.AudioGapDeviation);
            Assert.Equal(0, gdv.DeviatingFrames);

            Assert.Equal(64000, gdv.FrameSize);
            Assert.Equal(320, gdv.Width);
            Assert.Equal(200, gdv.Height);
            // the player's own table says 640x200 for mode 1; the payloads are the ones that say otherwise
            Assert.Equal(128000, gdv.ModeFrameSize);

            var last = gdv.Frames[gdv.Frames.Length - 1];
            Assert.Equal(bytes.Length, last.PayloadOffset + last.PayloadBytes);
            for (int i = 1; i < gdv.Frames.Length; i++)
            {
                var previous = gdv.Frames[i - 1];
                Assert.Equal(previous.PayloadOffset + previous.PayloadBytes, gdv.Frames[i].AudioOffset);
            }

            // the field itself: 00 28 on every record, which is why it is skipped and not interpreted
            for (int i = 0; i < gdv.Frames.Length; i += 7)
            {
                int record = gdv.Frames[i].PayloadOffset - GdvFile.RecordHeaderBytes - gdv.RecordAppendix;
                Assert.Equal(0x00, bytes[record + 8]);
                Assert.Equal(0x28, bytes[record + 9]);
            }
        }

        /// <summary>
        /// Every frame of both files decodes a complete picture: the payload walks (write or skip) exactly
        /// to the last pixel and never past it.  385 frames of 57 600 bytes is a strong statement about the
        /// opcode table - a wrong length, distance or skip size leaves the decode short or long on the very
        /// first frame that uses it.
        /// </summary>
        [Theory]
        [InlineData("INTRO.GDV")]
        [InlineData("LOGO_S.GDV")]
        public void EveryFramePayloadCoversItsWholePicture(string fileName)
        {
            var bytes = Cutscene(fileName);
            if (TestContent.Skipped(bytes == null ? null : fileName)) return;

            var gdv = Open(fileName);
            foreach (var frame in gdv.Frames)
            {
                if (frame.IsRepeat) continue;
                int reached = GdvFile.DecodeFrame(bytes, frame.PayloadOffset, frame.PayloadBytes, null,
                                                  gdv.FrameSize, gdv.Version, gdv.BufferSize,
                                                  out int consumed, out _);
                Assert.Equal(gdv.Window + gdv.FrameSize, reached);
                Assert.True(consumed <= frame.PayloadBytes,
                            "frame " + frame.Index + " consumed " + consumed + " of " + frame.PayloadBytes);
            }
        }

        /// <summary>
        /// A back-reference never reaches in front of the frame: the window is the part of *this* frame that
        /// is already decoded.  If the distance arithmetic were off by the window size, this is where it
        /// would show.
        /// </summary>
        [Fact]
        public void BackReferencesStayInsideTheFrame()
        {
            var bytes = Cutscene("INTRO.GDV");
            if (TestContent.Skipped(bytes != null ? "INTRO.GDV" : null)) return;

            var gdv = Open("INTRO.GDV");
            var buffer = new byte[gdv.BufferSize];
            int references = 0;
            for (int i = 0; i < gdv.Frames.Length; i++)
            {
                var frame = gdv.Frames[i];
                if (frame.IsRepeat) continue;
                int dest = gdv.Window;
                int src = frame.PayloadOffset;
                int end = src + frame.PayloadBytes;
                int ops = 0, control = 0;
                while (dest < gdv.Window + gdv.FrameSize)
                {
                    if (ops == 0) { control = bytes[src++]; ops = 4; }
                    int op = (control >> 6) & 3;
                    control = (control << 2) & 0xFF;
                    ops--;
                    if (op == 3) break;
                    if (op == 0) { dest++; src++; }
                    else if (op == 1)
                    {
                        int word = bytes[src] | (bytes[src + 1] << 8);
                        src += 2;
                        int from = dest - gdv.Window + (word >> 4);
                        Assert.True(from >= 0, "frame " + i + " reads 0x" + from.ToString("x") + " before the window");
                        Assert.True(from < dest, "frame " + i + " reads forward from 0x" + from.ToString("x"));
                        references++;
                        dest += (word & 0x0F) + 3;
                    }
                    else dest += bytes[src++] + 2;
                    Assert.True(src <= end, "frame " + i + " runs past its payload");
                }
            }
            Assert.True(references > 1000, "expected the intro to use back-references; found " + references);
        }

        /// <summary>
        /// The first frame of the intro is (almost) all skips - it fades in from black - so decoding it over a
        /// zeroed buffer leaves a nearly black picture, and the second frame has more to say than the first.
        /// That is the shape of the payload sizes the container reports, and it is what "skip means unchanged"
        /// has to look like.
        /// </summary>
        [Fact]
        public void TheFirstFramesAreTheZeroedFadeIn()
        {
            var bytes = Cutscene("INTRO.GDV");
            if (TestContent.Skipped(bytes != null ? "INTRO.GDV" : null)) return;

            var gdv = Open("INTRO.GDV");
            var video = new GdvVideoBuffer(gdv);
            Assert.Equal(-1, video.CurrentFrame);

            Assert.True(video.DecodeFrame(bytes, 0, out int written0));
            Assert.Equal(0, video.CurrentFrame);
            Assert.True(written0 < gdv.FrameSize / 8, "the first frame wrote " + written0 + " bytes");

            int nonZero = 0;
            foreach (byte b in video.Pixels) if (b != 0) nonZero++;
            Assert.True(nonZero < gdv.FrameSize / 8, "the first frame has " + nonZero + " non-black pixels");

            Assert.True(video.DecodeFrame(bytes, 1, out int written1));
            Assert.True(written1 >= written0);

            var rgb = new byte[gdv.FrameSize * 3];
            video.ToRgb(rgb, gdv.PaletteEightBit());
            Assert.Equal(gdv.FrameSize * 3, rgb.Length);
        }

        /// <summary>
        /// The 4 KiB in front of the picture is a ramp, not zeros (`FUN_00010E50`, version-1 branch: sixteen
        /// bytes of 0, of 1, ... of 0xFF).  A back-reference near the top of a frame reads into it, so a buffer
        /// that starts zeroed puts black pixels into the picture - and because the frames are a delta chain
        /// those pixels are carried forward and multiplied for the rest of the clip (measured over frames
        /// 100..340: 179 147 index-0 pixels with the ramp, ~2.9 million without it).
        /// </summary>
        [Fact]
        public void TheBufferIsRampedInFrontOfThePicture()
        {
            var bytes = Cutscene("INTRO.GDV");
            if (TestContent.Skipped(bytes != null ? "INTRO.GDV" : null)) return;
            Assert.NotNull(bytes);
            var gdv = Open("INTRO.GDV");
            var video = new GdvVideoBuffer(gdv);

            var prefix = video.Prefix;
            Assert.Equal(0x1000, prefix.Count);
            for (int i = 0; i < prefix.Count; i++)
                Assert.Equal((byte)(i / 16), prefix.Array[prefix.Offset + i]);
            foreach (byte b in video.Pixels) Assert.Equal(0, b);   /* the picture itself starts black */

            long black = 0;
            for (int i = 0; i < gdv.FrameCount; i++)
            {
                Assert.True(video.DecodeFrame(bytes, i, out _));
                if (i < 100 || i > 340) continue;                    /* the intro fades in from black */
                foreach (byte b in video.Pixels) if (b == 0) black++;
            }
            Assert.True(black < 400000, black + " index-0 pixels over 241 frames");
        }

        /// <summary>A frame cannot be decoded out of order: it is a delta against the one before it.</summary>
        [Fact]
        public void FramesMustBeDecodedInOrder()
        {
            var bytes = Cutscene("INTRO.GDV");
            if (TestContent.Skipped(bytes != null ? "INTRO.GDV" : null)) return;

            var video = new GdvVideoBuffer(Open("INTRO.GDV"));
            Assert.Throws<InvalidOperationException>(() => video.DecodeFrame(bytes, 1, out _));

            Assert.True(video.DecodeFrame(bytes, 0, out _));
            Assert.Throws<InvalidOperationException>(() => video.DecodeFrame(bytes, 0, out _));

            video.Reset();
            Assert.Equal(-1, video.CurrentFrame);
            Assert.True(video.DecodeFrame(bytes, 0, out _));
        }

        /// <summary>
        /// The palette is 256 entries of 6-bit DAC values, the same convention `.PAL` files use, scaled for a
        /// texture the way `PaletteFile` scales its own.
        /// </summary>
        [Fact]
        public void ThePaletteIsSixBitAndScalesLikeAPaletteFile()
        {
            var bytes = Cutscene("INTRO.GDV");
            if (TestContent.Skipped(bytes != null ? "INTRO.GDV" : null)) return;

            var gdv = Open("INTRO.GDV");
            Assert.Equal(GdvFile.PaletteBytes, gdv.Palette.Length);
            foreach (byte value in gdv.Palette) Assert.True(value <= 0x3F);

            var rgb = gdv.PaletteEightBit();
            for (int i = 0; i < rgb.Length; i++)
                Assert.Equal((byte)((gdv.Palette[i] << 2) | (gdv.Palette[i] >> 4)), rgb[i]);
        }

        // ---- the sound -----------------------------------------------------------------------------

        /// <summary>
        /// The sound is one block per frame, interleaved into the stream: 385 x 1 837 bytes of 8-bit unsigned
        /// mono for the intro, 82 x 2 450 for the logo, centred on 0x80.  CopyAudio glues the blocks back into
        /// one run of samples, and the rate is the one the blocks fill - 1 837 x 12 = 22 044 Hz for INTRO
        /// against the header's nominal 22 050 (a half sample dropped per frame), 2 450 x 9 = 22 050 exactly
        /// for LOGO_S - so the sound and the pictures cannot drift apart.
        /// </summary>
        [Theory]
        [InlineData("INTRO.GDV", 385, 1837, 22044)]
        [InlineData("LOGO_S.GDV", 82, 2450, 22050)]
        public void TheAudioBlocksConcatenateIntoOneRunOfSamples(string fileName, int frames, int perFrame, int rate)
        {
            var bytes = Cutscene(fileName);
            if (TestContent.Skipped(bytes == null ? null : fileName)) return;
            var gdv = Open(fileName);

            Assert.Equal(perFrame, gdv.AudioBytesPerFrame);
            Assert.Equal(frames * perFrame, gdv.AudioSampleCount);
            Assert.Equal(rate, gdv.AudioSampleRate);
            var pcm = new byte[gdv.AudioSampleCount];
            Assert.Equal(pcm.Length, gdv.CopyAudio(bytes, pcm));

            /* each frame's block sits in the copy where the frame is in the clip - a block copied twice,
             * dropped or read from the wrong offset shows up here */
            for (int i = 0; i < frames; i++)
            {
                var frame = gdv.Frames[i];
                Assert.Equal(perFrame, frame.AudioBytes);
                for (int k = 0; k < perFrame; k += 331)
                    Assert.Equal(bytes[frame.AudioOffset + k], pcm[i * perFrame + k]);
            }
        }

        /// <summary>
        /// The intro's blocks carry real sound, not silence: at 0x80 a byte is the middle of the unsigned
        /// range, and most of the clip is away from it.
        /// </summary>
        [Fact]
        public void TheIntroCarriesRealSound()
        {
            var bytes = Cutscene("INTRO.GDV");
            if (TestContent.Skipped(bytes != null ? "INTRO.GDV" : null)) return;
            var gdv = Open("INTRO.GDV");

            var pcm = new byte[gdv.AudioSampleCount];
            gdv.CopyAudio(bytes, pcm);
            int silent = 0;
            foreach (byte sample in pcm) if (sample >= 0x7C && sample <= 0x84) silent++;
            Assert.True(silent < pcm.Length / 2, silent + " of " + pcm.Length + " samples sit at the mid-point");
        }

        // ---- rejection cases, on synthesised bytes ------------------------------------------------

        /// <summary>A header whose version is neither 1 nor 2 is rejected, not guessed at.</summary>
        [Fact]
        public void AnUnknownVersionIsRejected()
        {
            var bytes = Synthetic(version: 7);
            var parsed = GdvFile.Parse(bytes, "synthetic");
            Assert.False(parsed.Ok);
            Assert.Equal(ContentError.BadHeader, parsed.Problem.Code);
            Assert.Contains("version", parsed.Problem.Message);
        }

        /// <summary>A mode index the player's tables do not define is rejected.</summary>
        [Fact]
        public void AnUnknownModeIndexIsRejected()
        {
            var bytes = Synthetic(mode: 0x40);
            var parsed = GdvFile.Parse(bytes, "synthetic");
            Assert.False(parsed.Ok);
            Assert.Equal(ContentError.BadHeader, parsed.Problem.Code);
            Assert.Contains("mode", parsed.Problem.Message);
        }

        /// <summary>A palette byte above 0x3F is not a DAC value.</summary>
        [Fact]
        public void APaletteValueAboveSixtyThreeIsRejected()
        {
            var bytes = Synthetic(paletteValue: 0x40);
            var parsed = GdvFile.Parse(bytes, "synthetic");
            Assert.False(parsed.Ok);
            Assert.Equal(ContentError.ValueOutOfRange, parsed.Problem.Code);
        }

        /// <summary>A frame record whose type is neither 2 (a picture) nor 3 (the previous picture again) is not a frame.</summary>
        [Fact]
        public void ARecordThatIsNotAFrameIsRejected()
        {
            var bytes = Synthetic(recordType: 5);
            var parsed = GdvFile.Parse(bytes, "synthetic");
            Assert.False(parsed.Ok);
            Assert.Equal(ContentError.BadFormat, parsed.Problem.Code);
            Assert.Contains("type 5", parsed.Problem.Message);
        }

        /// <summary>A repeat record (type 3) is accepted and carries no picture.</summary>
        [Fact]
        public void ARepeatRecordCarriesNoPicture()
        {
            var bytes = Synthetic(recordType: GdvFile.RepeatRecordType);
            var parsed = GdvFile.Parse(bytes, "synthetic");
            Assert.True(parsed.Ok, parsed.Problem?.ToString());
            Assert.True(parsed.Value.Frames[0].IsRepeat);
            Assert.Equal(GdvFile.RecordHeaderBytes, parsed.Value.Frames[0].PayloadBytes);
            Assert.Equal(0, parsed.Value.PictureFrames);
        }

        /// <summary>
        /// A payload that does not cover the whole picture is a truncated stream - the decoder walks to the
        /// last pixel, so a short one stops early.
        /// </summary>
        [Fact]
        public void APayloadThatStopsBeforeTheEndOfTheFrameIsRejected()
        {
            var bytes = Synthetic(payload: new byte[] { 0xFF, 0x0A });   // one skip of 12 bytes, then nothing
            var parsed = GdvFile.Parse(bytes, "synthetic");
            Assert.False(parsed.Ok);
            Assert.Equal(ContentError.SizeMismatch, parsed.Problem.Code);
            Assert.Equal(0, parsed.Problem.EntryIndex);
        }

        /// <summary>A file that stops in the middle of a frame's payload is rejected rather than read past.</summary>
        [Fact]
        public void ATruncatedFileIsRejected()
        {
            var good = Synthetic();
            var short_ = new byte[good.Length - 4];
            Array.Copy(good, short_, short_.Length);
            var parsed = GdvFile.Parse(short_, "synthetic");
            Assert.False(parsed.Ok);
            Assert.Equal(ContentError.TooShort, parsed.Problem.Code);
        }

        /// <summary>No magic at all: the entry is not a cutscene.</summary>
        [Fact]
        public void AFileWithoutTheMagicIsRejected()
        {
            var bytes = new byte[0x400];
            var parsed = GdvFile.Parse(bytes, "synthetic");
            Assert.False(parsed.Ok);
            Assert.Equal(ContentError.BadHeader, parsed.Problem.Code);
        }

        /// <summary>
        /// A cutscene made of the smallest legal pieces: mode 2 (320x167 = 53 440 bytes), one frame, a palette
        /// of zeros, 2 000 audio bytes per second at 10 fps (200 bytes per frame), and a payload of nothing but
        /// skips - 254-byte skips, i.e. 256 bytes each: 208 of them cover 53 248 and one more covers the rest.
        /// </summary>
        static byte[] Synthetic(int version = 1, int mode = 2, int recordType = GdvFile.VideoRecordType,
                                byte paletteValue = 0, byte[] payload = null, int frames = 1, int appendix = 0)
        {
            if (payload == null)
            {
                var skips = new List<byte>();
                int frameSize = 320 * 167;
                while (frameSize > 0)
                {
                    int run = Math.Min(256, frameSize);
                    skips.Add(0xAA);                       // four skips
                    for (int i = 0; i < 4 && frameSize > 0; i++)
                    {
                        int step = Math.Min(256, frameSize);
                        skips.Add((byte)(step - 2));
                        frameSize -= step;
                    }
                    if (frameSize <= 0) break;
                }
                payload = skips.ToArray();
            }

            var bytes = new List<byte>();
            void U16(int v) { bytes.Add((byte)(v & 0xFF)); bytes.Add((byte)((v >> 8) & 0xFF)); }
            void U32(uint v) { U16((int)(v & 0xFFFF)); U16((int)(v >> 16)); }

            U32(GdvFile.Magic);
            U16(mode);
            U16(frames);
            U16(10);                                       // fps
            U16(1);                                        // read ahead
            U16(2000);                                     // audio bytes per second -> 200 per frame
            U16(version);
            U16(0x1000);                                   // video bytes per frame
            bytes.Add(0x04);
            bytes.Add(0x05);
            U16(0); U16(0);                                // the +0x14 zeros

            for (int i = 0; i < GdvFile.PaletteBytes; i++) bytes.Add(paletteValue);
            for (int f = 0; f < frames; f++)
            {
                for (int i = 0; i < 200; i++) bytes.Add(0x80);  // the audio block
                bool repeat = recordType == GdvFile.RepeatRecordType;
                U16(GdvFile.RecordMagic);
                U16(repeat ? GdvFile.RecordHeaderBytes : payload.Length);   // a repeat declares 8 zero bytes
                U16(recordType);
                U16(0);
                for (int i = 0; i < appendix; i++) bytes.Add(i == 1 ? (byte)0x28 : (byte)0x00);
                if (repeat) { for (int i = 0; i < GdvFile.RecordHeaderBytes; i++) bytes.Add(0x00); }
                else bytes.AddRange(payload);
            }
            return bytes.ToArray();
        }

        /// <summary>
        /// The record layout is chosen by the container, not by a guess: a file whose records carry the
        /// 2-byte field parses with <see cref="GdvFile.RecordAppendix"/> 2 and no audio deviation, the same
        /// frames without it parse with none, and reading a file with the field as if it had none puts every
        /// audio block 2 bytes over - which is what the choice is made on.
        /// </summary>
        [Fact]
        public void TheRecordLayoutIsChosenByTheAudioBlocks()
        {
            var plain = GdvFile.Parse(Synthetic(frames: 3), "plain");
            Assert.True(plain.Ok, plain.Problem?.ToString());
            Assert.Equal(0, plain.Value.RecordAppendix);
            Assert.Equal(0, plain.Value.AudioGapDeviation);

            var field = GdvFile.Parse(Synthetic(frames: 3, appendix: 2), "field");
            Assert.True(field.Ok, field.Problem?.ToString());
            Assert.Equal(2, field.Value.RecordAppendix);
            Assert.Equal(0, field.Value.AudioGapDeviation);
            Assert.Equal(3, field.Value.FrameCount);
            Assert.Equal(320 * 167, field.Value.FrameSize);
        }
    }
}
