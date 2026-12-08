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
            Assert.Equal(3920571, expectedTotal);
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
            if (TestContent.Skipped(bytes == null ? "INTRO.GDV" : null)) return;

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
                Assert.Equal(0, frame.PayloadBytes);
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
            if (TestContent.Skipped(bytes == null ? "INTRO.GDV" : null)) return;

            var gdv = Open("INTRO.GDV");
            Assert.Equal(385, gdv.Frames.Length);
            Assert.Equal(0, gdv.DeviatingFrames);

            var last = gdv.Frames[gdv.Frames.Length - 1];
            Assert.Equal(bytes.Length, last.PayloadOffset + last.PayloadBytes);

            for (int i = 1; i < gdv.Frames.Length; i++)
            {
                var previous = gdv.Frames[i - 1];
                var frame = gdv.Frames[i];
                Assert.Equal(previous.PayloadOffset + previous.PayloadBytes + gdv.AudioBytesPerFrame, frame.AudioOffset);
                Assert.Equal(gdv.AudioBytesPerFrame, frame.AudioBytes);
            }
            Assert.Equal(0x18 + GdvFile.PaletteBytes + gdv.AudioBytesPerFrame, gdv.Frames[0].AudioOffset);
        }

        /// <summary>
        /// LOGO_S.GDV is a *different* variant and is rejected rather than half-decoded.  Its frames do not
        /// tile under the player's arithmetic (the first audio block is 2 450 bytes, every later one 2 452)
        /// and its payloads do not decode with the player's codec: they begin with a 2-byte prefix
        /// (<c>00 28</c>) and only then the same control-byte/skip pattern, so the codec's first control byte
        /// reads as four literals followed by "end of frame".  `SLIP.BAT` runs `logo.exe` before
        /// `playgdv intro.gdv`, which is consistent with the logo having its own reader.
        /// </summary>
        [Fact]
        public void LogoSIsADifferentVariantAndIsRejected()
        {
            var bytes = Cutscene("LOGO_S.GDV");
            if (TestContent.Skipped(bytes == null ? "LOGO_S.GDV" : null)) return;

            var parsed = GdvFile.Parse(bytes, "LOGO_S.GDV");
            Assert.False(parsed.Ok);
            Assert.Contains("LOGO_S.GDV", parsed.Problem.ToString());

            // what the file *does* say: the header is the one this reader knows, and the record magic walks
            // to 82 frames with the first gap 2 450 and the rest 2 452
            Assert.Equal(GdvFile.Magic, (uint)(bytes[0x34] | (bytes[0x35] << 8) | (bytes[0x36] << 16) | (bytes[0x37] << 24)));
            int magicAt = 0x34C;
            int gaps = 0;
            while (true)
            {
                int found = -1;
                for (int i = magicAt + 2000; i < bytes.Length - 8; i++)
                {
                    if (bytes[i] == 0x05 && bytes[i + 1] == 0x13 &&
                        (bytes[i + 4] | (bytes[i + 5] << 8)) == GdvFile.VideoRecordType)
                    {
                        found = i;
                        break;
                    }
                }
                if (found < 0) break;
                gaps++;
                magicAt = found;
                if (gaps > 100) break;
            }
            Assert.True(gaps >= 80, "expected the logo's 82 records; walked " + gaps);
        }

        /// <summary>
        /// Every frame of both files decodes a complete picture: the payload walks (write or skip) exactly
        /// to the last pixel and never past it.  385 frames of 57 600 bytes is a strong statement about the
        /// opcode table - a wrong length, distance or skip size leaves the decode short or long on the very
        /// first frame that uses it.
        /// </summary>
        [Theory]
        [InlineData("INTRO.GDV")]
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
            if (TestContent.Skipped(bytes == null ? "INTRO.GDV" : null)) return;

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
            if (TestContent.Skipped(bytes == null ? "INTRO.GDV" : null)) return;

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

        /// <summary>A frame cannot be decoded out of order: it is a delta against the one before it.</summary>
        [Fact]
        public void FramesMustBeDecodedInOrder()
        {
            var bytes = Cutscene("INTRO.GDV");
            if (TestContent.Skipped(bytes == null ? "INTRO.GDV" : null)) return;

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
            if (TestContent.Skipped(bytes == null ? "INTRO.GDV" : null)) return;

            var gdv = Open("INTRO.GDV");
            Assert.Equal(GdvFile.PaletteBytes, gdv.Palette.Length);
            foreach (byte value in gdv.Palette) Assert.True(value <= 0x3F);

            var rgb = gdv.PaletteEightBit();
            for (int i = 0; i < rgb.Length; i++)
                Assert.Equal((byte)((gdv.Palette[i] << 2) | (gdv.Palette[i] >> 4)), rgb[i]);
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
            Assert.Equal(0, parsed.Value.Frames[0].PayloadBytes);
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
                                byte paletteValue = 0, byte[] payload = null)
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
            U16(1);                                        // one frame
            U16(10);                                       // fps
            U16(1);                                        // read ahead
            U16(2000);                                     // audio bytes per second -> 200 per frame
            U16(version);
            U16(0x1000);                                   // video bytes per frame
            bytes.Add(0x04);
            bytes.Add(0x05);
            U16(0); U16(0);                                // the +0x14 zeros

            for (int i = 0; i < GdvFile.PaletteBytes; i++) bytes.Add(paletteValue);
            for (int i = 0; i < 200; i++) bytes.Add(0x80);  // the audio block

            U16(GdvFile.RecordMagic);
            U16(payload.Length);
            U16(recordType);
            U16(0);
            bytes.AddRange(payload);
            return bytes.ToArray();
        }
    }
}
