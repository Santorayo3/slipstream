// The moving doors the original's track code finds and `FUN_0003C75C` turns into scene objects
// (docs/formats/doors.md):
//
//   * `FUN_0003C324` walks the .TRD group table.  For every group with a slot run (+0x04) it reads
//     every 0x22-byte slot record in that run (not only the one the scenery walker draws), resolves
//     the slot's box through `word[slot+2]` and scans the box's **first** panel list (+0x04).
//   * A panel with flag bit 0x20 (the shipped doors all carry 0x21) is a door.  The table holds at
//     most 8 records of 0x64 bytes at 0x339A6, with the count at 0x339A4.
//   * The geometry is the panel's four corners: half-width = |c1-c0|/2, half-height = |c3-c0|/2,
//     centre = (c0+c2)/2 + slot origin, a 2.14 basis whose row 2 is the normal's horizontal
//     direction and whose row 1 is world up, and a movement axis snapped to +-Y when the c0-c3 edge
//     is mostly vertical (otherwise horizontal).  The record's +0x5E..62 stores the negated axis;
//     the two stops are centre + axis*1.9375H (+0x24) and the midpoint of that and the centre
//     (+0x30, the starting point).  The animation callback is transcribed in RaceDoors.
//   * `FUN_0003C813` builds the draw template from the record's half extents: when +0x60 (motionY)
//     is zero the two extents are swapped, then each is reduced to the template pool's 1/64 unit
//     ((value >> 6) << 6).  The drawn quad is those extents around the object's position.
//   * `FUN_0003C22A` clips the draw against the camera-space plane through record +0x18 (PointC)
//     with normal -storedAxis, keeping the side the motion does not enter.  For TOKYO that is the
//     tunnel ceiling: the panel is cut exactly at the ceiling instead of poking through it.
//
// Everything here is read from the same two files the track renderer already parses; the caller
// parses the boxes of the group-run slots (`BoxOffsets`) so geometry.Boxes holds every door box.
using System;
using System.Collections.Generic;

namespace Slipstream.Content
{
    /// <summary>One moving door: the panel's corners in world 16.16 and the original's record fields.</summary>
    public sealed class TrackDoor
    {
        public TrackDoor(int index, int panelOffset, int slotOffset, int boxOffset, int neighbourSlotOffset,
                         int visibility, TrackVector3 center, TrackVector3 sourceOrigin,
                         int halfWidth, int halfHeight,
                         int[] basis, int motionX, int motionY, int motionZ,
                         TrackVector3 pointC, TrackVector3 stopA, TrackVector3 start)
        {
            Index = index;
            PanelOffset = panelOffset;
            SlotOffset = slotOffset;
            BoxOffset = boxOffset;
            NeighbourSlotOffset = neighbourSlotOffset;
            Visibility = visibility;
            Center = center;
            SourceOrigin = sourceOrigin;
            HalfWidth = halfWidth;
            HalfHeight = halfHeight;
            Basis = basis;
            MotionX = motionX;
            MotionY = motionY;
            MotionZ = motionZ;
            PointC = pointC;
            StopA = stopA;
            Start = start;
        }

        /// <summary>Position in the door table (0..7).</summary>
        public int Index { get; }
        /// <summary>The .TRC panel offset (`FUN_0003C324`'s `0x3C710`).</summary>
        public int PanelOffset { get; }
        /// <summary>The .TRD slot record offset the panel belongs to.</summary>
        public int SlotOffset { get; }
        /// <summary>The .TRC box offset the slot names.</summary>
        public int BoxOffset { get; }
        /// <summary>The slot named by the panel's neighbour link (+0x14), or 0 when none matched.</summary>
        public int NeighbourSlotOffset { get; }
        /// <summary>The source box's visibility word (+0x16).</summary>
        public int Visibility { get; }
        /// <summary>The door's centre (c0+c2)/2 + slot origin, 16.16.</summary>
        public TrackVector3 Center { get; }
        /// <summary>The source slot's origin (the sector that owns the door; its scene-node callback is the flipped 0x3C2EA).</summary>
        public TrackVector3 SourceOrigin { get; }
        /// <summary>Record +0x3C: |c1-c0|/2 in 16.16.</summary>
        public int HalfWidth { get; }
        /// <summary>Record +0x48: |c3-c0|/2 in 16.16.</summary>
        public int HalfHeight { get; }
        /// <summary>
        /// The template half extent on local X (`FUN_0003C813`): for horizontal doors (+0x60 == 0)
        /// the two record extents are exchanged; either way the template pool stores 1/64 units
        /// (`(value >> 6) << 6`).
        /// </summary>
        public int TemplateHalfWidth => QuantizeTemplate(MotionY == 0 ? HalfHeight : HalfWidth);
        /// <summary>The template half extent on local Y (`FUN_0003C813`).</summary>
        public int TemplateHalfHeight => QuantizeTemplate(MotionY == 0 ? HalfWidth : HalfHeight);
        /// <summary>
        /// Record +0x4C: nine 2.14 words, row-major; row 0 = (n.z, 0, -n.x), row 1 = world up,
        /// row 2 = the panel normal's horizontal direction.
        /// </summary>
        public int[] Basis { get; }
        /// <summary>Record +0x5E/+0x60/+0x62: the 2.14 axis used when state is 0 (the negation of the edge axis).</summary>
        public int MotionX { get; }
        public int MotionY { get; }
        public int MotionZ { get; }
        /// <summary>Record +0x18: centre + motion * half-height.</summary>
        public TrackVector3 PointC { get; }
        /// <summary>Record +0x24: the far stop, centre + motion * (2H - H/16).</summary>
        public TrackVector3 StopA { get; }
        /// <summary>Record +0x30: the starting stop, average of <see cref="StopA"/> and <see cref="Center"/>.</summary>
        public TrackVector3 Start { get; }

        public override string ToString() =>
            "door " + Index + " panel@0x" + PanelOffset.ToString("x") + " slot@0x" + SlotOffset.ToString("x");

        static int QuantizeTemplate(int halfExtent) => (halfExtent >> 6) << 6;
    }

    /// <summary>The door table (`FUN_0003C324`'s scan of the .TRD group slots and their boxes).</summary>
    public sealed class TrackDoorTable
    {
        public const int MaxDoors = 8;
        public const int RecordBytes = 0x64;
        public const int DoorFlag = 0x20;

        TrackDoorTable(IReadOnlyList<TrackDoor> doors) { Doors = doors; }

        public IReadOnlyList<TrackDoor> Doors { get; }

        /// <summary>
        /// Every box offset named by a slot in a group's slot run.  <see cref="TrackGeometry.Parse"/>
        /// is given this list too, because the door scan reaches slots the driving graph and the
        /// first-slot scenery walker do not.
        /// </summary>
        public static ContentResult<List<int>> BoxOffsets(byte[] trd, string label = "track doors")
        {
            var offsets = new List<int>();
            var table = TrackGroupTable.Parse(trd, label);
            if (!table.Ok) return ContentResult<List<int>>.Fail(table.Problem);
            foreach (var group in table.Value.Groups)
            {
                if (group.SlotRunOffset == 0) continue;
                int run = group.SlotRunOffset;
                int count = TrackSlotGraph.U16(trd, run);
                for (int i = 0; i < count; i++)
                {
                    var slot = TrackSlotGraph.ReadSlot(trd, run + 2 + i * TrackSlotGraph.SlotBytes);
                    if (slot.BoxOffset != 0 && !offsets.Contains(slot.BoxOffset)) offsets.Add(slot.BoxOffset);
                }
            }
            return ContentResult<List<int>>.Success(offsets);
        }

        public static ContentResult<TrackDoorTable> Parse(byte[] trd, TrackGeometry geometry,
                                                          string label = "track doors")
        {
            if (trd == null) throw new ArgumentNullException(nameof(trd));
            if (geometry == null) throw new ArgumentNullException(nameof(geometry));

            var table = TrackGroupTable.Parse(trd, label);
            if (!table.Ok) return ContentResult<TrackDoorTable>.Fail(table.Problem);

            var doors = new List<TrackDoor>();
            foreach (var group in table.Value.Groups)
            {
                if (group.SlotRunOffset == 0) continue;
                int run = group.SlotRunOffset;
                int slotCount = TrackSlotGraph.U16(trd, run);
                for (int s = 0; s < slotCount && doors.Count < MaxDoors; s++)
                {
                    int slotOffset = run + 2 + s * TrackSlotGraph.SlotBytes;
                    var slot = TrackSlotGraph.ReadSlot(trd, slotOffset);
                    if (slot.BoxOffset == 0) continue;

                    TrackBoxGeometry box;
                    if (!geometry.Boxes.TryGetValue(slot.BoxOffset, out box)) continue;

                    for (int p = 0; p < box.Panels.Count && doors.Count < MaxDoors; p++)
                    {
                        var panel = box.Panels[p];
                        if ((panel.Flags & DoorFlag) == 0) continue;
                        if (panel.Indices.Count < 4)
                            return ContentResult<TrackDoorTable>.Fail(ContentError.BadFormat,
                                "door panel 0x" + panel.Offset.ToString("x") + " has " + panel.Indices.Count +
                                " corners", label);
                        if (panel.Indices[0] < 0 || panel.Indices[0] >= box.Pool.Count ||
                            panel.Indices[1] < 0 || panel.Indices[1] >= box.Pool.Count ||
                            panel.Indices[2] < 0 || panel.Indices[2] >= box.Pool.Count ||
                            panel.Indices[3] < 0 || panel.Indices[3] >= box.Pool.Count)
                            return ContentResult<TrackDoorTable>.Fail(ContentError.BoxOutOfRange,
                                "door panel 0x" + panel.Offset.ToString("x") + " names a vertex outside its box pool",
                                label);

                        var v0 = Corner(box, panel.Indices[0]);
                        var v1 = Corner(box, panel.Indices[1]);
                        var v2 = Corner(box, panel.Indices[2]);
                        var v3 = Corner(box, panel.Indices[3]);

                        int halfWidth = (int)(Distance(v1, v0) >> 1);
                        int halfHeight = (int)(Distance(v3, v0) >> 1);
                        var center = new TrackVector3(
                            ((v0.RawX + v2.RawX) >> 1) + slot.Origin.RawX,
                            ((v0.RawY + v2.RawY) >> 1) + slot.Origin.RawY,
                            ((v0.RawZ + v2.RawZ) >> 1) + slot.Origin.RawZ);

                        int nx, ny, nz;
                        Normalize2_14(panel.NormalX, 0, panel.NormalZ, out nx, out ny, out nz);
                        var basis = new[]
                        {
                            nz, 0, -nx,
                            0, 0x4000, 0,
                            nx, 0, nz,
                        };

                        int ax, ay, az;
                        EdgeAxis(v0.RawX - v3.RawX, v0.RawY - v3.RawY, v0.RawZ - v3.RawZ, out ax, out ay, out az);
                        int mx = -ax, my = -ay, mz = -az;

                        var pointC = Add(center, Scale(mx, my, mz, halfHeight));
                        int farScalar = (halfHeight << 1) - (halfHeight >> 4);
                        var stopA = Add(center, Scale(mx, my, mz, farScalar));
                        var start = new TrackVector3(
                            (stopA.RawX + center.RawX) >> 1,
                            (stopA.RawY + center.RawY) >> 1,
                            (stopA.RawZ + center.RawZ) >> 1);

                        int neighbour = 0;
                        for (int k = 0; k < 3; k++)
                        {
                            int mesh = k == 0 ? slot.NeighbourMesh0
                                     : k == 1 ? slot.NeighbourMesh1 : slot.NeighbourMesh2;
                            if (mesh != panel.Offset) continue;
                            neighbour = slot.Neighbour(k);
                            break;
                        }

                        doors.Add(new TrackDoor(doors.Count, panel.Offset, slotOffset, slot.BoxOffset,
                            neighbour, box.Visibility, center, slot.Origin, halfWidth, halfHeight, basis, mx, my, mz,
                            pointC, stopA, start));
                    }
                }
            }
            return ContentResult<TrackDoorTable>.Success(new TrackDoorTable(doors));
        }

        static TrackVector3 Corner(TrackBoxGeometry box, int index)
        {
            TrackPoint v = box.Pool.Vertices[index];
            return new TrackVector3(v.X << 6, v.Y << 6, v.Z << 6);
        }

        static long Distance(TrackVector3 a, TrackVector3 b)
        {
            long dx = (long)a.RawX - b.RawX;
            long dy = (long)a.RawY - b.RawY;
            long dz = (long)a.RawZ - b.RawZ;
            return Isqrt(dx * dx + dy * dy + dz * dz);
        }

        static long Isqrt(long value)
        {
            if (value <= 0) return 0;
            long x = (long)Math.Sqrt(value);
            while ((x + 1) * (x + 1) <= value) x++;
            while (x * x > value) x--;
            return x;
        }

        static void Normalize2_14(int x, int y, int z, out int nx, out int ny, out int nz)
        {
            double length = Math.Sqrt((double)x * x + (double)y * y + (double)z * z);
            if (length <= 0)
            {
                nx = ny = nz = 0;
                return;
            }
            if (Math.Abs(length - 0x4000) < 1e-9)
            {
                nx = x;
                ny = y;
                nz = z;
                return;
            }
            double scale = 0x4000 / length;
            nx = (int)Math.Round(x * scale, MidpointRounding.AwayFromZero);
            ny = (int)Math.Round(y * scale, MidpointRounding.AwayFromZero);
            nz = (int)Math.Round(z * scale, MidpointRounding.AwayFromZero);
        }

        static void EdgeAxis(int dx, int dy, int dz, out int ax, out int ay, out int az)
        {
            int nx, ny, nz;
            Normalize2_14(dx, dy, dz, out nx, out ny, out nz);
            if (ny >= 0x3000)
            {
                ax = 0; ay = 0x4000; az = 0;
                return;
            }
            if (ny <= -0x3000)
            {
                ax = 0; ay = -0x4000; az = 0;
                return;
            }
            Normalize2_14(nx, 0, nz, out ax, out ay, out az);
        }

        static TrackVector3 Scale(int x, int y, int z, int scalar) =>
            new TrackVector3((int)(((long)x * scalar) >> 14), (int)(((long)y * scalar) >> 14),
                             (int)(((long)z * scalar) >> 14));

        static TrackVector3 Add(TrackVector3 a, TrackVector3 b) =>
            new TrackVector3(a.RawX + b.RawX, a.RawY + b.RawY, a.RawZ + b.RawZ);
    }
}
