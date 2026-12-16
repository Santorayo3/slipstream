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

        static readonly IReadOnlyList<TrackPortal> NoPortals = new TrackPortal[0];

        readonly TrackSlotGraph _graph;
        readonly TrackBoxTable _boxes;
        readonly TrackGeometry _geometry;
        readonly Dictionary<int, TrackSlot> _slots;
        readonly Dictionary<int, IReadOnlyList<TrackPortal>> _portals;

        TrackModel(string name, TrackSlotGraph graph, TrackBoxTable boxes, TrackGeometry geometry)
        {
            Name = name;
            _graph = graph;
            _boxes = boxes;
            _geometry = geometry;
            _slots = new Dictionary<int, TrackSlot>(graph.Slots.Count);
            foreach (var slot in graph.Slots) _slots[slot.Offset] = slot;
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

        /// <summary>Every slot reachable from the first or last slot, ordered by offset.</summary>
        public IReadOnlyList<TrackSlot> Slots => _graph.Slots;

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

            var offsets = new List<int>();
            foreach (var slot in graph.Value.Slots)
                if (slot.BoxOffset != 0 && !offsets.Contains(slot.BoxOffset)) offsets.Add(slot.BoxOffset);
            var geometry = TrackGeometry.Parse(trc, offsets, name + ".trc");
            if (!geometry.Ok) throw new InvalidOperationException(geometry.Problem.ToString());

            return new TrackModel(name, graph.Value, boxes.Value, geometry.Value);
        }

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
