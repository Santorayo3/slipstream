// The track's two gameplay files inside the archive (docs/formats/track.md):
//
//   .TRD  the slot graph: a header, then 0x22-byte slot records reached through the graph
//   .TRC  the box table (slot+0x02 indexes it) followed by the geometry (Tier B)
//
// Both are used from the file's own offsets: a slot neighbour is an offset into the .TRD entry, a
// box reference is an offset into the .TRC entry.  The walk below is the exact rule the recorded
// NORWAY route came out of, so the reader's proof is a route that matches the running game rather
// than a plausible-looking graph.
using System;
using System.Collections.Generic;

namespace Slipstream.Content
{
    public readonly struct TrackVector3
    {
        /// <summary>16.16 fixed point, the .TRD's own representation.</summary>
        public readonly int RawX, RawY, RawZ;

        public TrackVector3(int x, int y, int z)
        {
            RawX = x;
            RawY = y;
            RawZ = z;
        }

        public float X => RawX / 65536f;
        public float Y => RawY / 65536f;
        public float Z => RawZ / 65536f;

        public override string ToString() => "(" + X.ToString("F3") + ", " + Y.ToString("F3") + ", " + Z.ToString("F3") + ")";
    }

    public readonly struct TrackSlot
    {
        /// <summary>The record's offset in the .TRD entry - what the graph stores and what a driver record carries.</summary>
        public int Offset { get; }
        /// <summary>0..5 in the shipped tracks; selects the box behaviour.</summary>
        public int Type { get; }
        /// <summary>An offset into the .TRC entry (meaningful when the slot is enterable).</summary>
        public int BoxOffset { get; }
        public int Neighbour0 { get; }
        public int Neighbour1 { get; }
        public int Neighbour2 { get; }
        public int NeighbourMesh0 { get; }
        public int NeighbourMesh1 { get; }
        public int NeighbourMesh2 { get; }
        public TrackVector3 Origin { get; }
        public int TrailingOffset { get; }
        public ushort Flags { get; }

        public TrackSlot(int offset, int type, int boxOffset, int n0, int nm0, int n1, int nm1, int n2,
                         int nm2, TrackVector3 origin, int trailingOffset, ushort flags)
        {
            Offset = offset;
            Type = type;
            BoxOffset = boxOffset;
            Neighbour0 = n0;
            Neighbour1 = n1;
            Neighbour2 = n2;
            NeighbourMesh0 = nm0;
            NeighbourMesh1 = nm1;
            NeighbourMesh2 = nm2;
            Origin = origin;
            TrailingOffset = trailingOffset;
            Flags = flags;
        }

        public int Neighbour(int index)
        {
            switch (index)
            {
                case 0: return Neighbour0;
                case 1: return Neighbour1;
                case 2: return Neighbour2;
                default: throw new ArgumentOutOfRangeException(nameof(index));
            }
        }
    }

    public sealed class TrackRoute
    {
        public TrackRoute(List<int> slots, bool closed)
        {
            Slots = slots;
            Closed = closed;
        }

        /// <summary>The slot offsets in the order the walk visits them.</summary>
        public IReadOnlyList<int> Slots { get; }
        /// <summary>True when the walk came back to the first slot.</summary>
        public bool Closed { get; }

        public string ToHexList()
        {
            var parts = new string[Slots.Count];
            for (int i = 0; i < Slots.Count; i++) parts[i] = Slots[i].ToString("x4");
            return string.Join(",", parts);
        }
    }

    public sealed class TrackSlotGraph
    {
        public const int SlotBytes = 0x22;
        public const int HeaderBytes = 0x12;
        public const int FormatWord = 0x000A;

        readonly byte[] _bytes;
        readonly Dictionary<int, TrackSlot> _slots;

        TrackSlotGraph(byte[] bytes, int size, int first, int last, int poolEnd, List<TrackSlot> slots)
        {
            _bytes = bytes;
            Size = size;
            First = first;
            Last = last;
            PoolEnd = poolEnd;
            var ordered = new List<TrackSlot>(slots);
            ordered.Sort((a, b) => a.Offset.CompareTo(b.Offset));
            Slots = ordered;
            _slots = new Dictionary<int, TrackSlot>(slots.Count);
            foreach (var s in slots) _slots.Add(s.Offset, s);
        }

        /// <summary>The header's size word; equals the entry's length.</summary>
        public int Size { get; }
        public int First { get; }
        public int Last { get; }
        public int PoolEnd { get; }
        /// <summary>Every slot reachable from First or Last, ordered by offset.</summary>
        public IReadOnlyList<TrackSlot> Slots { get; }
        /// <summary>The four header words at 0x0A..0x11 that are not decoded yet.</summary>
        public ushort HeaderA => (ushort)U16(_bytes, 0x0A);
        public ushort HeaderB => (ushort)U16(_bytes, 0x0C);
        public ushort HeaderC => (ushort)U16(_bytes, 0x0E);
        public ushort HeaderD => (ushort)U16(_bytes, 0x10);

        public bool TryGet(int offset, out TrackSlot slot) => _slots.TryGetValue(offset, out slot);

        public TrackSlot SlotAt(int offset)
        {
            TrackSlot slot;
            if (!_slots.TryGetValue(offset, out slot))
                throw new ArgumentException("no slot at 0x" + offset.ToString("x") + " in this graph", nameof(offset));
            return slot;
        }

        public static ContentResult<TrackSlotGraph> Parse(byte[] trd, string label = "track.trd")
        {
            if (trd == null) throw new ArgumentNullException(nameof(trd));
            if (trd.Length < HeaderBytes) return Fail(trd.Length, label);
            int size = U16(trd, 0x00);
            int format = U16(trd, 0x02);
            int first = U16(trd, 0x04);
            int last = U16(trd, 0x06);
            int poolEnd = U16(trd, 0x08);

            if (size != trd.Length)
                return ContentResult<TrackSlotGraph>.Fail(ContentError.SizeMismatch,
                    "the header says " + size + " bytes, the entry is " + trd.Length, label);
            if (format != FormatWord)
                return ContentResult<TrackSlotGraph>.Fail(ContentError.BadFormat,
                    "the header's format word is 0x" + format.ToString("x") + ", expected 0x" + FormatWord.ToString("x"), label);
            if (poolEnd > trd.Length || poolEnd < HeaderBytes)
                return ContentResult<TrackSlotGraph>.Fail(ContentError.BadHeader,
                    "the slot pool ends at 0x" + poolEnd.ToString("x") + ", outside this " + trd.Length + "-byte entry", label);
            if (!IsSlotStart(trd, first, poolEnd))
                return ContentResult<TrackSlotGraph>.Fail(ContentError.BadHeader,
                    "the first slot offset 0x" + first.ToString("x") + " is not a slot inside the pool", label);
            if (!IsSlotStart(trd, last, poolEnd))
                return ContentResult<TrackSlotGraph>.Fail(ContentError.BadHeader,
                    "the last slot offset 0x" + last.ToString("x") + " is not a slot inside the pool", label);

            var slots = new List<TrackSlot>();
            var seen = new HashSet<int>();
            var pending = new Stack<int>();
            pending.Push(first);
            pending.Push(last);
            while (pending.Count > 0)
            {
                int at = pending.Pop();
                if (!seen.Add(at)) continue;
                var slot = ParseSlot(trd, at);
                slots.Add(slot);
                for (int k = 0; k < 3; k++)
                {
                    int next = slot.Neighbour(k);
                    if (next == 0 || seen.Contains(next)) continue;
                    if (!IsSlotStart(trd, next, poolEnd))
                        return ContentResult<TrackSlotGraph>.Fail(ContentError.SlotOutOfRange,
                            "slot 0x" + at.ToString("x") + "'s neighbour " + k + " points at 0x" +
                            next.ToString("x") + ", outside the pool [0x" + HeaderBytes.ToString("x") + "..0x" +
                            poolEnd.ToString("x") + "]", label);
                    pending.Push(next);
                }
            }

            return ContentResult<TrackSlotGraph>.Success(new TrackSlotGraph(trd, size, first, last, poolEnd, slots));
        }

        static ContentResult<TrackSlotGraph> Fail(int length, string label) =>
            ContentResult<TrackSlotGraph>.Fail(ContentError.TooShort,
                "a .TRD entry is " + length + " bytes; the header alone is " + HeaderBytes, label);

        static bool IsSlotStart(byte[] bytes, int offset, int poolEnd) =>
            offset >= HeaderBytes && offset <= poolEnd && offset + SlotBytes <= bytes.Length;

        static TrackSlot ParseSlot(byte[] bytes, int at)
        {
            return new TrackSlot(
                offset: at,
                type: U16(bytes, at + 0x00),
                boxOffset: U16(bytes, at + 0x02),
                n0: U16(bytes, at + 0x04), nm0: U16(bytes, at + 0x06),
                n1: U16(bytes, at + 0x08), nm1: U16(bytes, at + 0x0A),
                n2: U16(bytes, at + 0x0C), nm2: U16(bytes, at + 0x0E),
                origin: new TrackVector3(I32(bytes, at + 0x12), I32(bytes, at + 0x16), I32(bytes, at + 0x1A)),
                trailingOffset: U16(bytes, at + 0x1E),
                flags: (ushort)U16(bytes, at + 0x20));
        }

        /// <summary>
        /// The lap a driver walks: from First, take the unused neighbour whose direction best matches
        /// the current heading (a visited candidate is penalised by 0.5).  This is the rule
        /// tools/formats/track-read.ps1 uses, and the route it produced was checked against the
        /// running game's own walk.
        /// </summary>
        public TrackRoute WalkRoute()
        {
            var walk = new List<int>();
            int current = First, previous = Last;
            bool closed = false;

            for (int step = 0; step < 256; step++)
            {
                walk.Add(current);
                var here = SlotAt(current).Origin;
                var back = SlotAt(previous).Origin;
                double hx = here.X - back.X, hz = here.Z - back.Z;
                double hn = Math.Sqrt(hx * hx + hz * hz);
                if (hn > 0) { hx /= hn; hz /= hn; }

                int best = 0;
                double bestDot = -2.0;
                var slot = SlotAt(current);
                for (int k = 0; k < 3; k++)
                {
                    int candidate = slot.Neighbour(k);
                    if (candidate == 0 || candidate == previous) continue;
                    TrackSlot candidateSlot;
                    if (!_slots.TryGetValue(candidate, out candidateSlot)) continue;
                    double cx = candidateSlot.Origin.X - here.X;
                    double cz = candidateSlot.Origin.Z - here.Z;
                    double cn = Math.Sqrt(cx * cx + cz * cz);
                    if (cn <= 0) continue;
                    double dot = (cx * hx + cz * hz) / cn;
                    if (walk.Contains(candidate)) dot -= 0.5;
                    if (dot > bestDot) { bestDot = dot; best = candidate; }
                }

                if (best == 0) break;
                if (best == First) { closed = true; break; }
                previous = current;
                current = best;
            }

            return new TrackRoute(walk, closed);
        }

        /// <summary>Cross-checks the graph against a box table of <paramref name="boxTableLength"/> bytes.</summary>
        public ContentResult<int> Validate(int boxTableLength)
        {
            foreach (var slot in Slots)
            {
                if (slot.BoxOffset != 0 && slot.Type != 0 && slot.BoxOffset + TrackBoxTable.BoxBytes > boxTableLength)
                    return ContentResult<int>.Fail(ContentError.BoxOutOfRange,
                        "slot 0x" + slot.Offset.ToString("x") + " refers to a box at 0x" +
                        slot.BoxOffset.ToString("x") + ", outside the " + boxTableLength + "-byte .TRC entry");
            }
            return ContentResult<int>.Success(Slots.Count);
        }

        internal static int U16(byte[] b, int o) => b[o] | (b[o + 1] << 8);
        internal static int I32(byte[] b, int o) => b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24);
    }

    public readonly struct TrackBox
    {
        public int Offset { get; }
        public ushort Id { get; }
        public ushort Next { get; }
        /// <summary>0 means the slot has no geometry and cannot be entered.</summary>
        public ushort MeshOffset { get; }
        public ushort Unknown6 { get; }
        /// <summary>Six bounds in 1/64 of a 1/1024 world unit: the world bound is value * 64 / 65536.</summary>
        public short XLo { get; }
        public short XHi { get; }
        public short YLo { get; }
        public short YHi { get; }
        public short ZLo { get; }
        public short ZHi { get; }

        public TrackBox(int offset, ushort id, ushort next, ushort meshOffset, ushort unknown6,
                        short xLo, short xHi, short yLo, short yHi, short zLo, short zHi)
        {
            Offset = offset;
            Id = id;
            Next = next;
            MeshOffset = meshOffset;
            Unknown6 = unknown6;
            XLo = xLo;
            XHi = xHi;
            YLo = yLo;
            YHi = yHi;
            ZLo = zLo;
            ZHi = zHi;
        }

        public float WorldXLo => XLo * 64f / 65536f;
        public float WorldXHi => XHi * 64f / 65536f;
        public float WorldYLo => YLo * 64f / 65536f;
        public float WorldYHi => YHi * 64f / 65536f;
        public float WorldZLo => ZLo * 64f / 65536f;
        public float WorldZHi => ZHi * 64f / 65536f;
    }

    public sealed class TrackBoxTable
    {
        public const int BoxBytes = 0x14;
        public const int HeaderBytes = 0x12;
        public const int FormatWord = 0x000A;

        readonly byte[] _bytes;

        TrackBoxTable(byte[] bytes, int size, int format, int boxPoolEnd)
        {
            _bytes = bytes;
            Size = size;
            Format = format;
            BoxPoolEnd = boxPoolEnd;
        }

        public int Size { get; }
        public int Format { get; }
        /// <summary>The end of the box table inside the entry; the geometry follows it.</summary>
        public int BoxPoolEnd { get; }

        public static ContentResult<TrackBoxTable> Parse(byte[] trc, string label = "track.trc")
        {
            if (trc == null) throw new ArgumentNullException(nameof(trc));
            if (trc.Length < HeaderBytes)
                return ContentResult<TrackBoxTable>.Fail(ContentError.TooShort,
                    "a .TRC entry is " + trc.Length + " bytes; the header alone is " + HeaderBytes, label);
            int size = TrackSlotGraph.U16(trc, 0x00);
            int format = TrackSlotGraph.U16(trc, 0x06);
            int poolEnd = TrackSlotGraph.U16(trc, 0x08);
            if (size != trc.Length)
                return ContentResult<TrackBoxTable>.Fail(ContentError.SizeMismatch,
                    "the header says " + size + " bytes, the entry is " + trc.Length, label);
            // The word at +0x06 is 0x000A on nine tracks and 0x2EEA on HAWAII, whose boxes parse with
            // the same layout, so it is recorded and not gated on (docs/formats/track.md).
            if (poolEnd < HeaderBytes || poolEnd > trc.Length)
                return ContentResult<TrackBoxTable>.Fail(ContentError.BoxOutOfRange,
                    "the box pool ends at 0x" + poolEnd.ToString("x") + ", outside this " + trc.Length + "-byte entry", label);
            return ContentResult<TrackBoxTable>.Success(new TrackBoxTable(trc, size, format, poolEnd));
        }

        public bool Contains(int offset) => offset >= HeaderBytes && offset + BoxBytes <= _bytes.Length;

        public ContentResult<TrackBox> BoxAt(int offset)
        {
            if (!Contains(offset))
                return ContentResult<TrackBox>.Fail(ContentError.BoxOutOfRange,
                    "a box at 0x" + offset.ToString("x") + " is outside the " + _bytes.Length + "-byte entry");
            return ContentResult<TrackBox>.Success(new TrackBox(
                offset,
                (ushort)TrackSlotGraph.U16(_bytes, offset + 0x00),
                (ushort)TrackSlotGraph.U16(_bytes, offset + 0x02),
                (ushort)TrackSlotGraph.U16(_bytes, offset + 0x04),
                (ushort)TrackSlotGraph.U16(_bytes, offset + 0x06),
                (short)TrackSlotGraph.U16(_bytes, offset + 0x08),
                (short)TrackSlotGraph.U16(_bytes, offset + 0x0A),
                (short)TrackSlotGraph.U16(_bytes, offset + 0x0C),
                (short)TrackSlotGraph.U16(_bytes, offset + 0x0E),
                (short)TrackSlotGraph.U16(_bytes, offset + 0x10),
                (short)TrackSlotGraph.U16(_bytes, offset + 0x12)));
        }

        /// <summary>Follows the sibling chain from one box, stopping on a cycle or a bad offset.</summary>
        public ContentResult<List<int>> WalkSiblings(int firstOffset, int limit = 4096)
        {
            var chain = new List<int>();
            var seen = new HashSet<int>();
            int at = firstOffset;
            while (at != 0)
            {
                if (!Contains(at))
                    return ContentResult<List<int>>.Fail(ContentError.BoxOutOfRange,
                        "the box chain reaches 0x" + at.ToString("x") + ", outside the entry");
                if (!seen.Add(at))
                    return ContentResult<List<int>>.Fail(ContentError.BoxOutOfRange,
                        "the box chain loops at 0x" + at.ToString("x"));
                chain.Add(at);
                if (chain.Count > limit)
                    return ContentResult<List<int>>.Fail(ContentError.BoxOutOfRange,
                        "the box chain did not end within " + limit + " records");
                at = BoxAt(at).Value.Next;
            }
            return ContentResult<List<int>>.Success(chain);
        }
    }
}
