// The HMI "HMIMIDIP" music entries (docs/formats/hmp.md).
//
// The game's HMI sound driver plays .HMP sequences.  The event stream is MIDI - status bytes,
// running status, meta and sysex events - carried in a track table whose waits count HMI ticks at
// the header's ticks-per-second, so turning it into a Standard MIDI File is a time-base conversion
// plus a selection of the tracks that list the General MIDI device.
//
// The byte map is measured on the seven shipped entries: this release's track table starts at
// 0x388, every track is a 12-byte header {number, byte length, channel} followed by its events, and
// the tracks tile the header's end pointer (0x20) exactly.  The independent check is the MIT
// hmi2mid converter (NRS-NewRisingSun/hmi2mid) with its 0x308 base moved to 0x388; the seven
// outputs' hashes are pinned by HmpTests.
using System;
using System.Collections.Generic;
using System.Text;

namespace Slipstream.Content
{
    /// <summary>One track of an <see cref="HmpFile"/>: its table header and its converted MIDI events.</summary>
    public sealed class HmpTrack
    {
        internal HmpTrack(int number, int channel, int byteLength, int priority, int[] devices,
                          int eventCount, int noteCount, long ticks, byte[] midiEvents)
        {
            Number = number;
            Channel = channel;
            ByteLength = byteLength;
            Priority = priority;
            Devices = devices ?? new int[0];
            EventCount = eventCount;
            NoteCount = noteCount;
            Ticks = ticks;
            MidiEvents = midiEvents ?? new byte[0];
        }

        /// <summary>The track number in the table; the conductor is 0.</summary>
        public int Number { get; }
        /// <summary>The MIDI channel the header names (the event bytes carry the same channel).</summary>
        public int Channel { get; }
        /// <summary>The track's byte length including its 12-byte header.</summary>
        public int ByteLength { get; }
        /// <summary>The per-channel priority table's value for this track's channel.</summary>
        public int Priority { get; }
        /// <summary>The device ids the track can play on (0 = General MIDI, 2 = FM, 10 = Ultrasound, ...).</summary>
        public IReadOnlyList<int> Devices { get; }
        /// <summary>Events emitted into the MIDI track (loop markers included, controllers 102..119 dropped).</summary>
        public int EventCount { get; }
        /// <summary>Note-on events with a non-zero velocity.</summary>
        public int NoteCount { get; }
        /// <summary>The cumulative HMI tick count when the track's end-of-track event is reached.</summary>
        public long Ticks { get; }

        /// <summary>The track's SMF events, delta times already converted; includes the end-of-track meta.</summary>
        internal byte[] MidiEvents { get; }

        /// <summary>True when the track is the conductor or lists the General MIDI device.</summary>
        public bool IsGeneralMidi => Number == 0 || Devices.Count == 0 || ContainsGeneralMidi(Devices);

        internal static bool ContainsGeneralMidi(IReadOnlyList<int> devices)
        {
            for (int i = 0; i < devices.Count; i++)
                if (devices[i] == 0) return true;
            return false;
        }
    }

    /// <summary>
    /// One record of a track's HMI branch table (docs/formats/hmp.md): where the branch resumes,
    /// its id, the loop count the driver counts down and the controllers it sends on entry.
    /// </summary>
    public sealed class HmpBranch
    {
        internal HmpBranch(int track, int offset, int id, int patch, int loopCount, int ccOffset, byte[] cc)
        {
            Track = track;
            Offset = offset;
            Id = id;
            Patch = patch;
            LoopCount = loopCount;
            CcOffset = ccOffset;
            Cc = cc ?? new byte[0];
        }

        /// <summary>The track the record belongs to.</summary>
        public int Track { get; }
        /// <summary>Byte offset into the track's event data (from the first delta) where playback resumes.</summary>
        public int Offset { get; }
        /// <summary>The branch's id: the value controllers 109..121 name it by.</summary>
        public int Id { get; }
        /// <summary>The program the driver sends on entry when <c>ccrestore[108]</c> is set (0 in every shipped entry).</summary>
        public int Patch { get; }
        /// <summary>How often the loop is taken: 0 not at all, 255 always, otherwise the repeats left.</summary>
        public int LoopCount { get; }
        /// <summary>Offset of the controller list in the entry.</summary>
        public int CcOffset { get; }
        /// <summary>The entry's controller list: <c>{controller, value}</c> pairs.</summary>
        public IReadOnlyList<byte> Cc { get; }
    }

    /// <summary>
    /// An HMI "HMIMIDIP" sequence.  <see cref="Parse"/> validates the source and converts every track;
    /// <see cref="ToStandardMidi"/> assembles the General MIDI arrangement as a format-1 SMF.
    /// </summary>
    public sealed class HmpFile
    {
        /// <summary>The eight signature bytes every entry starts with.</summary>
        public const string Signature = "HMIMIDIP";
        /// <summary>This release's fixed header size; the first track header sits here.</summary>
        public const int HeaderBytes = 0x388;
        /// <summary>The table entry in front of every track: number, byte length, channel.</summary>
        public const int TrackHeaderBytes = 12;
        /// <summary>The branch record's size: offset, id, patch, loop count, cc count, pad, cc offset, two reserved.</summary>
        public const int BranchRecordBytes = 24;
        /// <summary>The device table's capacity leaves room for 38 tracks before the table starts.</summary>
        public const int MaxTrackCount = (HeaderBytes - 0x80) / 20;

        const int OffsetEndOfTracks = 0x20;
        const int OffsetTrackCount = 0x30;
        const int OffsetTimeBase = 0x34;
        const int OffsetTicksPerSecond = 0x38;
        const int OffsetSongDuration = 0x3C;
        const int OffsetPriorities = 0x40;
        const int OffsetDevices = 0x80;
        const int DeviceEntryBytes = 4;
        const int DeviceEntriesPerTrack = 5;
        const byte DeviceMarker = 0xA0;

        /// <summary>The tempo written at the start of the conductor track: 120 BPM.</summary>
        static readonly byte[] TempoEvent = { 0x00, 0xFF, 0x51, 0x03, 0x07, 0xA1, 0x20 };

        HmpFile(string label, int trackCount, int timeBase, int ticksPerSecond, int songDuration,
                HmpTrack[] tracks, byte[] source, int[] dataStart, int[] dataEnd, HmpBranch[][] branches)
        {
            Label = label;
            TrackCount = trackCount;
            TimeBase = timeBase;
            TicksPerSecond = ticksPerSecond;
            SongDuration = songDuration;
            Tracks = tracks;
            _source = source;
            _dataStart = dataStart;
            _dataEnd = dataEnd;
            _branches = branches;

            int included = 0;
            for (int i = 0; i < tracks.Length; i++)
                if (tracks[i].IsGeneralMidi) included++;
            GeneralMidiTrackCount = included;
        }

        readonly byte[] _source;
        readonly int[] _dataStart;
        readonly int[] _dataEnd;
        readonly HmpBranch[][] _branches;

        /// <summary>One track's branch table, in the order the entry carries it (empty when it has none).</summary>
        public IReadOnlyList<HmpBranch> Branches(int track)
        {
            if (track < 0 || track >= TrackCount) throw new ArgumentOutOfRangeException(nameof(track));
            return _branches[track];
        }

        /// <summary>
        /// The entry's bytes and a track's event bytes in them, for a player that reads the tracks
        /// as they are (HmiSequencer) instead of the converted Standard MIDI File.
        /// </summary>
        public byte[] SourceBytes => _source;
        public int TrackDataStart(int track) => _dataStart[track];
        public int TrackDataEnd(int track) => _dataEnd[track];


        public string Label { get; }
        public int TrackCount { get; }
        /// <summary>The SMF division to use: the HMI time base, 384 ticks per quarter note.</summary>
        public int TimeBase { get; }
        /// <summary>The HMI sequencer's ticks per second (120 in every shipped entry).</summary>
        public int TicksPerSecond { get; }
        /// <summary>The header's duration field in seconds; the track's own end is one to two seconds later.</summary>
        public int SongDuration { get; }
        public IReadOnlyList<HmpTrack> Tracks { get; }

        /// <summary>The conductor plus every track that lists General MIDI (or lists no device at all).</summary>
        public int GeneralMidiTrackCount { get; }

        /// <summary>True when there is at least one non-conductor track to export.</summary>
        public bool HasGeneralMidiArrangement => GeneralMidiTrackCount > 1;

        public static ContentResult<HmpFile> Parse(byte[] bytes, string label = "hmp")
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));

            if (bytes.Length < HeaderBytes + TrackHeaderBytes)
                return Fail(ContentError.TooShort,
                    "the entry is shorter than the " + HeaderBytes + "-byte header plus one track", label);

            if (!HasSignature(bytes))
                return Fail(ContentError.BadFormat, "the entry does not start with " + Signature, label);

            int trackCount = ReadU32(bytes, OffsetTrackCount);
            if (trackCount < 1 || trackCount > MaxTrackCount)
                return Fail(ContentError.BadHeader,
                    "the track count " + trackCount + " is outside 1.." + MaxTrackCount, label);

            int timeBase = ReadU32(bytes, OffsetTimeBase);
            if (timeBase < 1 || timeBase > 0x7FFF)
                return Fail(ContentError.BadHeader, "the time base " + timeBase + " is not a 15-bit division", label);

            int ticksPerSecond = ReadU32(bytes, OffsetTicksPerSecond);
            if (ticksPerSecond < 1)
                return Fail(ContentError.BadHeader, "the ticks-per-second field is zero", label);

            int songDuration = ReadU32(bytes, OffsetSongDuration);

            int dataEnd = ReadU32(bytes, OffsetEndOfTracks);
            if (dataEnd < HeaderBytes || dataEnd > bytes.Length)
                return Fail(ContentError.BadHeader,
                    "the end-of-tracks pointer 0x" + dataEnd.ToString("x") + " is outside the header..file range", label);

            var tracks = new HmpTrack[trackCount];
            var trackDataStart = new int[trackCount];
            var trackDataEnd = new int[trackCount];
            int position = HeaderBytes;
            for (int index = 0; index < trackCount; index++)
            {
                if (position + TrackHeaderBytes > dataEnd)
                    return Fail(ContentError.BadHeader,
                        "track " + index + ": the 12-byte header leaves the track area", label);

                int number = ReadU32(bytes, position);
                int length = ReadU32(bytes, position + 4);
                int channel = ReadU32(bytes, position + 8);

                if (number != index)
                    return Fail(ContentError.BadHeader,
                        "track " + index + ": the table says track number " + number, label);
                if (channel < 0 || channel > 15)
                    return Fail(ContentError.BadHeader,
                        "track " + index + ": channel " + channel + " is outside 0..15", label);
                if (length < TrackHeaderBytes || position > dataEnd - length)
                    return Fail(ContentError.BadHeader,
                        "track " + index + ": byte length " + length + " leaves the track area", label);

                int priority = ReadU32(bytes, OffsetPriorities + channel * 4);
                int[] devices = ReadDevices(bytes, index);

                byte[] midiEvents;
                int eventCount, noteCount;
                long ticks;
                ContentProblem problem = ReadEvents(bytes, position + TrackHeaderBytes, position + length,
                                                    index, timeBase, ticksPerSecond, false,
                                                    out midiEvents, out eventCount, out noteCount, out ticks);
                if (problem != null) return ContentResult<HmpFile>.Fail(problem);

                trackDataStart[index] = position + TrackHeaderBytes;
                trackDataEnd[index] = position + length;
                tracks[index] = new HmpTrack(index, channel, length, priority, devices,
                                             eventCount, noteCount, ticks, midiEvents);
                position += length;
            }

            if (position != dataEnd)
                return Fail(ContentError.BadHeader,
                    "the tracks end at 0x" + position.ToString("x") + ", not at the 0x" +
                    dataEnd.ToString("x") + " end pointer", label);

            // The branch table follows the tracks: one count byte per track, the 24-byte records
            // those counts sum to, then the controller lists the records point into.
            if (dataEnd + trackCount > bytes.Length)
                return Fail(ContentError.BadHeader,
                    "the branch table's " + trackCount + " track counts leave the entry", label);

            int branchTotal = 0;
            var branchCounts = new int[trackCount];
            for (int track = 0; track < trackCount; track++)
            {
                branchCounts[track] = bytes[dataEnd + track];
                branchTotal += branchCounts[track];
            }

            int branchRecord = dataEnd + trackCount;
            if (branchTotal > (bytes.Length - branchRecord) / BranchRecordBytes)
                return Fail(ContentError.BadHeader,
                    "the " + branchTotal + " branch records leave the entry", label);

            var branches = new HmpBranch[trackCount][];
            for (int track = 0; track < trackCount; track++)
            {
                branches[track] = new HmpBranch[branchCounts[track]];
                int dataLength = trackDataEnd[track] - trackDataStart[track];
                for (int k = 0; k < branchCounts[track]; k++, branchRecord += BranchRecordBytes)
                {
                    int offset = ReadU32(bytes, branchRecord);
                    int id = bytes[branchRecord + 4];
                    int patch = bytes[branchRecord + 5];
                    int loopCount = bytes[branchRecord + 6];
                    int ccCount = bytes[branchRecord + 7];
                    int ccOffset = ReadU32(bytes, branchRecord + 12);
                    if (offset < 0 || offset > dataLength)
                        return Fail(ContentError.BadHeader,
                            "track " + track + ": branch " + k + " offsets 0x" + offset.ToString("x") +
                            " outside the track's " + dataLength + " event bytes", label);
                    if (ccCount > 0xFF || ccOffset < 0 || ccOffset > bytes.Length - ccCount)
                        return Fail(ContentError.BadHeader,
                            "track " + track + ": branch " + k + "'s controller list leaves the entry", label);

                    var cc = new byte[ccCount];
                    Array.Copy(bytes, ccOffset, cc, 0, ccCount);
                    branches[track][k] = new HmpBranch(track, offset, id, patch, loopCount, ccOffset, cc);
                }
            }

            return ContentResult<HmpFile>.Success(
                new HmpFile(label, trackCount, timeBase, ticksPerSecond, songDuration, tracks,
                            bytes, trackDataStart, trackDataEnd, branches));
        }

        /// <summary>
        /// The General MIDI arrangement as a Standard MIDI File: format 1, the HMI time base as the
        /// division, the conductor's tempo (120 BPM), and one MTrk per included HMP track.
        /// </summary>
        public byte[] ToStandardMidi() => ToStandardMidi(false);

        /// <summary>
        /// The arrangement as a Standard MIDI File.  With <paramref name="keepLoopControllers"/>
        /// the two HMI loop controllers stay controller events - CC110 (loop start) and CC111
        /// (loop end), with the values the original sends - instead of the `Loop start`/`Loop end`
        /// text markers <see cref="ToStandardMidi()"/> writes; a sequencer that recognises them
        /// (MeltySynth's `IncredibleMachine` loop type) then loops where the original driver loops.
        /// Every other event is the same.
        /// </summary>
        public byte[] ToStandardMidi(bool keepLoopControllers)
        {
            if (!HasGeneralMidiArrangement)
                throw new InvalidOperationException("'" + Label + "' has no General MIDI tracks to export");

            var included = new List<HmpTrack>(GeneralMidiTrackCount);
            foreach (var track in Tracks)
                if (track.IsGeneralMidi) included.Add(track);

            var output = new List<byte>(8192);
            output.AddRange(Encoding.ASCII.GetBytes("MThd"));
            WriteBigEndian32(output, 6);
            WriteBigEndian16(output, 1);
            WriteBigEndian16(output, included.Count);
            WriteBigEndian16(output, TimeBase);

            foreach (var track in included)
            {
                byte[] events = keepLoopControllers ? LoopTrackEvents(track) : track.MidiEvents;
                var chunk = new List<byte>(events.Length + 32);
                if (track.Number == 0) chunk.AddRange(TempoEvent);

                string name = NameFor(track);
                if (name.Length > 2)
                {
                    chunk.Add(0x00);
                    chunk.Add(0xFF);
                    chunk.Add(0x03);
                    chunk.Add((byte)name.Length);
                    chunk.AddRange(Encoding.ASCII.GetBytes(name));
                }
                chunk.AddRange(events);

                output.AddRange(Encoding.ASCII.GetBytes("MTrk"));
                WriteBigEndian32(output, chunk.Count);
                output.AddRange(chunk);
            }

            return output.ToArray();
        }

        /// <summary>One track's events read again with CC110/CC111 kept as controller events.</summary>
        byte[] LoopTrackEvents(HmpTrack track)
        {
            byte[] events;
            ContentProblem problem = ReadEvents(_source, _dataStart[track.Number], _dataEnd[track.Number],
                                                track.Number, TimeBase, TicksPerSecond, true,
                                                out events, out _, out _, out _);
            if (problem != null)
                throw new InvalidOperationException("'" + Label + "': " + problem);
            return events;
        }

        /// <summary>The track name hmi2mid uses: the device letters and, for a part track, its priority.</summary>
        static string NameFor(HmpTrack track)
        {
            var text = new StringBuilder("[");
            foreach (int device in track.Devices)
            {
                char letter = DeviceLetter(device);
                if (letter != '\0') text.Append(letter);
            }
            if (track.Priority != 0 && track.Number > 0) text.Append(track.Priority);
            return text.Append(']').ToString();
        }

        static char DeviceLetter(int device)
        {
            switch (device)
            {
                case 0: return 'G';
                case 2: return 'F';
                case 3: return 'C';
                case 4: return 'M';
                case 5: return 'D';
                case 6: return 'I';
                case 7: return 'W';
                case 10: return 'U';
                default: return '\0';
            }
        }

        /// <summary>
        /// Reads one track's event stream into SMF events.  HMI waits accumulate until an event is
        /// emitted, controllers 102..119 (except the 110/111 loop markers) are dropped, and every
        /// emitted event carries an explicit status byte.
        /// </summary>
        static ContentProblem ReadEvents(byte[] bytes, int start, int end, int trackIndex,
                                         int timeBase, int ticksPerSecond, bool keepLoopControllers,
                                         out byte[] midi, out int eventCount, out int noteCount, out long ticks)
        {
            var output = new List<byte>(end - start);
            eventCount = 0;
            noteCount = 0;
            long pending = 0;
            long remainder = 0;
            long total = 0;
            int position = start;
            int lastStatus = 0;
            bool ended = false;

            while (position < end)
            {
                long wait = 0;
                int shift = 0;
                while (true)
                {
                    if (position >= end)
                    {
                        midi = null; ticks = 0;
                        return Bad(trackIndex, "a wait time runs past the track's end");
                    }
                    byte b = bytes[position++];
                    wait |= (long)(b & 0x7F) << shift;
                    shift += 7;
                    if ((b & 0x80) != 0) break;
                    if (shift > 28)
                    {
                        midi = null; ticks = 0;
                        return Bad(trackIndex, "a wait time is longer than four bytes");
                    }
                }
                pending += wait;
                total += wait;

                if (position >= end)
                {
                    midi = null; ticks = 0;
                    return Bad(trackIndex, "a wait time is not followed by an event");
                }

                int command = bytes[position];
                int data;
                if ((command & 0x80) == 0)
                {
                    if (lastStatus == 0)
                    {
                        midi = null; ticks = 0;
                        return Bad(trackIndex, "a data byte appears before any status byte");
                    }
                    command = lastStatus;
                    data = position;
                }
                else
                {
                    position++;
                    data = position;
                }

                int high = command & 0xF0;
                if (high == 0xB0)
                {
                    if (data + 1 >= end)
                    {
                        midi = null; ticks = 0;
                        return Bad(trackIndex, "a controller event is cut short");
                    }
                    int controller = bytes[data];
                    if (controller == 110 || controller == 111)
                    {
                        if (!keepLoopControllers)
                        {
                            EmitText(output, Delta(pending, ref remainder, timeBase, ticksPerSecond),
                                     controller == 110 ? "Loop start" : "Loop end");
                            pending = 0;
                            position = data + 2;
                            eventCount++;
                            continue;
                        }
                    }
                    else if (controller >= 102 && controller <= 119)
                    {
                        position = data + 2;
                        continue;
                    }
                }

                if (command == 0xFF)
                {
                    if (data + 1 >= end)
                    {
                        midi = null; ticks = 0;
                        return Bad(trackIndex, "a meta event is cut short");
                    }
                    int type = bytes[data];
                    int length = bytes[data + 1];
                    if (data + 2 + length > end)
                    {
                        midi = null; ticks = 0;
                        return Bad(trackIndex, "a meta event's payload leaves the track");
                    }

                    WriteVarLen(output, Delta(pending, ref remainder, timeBase, ticksPerSecond));
                    pending = 0;
                    output.Add(0xFF);
                    output.Add((byte)type);
                    output.Add((byte)length);
                    for (int i = 0; i < length; i++) output.Add(bytes[data + 2 + i]);
                    eventCount++;

                    if (type == 0x2F)
                    {
                        if (length != 0 || data + 2 != end)
                        {
                            midi = null; ticks = 0;
                            return Bad(trackIndex, "the end-of-track meta is not the track's last event");
                        }
                        ended = true;
                        position = end;
                        break;
                    }
                    position = data + 2 + length;
                    continue;
                }

                if (command == 0xF0)
                {
                    if (data >= end)
                    {
                        midi = null; ticks = 0;
                        return Bad(trackIndex, "a sysex event is cut short");
                    }
                    int length = bytes[data];
                    if (data + 1 + length > end)
                    {
                        midi = null; ticks = 0;
                        return Bad(trackIndex, "a sysex payload leaves the track");
                    }
                    WriteVarLen(output, Delta(pending, ref remainder, timeBase, ticksPerSecond));
                    pending = 0;
                    output.Add(0xF0);
                    output.Add((byte)length);
                    for (int i = 0; i < length; i++) output.Add(bytes[data + 1 + i]);
                    eventCount++;
                    position = data + 1 + length;
                    continue;
                }

                if (command < 0x80 || command > 0xEF)
                {
                    midi = null; ticks = 0;
                    return Bad(trackIndex, "unknown command 0x" + command.ToString("x2"));
                }

                int dataBytes = (high == 0xC0 || high == 0xD0) ? 1 : 2;
                if (data + dataBytes > end)
                {
                    midi = null; ticks = 0;
                    return Bad(trackIndex, "a channel event is cut short");
                }

                WriteVarLen(output, Delta(pending, ref remainder, timeBase, ticksPerSecond));
                pending = 0;
                output.Add((byte)command);
                for (int i = 0; i < dataBytes; i++) output.Add(bytes[data + i]);
                if (high == 0x90 && bytes[data + 1] != 0) noteCount++;
                lastStatus = command;
                eventCount++;
                position = data + dataBytes;
            }

            if (!ended)
            {
                midi = null; ticks = 0;
                return Bad(trackIndex, "the track has no end-of-track meta");
            }

            midi = output.ToArray();
            ticks = total;
            return null;
        }

        static ContentProblem Bad(int trackIndex, string message) =>
            new ContentProblem(ContentError.BadFormat, "track " + trackIndex + ": " + message);

        /// <summary>
        /// HMI ticks to SMF ticks.  At 120 BPM a quarter note is 500 000 microseconds, so the elapsed
        /// seconds scale the HMI time base by two; the remainder carries into the next delta.
        /// </summary>
        static long Delta(long ticks, ref long remainder, int timeBase, int ticksPerSecond)
        {
            long numerator = ticks * 2L * timeBase + remainder;
            long delta = numerator / ticksPerSecond;
            remainder = numerator % ticksPerSecond;
            return delta;
        }

        static void EmitText(List<byte> output, long delta, string text)
        {
            WriteVarLen(output, delta);
            output.Add(0xFF);
            output.Add(0x01);
            output.Add((byte)text.Length);
            output.AddRange(Encoding.ASCII.GetBytes(text));
        }

        static void WriteVarLen(List<byte> output, long value)
        {
            var buffer = new byte[5];
            int count = 0;
            buffer[count++] = (byte)(value & 0x7F);
            while ((value >>= 7) != 0) buffer[count++] = (byte)((value & 0x7F) | 0x80);
            for (int i = count - 1; i >= 0; i--) output.Add(buffer[i]);
        }

        static void WriteBigEndian16(List<byte> output, int value)
        {
            output.Add((byte)(value >> 8));
            output.Add((byte)value);
        }

        static void WriteBigEndian32(List<byte> output, int value)
        {
            output.Add((byte)(value >> 24));
            output.Add((byte)(value >> 16));
            output.Add((byte)(value >> 8));
            output.Add((byte)value);
        }

        static bool HasSignature(byte[] bytes)
        {
            for (int i = 0; i < Signature.Length; i++)
                if (bytes[i] != (byte)Signature[i]) return false;
            return true;
        }

        static int[] ReadDevices(byte[] bytes, int trackIndex)
        {
            var devices = new List<int>(DeviceEntriesPerTrack);
            int at = OffsetDevices + trackIndex * DeviceEntriesPerTrack * DeviceEntryBytes;
            for (int i = 0; i < DeviceEntriesPerTrack; i++)
            {
                int entry = at + i * DeviceEntryBytes;
                if (bytes[entry + 1] == DeviceMarker) devices.Add(bytes[entry]);
            }
            return devices.ToArray();
        }

        static int ReadU32(byte[] bytes, int offset) => unchecked((int)BitConverter.ToUInt32(bytes, offset));

        static ContentResult<HmpFile> Fail(ContentError code, string message, string label) =>
            ContentResult<HmpFile>.Fail(code, message, label);
    }
}
