// The track's gameplay graph at run time (docs/formats/track.md): the slot records, the box table
// and the game's own containment arithmetic.
//
// This is the Tier A half of a track.  The presentation half (the panel mesh, the scenery tree)
// lives in Slipstream.Game; nothing here knows about meshes or Unity.
//
// The arithmetic is FUN_00038524's, measured rather than guessed:
//
//   * a slot record is 0x22 bytes and its box is named by the u16 at +0x02;
//   * a box owns six i16 bounds (+0x08 .. +0x12) in 1/64 of a 1/1024 world unit, so the box's
//     raw 16.16 limit is (short)bound << 6;
//   * the position is made relative to the slot's own 16.16 origin (+0x12/+0x16/+0x1A) and must
//     sit inside all three bounds; a box whose +0x04 word is zero has no geometry and cannot be
//     entered.
//   * after the bounds, FUN_00038524 tests the eye against every panel of the box's first list
//     whose flags lack 0x40: the signed distance from the panel's first pool corner along its
//     normal must be at least -256 (16.16 units, -1/256 world).  This is the plane test that hands
//     an overlapping box's slot over to its neighbour while the bounds still overlap.
using System;
using System.Collections.Generic;
using Slipstream.Content;

namespace Slipstream.Sim
{
    /// <summary>
    /// One slot's portal connection: the panel record at <see cref="PanelOffset"/> in the from-slot's
    /// box names the neighbour slot, and its quad is the opening through which FUN_00039e67 recursively
    /// draws that neighbour (slot+0x06/+0x0A/+0x0E are the portal panel offsets of the three neighbours).
    /// </summary>
    public sealed class TrackPortal
    {
        public TrackPortal(int fromSlot, int toSlot, int panelOffset, TrackVector3[] corners)
        {
            FromSlot = fromSlot;
            ToSlot = toSlot;
            PanelOffset = panelOffset;
            Corners = corners;
        }

        public int FromSlot { get; }
        public int ToSlot { get; }
        public int PanelOffset { get; }
        /// <summary>The portal quad's world corners in raw 16.16 units.</summary>
        public TrackVector3[] Corners { get; }
    }

    /// <summary>One track's slot graph and boxes, in the game's own integer units.</summary>
    public sealed class TrackModel
    {
        /// <summary>Slot record size, 0x22 bytes (docs/formats/track.md).</summary>
        public const int SlotBytes = 0x22;

        /// <summary>
        /// The first eight bytes of the refuel tunnel's surface name: `FUN_0003d568` compares the
        /// material's first dword with "REFU" (`0x55464552`) and the second with "EL 3"
        /// (`0x33204c45`), i.e. the runtime name's prefix "REFUEL 3".
        /// </summary>
        public const string RefuelNamePrefix = "REFUEL 3";

        static readonly IReadOnlyList<TrackPortal> NoPortals = new TrackPortal[0];

        readonly TrackSlotGraph _graph;
        readonly TrackBoxTable _boxes;
        readonly TrackGeometry _geometry;
        readonly Dictionary<int, TrackSlot> _slots;
        readonly Dictionary<int, IReadOnlyList<TrackPortal>> _portals;

        TrackModel(string name, TrackSlotGraph graph, TrackBoxTable boxes, TrackGeometry geometry,
                   int refuelSlot, TrackSlot refuelRecord)
        {
            Name = name;
            _graph = graph;
            _boxes = boxes;
            _geometry = geometry;
            RefuelSlot = refuelSlot;
            _slots = new Dictionary<int, TrackSlot>(graph.Slots.Count + 1);
            foreach (var slot in graph.Slots) _slots[slot.Offset] = slot;
            // the refuel slot is named by a group slot run, not necessarily by the driving graph; keep
            // its record so Contains/TryGetSlot/TryGetBoxGeometry can answer for it
            if (refuelSlot != 0) _slots[refuelRecord.Offset] = refuelRecord;
            _portals = BuildPortals(graph.Slots, geometry);
        }

        static Dictionary<int, IReadOnlyList<TrackPortal>> BuildPortals(IReadOnlyList<TrackSlot> slots,
                                                                         TrackGeometry geometry)
        {
            var portals = new Dictionary<int, IReadOnlyList<TrackPortal>>();
            foreach (TrackSlot slot in slots)
            {
                if (slot.BoxOffset == 0) continue;
                TrackBoxGeometry box;
                if (!geometry.Boxes.TryGetValue(slot.BoxOffset, out box)) continue;

                List<TrackPortal> list = null;
                for (int k = 0; k < 3; k++)
                {
                    int to = slot.Neighbour(k);
                    int mesh = k == 0 ? slot.NeighbourMesh0 : k == 1 ? slot.NeighbourMesh1 : slot.NeighbourMesh2;
                    if (to == 0 || mesh == 0) continue;

                    TrackPanel portal = null;
                    for (int i = 0; i < box.Panels.Count; i++)
                    {
                        TrackPanel candidate = box.Panels[i];
                        if (candidate.Offset == mesh && (candidate.Flags & 0x01) != 0)
                        {
                            portal = candidate;
                            break;
                        }
                    }
                    if (portal == null) continue;

                    var corners = new TrackVector3[portal.Indices.Count];
                    for (int i = 0; i < portal.Indices.Count; i++)
                    {
                        int index = portal.Indices[i];
                        if (index < 0 || index >= box.Pool.Vertices.Count) continue;
                        TrackPoint point = box.Pool.Vertices[index];
                        corners[i] = new TrackVector3(slot.Origin.RawX + (point.X << 6),
                                                      slot.Origin.RawY + (point.Y << 6),
                                                      slot.Origin.RawZ + (point.Z << 6));
                    }
                    if (list == null) list = new List<TrackPortal>(3);
                    list.Add(new TrackPortal(slot.Offset, to, mesh, corners));
                }
                if (list != null) portals[slot.Offset] = list;
            }
            return portals;
        }

        /// <summary>The portal connections out of one slot (`slot+0x04/+0x08/+0x0C` with their portal panels).</summary>
        public IReadOnlyList<TrackPortal> PortalsFrom(int slotOffset)
        {
            IReadOnlyList<TrackPortal> list;
            return _portals.TryGetValue(slotOffset, out list) ? list : NoPortals;
        }

        /// <summary>The track's content name, e.g. "can" (the data's spelling of Arizona).</summary>
        public string Name { get; }

        /// <summary>The .TRD header's first slot, 0x087A on CAN (the finish pair's line entry).</summary>
        public int FirstSlot => _graph.First;

        /// <summary>The .TRD header's last slot, 0x1EB2 on CAN (where a race spawns the player).</summary>
        public int LastSlot => _graph.Last;

        /// <summary>
        /// The refuel tunnel's slot offset (`FUN_0003d568`), or 0 when the track has none.  The
        /// original scans the group table's slot runs (the +0x04 runs, not the scenery trees) and
        /// keeps the slot whose box's first panel list names the material "REFUEL 3" - CHICAGO's is
        /// 0x1A42.  The vehicle update (`FUN_00035e53`) repairs a craft whose driver record sits in
        /// this slot, and the slot draw (`FUN_0003d8c0`) spawns the lightning bolts around it.
        /// </summary>
        public int RefuelSlot { get; }

        /// <summary>Every slot reachable from the first or last slot, ordered by offset.</summary>
        public IReadOnlyList<TrackSlot> Slots => _graph.Slots;

        /// <summary>The parsed geometry (pool, panel lists and material name table).</summary>
        public TrackGeometry Geometry => _geometry;

        /// <summary>The lap the reader walks: the first slot's chain, closed when it returns.</summary>
        public TrackRoute Route => _graph.WalkRoute();

        public bool TryGetSlot(int offset, out TrackSlot slot) => _slots.TryGetValue(offset, out slot);

        public TrackSlot SlotAt(int offset) => _graph.SlotAt(offset);

        /// <summary>Parses a track's .TRD and .TRC entries; <paramref name="name"/> is for messages.</summary>
        public static TrackModel Parse(string name, byte[] trd, byte[] trc)
        {
            if (trd == null) throw new ArgumentNullException(nameof(trd));
            if (trc == null) throw new ArgumentNullException(nameof(trc));

            var graph = TrackSlotGraph.Parse(trd, name + ".trd");
            if (!graph.Ok) throw new InvalidOperationException(graph.Problem.ToString());
            var boxes = TrackBoxTable.Parse(trc, name + ".trc");
            if (!boxes.Ok) throw new InvalidOperationException(boxes.Problem.ToString());

            var validate = graph.Value.Validate(trc.Length);
            if (!validate.Ok) throw new InvalidOperationException(validate.Problem.ToString());

            var groups = TrackGroupTable.Parse(trd, name + ".trd");
            var offsets = new List<int>();
            foreach (var slot in graph.Value.Slots)
                if (slot.BoxOffset != 0 && !offsets.Contains(slot.BoxOffset)) offsets.Add(slot.BoxOffset);
            if (groups.Ok)
            {
                foreach (var group in groups.Value.Groups)
                {
                    if (group.SlotRunOffset == 0) continue;
                    int count = U16(trd, group.SlotRunOffset);
                    int at = group.SlotRunOffset + 2;
                    for (int i = 0; i < count; i++, at += TrackGroupTable.SlotRecordBytes)
                    {
                        var slot = TrackSlotGraph.ReadSlot(trd, at);
                        if (slot.BoxOffset != 0 && !offsets.Contains(slot.BoxOffset))
                            offsets.Add(slot.BoxOffset);
                    }
                }
            }
            var geometry = TrackGeometry.Parse(trc, offsets, name + ".trc");
            if (!geometry.Ok) throw new InvalidOperationException(geometry.Problem.ToString());

            TrackSlot refuelRecord = default(TrackSlot);
            int refuel = groups.Ok ? FindRefuelSlot(trd, groups.Value, geometry.Value, out refuelRecord) : 0;
            return new TrackModel(name, graph.Value, boxes.Value, geometry.Value, refuel, refuelRecord);
        }

        /// <summary>
        /// `FUN_0003d568`: walks the group table's slot runs and keeps the last slot whose box's
        /// first panel list (list A, not the scenery list) carries a material whose runtime name
        /// begins with <see cref="RefuelNamePrefix"/>.  The panel word is the .TRC material key
        /// here, so the name comes from <see cref="TrackGeometry.NameRecords"/>; the original reads
        /// the same name from the .MAT runtime table after the loader's remap.
        /// </summary>
        static int FindRefuelSlot(byte[] trd, TrackGroupTable table, TrackGeometry geometry,
                                  out TrackSlot found)
        {
            found = default(TrackSlot);
            int foundOffset = 0;
            foreach (var group in table.Groups)
            {
                if (group.SlotRunOffset == 0) continue;
                int count = U16(trd, group.SlotRunOffset);
                int at = group.SlotRunOffset + 2;
                for (int i = 0; i < count; i++, at += TrackGroupTable.SlotRecordBytes)
                {
                    TrackSlot slot = TrackSlotGraph.ReadSlot(trd, at);
                    TrackBoxGeometry box;
                    if (slot.BoxOffset == 0 || !geometry.Boxes.TryGetValue(slot.BoxOffset, out box)) continue;
                    for (int p = 0; p < box.Panels.Count; p++)
                    {
                        if (!NamesRefuel(geometry, box.Panels[p].MaterialIndex & 0x7FFF)) continue;
                        found = slot;
                        foundOffset = slot.Offset;
                        break;
                    }
                }
            }
            return foundOffset;
        }

        static bool NamesRefuel(TrackGeometry geometry, int materialKey)
        {
            for (int i = 0; i < geometry.NameRecords.Count; i++)
            {
                TrackNameRecord record = geometry.NameRecords[i];
                if (record.MaterialKey != materialKey) continue;
                string name = record.Name;
                return name.Length >= RefuelNamePrefix.Length &&
                       string.Compare(name, 0, RefuelNamePrefix, 0, RefuelNamePrefix.Length,
                                      StringComparison.OrdinalIgnoreCase) == 0;
            }
            return false;
        }

        static int U16(byte[] b, int o) => b[o] | (b[o + 1] << 8);

        /// <summary>
        /// FUN_00038524: first the six bounds (in the slot's own frame), then every panel of the
        /// box's first list whose flags lack 0x40 must have the point at least -1/256 on its normal's
        /// side.  The box's +0x04 word must be non-zero - a slot with no geometry is not enterable.
        /// </summary>
        public bool Contains(int slotOffset, int x, int y, int z)
        {
            TrackSlot slot;
            if (!InBounds(slotOffset, x, y, z, out slot)) return false;

            TrackBoxGeometry geometry;
            if (!_geometry.Boxes.TryGetValue(slot.BoxOffset, out geometry)) return false;

            int rx = x - slot.Origin.RawX;
            int ry = y - slot.Origin.RawY;
            int rz = z - slot.Origin.RawZ;
            for (int i = 0; i < geometry.Panels.Count; i++)
            {
                TrackPanel panel = geometry.Panels[i];
                if ((panel.Flags & 0x40) != 0 || panel.Indices.Count == 0) continue;
                TrackPoint corner = geometry.Pool.Vertices[panel.Indices[0]];
                long dx = (long)rx - ((long)corner.X << 6);
                long dy = (long)ry - ((long)corner.Y << 6);
                long dz = (long)rz - ((long)corner.Z << 6);
                long dot = dx * panel.NormalX + dy * panel.NormalY + dz * panel.NormalZ;
                if ((dot >> 14) < -256) return false;
            }
            return true;
        }

        /// <summary>
        /// The road plane under a point for the vehicle shadows (docs/race-screen.md section 18).
        /// The original draws the shadows on the panels that receive them - a route-list panel whose
        /// flags have bit 1 set, the branch FUN_0003948C takes into FUN_00039738 - and projects the
        /// shadow vertices along the world's vertical onto that panel's plane (FUN_0001CC70).  This
        /// returns the plane whose intersection with the vertical line through the point is the
        /// highest one below it: bit 1 set, an upward normal (a vertical wall has no vertical
        /// projection - FUN_0001AB34 rejects a plane whose normal has less than 0x200 of the 14-bit
        /// vertical), the point at or above it.  The vertical distance is what ranks the panels, so a
        /// banked embankment beside the road cannot take the shadow from the road under the craft.
        /// The anchor is world 16.16 and the normal the panel's own 14-bit words (0x4000 = 1.0).
        /// </summary>
        public bool TryFindShadowPlane(int slotOffset, int x, int y, int z, out TrackVector3 anchor,
                                       out TrackVector3 normal)
        {
            anchor = default;
            normal = default;
            TrackSlot slot;
            if (slotOffset == 0 || !_slots.TryGetValue(slotOffset, out slot) || slot.BoxOffset == 0) return false;
            TrackBoxGeometry geometry;
            if (!_geometry.Boxes.TryGetValue(slot.BoxOffset, out geometry)) return false;

            int rx = x - slot.Origin.RawX;
            int ry = y - slot.Origin.RawY;
            int rz = z - slot.Origin.RawZ;
            long best = long.MaxValue;
            for (int i = 0; i < geometry.Panels.Count; i++)
            {
                TrackPanel panel = geometry.Panels[i];
                // the route list's own gate (FUN_0003948C: flags & 0x05 == 0) and the branch that
                // reaches FUN_00039738: flags bit 1 set; then FUN_0001AB34's dot(-V, D) >= 0x200,
                // the test that keeps a wall (NORWAY panel 0, normal y 475) from taking a shadow
                if ((panel.Flags & 0x05) != 0 || (panel.Flags & 0x02) == 0 || panel.NormalY < 0x200) continue;
                if (panel.Indices.Count == 0) continue;
                TrackPoint corner = geometry.Pool.Vertices[panel.Indices[0]];
                long dx = (long)rx - ((long)corner.X << 6);
                long dy = (long)ry - ((long)corner.Y << 6);
                long dz = (long)rz - ((long)corner.Z << 6);
                long distance = (dx * panel.NormalX + dy * panel.NormalY + dz * panel.NormalZ) >> 14;
                if (distance <= 0) continue;
                long drop = (distance << 14) / panel.NormalY;                // along the world vertical
                if (drop >= best) continue;
                best = drop;
                anchor = new TrackVector3(slot.Origin.RawX + (corner.X << 6), slot.Origin.RawY + (corner.Y << 6),
                                          slot.Origin.RawZ + (corner.Z << 6));
                normal = new TrackVector3(panel.NormalX, panel.NormalY, panel.NormalZ);
            }
            return best != long.MaxValue;
        }

        /// <summary>
        /// `FUN_00034CED`: the chase camera's track-clearance query.  A ray from the craft along
        /// `(dx, dy, dz)` (the negated camera basis forward row, in 14-bit units) is clipped to the
        /// route panels of the craft's slot and its three neighbours, returning the first hit
        /// distance in 16.16 world units.  A craft outside every box returns 0x2250; a ray that
        /// reaches no panel returns 0x7FFFFFFF (so the caller's speed distance is the limit).
        /// </summary>
        public int ChaseClearance(int x, int y, int z, int dx, int dy, int dz)
        {
            int slot = FindSlotAt(0, x, y, z);
            if (slot == 0) return 0x2250;

            int minimum = 0x7FFFFFFF;
            ClearanceOfSlot(slot, x, y, z, dx, dy, dz, ref minimum);
            TrackSlot record;
            if (_slots.TryGetValue(slot, out record))
            {
                for (int k = 0; k < 3; k++)
                {
                    int next = record.Neighbour(k);
                    if (next != 0) ClearanceOfSlot(next, x, y, z, dx, dy, dz, ref minimum);
                }
            }
            return minimum;
        }

        /// <summary>
        /// `FUN_00034D8F`: walks one slot's box panels and lowers <paramref name="minimum"/> to the
        /// first ray hit inside a panel polygon.  The assembly's 14-bit shifts carry the bit-13
        /// rounding (`SHRD` then `ADC 0`) for the dot products, while the hit-point multiply is a
        /// plain `SHRD 14`.
        /// </summary>
        void ClearanceOfSlot(int slotOffset, int x, int y, int z, int dx, int dy, int dz,
                             ref int minimum)
        {
            TrackSlot slot;
            if (!_slots.TryGetValue(slotOffset, out slot) || slot.BoxOffset == 0) return;
            TrackBoxGeometry box;
            if (!_geometry.Boxes.TryGetValue(slot.BoxOffset, out box)) return;

            int rx = x - slot.Origin.RawX;
            int ry = y - slot.Origin.RawY;
            int rz = z - slot.Origin.RawZ;

            for (int i = 0; i < box.Panels.Count; i++)
            {
                TrackPanel panel = box.Panels[i];
                if ((panel.Flags & 0x41) != 0 || panel.Indices.Count == 0) continue;

                long facing = (long)panel.NormalX * dx + (long)panel.NormalY * dy +
                              (long)panel.NormalZ * dz;
                if (facing >= 0) continue;

                long planeDistance = -Shift14(facing);
                if (planeDistance < 0x10) continue;

                int index = panel.Indices[0];
                if (index < 0 || index >= box.Pool.Vertices.Count) continue;
                TrackPoint corner = box.Pool.Vertices[index];
                long vx = (long)corner.X << 6;
                long vy = (long)corner.Y << 6;
                long vz = (long)corner.Z << 6;

                long ax = rx - vx;
                long ay = ry - vy;
                long az = rz - vz;
                long side = (ax * panel.NormalX + ay * panel.NormalY + az * panel.NormalZ);
                long distance = Shift14(side);
                if (distance < 0) continue;

                // the ray-plane intersection in 16.16; the original's 32-bit divide guard rejects
                // anything farther than four world units (0x40000)
                long t = (distance * 0x4000L) / planeDistance;
                if (t < 0 || t > 0x40000L) continue;

                long hx = rx + ((long)dx * t >> 14);
                long hy = ry + ((long)dy * t >> 14);
                long hz = rz + ((long)dz * t >> 14);
                if (!PanelContains(box, panel, hx, hy, hz)) continue;

                if (distance < 0x988)
                {
                    minimum = 0x2250;
                }
                else if (t < minimum)
                {
                    minimum = (int)t;
                }
            }
        }

        /// <summary>
        /// `FUN_00036CEC`'s convex-polygon test: for every edge the point must be on the positive
        /// side of `panelNormal × edge` through the edge's first vertex.
        /// </summary>
        static bool PanelContains(TrackBoxGeometry box, TrackPanel panel, long px, long py, long pz)
        {
            int count = panel.Indices.Count;
            if (count < 2) return false;
            int first = panel.Indices[0];
            if (first < 0 || first >= box.Pool.Vertices.Count) return false;
            TrackPoint start = box.Pool.Vertices[first];
            long sx = (long)start.X << 6;
            long sy = (long)start.Y << 6;
            long sz = (long)start.Z << 6;
            long ax = px - sx, ay = py - sy, az = pz - sz;
            TrackPoint a = start;
            for (int i = 1; i <= count; i++)
            {
                int next = i == count ? panel.Indices[0] : panel.Indices[i];
                if (next < 0 || next >= box.Pool.Vertices.Count) return false;
                TrackPoint b = box.Pool.Vertices[next];

                long ex = ((long)b.X - a.X) << 6;
                long ey = ((long)b.Y - a.Y) << 6;
                long ez = ((long)b.Z - a.Z) << 6;

                long cx = (long)panel.NormalY * ez - (long)panel.NormalZ * ey;
                long cy = (long)panel.NormalZ * ex - (long)panel.NormalX * ez;
                long cz = (long)panel.NormalX * ey - (long)panel.NormalY * ex;
                if (cx * ax + cy * ay + cz * az < 0) return false;

                long bxs = (long)b.X << 6, bys = (long)b.Y << 6, bzs = (long)b.Z << 6;
                ax = px - bxs;
                ay = py - bys;
                az = pz - bzs;
                a = b;
            }
            return true;
        }

        static long Shift14(long value) => (value + 0x2000) >> 14;

        /// <summary>The six bounds of FUN_00038524 without its panel plane test.</summary>
        bool InBounds(int slotOffset, int x, int y, int z, out TrackSlot slot)
        {
            if (!_slots.TryGetValue(slotOffset, out slot)) return false;
            if (slot.BoxOffset == 0) return false;

            TrackBox box;
            if (!TryGetBox(slot.BoxOffset, out box)) return false;
            if (box.PanelOffset == 0) return false;

            int rx = x - slot.Origin.RawX;
            int ry = y - slot.Origin.RawY;
            int rz = z - slot.Origin.RawZ;

            if (rx < (box.XLo << 6) || rx > (box.XHi << 6)) return false;
            if (ry < (box.YLo << 6) || ry > (box.YHi << 6)) return false;
            if (rz < (box.ZLo << 6) || rz > (box.ZHi << 6)) return false;
            return true;
        }

        public bool TryGetBox(int boxOffset, out TrackBox box)
        {
            box = default;
            if (!_boxes.Contains(boxOffset)) return false;
            var read = _boxes.BoxAt(boxOffset);
            if (!read.Ok) return false;
            box = read.Value;
            return true;
        }

        /// <summary>The parsed geometry (pool and both panel lists) of a slot's box.</summary>
        public bool TryGetBoxGeometry(int slotOffset, out TrackBoxGeometry geometry)
        {
            geometry = null;
            TrackSlot slot;
            if (!_slots.TryGetValue(slotOffset, out slot) || slot.BoxOffset == 0) return false;
            return _geometry.Boxes.TryGetValue(slot.BoxOffset, out geometry);
        }

        /// <summary>
        /// The slot a craft at <paramref name="position"/> is in, starting from the slot it already
        /// occupied: staying put wins, then the three neighbours in the record's own order.  This is
        /// the graph walk the harness's autopilot flies with (bounds only, like its auto_in_slot);
        /// the game also filters candidates through its cell grid (FUN_0003A99B) before the same
        /// containment test, a filter that only avoids testing slots that are far away.
        /// </summary>
        public int StepSlot(int currentSlot, int x, int y, int z)
        {
            TrackSlot slot;
            if (currentSlot != 0 && InBounds(currentSlot, x, y, z, out slot)) return currentSlot;

            if (currentSlot == 0 || !_slots.TryGetValue(currentSlot, out slot)) return currentSlot;
            for (int k = 0; k < 3; k++)
            {
                int next = slot.Neighbour(k);
                if (next != 0 && InBounds(next, x, y, z, out slot)) return next;
            }
            return currentSlot;
        }

        /// <summary>The slot's own 16.16 origin (docs/formats/track.md).</summary>
        public TrackVector3 OriginOf(int slotOffset) => _slots[slotOffset].Origin;

        /// <summary>
        /// The view mask `FUN_00039d5a` derives from a slot's box: `word[box+0x16] & 0x5F`, or 0 when
        /// the slot has no box in the table.  This is the `[0x33EF0]` value the box and object gates use
        /// (<see cref="TrackVisibility"/>).
        /// </summary>
        public bool TryGetViewMask(int slotOffset, out int viewMask)
        {
            viewMask = 0;
            TrackSlot slot;
            if (!_slots.TryGetValue(slotOffset, out slot) || slot.BoxOffset == 0) return false;
            TrackBox box;
            if (!TryGetBox(slot.BoxOffset, out box)) return false;
            viewMask = TrackVisibility.ViewMask(box.Visibility);
            return true;
        }

        /// <summary>
        /// The slot the eye is in (`FUN_000383f8`): the slot it already occupied wins, then that slot's
        /// three neighbours, then the remaining graph slots through the cell grid's filter.  Returns 0
        /// when no box contains the eye; `FUN_00039c58` leaves `[0x33EF0]` at `0xFFFF` then, and the
        /// second track pass draws every layer.
        /// </summary>
        public int FindSlotAt(int previousSlot, int x, int y, int z)
        {
            if (previousSlot != 0 && Contains(previousSlot, x, y, z)) return previousSlot;

            TrackSlot previous;
            if (previousSlot != 0 && _slots.TryGetValue(previousSlot, out previous))
            {
                for (int k = 0; k < 3; k++)
                {
                    int next = previous.Neighbour(k);
                    if (next != 0 && Contains(next, x, y, z)) return next;
                }
            }

            foreach (TrackSlot slot in _graph.Slots)
                if (Contains(slot.Offset, x, y, z)) return slot.Offset;
            return 0;
        }
    }
}
