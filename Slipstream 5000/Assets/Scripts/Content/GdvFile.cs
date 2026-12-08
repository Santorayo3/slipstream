// A cutscene (.GDV): Gremlin's own container, and the frame codec the player uses on it.
//
// Measured on both shipped files and read out of the player's own instructions (docs/formats/gdv.md):
// a 24-byte header (magic 0x29111994, a video mode index into the player's width/height tables, the
// frame count, the fps, the audio bytes per second, a version and the video bytes per frame), then a
// 768-byte palette of 6-bit DAC values, then per frame: an audio block of
// `audioBytesPerSecond / fps` bytes, an 8-byte record header {u16 0x1305, u16 len, u16 type 2, u16 0}
// and `len` bytes of compressed video.  Walking INTRO.GDV that way reaches frame 385 of 385 at exactly
// the end of the file.  LOGO_S.GDV carries one extra field per record (see RecordAppendix) and walks
// to the end the same way once it is skipped.
//
// The pixels are a delta against the frame already in the buffer: an unchanged run is *skipped*, not
// written, so a frame cannot be decoded on its own - GdvVideoBuffer keeps the previous one.  The
// decoder is the player's second code object (0x30071 for version 1, byte oriented; 0x30000 for
// version 2, word oriented); what it does is written out in DecodeFrame.
//
// The audio is 8-bit unsigned mono PCM, one block per frame, interleaved into the stream: CopyAudio
// hands the blocks out as one run of samples at the rate the frames advance.
//
// Nothing here is committed or embedded: the caller hands in the extracted file bytes.
using System;

namespace Slipstream.Content
{
    /// <summary>One frame's place in a <see cref="GdvFile"/>'s byte stream.</summary>
    public readonly struct GdvFrame
    {
        public GdvFrame(int index, int audioOffset, int audioBytes, int payloadOffset, int payloadBytes,
                        int gapDeviation, bool repeat)
        {
            Index = index;
            AudioOffset = audioOffset;
            AudioBytes = audioBytes;
            PayloadOffset = payloadOffset;
            PayloadBytes = payloadBytes;
            GapDeviation = gapDeviation;
            IsRepeat = repeat;
        }

        public int Index { get; }
        /// <summary>Where the frame's audio block starts.</summary>
        public int AudioOffset { get; }
        /// <summary>How long the audio block is (the container's arithmetic, or what the file has).</summary>
        public int AudioBytes { get; }
        /// <summary>Where the compressed video payload starts (after the 8-byte record header).</summary>
        public int PayloadOffset { get; }
        /// <summary>
        /// The payload's declared length.  A repeat record declares 8 and its bytes are zeros - it carries no
        /// picture (see <see cref="IsRepeat"/>), but it does occupy the file, which is what makes the walk tile
        /// to the last byte.
        /// </summary>
        public int PayloadBytes { get; }
        /// <summary>
        /// How many bytes this frame's audio block is longer than `audioBytesPerSecond / fps`.  Zero for
        /// every frame of both files, which is one of the two things that pins the record layout down.
        /// </summary>
        public int GapDeviation { get; }
        /// <summary>
        /// A type-3 record: the frame carries no new picture (the previous one stays on screen for another
        /// 1/fps of a second) and its payload is 8 zero bytes.  INTRO.GDV has 44 of them, all at the end.
        /// </summary>
        public bool IsRepeat { get; }
    }

    public sealed class GdvFile
    {
        public const int HeaderBytes = 0x18;
        public const int PaletteBytes = 0x300;
        public const int RecordHeaderBytes = 8;
        public const ushort RecordMagic = 0x1305;
        public const ushort VideoRecordType = 2;
        public const ushort RepeatRecordType = 3;
        public const ushort PaletteRecordType = 1;
        public const int MaximumModeIndex = 0x20;

        /// <summary>The magic as a little-endian dword: the bytes <c>94 19 11 29</c>.</summary>
        public const uint Magic = 0x29111994;

        /// <summary>
        /// The player's own width/height tables (image 0x5056C and 0x505AC).  A mode index the tables do
        /// not define is rejected rather than guessed at.
        /// </summary>
        static readonly int[] ModeWidth = { 320, 640, 320, 320, 320, 320, 160, 160, 320, 320, 320, 320, 320, 320, 320, 320, 640, 640 };
        static readonly int[] ModeHeight = { 200, 200, 167, 180, 400, 170, 85, 83, 200, 200, 200, 200, 200, 200, 200, 200, 400, 200 };

        /// <summary>How far into the file the magic may sit (LOGO_S.GDV's preamble puts it at 0x34).</summary>
        const int PreambleSearch = 0x100;
        /// <summary>How far a record may sit from where the audio arithmetic expects it.</summary>
        const int RecordSearch = 0x40;

        /// <summary>
        /// The record layouts that ship, as the bytes between the 8-byte record header and the payload:
        /// INTRO.GDV has none, LOGO_S.GDV has two (a u16 0x2800 on every record, the repeats included).
        /// A file is walked under both and the layout that leaves every audio block at its declared size
        /// wins; the wrong one puts the payload two bytes off and shows as ±2 bytes of "audio" per frame.
        /// </summary>
        static readonly int[] RecordLayouts = { 0, 2 };

        readonly byte[] _palette;
        readonly GdvFrame[] _frames;

        GdvFile(int headerOffset, int modeIndex, int frameCount, int fps, int readAhead,
                int audioBytesPerSecond, int version, int videoBytesPerFrame, byte videoType, byte audioType,
                byte[] palette, GdvFrame[] frames, int recordAppendix, int width, int height, int modeFrameSize,
                int audioGapDeviation)
        {
            HeaderOffset = headerOffset;
            ModeIndex = modeIndex;
            FrameCount = frameCount;
            Fps = fps;
            ReadAhead = readAhead;
            AudioBytesPerSecond = audioBytesPerSecond;
            Version = version;
            VideoBytesPerFrame = videoBytesPerFrame;
            VideoType = videoType;
            AudioType = audioType;
            _palette = palette;
            _frames = frames;
            RecordAppendix = recordAppendix;
            Width = width;
            Height = height;
            ModeFrameSize = modeFrameSize;
            AudioGapDeviation = audioGapDeviation;
        }

        /// <summary>Where the 24-byte header sits (0 for INTRO.GDV, 0x34 for LOGO_S.GDV's preamble).</summary>
        public int HeaderOffset { get; }
        public int ModeIndex { get; }
        public int FrameCount { get; }
        public int Fps { get; }
        /// <summary>Header +0x0A: 1 in both files; the player only treats 0 as "off".</summary>
        public int ReadAhead { get; }
        public int AudioBytesPerSecond { get; }
        /// <summary>Header +0x0E: 1 or 2.  Two is the word-oriented codec and shifts the width by one.</summary>
        public int Version { get; }
        public int VideoBytesPerFrame { get; }
        /// <summary>Header +0x12 (the video type byte as the file has it).</summary>
        public byte VideoType { get; }
        /// <summary>Header +0x13 (the audio type byte as the file has it).</summary>
        public byte AudioType { get; }

        public int Width { get; }
        public int Height { get; }
        public int FrameSize => Width * Height;

        /// <summary>
        /// Bytes between the 8-byte record header and the payload: 0 in INTRO.GDV, 2 in LOGO_S.GDV (a u16
        /// 0x2800 on every record).  What the field means is not known; what is measured is that the payload
        /// begins after it, that the stream then consumes exactly its declared length, and that the file
        /// tiles to its last byte only with it skipped.
        /// </summary>
        public int RecordAppendix { get; }

        /// <summary>
        /// The picture size the player's own mode tables imply, <c>(width &lt;&lt; shift) * height</c>.  It is
        /// what INTRO.GDV's payloads cover; LOGO_S.GDV's cover 64 000 bytes where its mode index would say
        /// 128 000, so <see cref="FrameSize"/> is measured from the payloads and this is only the comparison.
        /// </summary>
        public int ModeFrameSize { get; }

        /// <summary>How far the audio blocks are off their declared size, summed over every frame.</summary>
        public int AudioGapDeviation { get; }

        /// <summary>The 768 bytes of 6-bit DAC values, three per entry.</summary>
        public byte[] Palette => _palette;
        public GdvFrame[] Frames => _frames;

        /// <summary>Audio bytes per frame as the player computes it (integer division).</summary>
        public int AudioBytesPerFrame => Fps > 0 ? AudioBytesPerSecond / Fps : 0;

        /// <summary>
        /// The rate the picture's audio plays at: one frame's block times the frame rate, i.e. the rate at
        /// which a block fills exactly 1/fps.  INTRO.GDV: 1 837 x 12 = 22 044 Hz against the header's nominal
        /// 22 050 (the writer dropped the half sample); LOGO_S.GDV: 2 450 x 9 = 22 050, exact.  Playing at the
        /// block-derived rate keeps sound and pictures on one clock instead of 0.03 % apart.
        /// </summary>
        public int AudioSampleRate => AudioBytesPerFrame * Fps;

        /// <summary>The clip's audio as one run of samples: every frame's block, in order.</summary>
        public int AudioSampleCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _frames.Length; i++) n += _frames[i].AudioBytes;
                return n;
            }
        }

        /// <summary>The bytes in front of the pixels that a back-reference can reach into.</summary>
        public int Window => Version >= 2 ? 0x2000 : 0x1000;

        /// <summary>The buffer one frame needs: the window, then the pixels.</summary>
        public int BufferSize => Window + FrameSize;

        public double Seconds => Fps > 0 ? (double)FrameCount / Fps : 0;

        /// <summary>How many frames' audio blocks differ from the arithmetic (0 for INTRO.GDV).</summary>
        public int DeviatingFrames
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _frames.Length; i++) if (_frames[i].GapDeviation != 0) n++;
                return n;
            }
        }

        /// <summary>How many frames carry a new picture (the rest repeat the one before them).</summary>
        public int PictureFrames
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _frames.Length; i++) if (!_frames[i].IsRepeat) n++;
                return n;
            }
        }

        /// <summary>The palette scaled to 8-bit channels (v &lt;&lt; 2 | v &gt;&gt; 4), 768 bytes, RGB.</summary>
        public byte[] PaletteEightBit()
        {
            var rgb = new byte[_palette.Length];
            for (int i = 0; i < rgb.Length; i++)
            {
                byte v = _palette[i];
                rgb[i] = (byte)((v << 2) | (v >> 4));
            }
            return rgb;
        }

        /// <summary>
        /// Copies the clip's sound into <paramref name="pcm"/> as one run of samples in frame order - 8-bit
        /// unsigned mono at <see cref="AudioSampleRate"/>, centred on 0x80, which is what the blocks hold -
        /// and returns the count.  <paramref name="bytes"/> is the array this file was parsed from.
        /// </summary>
        public int CopyAudio(byte[] bytes, byte[] pcm, int pcmOffset = 0)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            if (pcm == null) throw new ArgumentNullException(nameof(pcm));
            int count = AudioSampleCount;
            if (pcm.Length < pcmOffset + count)
                throw new ArgumentException("pcm needs " + (pcmOffset + count) + " bytes", nameof(pcm));

            int at = pcmOffset;
            for (int i = 0; i < _frames.Length; i++)
            {
                var frame = _frames[i];
                Buffer.BlockCopy(bytes, frame.AudioOffset, pcm, at, frame.AudioBytes);
                at += frame.AudioBytes;
            }
            return count;
        }

        public static ContentResult<GdvFile> Parse(byte[] bytes, string label = "cutscene")
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            if (bytes.Length < HeaderBytes)
                return ContentResult<GdvFile>.Fail(ContentError.TooShort,
                    "a cutscene starts with a 24-byte header; the entry is " + bytes.Length + " bytes", label);

            int header = FindHeader(bytes);
            if (header < 0)
                return ContentResult<GdvFile>.Fail(ContentError.BadHeader,
                    "no 0x29111994 magic in the first " + PreambleSearch + " bytes", label);

            int mode = ReadU16(bytes, header + 0x04);
            int frameCount = ReadU16(bytes, header + 0x06);
            int fps = ReadU16(bytes, header + 0x08);
            int readAhead = ReadU16(bytes, header + 0x0A);
            int audioPerSecond = ReadU16(bytes, header + 0x0C);
            int version = ReadU16(bytes, header + 0x0E);
            int videoPerFrame = ReadU16(bytes, header + 0x10);
            byte videoType = bytes[header + 0x12];
            byte audioType = bytes[header + 0x13];

            if (mode > MaximumModeIndex || ModeWidth.Length <= mode || ModeWidth[mode] == 0)
                return ContentResult<GdvFile>.Fail(ContentError.BadHeader,
                    "the video mode index is " + mode + "; the player's tables define 0.." + (ModeWidth.Length - 1), label);
            if (frameCount == 0)
                return ContentResult<GdvFile>.Fail(ContentError.BadHeader, "the header says the file holds 0 frames", label);
            if (fps == 0)
                return ContentResult<GdvFile>.Fail(ContentError.BadHeader, "the header says 0 frames per second", label);
            if (version < 1 || version > 2)
                return ContentResult<GdvFile>.Fail(ContentError.BadHeader,
                    "the version is " + version + "; the player knows 1 (byte codec) and 2 (word codec)", label);
            if (videoPerFrame == 0)
                return ContentResult<GdvFile>.Fail(ContentError.BadHeader, "the header says 0 video bytes per frame", label);

            int paletteOffset = header + HeaderBytes;
            if ((long)paletteOffset + PaletteBytes > bytes.Length)
                return ContentResult<GdvFile>.Fail(ContentError.TooShort,
                    "the 768-byte palette needs " + ((long)paletteOffset + PaletteBytes) + " bytes; the entry is " +
                    bytes.Length + " bytes", label);

            var palette = new byte[PaletteBytes];
            Array.Copy(bytes, paletteOffset, palette, 0, PaletteBytes);
            for (int i = 0; i < palette.Length; i++)
            {
                if (palette[i] > 0x3F)
                    return ContentResult<GdvFile>.Fail(ContentError.ValueOutOfRange,
                        "palette component " + i + " is 0x" + palette[i].ToString("x2") + "; DAC values are 6-bit", label);
            }

            int audioPerFrame = audioPerSecond / fps;
            if (audioPerFrame <= 0)
                return ContentResult<GdvFile>.Fail(ContentError.BadHeader,
                    "the header has " + audioPerSecond + " audio bytes per second at " + fps +
                    " frames per second, i.e. no audio block per frame", label);

            ContentProblem rejected = null;
            GdvFile chosen = null;
            int fewestOff = int.MaxValue;
            foreach (int appendix in RecordLayouts)
            {
                var attempt = Walk(bytes, label, header, mode, frameCount, fps, readAhead, audioPerSecond,
                                   version, videoPerFrame, videoType, audioType, palette, audioPerFrame, appendix);
                if (!attempt.Ok)
                {
                    if (rejected == null) rejected = attempt.Problem;
                    continue;
                }
                if (attempt.Value.AudioGapDeviation < fewestOff)
                {
                    fewestOff = attempt.Value.AudioGapDeviation;
                    chosen = attempt.Value;
                }
            }

            if (chosen != null) return ContentResult<GdvFile>.Success(chosen);
            return ContentResult<GdvFile>.Fail(rejected ??
                new ContentProblem(ContentError.BadFormat, "neither record layout walks the frame stream", label));
        }

        /// <summary>
        /// Walks the frame stream under one record layout (<see cref="RecordLayouts"/>): the frames, the
        /// picture size their payloads cover, and the container's own tile - or the first thing that did not fit.
        /// </summary>
        static ContentResult<GdvFile> Walk(byte[] bytes, string label, int header, int mode, int frameCount,
                                           int fps, int readAhead, int audioPerSecond, int version,
                                           int videoPerFrame, byte videoType, byte audioType, byte[] palette,
                                           int audioPerFrame, int appendix)
        {
            int paletteOffset = header + HeaderBytes;
            int height = ModeHeight[mode];
            int window = version >= 2 ? 0x2000 : 0x1000;
            int modeFrameSize = (ModeWidth[mode] << (version >= 2 ? 1 : 0)) * height;

            var frames = new GdvFrame[frameCount];
            int pos = paletteOffset + PaletteBytes;
            int pictureBytes = -1;

            for (int i = 0; i < frameCount; i++)
            {
                int expected = pos + audioPerFrame;
                int record = FindRecord(bytes, expected);
                if (record < 0)
                    return ContentResult<GdvFile>.Fail(ContentError.BadFormat,
                        "frame " + i + " has no 0x1305 record within " + RecordSearch + " bytes of 0x" +
                        expected.ToString("x") + " (where the audio block would end)", label, entryIndex: i);

                int length = ReadU16(bytes, record + 2);
                int type = ReadU16(bytes, record + 4);
                if (type != VideoRecordType && type != RepeatRecordType)
                    return ContentResult<GdvFile>.Fail(ContentError.BadFormat,
                        "frame " + i + "'s record has type " + type + "; a frame record is type " +
                        VideoRecordType + " (a picture) or " + RepeatRecordType + " (the previous picture again)",
                        label, entryIndex: i);
                if (type == VideoRecordType && length > videoPerFrame)
                    return ContentResult<GdvFile>.Fail(ContentError.ValueOutOfRange,
                        "frame " + i + "'s payload is " + length + " bytes, more than the header's " +
                        videoPerFrame + " bytes per frame", label, entryIndex: i);

                int payload = record + RecordHeaderBytes + appendix;
                if ((long)payload + length > bytes.Length)
                    return ContentResult<GdvFile>.Fail(ContentError.TooShort,
                        "frame " + i + "'s payload runs " + ((long)payload + length - bytes.Length) +
                        " bytes past the end of the entry", label, entryIndex: i);

                bool repeat = type == RepeatRecordType;
                frames[i] = new GdvFrame(i, pos, record - pos, payload, length, record - expected, repeat);
                pos = payload + length;

                if (repeat) continue;

                /* The payload's own end marker says where the picture ends, so it is decoded with no picture
                 * limit and the size falls out of the walk.  Every picture in a file has to cover the same
                 * number of bytes: that keeps the size a property of the container rather than of whichever
                 * frame happened to decode.  A byte reaches at most 257 picture bytes (a skip), so the bound
                 * below is the furthest any legal stream of this length can go. */
                int bound = 257 * length + 4;
                int reached = DecodeFrame(bytes, payload, length, null, bound, version, window + bound,
                                          out _, out _) - window;
                if (reached <= 0)
                    return ContentResult<GdvFile>.Fail(ContentError.SizeMismatch,
                        "frame " + i + "'s payload covers no picture bytes", label, entryIndex: i);
                if (pictureBytes < 0) pictureBytes = reached;
                else if (reached != pictureBytes)
                    return ContentResult<GdvFile>.Fail(ContentError.SizeMismatch,
                        "frame " + i + "'s payload covers " + reached + " bytes; the frames before it cover " +
                        pictureBytes, label, entryIndex: i);
            }

            /* A file whose records are all repeats carries no picture of its own; it still needs a size, and
             * the mode tables are the only thing saying what it would have been. */
            if (pictureBytes <= 0) pictureBytes = modeFrameSize;
            if (pictureBytes % height != 0)
                return ContentResult<GdvFile>.Fail(ContentError.SizeMismatch,
                    "the pictures cover " + pictureBytes + " bytes, which is not a whole number of " + height +
                    "-pixel rows", label);

            int off = 0;
            for (int i = 0; i < frames.Length; i++) off += Math.Abs(frames[i].GapDeviation);

            return ContentResult<GdvFile>.Success(new GdvFile(header, mode, frameCount, fps, readAhead,
                audioPerSecond, version, videoPerFrame, videoType, audioType, palette, frames, appendix,
                pictureBytes / height, height, modeFrameSize, off));
        }

        static int FindHeader(byte[] bytes)
        {
            int limit = Math.Min(bytes.Length - HeaderBytes, PreambleSearch);
            for (int i = 0; i <= limit; i++)
                if (ReadU32(bytes, i) == Magic) return i;
            return -1;
        }

        /// <summary>
        /// The record header nearest to <paramref name="expected"/>, within <see cref="RecordSearch"/>
        /// bytes: the position itself first, then one byte either side and so on.  INTRO.GDV lands exactly
        /// where the audio arithmetic says, and an earlier candidate (a 0x1305 inside an audio block) must
        /// not be preferred over it.
        /// </summary>
        static int FindRecord(byte[] bytes, int expected)
        {
            for (int delta = 0; delta <= RecordSearch; delta++)
            {
                if (expected + delta + RecordHeaderBytes <= bytes.Length && IsRecordMagic(bytes, expected + delta))
                    return expected + delta;
                if (expected - delta >= 0 && IsRecordMagic(bytes, expected - delta))
                    return expected - delta;
            }
            return -1;
        }

        static bool IsRecordMagic(byte[] bytes, int at) =>
            bytes[at] == (RecordMagic & 0xFF) && bytes[at + 1] == (RecordMagic >> 8);

        /// <summary>
        /// One frame decoded over <paramref name="frame"/>, which must already carry the previous frame
        /// (the codec skips unchanged runs instead of writing them); pass <c>null</c> to walk a payload
        /// without writing anything.  Returns the offset the decoder reached:
        /// <c>window + frameSize</c> for a complete frame.
        ///
        /// Version 1 (the player's FUN_00030071) - a control byte driving four operations, most significant
        /// pair first, over bytes, starting at <c>window</c> = 0x1000:
        ///   op 0  one literal byte
        ///   op 1  a back-reference: u16 w, length (w &amp; 0xF) + 3 bytes, distance 0x1000 - (w &gt;&gt; 4)
        ///   op 2  a skip: one byte n, (n + 2) bytes stay as the previous frame left them
        ///   op 3  end of the frame
        /// Version 2 (FUN_00030000) is the same four operations on 16-bit words: literals are words, the
        /// length is (w &amp; 0xF) + 3 *words*, the distance 0x2000 - (w &gt;&gt; 4) * 2 bytes, and a skip
        /// advances (n + 2) * 2 bytes.
        /// </summary>
        public static int DecodeFrame(byte[] payload, int offset, int length, byte[] frame, int frameSize,
                                      int version, int bufferSize, out int consumed, out int written)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            int window = version >= 2 ? 0x2000 : 0x1000;
            int unit = version >= 2 ? 2 : 1;
            int limit = window + frameSize;
            int src = offset;
            int end = Math.Min(offset + length, payload.Length);
            int dest = window;
            int ops = 0;
            int control = 0;
            written = 0;

            while (dest < limit)
            {
                if (ops == 0)
                {
                    if (src >= end) break;
                    control = payload[src++];
                    ops = 4;
                }
                int op = (control >> 6) & 3;
                control = (control << 2) & 0xFF;
                ops--;

                if (op == 3) break;                       /* end of frame */

                if (op == 0)                              /* literal */
                {
                    if (src + unit > end) break;
                    if (frame != null && dest + unit <= bufferSize)
                        for (int k = 0; k < unit; k++) frame[dest + k] = payload[src + k];
                    dest += unit;
                    src += unit;
                    written += unit;
                }
                else if (op == 1)                         /* back-reference */
                {
                    if (src + 2 > end) break;
                    int word = payload[src] | (payload[src + 1] << 8);
                    src += 2;
                    int count = ((word & 0x0F) + 3) * unit;
                    int from = dest - window + (word >> 4) * unit;
                    if (frame != null && from >= 0 && dest + count <= bufferSize)
                        for (int k = 0; k < count; k++) frame[dest + k] = frame[from + k];
                    dest += count;
                    written += count;
                }
                else                                      /* op 2: an unchanged run, not written at all */
                {
                    if (src >= end) break;
                    dest += (payload[src++] + 2) * unit;
                }
            }

            consumed = src - offset;
            return dest;
        }

        static int ReadU16(byte[] b, int o) => b[o] | (b[o + 1] << 8);
        static uint ReadU32(byte[] b, int o) => (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
    }

    /// <summary>
    /// The frame buffer a cutscene is decoded into, one frame at a time and in order.  It exists because
    /// the codec is a delta: frame N is decoded *over* frame N-1, so the buffer has to survive between
    /// frames and the frames cannot be decoded independently.
    /// </summary>
    public sealed class GdvVideoBuffer
    {
        readonly GdvFile _file;
        readonly byte[] _buffer;

        public GdvVideoBuffer(GdvFile file)
        {
            _file = file ?? throw new ArgumentNullException(nameof(file));
            _buffer = new byte[file.BufferSize];
            Reset();
        }

        /// <summary>The file this buffer decodes.</summary>
        public GdvFile File => _file;
        /// <summary>The frame in the buffer, or -1 before the first one.</summary>
        public int CurrentFrame { get; private set; }
        /// <summary>The pixels: <see cref="GdvFile.Width"/> x <see cref="GdvFile.Height"/> palette indices.</summary>
        public ArraySegment<byte> Pixels => new ArraySegment<byte>(_buffer, _file.Window, _file.FrameSize);
        /// <summary>The ramp in front of the picture, which a back-reference near the top reads into.</summary>
        public ArraySegment<byte> Prefix => new ArraySegment<byte>(_buffer, 0, _file.Window);

        /// <summary>Forgets the frames decoded so far, i.e. the next one starts from the player's empty buffer.</summary>
        public void Reset()
        {
            Array.Clear(_buffer, 0, _buffer.Length);
            FillPrefix(_buffer, _file.Window, _file.Version);
            CurrentFrame = -1;
        }

        /// <summary>
        /// The bytes in front of the picture are **not zero**: the player ramps them before the first frame
        /// (`FUN_00010E50`, the version-1 branch - `16` bytes of 0, `16` of 1, ... `16` of 0xFF, 4 096 bytes
        /// in all).  A back-reference near the top of the frame reads that ramp instead of running off the
        /// block, so decoding over zeros writes black wherever the encoder meant the ramp, and the delta chain
        /// then carries those pixels forward for the rest of the clip.
        /// </summary>
        static void FillPrefix(byte[] buffer, int window, int version)
        {
            for (int i = 0; i < window; i++)
            {
                if (version >= 2)
                {
                    /* the word codec's branch (0x10EFB) stores four 16-bit words per step and steps the value
                     * by 0x20; no version 2 file ships, so this mirrors the instructions without a sample */
                    int value = (i / 8) * 0x20;
                    buffer[i] = (byte)((i & 1) == 0 ? value & 0xFF : (value >> 8) & 0xFF);
                    continue;
                }
                int perStep = window / 256;
                buffer[i] = (byte)(perStep > 0 ? i / perStep : 0);
            }
        }

        /// <summary>
        /// Decodes frame <paramref name="index"/> over the current content.  Frames must be taken in order
        /// (or from a <see cref="Reset"/>): decoding a gap would decode a delta over the wrong picture.
        /// </summary>
        public bool DecodeFrame(byte[] bytes, int index, out int written)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            written = 0;
            if (index < 0 || index >= _file.Frames.Length) return false;
            if (index != CurrentFrame + 1)
                throw new InvalidOperationException("frame " + index + " cannot follow frame " + CurrentFrame);
            var info = _file.Frames[index];
            if (info.IsRepeat)
            {
                CurrentFrame = index;                 /* nothing to decode: the picture stays */
                return true;
            }
            int covered = GdvFile.DecodeFrame(bytes, info.PayloadOffset, info.PayloadBytes, _buffer, _file.FrameSize,
                                              _file.Version, _buffer.Length, out _, out written);
            CurrentFrame = index;
            return covered >= _file.Window + _file.FrameSize;
        }

        /// <summary>The current frame as 8-bit RGB, through the cutscene's own palette.</summary>
        public void ToRgb(byte[] rgb, byte[] paletteEightBit)
        {
            if (rgb == null) throw new ArgumentNullException(nameof(rgb));
            if (paletteEightBit == null) throw new ArgumentNullException(nameof(paletteEightBit));
            if (rgb.Length < _file.FrameSize * 3)
                throw new ArgumentException("rgb needs " + (_file.FrameSize * 3) + " bytes", nameof(rgb));
            int at = _file.Window;
            for (int i = 0; i < _file.FrameSize; i++)
            {
                int c = _buffer[at + i] * 3;
                rgb[i * 3 + 0] = paletteEightBit[c + 0];
                rgb[i * 3 + 1] = paletteEightBit[c + 1];
                rgb[i * 3 + 2] = paletteEightBit[c + 2];
            }
        }
    }
}
