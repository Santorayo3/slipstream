// The .TRD's scenery: the group table's trees, slot runs and objects, walked the way the renderer walks
// them (docs/formats/track.md, "the group table").
//
// A track's .TRD holds two different things: the slot graph the drivers walk (TrackSlotGraph, reached
// through the slots' own neighbour words) and the scenery groups that name every slot the *renderer*
// draws.  The two overlap but are not the same set: on NEWYORK the neighbour graph reaches 49 slots and
// the groups' 92 records (49 trees, 43 single slots) name 205, so 156 slots - the towers, the skyline,
// the river and the bridge decks - are only reachable from here.
//
// Proved from the code, not from a plausible hexdump:
//   FUN_00037819(group) sets the group origin from +0x0A/+0x0E/+0x12, resolves the group's point table
//   at +0x02 through FUN_0001dcf7/FUN_000377f4, and then draws ONE of three ways:
//     * +0x06 != 0: FUN_0002739c walks the scenery tree at that offset (FUN_000273c8 is the node walk):
//         tree: u16 count, then count x 0x18-byte nodes from +2; the root is tree+2
//         node: +0x00 dword child A, +0x04 dword child B (offsets relative to the tree base, 0 = none)
//               +0x08 dword value (a slot offset when the type is 2, an object offset otherwise)
//               +0x0C word  type   -> 2 draws the value through FUN_00039a6e (a slot), anything else
//                                      through FUN_00037931 (a .SHP object)
//               +0x10 word  0xFFFF marks a leaf: the walk draws the value and stops; otherwise it tests
//                           the cull box at +0x12/+0x14/+0x16 (`FUN_000193ff`) and recurses into both
//                           children (in an order that depends on the test's answer, which does not
//                           matter for the set of slots it draws).
//       FUN_000378f0 is the leaf call: `if (type == 2) draw slot else draw object`, each behind
//       FUN_0003a597, which refuses a slot offset it has already drawn this frame - so a slot named
//       twice is drawn once.
//     * +0x08 != 0: FUN_000378ad draws that one object through FUN_00037931 - the record at +0x08 + 2,
//       the count word sitting in front of the list FUN_000347d3 loads (`count` records of 0x46 bytes;
//       every tree-less group on the ten tracks has one).
//     * +0x04 != 0: FUN_000378ad draws the slot at +0x04 + 2 through FUN_00039a6e (the word at +0x04 is
//       1 on every shipped group, and the code never reads it: it only skips the two bytes).
//
// What a slot draws is the box's two panel lists: FUN_00039a6e reads `slot+0x02` as a box, sets the
// origin from `slot+0x12/+0x16/+0x1A` and `slot+0x10`, and hands the box to FUN_0003948c (list A, gate
// `flags & 0x05 == 0`) and then, when `word[box+0x06]` is not zero, to FUN_0003872c (list B, gate
// `flags & 0x15 == 0`).  The word at `box+0x16`, which gates the whole slot (`& the mask 0x5F` that
// `0x39d5a` derives from it), is 0x0001 or 0x0021 on every box an NEWYORK group reaches, so every one of
// them is drawn.
using System;
using System.Collections.Generic;
using System.Text;

namespace Slipstream.Content
{
    /// <summary>
    /// One .SHP object a scenery group names: the 0x46-byte record a tree node's value (type != 2) or a
    /// tree-less group's +0x08 list names, placed and drawn by `FUN_00037931` (docs/formats/track.md,
    /// "the scenery objects").
    /// </summary>
    public sealed class TrackSceneryObject
    {
        /// <summary>The record's length in the .TRD (`FUN_000347d3` reads `count` of them).</summary>
        public const int RecordBytes = 0x46;
        /// <summary>+0x00: the .SHP file name, a fixed field padded with zeroes.</summary>
        public const int NameBytes = 12;
        /// <summary>+0x24: the nine 2.14 words of the object's 3x3 rotation, row-major.</summary>
        public const int RotationOffset = 0x24;
        public const int RotationWords = 9;
        /// <summary>The rotation's fixed point: 1.0 is 0x4000, like every 2.14 word in the game.</summary>
        public const int RotationOne = 0x4000;

        public TrackSceneryObject(int offset, string shape, int group, int pointIndex, TrackVector3 position,
                                  int cullRadius, int lift, int[] rotation, int visibilityMask, bool billboard)
        {
            Offset = offset;
            Shape = shape;
            Group = group;
            PointIndex = pointIndex;
            Position = position;
            CullRadius = cullRadius;
            Lift = lift;
            Rotation = rotation;
            VisibilityMask = visibilityMask;
            Billboard = billboard;
        }

        /// <summary>The record's offset in the .TRD entry.</summary>
        public int Offset { get; }
        /// <summary>The twelve characters at +0x00: the .SHP the object draws ("nyboat1.shp").</summary>
        public string Shape { get; }
        /// <summary>The group that named the object.</summary>
        public int Group { get; }
        /// <summary>
        /// +0x0E: which of the group's points (`FUN_0003775f`, the 8-byte table the group's +0x02 names)
        /// the object is anchored on.  The record carries the anchor itself as well (+0x10..+0x18), and the
        /// two agree on every shipped object: the anchor is the group origin plus the point times 64.
        /// </summary>
        public int PointIndex { get; }
        /// <summary>+0x10/+0x14/+0x18: the anchor in world 16.16.</summary>
        public TrackVector3 Position { get; }
        /// <summary>+0x1C: the shape's cull radius - the loader copies the .SHP header's +0x1C here.</summary>
        public int CullRadius { get; }
        /// <summary>
        /// +0x20: a lift along world +Y, in 16.16.  The loader writes minus the shape's own yMin there
        /// (header +0x28), so the shape's lowest vertex rests on the anchor.
        /// </summary>
        public int Lift { get; }
        /// <summary>
        /// +0x24: the object's 3x3 rotation, nine 2.14 words, row-major.  A yaw matrix on every shipped
        /// object: `[cos, 0, -sin; 0, 1, 0; sin, 0, cos]`.
        /// </summary>
        public IReadOnlyList<int> Rotation { get; }
        /// <summary>+0x36: the bit `FUN_00037931` tests against the frame's visibility mask (0x33EF0).</summary>
        public int VisibilityMask { get; }
        /// <summary>+0x38: non-zero turns the shape towards the camera (HAWAII's palm trees).</summary>
        public bool Billboard { get; }

        /// <summary>The anchor the shape is drawn at: +0x20 lifted along world +Y.</summary>
        public TrackVector3 World => new TrackVector3(Position.RawX, Position.RawY + Lift, Position.RawZ);

        public override string ToString() =>
            "object@0x" + Offset.ToString("x") + " " + Shape + " at " + World;
    }

    /// <summary>The scenery a .TRD's group table names: the slots it draws and the objects it places.</summary>
    public sealed class TrackScenery
    {
        /// <summary>One tree node: two child offsets, a value, a type and a cull box.</summary>
        public const int NodeBytes = 0x18;
        /// <summary>The node type that names a slot (`FUN_000378f0`'s `cmp bx, 2`).</summary>
        public const int NodeTypeSlot = 2;
        /// <summary>The cull word of a node that draws its value without a visibility test.</summary>
        public const int LeafWord = 0xFFFF;

        TrackScenery(IReadOnlyList<TrackSlot> slots, IReadOnlyList<TrackSceneryObject> objects,
                     IReadOnlyDictionary<int, int> slotDrawRank, IReadOnlyDictionary<int, int> slotGroup)
        {
            Slots = slots;
            Objects = objects;
            SlotDrawRank = slotDrawRank;
            SlotGroup = slotGroup;
        }

        /// <summary>
        /// The slots the groups draw, in the order the groups name them, each offset once
        /// (`FUN_0003a597`'s list) - every one of them a slot the slot graph also holds when the group's
        /// record is instead reached from the route.
        /// </summary>
        public IReadOnlyList<TrackSlot> Slots { get; }

        /// <summary>
        /// Each slot's position in the order the original's **front-side** tree walk draws its group's
        /// slots (`FUN_000273c8`): child B, then the node's own value, then child A.  `FUN_000193ff` is
        /// the direction test that picks the branch order; its argument is the node's direction word
        /// against the eye, so a camera looking at the subtree's front takes this order (`JNC` after the
        /// call).  A slot named twice keeps its first position (`FUN_0003a597`).  A slot only the driving
        /// graph names is absent.
        /// </summary>
        public IReadOnlyDictionary<int, int> SlotDrawRank { get; }

        /// <summary>The group record offset that first draws each slot, keyed like <see cref="SlotDrawRank"/>.</summary>
        public IReadOnlyDictionary<int, int> SlotGroup { get; }

        /// <summary>
        /// The .SHP objects the groups name, each offset once: a tree node whose type is not 2 names one
        /// directly, and a group with no tree draws the first record of its +0x08 list.  NEWYORK names
        /// four - three river boats and the Statue of Liberty.
        /// </summary>
        public IReadOnlyList<TrackSceneryObject> Objects { get; }

        /// <summary>
        /// Walks a .TRD's group table (<see cref="TrackGroupTable.Parse"/>) the way `FUN_00037819` does:
        /// the tree walk when the group has a tree at +0x06, else the object at +0x08, else the slot at
        /// +0x04.  Every offset has to stay inside the entry and every node has to be one of the tree's
        /// own `count` records - a file that names anything else is broken, not "partly drawn".
        /// </summary>
        public static ContentResult<TrackScenery> Parse(byte[] trd, string label = "track scenery")
        {
            if (trd == null)
                return ContentResult<TrackScenery>.Fail(ContentError.TooShort, "no bytes", label);

            var table = TrackGroupTable.Parse(trd, label);
            if (!table.Ok) return ContentResult<TrackScenery>.Fail(table.Problem);

            int poolEnd = table.Value.BoxPoolEnd;
            var slots = new List<TrackSlot>();
            var objects = new List<TrackSceneryObject>();
            var drawn = new HashSet<int>();
            var nodeSeen = new HashSet<int>();
            var drawRank = new Dictionary<int, int>();
            var slotGroup = new Dictionary<int, int>();
            var orderSeen = new HashSet<int>();

            ContentProblem problem = null;
            foreach (var group in table.Value.Groups)
            {
                if (problem != null) break;
                if (group.Value02 == 0) continue;

                if (group.Value06 != 0)
                {
                    problem = WalkTree(trd, group, group.Value06, poolEnd, slots, objects, nodeSeen, drawn,
                                       label);
                }
                else if (group.ObjectOffset != 0)
                {
                    // `FUN_000378ad` draws `word[+0x08] + 2` - the first record of the list the count word
                    // at +0x08 introduces, never the count itself (and one record only: every tree-less
                    // group on the ten tracks has a list of one)
                    problem = AddObject(trd, group, group.ObjectOffset + 2, poolEnd, objects, drawn, label);
                }
                else if (group.SlotRunOffset != 0)
                {
                    int at = group.SlotRunOffset + 2;
                    if (!TrackSlotGraph.IsSlotStart(trd, at, poolEnd))
                    {
                        problem = new ContentProblem(ContentError.SlotOutOfRange,
                            "group 0x" + group.Offset.ToString("x") + " names a slot at 0x" + at.ToString("x") +
                            ", outside the pool", label);
                        break;
                    }
                    AddSlot(trd, at, slots, drawn);
                }
                if (problem != null) continue;

                // the same group in the order `FUN_000273c8` walks it from the front side of its own
                // directions (`FUN_000193ff` returns "front" and the walk takes `JNC` to child B first)
                if (group.Value06 != 0)
                {
                    int nextRank = 0;
                    WalkTreeDrawOrder(trd, group, group.Value06, 2, orderSeen, drawRank, slotGroup, ref nextRank);
                }
                else if (group.ObjectOffset == 0 && group.SlotRunOffset != 0)
                {
                    int at = group.SlotRunOffset + 2;
                    if (orderSeen.Add(at))
                    {
                        drawRank[at] = 0;
                        slotGroup[at] = group.Offset;
                    }
                }
            }
            if (problem != null) return ContentResult<TrackScenery>.Fail(problem);

            return ContentResult<TrackScenery>.Success(new TrackScenery(slots, objects, drawRank, slotGroup));
        }

        /// <summary>
        /// One group's tree: the root is the tree's first node (+2) and every child offset is relative to
        /// the tree base.  Both children are pushed whether the node is a leaf or not - a leaf's children
        /// are zero on every shipped tree - and a node reached twice is a broken file rather than a slot
        /// drawn twice, because `FUN_000273c8` recurses unconditionally and would draw it twice.
        /// </summary>
        static ContentProblem WalkTree(byte[] trd, TrackGroup group, int tree, int poolEnd,
                                       List<TrackSlot> slots, List<TrackSceneryObject> objects,
                                       HashSet<int> nodeSeen, HashSet<int> drawn, string label)
        {
            if (tree + 2 > poolEnd || tree < 0)
                return new ContentProblem(ContentError.BoxOutOfRange,
                    "group 0x" + group.Offset.ToString("x") + ": the scenery tree at 0x" + tree.ToString("x") +
                    " is past the pool end", label);

            int count = U16(trd, tree);
            if (count == 0 || tree + 2 + count * NodeBytes > poolEnd)
                return new ContentProblem(ContentError.SizeMismatch,
                    "group 0x" + group.Offset.ToString("x") + ": a scenery tree of " + count +
                    " nodes does not fit at 0x" + tree.ToString("x"), label);

            var pending = new Stack<int>();
            pending.Push(2);
            while (pending.Count > 0)
            {
                int node = pending.Pop();
                int index = (node - 2) / NodeBytes;
                if (node < 2 || index >= count || (node - 2) % NodeBytes != 0)
                    return new ContentProblem(ContentError.BoxOutOfRange,
                        "group 0x" + group.Offset.ToString("x") + ": a tree node at +0x" + node.ToString("x") +
                        " is not one of the tree's " + count + " nodes", label);
                if (!nodeSeen.Add(tree + node))
                    return new ContentProblem(ContentError.BoxOutOfRange,
                        "group 0x" + group.Offset.ToString("x") + ": the tree reaches node +0x" +
                        node.ToString("x") + " twice", label);

                int at = tree + node;
                int childA = I32(trd, at);
                int childB = I32(trd, at + 4);
                int value = I32(trd, at + 8);
                int type = U16(trd, at + 0x0C);
                int leaf = U16(trd, at + 0x10);

                if (value != 0)
                {
                    if (type == NodeTypeSlot)
                    {
                        if (!TrackSlotGraph.IsSlotStart(trd, value, poolEnd))
                            return new ContentProblem(ContentError.SlotOutOfRange,
                                "group 0x" + group.Offset.ToString("x") + ": a tree node names a slot at 0x" +
                                value.ToString("x") + ", outside the pool", label);
                        AddSlot(trd, value, slots, drawn);
                    }
                    else
                    {
                        ContentProblem problem = AddObject(trd, group, value, poolEnd, objects, drawn, label);
                        if (problem != null) return problem;
                    }
                }

                if (leaf == LeafWord) continue;
                if (childB != 0) pending.Push(childB);
                if (childA != 0) pending.Push(childA);
            }
            return null;
        }

        /// <summary>
        /// `FUN_000273c8`'s front-side order: child B, the node's own value, child A.  The direction test
        /// `FUN_000193ff` sets CF when the node's direction word points away from the eye, which makes the
        /// walker fall through into the child-A-first branch; a camera looking at the subtree's front takes
        /// the other branch (`JNC 0x27427`).  Only slots get a rank - the duplicates a box's panel
        /// carries across slots are ordered by this, and an object is not a panel.
        /// </summary>
        static void WalkTreeDrawOrder(byte[] trd, TrackGroup group, int tree, int node,
                                      HashSet<int> orderSeen, Dictionary<int, int> drawRank,
                                      Dictionary<int, int> slotGroup, ref int nextRank)
        {
            int at = tree + node;
            int childA = I32(trd, at);
            int childB = I32(trd, at + 4);
            int value = I32(trd, at + 8);
            int type = U16(trd, at + 0x0C);
            if (childB != 0) WalkTreeDrawOrder(trd, group, tree, childB, orderSeen, drawRank, slotGroup, ref nextRank);
            if (value != 0 && type == NodeTypeSlot && orderSeen.Add(value))
            {
                drawRank[value] = nextRank++;
                slotGroup[value] = group.Offset;
            }
            if (childA != 0) WalkTreeDrawOrder(trd, group, tree, childA, orderSeen, drawRank, slotGroup, ref nextRank);
        }

        /// <summary>
        /// `FUN_0003a597` refuses an offset the frame has already drawn, and it compares the offset - not the
        /// box and not the origin: two groups that name the same slot (or the same object) draw it once.
        /// </summary>
        static void AddSlot(byte[] trd, int at, List<TrackSlot> slots, HashSet<int> drawn)
        {
            if (!drawn.Add(at)) return;
            slots.Add(TrackSlotGraph.ReadSlot(trd, at));
        }

        static ContentProblem AddObject(byte[] trd, TrackGroup group, int at, int poolEnd,
                                        List<TrackSceneryObject> objects, HashSet<int> drawn, string label)
        {
            if (at < 0 || at + TrackSceneryObject.RecordBytes > poolEnd)
                return new ContentProblem(ContentError.BoxOutOfRange,
                    "group 0x" + group.Offset.ToString("x") + " names an object at 0x" + at.ToString("x") +
                    ", outside the pool", label);
            if (!drawn.Add(at)) return null;

            int end = at;
            while (end < at + TrackSceneryObject.NameBytes && trd[end] != 0) end++;
            string name = Encoding.ASCII.GetString(trd, at, end - at);

            var rotation = new int[TrackSceneryObject.RotationWords];
            for (int i = 0; i < rotation.Length; i++)
                rotation[i] = I16(trd, at + TrackSceneryObject.RotationOffset + 2 * i);

            objects.Add(new TrackSceneryObject(
                at, name, group.Offset,
                U16(trd, at + 0x0E),
                new TrackVector3(I32(trd, at + 0x10), I32(trd, at + 0x14), I32(trd, at + 0x18)),
                I32(trd, at + 0x1C),
                I32(trd, at + 0x20),
                rotation,
                U16(trd, at + 0x36),
                U16(trd, at + 0x38) != 0));
            return null;
        }

        static int U16(byte[] b, int o) => b[o] | (b[o + 1] << 8);
        static int I16(byte[] b, int o) => (short)(b[o] | (b[o + 1] << 8));
        static int I32(byte[] b, int o) => b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24);
    }
}
