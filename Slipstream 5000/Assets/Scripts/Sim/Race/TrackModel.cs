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
//
// FUN_00038524 continues after the bounds with a plane test over the box's own panels (a point
// behind a wall fails), which needs the .TRC panel normals; that part is Step 3's remaining work
// and is deliberately not approximated here - see docs/formats/track.md.
using System;
using System.Collections.Generic;
using Slipstream.Content;

namespace Slipstream.Sim
{
    /// <summary>One track's slot graph and boxes, in the game's own integer units.</summary>
    public sealed class TrackModel
    {
        /// <summary>Slot record size, 0x22 bytes (docs/formats/track.md).</summary>
        public const int SlotBytes = 0x22;

        readonly TrackSlotGraph _graph;
        readonly TrackBoxTable _boxes;
        readonly Dictionary<int, TrackSlot> _slots;

        TrackModel(string name, TrackSlotGraph graph, TrackBoxTable boxes)
        {
            Name = name;
            _graph = graph;
            _boxes = boxes;
            _slots = new Dictionary<int, TrackSlot>(graph.Slots.Count);
            foreach (var slot in graph.Slots) _slots[slot.Offset] = slot;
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

            return new TrackModel(name, graph.Value, boxes.Value);
        }

        /// <summary>
        /// FUN_00038524's bounds test: is <paramref name="position"/> (raw 16.16) inside the box the
        /// slot names?  The box's +0x04 word (the panel list offset) must be non-zero - a slot with no
        /// geometry is not enterable, which is how a wall is expressed.
        /// </summary>
        public bool Contains(int slotOffset, int x, int y, int z)
        {
            TrackSlot slot;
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
        /// the graph walk the harness's autopilot flies with; the game also filters candidates
        /// through its cell grid (FUN_0003A99B) before the same containment test, a filter that only
        /// avoids testing slots that are far away.  The panel plane test is not applied (see the
        /// header), so a position that clears the bounds is accepted.
        /// </summary>
        public int StepSlot(int currentSlot, int x, int y, int z)
        {
            if (currentSlot != 0 && Contains(currentSlot, x, y, z)) return currentSlot;

            TrackSlot slot;
            if (currentSlot == 0 || !_slots.TryGetValue(currentSlot, out slot)) return currentSlot;
            for (int k = 0; k < 3; k++)
            {
                int next = slot.Neighbour(k);
                if (next != 0 && Contains(next, x, y, z)) return next;
            }
            return currentSlot;
        }

        /// <summary>The slot's own 16.16 origin (docs/formats/track.md).</summary>
        public TrackVector3 OriginOf(int slotOffset) => _slots[slotOffset].Origin;
    }
}
