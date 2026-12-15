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

    /// <summary>
    /// One record of the table a .TRD appends at <see cref="TrackSlotGraph.PoolEnd"/>: the track's
    /// centreline as a linked chain of cells.  `FUN_0003AF50` (the minimap) draws the map's outline
    /// from these: a line from each cell's origin to the origin of the cell named at `+0x00`, and a
    /// second one to the cell at `+0x04` when that word is not zero (docs/race-screen.md 13.4).
    /// </summary>
    public readonly struct TrackCell
    {
        /// <summary>The record's offset in the .TRD entry.</summary>
        public int Offset { get; }
        /// <summary>+0x00: the next cell's offset, 0 at the end of the chain.</summary>
        public int Next { get; }
        /// <summary>+0x04: a second cell this one connects to, 0 = none.</summary>
        public int Branch { get; }
        /// <summary>+0x0C/+0x10/+0x14: the cell's origin, 16.16 world units.</summary>
        public TrackVector3 Origin { get; }

        public TrackCell(int offset, int next, int branch, TrackVector3 origin)
        {
            Offset = offset;
            Next = next;
            Branch = branch;
            Origin = origin;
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
        /// <summary>The centreline records appended at <see cref="PoolEnd"/> (docs/race-screen.md 13.4).</summary>
        public const int CellBytes = 0x32;

        readonly byte[] _bytes;
        readonly Dictionary<int, TrackSlot> _slots;
        readonly Dictionary<int, TrackCell> _cells;

        TrackSlotGraph(byte[] bytes, int size, int first, int last, int poolEnd, List<TrackSlot> slots,
                       List<TrackCell> cells)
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
            Cells = cells;
            _cells = new Dictionary<int, TrackCell>(cells.Count);
            foreach (var c in cells) _cells[c.Offset] = c;
        }

        /// <summary>The header's size word; equals the entry's length.</summary>
        public int Size { get; }
        public int First { get; }
        public int Last { get; }
        public int PoolEnd { get; }
        /// <summary>Every slot reachable from First or Last, ordered by offset.</summary>
        public IReadOnlyList<TrackSlot> Slots { get; }
        /// <summary>The centreline chain the minimap draws, in file order (empty when the entry has none).</summary>
        public IReadOnlyList<TrackCell> Cells { get; }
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

        public bool TryGetCell(int offset, out TrackCell cell) => _cells.TryGetValue(offset, out cell);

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
                var slot = ReadSlot(trd, at);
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

            return ContentResult<TrackSlotGraph>.Success(
                new TrackSlotGraph(trd, size, first, last, poolEnd, slots, ParseCells(trd, poolEnd)));
        }

        /// <summary>
        /// The centreline table at the pool end: `u16 count`, then `count` records of
        /// <see cref="CellBytes"/>.  All ten shipped tracks carry one (43..86 records).  A count that
        /// does not fit the entry is a broken file, and the table is then reported empty rather than
        /// half-read - the minimap simply draws no outline.
        /// </summary>
        static List<TrackCell> ParseCells(byte[] bytes, int poolEnd)
        {
            var cells = new List<TrackCell>();
            if (poolEnd <= 0 || poolEnd + 2 > bytes.Length) return cells;
            int count = U16(bytes, poolEnd);
            if (count == 0 || poolEnd + 2 + count * CellBytes > bytes.Length) return cells;
            for (int i = 0; i < count; i++)
            {
                int at = poolEnd + 2 + i * CellBytes;
                cells.Add(new TrackCell(
                    offset: at,
                    next: U16(bytes, at + 0x00),
                    branch: U16(bytes, at + 0x04),
                    origin: new TrackVector3(I32(bytes, at + 0x0C), I32(bytes, at + 0x10), I32(bytes, at + 0x14))));
            }
            return cells;
        }

        static ContentResult<TrackSlotGraph> Fail(int length, string label) =>
            ContentResult<TrackSlotGraph>.Fail(ContentError.TooShort,
                "a .TRD entry is " + length + " bytes; the header alone is " + HeaderBytes, label);

        /// <summary>True when <paramref name="offset"/> can hold a whole 0x22-byte slot inside the pool.</summary>
        public static bool IsSlotStart(byte[] bytes, int offset, int poolEnd) =>
            offset >= HeaderBytes && offset <= poolEnd && offset + SlotBytes <= bytes.Length;

        /// <summary>
        /// One slot record at <paramref name="at"/>.  The slot graph walks slots through their neighbours;
        /// the scenery groups (<see cref="TrackScenery"/>) name slots of their own, and both are the same
        /// 0x22-byte record, so both read it through here.
        /// </summary>
        public static TrackSlot ReadSlot(byte[] bytes, int at)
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
        internal static uint U32(byte[] b, int o) => (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
        internal static int I32(byte[] b, int o) => b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24);
    }

    public readonly struct TrackBox
    {
        public int Offset { get; }
        public ushort Id { get; }
        /// <summary>The vertex pool offset (relative to the .TRC) the box's panels index into.</summary>
        public ushort VertexPoolOffset { get; }
        /// <summary>
        /// The panel list offset (relative to the .TRC): 0 means the slot has no geometry and cannot be
        /// entered.  The list is u16 count + panels - see TrackGeometry.
        /// </summary>
        public ushort PanelOffset { get; }
        /// <summary>
        /// The second panel list (`box+0x06`, 0 = none): the same u16 count + panels layout as
        /// <see cref="PanelOffset"/>.  `FUN_00039a6e` walks it right after the first list with
        /// `FUN_0003872c`, whose gate is `flags & 0x15 == 0` instead of `flags & 0x05 == 0`, and it is the
        /// list the scenery lives in - NEWYORK's towers, skyline, river and bridge decks are all here
        /// (docs/formats/trc-geometry.md, "the second panel list").
        /// </summary>
        public ushort SceneryPanelOffset { get; }
        /// <summary>Six bounds in 1/64 of a 1/1024 world unit: the world bound is value * 64 / 65536.</summary>
        public short XLo { get; }
        public short XHi { get; }
        public short YLo { get; }
        public short YHi { get; }
        public short ZLo { get; }
        public short ZHi { get; }
        /// <summary>
        /// The raw word at box+0x16: the visibility gate `FUN_00039a6e` tests against the frame's view mask
        /// ([0x33EF0]) - `box+0x16 &amp; mask`, plus the 0x8 layer rule in <see cref="TrackVisibility"/>.
        /// </summary>
        public ushort Visibility { get; }

        public TrackBox(int offset, ushort id, ushort next, ushort meshOffset, ushort sceneryPanels,
                        short xLo, short xHi, short yLo, short yHi, short zLo, short zHi, ushort visibility = 0)
        {
            Offset = offset;
            Id = id;
            VertexPoolOffset = next;
            PanelOffset = meshOffset;
            SceneryPanelOffset = sceneryPanels;
            XLo = xLo;
            XHi = xHi;
            YLo = yLo;
            YHi = yHi;
            ZLo = zLo;
            ZHi = zHi;
            Visibility = visibility;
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

        /// <summary>
        /// The .TRC header is 0x0C bytes and the box table starts immediately: the first box a slot can
        /// name sits at 0x0C (NORWAY's slot 0x2C88 names it), which is where its id, pool at 0x26 and panel
        /// list at 0x70 came from - the earlier 0x12-byte header read those box fields as header words.
        /// </summary>
        public const int HeaderBytes = 0x0C;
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
            ushort visibility = offset + 0x18 <= _bytes.Length
                ? (ushort)TrackSlotGraph.U16(_bytes, offset + 0x16)
                : (ushort)0;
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
                (short)TrackSlotGraph.U16(_bytes, offset + 0x12),
                visibility));
        }

    }

    /// <summary>
    /// One scenery group in the .TRD (docs/formats/track.md, "the group table"): a variable-size record
    /// that names a run of 0x22-byte slot records, one per .TRK leaf.
    /// </summary>
    public sealed class TrackGroup
    {
        public TrackGroup(int offset, int size, int value02, int slotRunOffset, int value06, int objectOffset,
                          int raw0A, int raw0E, int raw12)
        {
            Offset = offset;
            Size = size;
            Value02 = value02;
            SlotRunOffset = slotRunOffset;
            Value06 = value06;
            ObjectOffset = objectOffset;
            Raw0A = raw0A;
            Raw0E = raw0E;
            Raw12 = raw12;
        }

        /// <summary>The record's offset in the .TRD entry.</summary>
        public int Offset { get; }
        /// <summary>The record's size at +0x00: the next record is this far on.</summary>
        public int Size { get; }
        /// <summary>
        /// The word at +0x02: an offset to a `u16 count` + count x 8-byte point table, the group's own
        /// local coordinates: `FUN_00037819` resolves every point through `FUN_000377f4` as
        /// `(i16) &lt;&lt; 6 + the group origin` before it draws anything, and a group whose word is 0 draws
        /// nothing at all.
        /// </summary>
        public int Value02 { get; }
        /// <summary>
        /// The word at +0x04: an offset to a `u16 count` + count x 0x22-byte slot records.  `FUN_000378ad`
        /// reads the second word on - for the word's value of 1 on every shipped group it draws the one
        /// slot at `+0x04 + 2`, and only when the group has neither a tree (+0x06) nor an object (+0x08).
        /// </summary>
        public int SlotRunOffset { get; }
        /// <summary>
        /// The word at +0x06: an offset to the group's scenery tree - `u16 count`, then `count` 0x18-byte
        /// nodes from +2, each with two child offsets, a value, a type and a cull box
        /// (<see cref="TrackScenery"/>).  `FUN_00037819` walks it with `FUN_0002739c` when it is not zero.
        /// </summary>
        public int Value06 { get; }
        /// <summary>
        /// The word at +0x08: an offset to a `.SHP` object record (12-byte name, position, angle, scale).
        /// `FUN_000378ad` draws it through `FUN_00037931` when the group has no tree; the port parses the
        /// record but does not draw it yet (docs/formats/track.md).
        /// </summary>
        public int ObjectOffset { get; }
        /// <summary>The dwords at +0x0A, +0x0E and +0x12 - the group's own 16.16 origin, read by FUN_00037819.</summary>
        public int Raw0A { get; }
        public int Raw0E { get; }
        public int Raw12 { get; }

        public override string ToString() => "group@0x" + Offset.ToString("x") + " (" + Size + " bytes)";
    }

    /// <summary>
    /// The .TRD's group table: the count sits at `word[+0x02]`, the records follow it and each carries
    /// its own size, so the table tiles [that offset + 2, the box pool end) exactly.  The group count
    /// equals the number of leaves in the track's .TRK, and every leaf's entry offset is a group start.
    /// </summary>
    public sealed class TrackGroupTable
    {
        public const int SlotRecordBytes = 0x22;

        TrackGroupTable(int countOffset, int poolEnd, IReadOnlyList<TrackGroup> groups, int slotRecords)
        {
            CountOffset = countOffset;
            BoxPoolEnd = poolEnd;
            Groups = groups;
            SlotRecordCount = slotRecords;
        }

        /// <summary>Where the count word lives - the value of the header's +0x02 word.</summary>
        public int CountOffset { get; }
        /// <summary>The header's +0x08 word: the end of the whole pool, so the end of the group table.</summary>
        public int BoxPoolEnd { get; }
        public IReadOnlyList<TrackGroup> Groups { get; }
        /// <summary>How many 0x22-byte slot records the groups' runs name in all.</summary>
        public int SlotRecordCount { get; }

        public static ContentResult<TrackGroupTable> Parse(byte[] trd, string label = "track groups")
        {
            if (trd == null)
                return ContentResult<TrackGroupTable>.Fail(ContentError.TooShort, "no bytes", label);
            if (trd.Length < TrackSlotGraph.HeaderBytes)
                return ContentResult<TrackGroupTable>.Fail(ContentError.TooShort,
                    "a .TRD header is " + TrackSlotGraph.HeaderBytes + " bytes; this entry is " + trd.Length,
                    label);

            int size = TrackSlotGraph.U16(trd, 0x00);
            if (size != trd.Length)
                return ContentResult<TrackGroupTable>.Fail(ContentError.SizeMismatch,
                    "the header says " + size + " bytes; the entry is " + trd.Length, label);

            int countOffset = TrackSlotGraph.U16(trd, 0x02);
            int poolEnd = TrackSlotGraph.U16(trd, 0x08);
            if (countOffset < 0x0A || countOffset + 2 > poolEnd || poolEnd > trd.Length)
                return ContentResult<TrackGroupTable>.Fail(ContentError.BadHeader,
                    "the group count at 0x" + countOffset.ToString("x") + " is outside the entry", label);

            int count = TrackSlotGraph.U16(trd, countOffset);
            var groups = new List<TrackGroup>(count);
            int at = countOffset + 2;
            int slotRecords = 0;
            for (int i = 0; i < count; i++)
            {
                if (at + 0x0C > poolEnd)
                    return ContentResult<TrackGroupTable>.Fail(ContentError.SizeMismatch,
                        "group " + i + " at 0x" + at.ToString("x") + " runs past the pool end", label);

                int size2 = TrackSlotGraph.U16(trd, at);
                if (size2 < 0x0C || at + size2 > poolEnd)
                    return ContentResult<TrackGroupTable>.Fail(ContentError.SizeMismatch,
                        "group " + i + " at 0x" + at.ToString("x") + " declares " + size2 + " bytes", label);

                var group = new TrackGroup(at, size2, TrackSlotGraph.U16(trd, at + 0x02),
                                           TrackSlotGraph.U16(trd, at + 0x04), TrackSlotGraph.U16(trd, at + 0x06),
                                           TrackSlotGraph.U16(trd, at + 0x08),
                                           (int)TrackSlotGraph.U32(trd, at + 0x0A),
                                           (int)TrackSlotGraph.U32(trd, at + 0x0E),
                                           (int)TrackSlotGraph.U32(trd, at + 0x12));
                groups.Add(group);

                if (group.SlotRunOffset != 0)
                {
                    if (group.SlotRunOffset + 2 > poolEnd)
                        return ContentResult<TrackGroupTable>.Fail(ContentError.SlotOutOfRange,
                            "group 0x" + at.ToString("x") + " names a slot run at 0x" +
                            group.SlotRunOffset.ToString("x") + ", past the pool end", label);
                    int runCount = TrackSlotGraph.U16(trd, group.SlotRunOffset);
                    if (group.SlotRunOffset + 2 + runCount * SlotRecordBytes > poolEnd)
                        return ContentResult<TrackGroupTable>.Fail(ContentError.SlotOutOfRange,
                            "group 0x" + at.ToString("x") + " names " + runCount +
                            " slot records that do not fit at 0x" + group.SlotRunOffset.ToString("x"), label);
                    slotRecords += runCount;
                }
                at += size2;
            }

            if (at != poolEnd)
                return ContentResult<TrackGroupTable>.Fail(ContentError.SizeMismatch,
                    "the group table ends at 0x" + at.ToString("x") + " but the pool ends at 0x" +
                    poolEnd.ToString("x"), label);

            return ContentResult<TrackGroupTable>.Success(
                new TrackGroupTable(countOffset, poolEnd, groups, slotRecords));
        }
    }
}
