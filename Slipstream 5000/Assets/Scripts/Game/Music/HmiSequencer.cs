// The HMI song player: the sequencer the original's sound driver runs for an .HMP entry
// (docs/formats/hmp.md, "The HMI sequencer").
//
// The transcription follows the driver's song handler and the reference reimplementation in
// NBlood's hmpplay.cpp (HMISongHandler / HMIBranchToSongLocation / HMISetTrackState):
//
//   * a track's wait is an HMI variable length number - seven bits a byte, the byte with the
//     high bit set ends it - counted in ticks at the header's ticks-per-second;
//   * controllers 109/115 set the loop count of a branch record to the byte six past the
//     controller event, 111/112 (and 117/118 for the track alone) count it down and, while it
//     is not zero (255 never counts down), loop every live track to the record's offset;
//     114 and 121 branch there; 103/104 fill the controller-restore mask; 108/110/113/116/120
//     do nothing;
//   * controller 119 calls the game's trigger callback, which is where the front end's theme
//     select lands (the driver's branch data is untouched by it until the next trigger);
//   * everything else is General MIDI and leaves through MidiOut.
//
// Only General MIDI events leave it: the notes, program changes, controllers and bends go to
// whoever listens (the SoundFont synthesizer), so the sequencing rules stay free of audio.
#nullable enable
using System;
using Slipstream.Content;

namespace Slipstream.Game
{
    /// <summary>Sends the events of an <see cref="HmpFile"/> the way the original HMI driver does.</summary>
    public sealed class HmiSequencer
    {
        /// <summary>Controller 119 values the game's callback acts on (0x10F08: <c>value &amp; 0x7f &lt; 4</c>).</summary>
        public const int TriggerValueLimit = 4;

        /// <summary>Event size including the status byte, indexed by the status' high nibble.</summary>
        static readonly int[] ChannelEventSize = { 0, 0, 0, 0, 0, 0, 0, 0, 3, 3, 3, 3, 2, 2, 3, 0 };

        /// <summary>Event size including the status byte, indexed by a 0xF_ status' low nibble.</summary>
        static readonly int[] SystemEventSize = { 0, 1, 2, 1, 0, 0, 0, 0, 2, 2, 2, 2, 2, 2, 2, 2 };

        readonly int _sampleRate;

        byte[] _data = Array.Empty<byte>();
        int _trackCount;
        int _ticksPerSecond = 120;
        int[] _channel = Array.Empty<int>();
        int[] _start = Array.Empty<int>();
        int[] _position = Array.Empty<int>();
        int[] _wait = Array.Empty<int>();
        int[] _elapsed = Array.Empty<int>();
        bool[] _live = Array.Empty<bool>();
        HmpBranch[][] _branches = Array.Empty<HmpBranch[]>();
        int[][] _loopCount = Array.Empty<int[]>();
        readonly byte[] _ccRestore = new byte[128];

        long _tickAccumulator;
        int _liveTracks;
        bool _jumped;

        public HmiSequencer(int sampleRate)
        {
            if (sampleRate < 1) throw new ArgumentOutOfRangeException(nameof(sampleRate));
            _sampleRate = sampleRate;
        }

        /// <summary>Every MIDI event the sequence plays: (channel, command, data1, data2).</summary>
        public Action<int, int, int, int>? MidiOut { get; set; }

        /// <summary>The game's trigger callback, called with controller 119's value.</summary>
        public Action<int>? Trigger { get; set; }

        /// <summary>True while a sequence has live tracks.</summary>
        public bool Playing => _liveTracks > 0;

        /// <summary>True once every track has run into its end-of-track meta.</summary>
        public bool EndOfSequence => _liveTracks == 0;

        /// <summary>Starts <paramref name="hmp"/> at the first event of every track.</summary>
        public void Play(HmpFile hmp)
        {
            if (hmp == null) throw new ArgumentNullException(nameof(hmp));

            _data = hmp.SourceBytes;
            _trackCount = hmp.TrackCount;
            _ticksPerSecond = hmp.TicksPerSecond;

            if (_channel.Length < _trackCount)
            {
                _channel = new int[_trackCount];
                _start = new int[_trackCount];
                _position = new int[_trackCount];
                _wait = new int[_trackCount];
                _elapsed = new int[_trackCount];
                _live = new bool[_trackCount];
                _branches = new HmpBranch[_trackCount][];
                _loopCount = new int[_trackCount][];
            }

            Array.Clear(_ccRestore, 0, _ccRestore.Length);
            _tickAccumulator = 0;
            _liveTracks = 0;

            for (int track = 0; track < _trackCount; track++)
            {
                _channel[track] = hmp.Tracks[track].Channel;
                _start[track] = hmp.TrackDataStart(track);
                _position[track] = _start[track];
                _elapsed[track] = 0;
                _live[track] = true;
                _liveTracks++;

                var records = hmp.Branches(track);
                var branch = new HmpBranch[records.Count];
                var loops = new int[records.Count];
                for (int i = 0; i < records.Count; i++)
                {
                    branch[i] = records[i];
                    loops[i] = records[i].LoopCount;
                }
                _branches[track] = branch;
                _loopCount[track] = loops;

                _wait[track] = ReadDelta(_data, ref _position[track]);
            }
        }

        /// <summary>Ends the sequence where it is.</summary>
        public void Stop()
        {
            _liveTracks = 0;
            _trackCount = 0;
        }

        /// <summary>
        /// Jumps every live track to the branch record of <paramref name="id"/>
        /// (HMIBranchToSongLocation, the game's 0x624F2).
        /// </summary>
        public void JumpToBranch(int id)
        {
            for (int track = 1; track < _trackCount; track++)
                if (_live[track]) JumpTrackTo(track, id);
            _jumped = true;
        }

        /// <summary>Runs the tick counter forward by <paramref name="samples"/> samples.</summary>
        public void Advance(int samples)
        {
            if (_liveTracks == 0 || samples <= 0) return;

            _tickAccumulator += (long)_ticksPerSecond * samples;
            while (_tickAccumulator >= _sampleRate && _liveTracks > 0)
            {
                _tickAccumulator -= _sampleRate;
                Tick();
            }
        }

        void Tick()
        {
            for (int track = 0; track < _trackCount && _liveTracks > 0; track++)
            {
                if (!_live[track]) continue;

                _elapsed[track]++;
                if (_elapsed[track] < _wait[track]) continue;

                // Zero waits chain: the loop is the driver's do/while.
                for (int guard = 0; guard < 65536; guard++)
                {
                    _jumped = false;
                    int size = Step(track);
                    if (!_live[track]) break;

                    _elapsed[track] = 0;
                    if (!_jumped)
                    {
                        _position[track] += size;
                        _wait[track] = ReadDelta(_data, ref _position[track]);
                    }

                    if (_wait[track] != 0) break;
                }
            }
        }

        /// <summary>Handles the event at the track's position and returns its byte size.</summary>
        int Step(int track)
        {
            int pos = _position[track];
            int command = _data[pos];
            int size = command < 0xF0 ? ChannelEventSize[command >> 4] : SystemEventSize[command & 0x0F];

            if (command == 0xFF)
            {
                int type = _data[pos + 1];
                if (type == 0x2F)
                {
                    _live[track] = false;
                    _liveTracks--;
                    return 3;
                }
                return type == 0x5F ? 5 : size;
            }

            if ((command & 0xF0) == 0xB0)
            {
                int controller = _data[pos + 1];
                int value = _data[pos + 2];
                switch (controller)
                {
                    case 103:
                        _ccRestore[value & 0x7F] = 0;
                        return size;
                    case 104:
                        _ccRestore[value & 0x7F] = 1;
                        return size;
                    case 108:
                    case 110:
                    case 113:
                    case 116:
                    case 120:
                        return size;
                    case 109:
                    case 115:
                        SetLoopCount(track, value, _data[pos + 6]);
                        return size;
                    case 111:
                    case 112:
                        LoopEnd(track, value, true);
                        return size;
                    case 114:
                        Branch(track, value, true);
                        return size;
                    case 117:
                    case 118:
                        LoopEnd(track, value, false);
                        return size;
                    case 119:
                        Trigger?.Invoke(value);
                        return size;
                    case 121:
                        Branch(track, value, false);
                        return size;
                }
            }

            if (MidiOut != null)
            {
                int channel = command & 0x0F;
                int kind = command & 0xF0;
                if (kind == 0xC0 || kind == 0xD0) MidiOut(channel, kind, _data[pos + 1], 0);
                else MidiOut(channel, kind, _data[pos + 1], _data[pos + 2]);
            }
            return size;
        }

        void SetLoopCount(int track, int id, int count)
        {
            int index = FindBranch(track, id);
            if (index >= 0) _loopCount[track][index] = count;
        }

        void LoopEnd(int track, int id, bool everyTrack)
        {
            int index = FindBranch(track, id);
            if (index < 0) return;

            int loop = _loopCount[track][index];
            if (loop != 0 && loop != 0xFF)
            {
                loop--;
                _loopCount[track][index] = loop;
            }
            if (loop == 0) return;

            if (everyTrack)
            {
                for (int t = 1; t < _trackCount; t++)
                    if (_live[t]) JumpTrackTo(t, id);
            }
            else
            {
                JumpTrackTo(track, id);
            }
            _jumped = true;
        }

        void Branch(int track, int id, bool everyTrack)
        {
            if (everyTrack)
            {
                for (int t = 1; t < _trackCount; t++)
                    if (_live[t]) JumpTrackTo(t, id);
            }
            else
            {
                JumpTrackTo(track, id);
            }
            _jumped = true;
        }

        bool JumpTrackTo(int track, int id)
        {
            int index = FindBranch(track, id);
            if (index < 0) return false;

            _position[track] = _start[track] + _branches[track][index].Offset;
            _wait[track] = ReadDelta(_data, ref _position[track]);
            _elapsed[track] = 0;
            return true;
        }

        int FindBranch(int track, int id)
        {
            var records = _branches[track];
            for (int i = 0; i < records.Length; i++)
                if (records[i].Id == id) return i;
            return -1;
        }

        /// <summary>
        /// HMIGetDeltaTime: an HMI wait - seven bits a byte, the byte with the high bit set ends it
        /// (the opposite of a Standard MIDI File's variable length number) - in ticks.  Moves
        /// <paramref name="position"/> past it.
        /// </summary>
        static int ReadDelta(byte[] data, ref int position)
        {
            int value = 0;
            int shift = 0;
            while (position < data.Length)
            {
                int b = data[position++];
                value |= (b & 0x7F) << shift;
                if ((b & 0x80) != 0) return value;
                shift += 7;
                if (shift > 28) return value;
            }
            return value;
        }
    }
}
