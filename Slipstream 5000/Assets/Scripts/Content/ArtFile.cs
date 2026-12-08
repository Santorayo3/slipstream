// .ART - the model assemblies (11 entries, RACER0..RACER9 and DRONE, 0x228..0x1848).  See
// docs/formats/art.md.  Not artwork: a .ART says which .SHP meshes make up a ship and where the parts
// hang, and the game never draws a byte of it.
//
// Proved against the file, the loader and the running game:
//   * the entry is loaded verbatim into guest RAM (RACER0 at 0x8BEC18, DRONE at 0x8B6C34 in an attract
//     race) - 0 differing bytes on all 11 files;
//   * the header is 0x58 bytes (a format word, the model's box, the length, the root node's offset) and
//     every file's root node sits at 0x58;
//   * a node is a fixed 0x1CC-byte block - tag, child offset, sibling offset, a kind word, a position,
//     two 8-slot banks of 12-byte .SHP names and two 4-slot banks of names with positions - followed by
//     a `u32` mount count and that many 16-byte `{char tag[4]; i32 x, y, z}` records.  The eleven
//     entries tile exactly under that rule: 0x58 plus the sum of (0x1D0 + 16 * mounts) over every
//     node equals the entry's length, and the nodes start where the previous one ends;
//   * the record builder at 0x11808 and the load/release passes at 0x11FCC and 0x120AC read exactly
//     those offsets (`CMP byte [ESI], 0` at pc 0x11859/0x11895/0x118DE/0x11948 and
//     0x11FDD/0x12000/0x12023/0x12046 - 8, 8, 4 and 4 slots on every node), and a
//     `GUEST_WATCH_READ` over RACER0's copy logs 504 name-byte reads = 21 names * 12 bytes * 2 passes;
//   * every one of the 253 names in the eleven files resolves to an entry of the shipped archive, i.e.
//     the slot layout cannot be shifted without producing a name the game could not have loaded.
//
// Engine-free like the other readers: the Unity side assembles a node's meshes into GameObjects, this
// class only decodes.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Slipstream.Content
{
    /// <summary>
    /// A position in the .ART's own unit, the one the two banks of positioned records and the nodes use.
    /// It is not the .SHP's 1/64: the header's box is the body mesh's box divided by 1.1988 on nine of
    /// the ten racers (docs/formats/art.md), so the two units are related but the rule is not known.
    /// </summary>
    public readonly struct ArtPoint
    {
        public int X { get; }
        public int Y { get; }
        public int Z { get; }

        public ArtPoint(int x, int y, int z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public bool IsZero => X == 0 && Y == 0 && Z == 0;

        public override string ToString() =>
            "(" + X.ToString(CultureInfo.InvariantCulture) + "," + Y.ToString(CultureInfo.InvariantCulture) +
            "," + Z.ToString(CultureInfo.InvariantCulture) + ")";
    }

    /// <summary>One 12-byte name slot: a .SHP entry, with no position of its own.</summary>
    public sealed class ArtMeshReference
    {
        public ArtMeshReference(int offset, string name)
        {
            Offset = offset;
            Name = name;
            int dot = name.IndexOf('.');
            string mesh = dot < 0 ? name : name.Substring(0, dot);
            MeshName = mesh.ToUpperInvariant();
            Extension = (dot < 0 ? "" : name.Substring(dot + 1)).ToUpperInvariant();
        }

        /// <summary>The slot's offset in the entry.</summary>
        public int Offset { get; }

        /// <summary>The slot's text as stored, e.g. <c>Racer0f0.Shp</c>; empty for an unused slot.</summary>
        public string Name { get; }

        /// <summary>The archive entry the loader resolves: <see cref="Name"/> up to the dot, uppercased.</summary>
        public string MeshName { get; }

        /// <summary>The text after the dot, uppercased (may be empty).</summary>
        public string Extension { get; }

        public bool IsEmpty => Name.Length == 0;
    }

    /// <summary>One 26-byte record of the two positioned banks: a .SHP name, a word and a position.</summary>
    public sealed class ArtPart
    {
        public ArtPart(int offset, string name, int word0C, ArtPoint position)
        {
            Offset = offset;
            Name = name;
            int dot = name.IndexOf('.');
            MeshName = (dot < 0 ? name : name.Substring(0, dot)).ToUpperInvariant();
            Word0C = word0C;
            Position = position;
        }

        /// <summary>The record's offset in the entry.</summary>
        public int Offset { get; }

        /// <summary>The name as stored, e.g. <c>R0frg00.SHP</c>; empty for an unused slot.</summary>
        public string Name { get; }

        /// <summary>The archive entry the loader resolves, up to the dot and uppercased.</summary>
        public string MeshName { get; }

        /// <summary>
        /// The `u16` at record +0x0C: 0x0012 on all 88 positioned records of the eleven files.  Neither
        /// pass reads it, so its meaning is not established.
        /// </summary>
        public int Word0C { get; }

        /// <summary>Record +0x0E / +0x12 / +0x16, the position.</summary>
        public ArtPoint Position { get; }

        public bool IsEmpty => Name.Length == 0;
    }

    /// <summary>A mount point of a node's tail: a four-character tag and a position, and nothing else.</summary>
    public sealed class ArtMount
    {
        public ArtMount(int offset, string tag, ArtPoint position)
        {
            Offset = offset;
            Tag = tag;
            Position = position;
        }

        /// <summary>The record's offset in the entry.</summary>
        public int Offset { get; }

        /// <summary>
        /// The four stored bytes, reversed (the original writes its tags back to front, so `niam` is
        /// `main`); the shipped racers carry `lasl`, `lasr`, `weap`, `head` and `smok`, plus one empty
        /// slot.  A pair `lasl`/`lasr` is mirrored in x on all ten racers.
        /// </summary>
        public string Tag { get; }

        /// <summary>Record +0x04 / +0x08 / +0x0C, in the same unit as <see cref="ArtNode.Position"/>.</summary>
        public ArtPoint Position { get; }
    }

    /// <summary>
    /// One node of the assembly tree: a 0x1CC-byte block plus its mount records.
    /// </summary>
    public sealed class ArtNode
    {
        public ArtNode(int offset, string tag, int childOffset, int siblingOffset, int kind, ArtPoint position,
                       IReadOnlyList<ArtMeshReference> meshes, IReadOnlyList<ArtMeshReference> meshes2,
                       IReadOnlyList<ArtPart> parts, IReadOnlyList<ArtPart> parts2,
                       IReadOnlyList<ArtMount> mounts, int bytes)
        {
            Offset = offset;
            Tag = tag;
            ChildOffset = childOffset;
            SiblingOffset = siblingOffset;
            Kind = kind;
            Position = position;
            Meshes = meshes;
            Meshes2 = meshes2;
            Parts = parts;
            Parts2 = parts2;
            Mounts = mounts;
            Bytes = bytes;
            Children = Array.Empty<ArtNode>();
        }

        /// <summary>The node's offset in the entry.</summary>
        public int Offset { get; }

        /// <summary>The tag at +0x00 with its bytes reversed, e.g. <c>main</c>, <c>fan1</c>, <c>shld</c>.</summary>
        public string Tag { get; }

        /// <summary>+0x04: the first child, or 0.  Zero also marks a childless node.</summary>
        public int ChildOffset { get; }

        /// <summary>
        /// +0x08: the next node in the same child list, or 0 for the last one.  The original closes a
        /// list of two or more by pointing the last node back at the first, which is why the walker at
        /// 0x1206F compares the next offset with the node it started from.
        /// </summary>
        public int SiblingOffset { get; }

        /// <summary>
        /// +0x0C, copied to the runtime record's +0xE0.  Measured over all 47 nodes: 0 on every root,
        /// 4 on the `jet*` pods, 8 on the `fan*` rotors, 12 on `shld`/`drv*` - and 12 as well on the
        /// single fan node of RACER0 and RACER2.  What the renderer does with it is not established.
        /// </summary>
        public int Kind { get; }

        /// <summary>+0x10/+0x14/+0x18, copied to the runtime record's +0x14/+0x18/+0x1C.</summary>
        public ArtPoint Position { get; }

        /// <summary>
        /// The first bank of 8 name slots at +0x1C (stride 0x0E), resolved into the runtime record's
        /// +0x3C.  On the ten racers' root it holds the six body meshes `RACERn`, `RACERnA`..`RACERnE`;
        /// on a jet or fan node it holds that part's meshes.
        /// </summary>
        public IReadOnlyList<ArtMeshReference> Meshes { get; }

        /// <summary>
        /// The second bank of 8 name slots at +0x8C, resolved into the runtime record's +0x4C.  On a
        /// racer's root it holds `RACERnS`, `RACERnSS` and `RACERnSD` (three of the eight slots).
        /// </summary>
        public IReadOnlyList<ArtMeshReference> Meshes2 { get; }

        /// <summary>
        /// The first bank of 4 positioned records at +0xFC (stride 0x1A), resolved into the runtime
        /// record's +0xA0 with its count at +0x9E.  On every racer it holds `R0frg00`..`R0frg03`.
        /// </summary>
        public IReadOnlyList<ArtPart> Parts { get; }

        /// <summary>
        /// The second bank of 4 positioned records at +0x164, resolved into the runtime record's +0x5E
        /// with its count at +0x5C.  On every racer it holds `R0frg50`..`R0frg53`.
        /// </summary>
        public IReadOnlyList<ArtPart> Parts2 { get; }

        /// <summary>The tail: the `u32` count at +0x1CC and that many 16-byte records from +0x1D0.</summary>
        public IReadOnlyList<ArtMount> Mounts { get; }

        /// <summary>
        /// The node's sub-parts: <see cref="ChildOffset"/> and every node its +0x08 chain reaches until
        /// the chain comes back to that first node (the original closes such a list by pointing the last
        /// node at the first, which is why its walker compares each next offset with the node the list
        /// started from).  Each entry's own <see cref="Children"/> holds its sub-parts in turn.
        /// </summary>
        public IReadOnlyList<ArtNode> Children { get; internal set; }

        /// <summary>The node's span: 0x1CC + 4 + 16 * <see cref="Mounts"/>.</summary>
        public int Bytes { get; }

        public override string ToString() => Tag + "@0x" + Offset.ToString("x", CultureInfo.InvariantCulture);
    }

    /// <summary>A whole `.ART` entry: the header and the assembly tree it points at.</summary>
    public sealed class ArtFile
    {
        /// <summary>Format word, box, length, root offset, a -1 and twelve parameter words.</summary>
        public const int HeaderBytes = 0x58;

        /// <summary>+0x00: `0x12` on all eleven files (a constant like the .SHP's, not a node count).</summary>
        public const int ExpectedWord00 = 0x12;

        public const int NodeFixedBytes = 0x1CC;      // tag .. the second bank of positioned parts
        public const int NodeMountCountAt = 0x1CC;
        public const int NodeMountsAt = 0x1D0;
        public const int MountBytes = 0x10;
        public const int NameSlotBytes = 0x0E;        // char[12] + u16
        public const int PartSlotBytes = 0x1A;        // char[12] + u16 + i32 x, y, z

        const int SlotBytes = 12;

        ArtFile(byte[] bytes, int word00, int[] bounds, int size, int rootOffset, int word24, int[] parameters,
                ArtNode root, IReadOnlyList<ArtNode> nodes)
        {
            _bytes = bytes;
            Word00 = word00;
            Bounds = bounds;
            Size = size;
            RootOffset = rootOffset;
            Word24 = word24;
            Parameters = parameters;
            Root = root;
            Nodes = nodes;
        }

        readonly byte[] _bytes;

        /// <summary>+0x00, <see cref="ExpectedWord00"/> on every shipped file.</summary>
        public int Word00 { get; }

        /// <summary>+0x04..+0x18: the model's box, <c>minX, minY, minZ, maxX, maxY, maxZ</c>.</summary>
        public IReadOnlyList<int> Bounds { get; }

        /// <summary>+0x1C: the entry's own length, which every rule below is checked against.</summary>
        public int Size { get; }

        /// <summary>+0x20: the root node's offset, 0x58 on every shipped file.</summary>
        public int RootOffset { get; }

        /// <summary>+0x24: -1 on every shipped file.</summary>
        public int Word24 { get; }

        /// <summary>
        /// +0x28..+0x54, twelve words that are identical in all eleven files.  The loader copies eight of
        /// them from +0x28 and eight more from +0x48 (the last four of which are the root node's own tag
        /// and offsets) into the runtime record at +0x7C and +0x9C, and the cull at 0x271B0 reads the box
        /// and +0x24.  Nothing here is model data, so it is exposed verbatim.
        /// </summary>
        public IReadOnlyList<int> Parameters { get; }

        /// <summary>The root node (`main`).</summary>
        public ArtNode Root { get; }

        /// <summary>Every node reached from the root, in the order the walker enters them.</summary>
        public IReadOnlyList<ArtNode> Nodes { get; }

        /// <summary>The node's raw 0x1CC-byte block and its mount records, for byte-level checks.</summary>
        public byte[] NodeBytes(ArtNode node)
        {
            if (node == null) throw new ArgumentNullException(nameof(node));
            var bytes = new byte[node.Bytes];
            Array.Copy(_bytes, node.Offset, bytes, 0, bytes.Length);
            return bytes;
        }

        /// <summary>The first mount of a node carrying <paramref name="tag"/>, or null.</summary>
        public static ArtMount FindMount(ArtNode node, string tag)
        {
            if (node == null) return null;
            foreach (var mount in node.Mounts)
                if (string.Equals(mount.Tag, tag, StringComparison.OrdinalIgnoreCase)) return mount;
            return null;
        }

        /// <summary>
        /// Parse one `.ART` entry.  Every rule below holds on all 11 shipped files, so a violation is a
        /// truncated or foreign entry and is named instead of decoded into a plausible-looking model.
        /// </summary>
        public static ContentResult<ArtFile> Parse(byte[] bytes, string label = "model")
        {
            if (bytes == null)
                return ContentResult<ArtFile>.Fail(ContentError.TooShort, "no bytes", label);
            if (bytes.Length < HeaderBytes + NodeFixedBytes + 4)
                return ContentResult<ArtFile>.Fail(ContentError.TooShort,
                    "a .ART is at least " + (HeaderBytes + NodeFixedBytes + 4) + " bytes; this entry is " +
                    bytes.Length, label);

            int word00 = I32(bytes, 0x00);
            if (word00 != ExpectedWord00)
                return ContentResult<ArtFile>.Fail(ContentError.BadHeader,
                    "the header word at +0x00 is 0x" + word00.ToString("x") + ", not 0x" +
                    ExpectedWord00.ToString("x"), label);

            int size = I32(bytes, 0x1C);
            if (size != bytes.Length)
                return ContentResult<ArtFile>.Fail(ContentError.SizeMismatch,
                    "the header says " + size + " bytes at +0x1C, the entry is " + bytes.Length, label);

            var bounds = new int[6];
            for (int i = 0; i < bounds.Length; i++) bounds[i] = I32(bytes, 0x04 + i * 4);

            int rootOffset = I32(bytes, 0x20);
            if (rootOffset < HeaderBytes || (long)rootOffset + NodeFixedBytes + 4 > bytes.Length)
                return ContentResult<ArtFile>.Fail(ContentError.BadHeader,
                    "the root node offset 0x" + rootOffset.ToString("x") + " is outside this " + bytes.Length +
                    "-byte entry", label);

            var parameters = new int[12];
            for (int i = 0; i < parameters.Length; i++) parameters[i] = I32(bytes, 0x28 + i * 4);

            var byOffset = new Dictionary<int, ArtNode>();
            ContentProblem problem = null;

            ArtNode ParseNode(int offset)
            {
                ArtNode cached;
                if (byOffset.TryGetValue(offset, out cached)) return cached;
                if (problem != null) return null;

                if (offset < 0 || offset >= bytes.Length)
                {
                    problem = new ContentProblem(ContentError.BadHeader,
                        "a node offset 0x" + offset.ToString("x") + " is outside the entry", label);
                    return null;
                }
                if ((long)offset + NodeFixedBytes + 4 > bytes.Length)
                {
                    problem = new ContentProblem(ContentError.BadHeader,
                        "the node at 0x" + offset.ToString("x") + " needs " + (NodeFixedBytes + 4) +
                        " bytes, past the end of the " + bytes.Length + "-byte entry", label);
                    return null;
                }

                string tag = Tag(bytes, offset);
                if (tag == null)
                {
                    problem = new ContentProblem(ContentError.BadHeader,
                        "the node at 0x" + offset.ToString("x") + " has no printable tag", label);
                    return null;
                }

                int child = I32(bytes, offset + 0x04);
                int sibling = I32(bytes, offset + 0x08);
                int kind = I32(bytes, offset + 0x0C);
                var position = new ArtPoint(I32(bytes, offset + 0x10), I32(bytes, offset + 0x14),
                                            I32(bytes, offset + 0x18));

                var meshes = NameBank(bytes, offset + 0x1C, 8, label, ref problem);
                var meshes2 = NameBank(bytes, offset + 0x8C, 8, label, ref problem);
                var parts = PartBank(bytes, offset + 0xFC, 4, label, ref problem);
                var parts2 = PartBank(bytes, offset + 0x164, 4, label, ref problem);
                if (problem != null) return null;

                int mountCount = I32(bytes, offset + NodeMountCountAt);
                if (mountCount < 0 || (long)offset + NodeMountsAt + (long)mountCount * MountBytes > bytes.Length)
                {
                    problem = new ContentProblem(ContentError.BadHeader,
                        "the node at 0x" + offset.ToString("x") + " says it has " + mountCount +
                        " mount records, which do not fit before the end of the entry", label);
                    return null;
                }

                var mounts = new List<ArtMount>(mountCount);
                for (int i = 0; i < mountCount; i++)
                {
                    int at = offset + NodeMountsAt + i * MountBytes;
                    string mountTag = Tag(bytes, at);
                    if (mountTag == null)
                    {
                        problem = new ContentProblem(ContentError.BadHeader,
                            "mount " + i + " of the node at 0x" + offset.ToString("x") + " has no printable tag",
                            label);
                        return null;
                    }
                    mounts.Add(new ArtMount(at, mountTag,
                        new ArtPoint(I32(bytes, at + 0x04), I32(bytes, at + 0x08), I32(bytes, at + 0x0C))));
                }

                int nodeBytes = NodeFixedBytes + 4 + mountCount * MountBytes;
                var node = new ArtNode(offset, tag, child, sibling, kind, position, meshes, meshes2, parts, parts2,
                                       mounts, nodeBytes);
                byOffset[offset] = node;
                return node;
            }

            var root = ParseNode(rootOffset);
            if (root == null)
                return ContentResult<ArtFile>.Fail(problem ?? new ContentProblem(ContentError.BadHeader,
                    "the root node could not be parsed", label));

            // link the child lists without recursion: a crafted file could otherwise chain enough
            // nodes to overflow the stack
            var linked = new HashSet<int>();
            var pending = new Stack<ArtNode>();
            pending.Push(root);
            while (pending.Count > 0 && problem == null)
            {
                var parent = pending.Pop();
                if (parent.ChildOffset == 0 || !linked.Add(parent.Offset)) continue;
                var listed = new HashSet<int>();
                int at = parent.ChildOffset;
                var children = new List<ArtNode>();
                while (true)
                {
                    if (!listed.Add(at))
                    {
                        problem = new ContentProblem(ContentError.BadHeader,
                            "the child list of " + parent.Tag + " at 0x" + parent.Offset.ToString("x") +
                            " visits 0x" + at.ToString("x") + " twice", label);
                        return ContentResult<ArtFile>.Fail(problem);
                    }
                    var child = ParseNode(at);
                    if (child == null)
                        return ContentResult<ArtFile>.Fail(problem ?? new ContentProblem(ContentError.BadHeader,
                            "a child of " + parent.Tag + " could not be parsed", label));
                    children.Add(child);
                    int next = child.SiblingOffset;
                    if (next == 0 || next == parent.ChildOffset || next == child.Offset) break;
                    at = next;
                }
                parent.Children = children;
                for (int i = children.Count - 1; i >= 0; i--) pending.Push(children[i]);
            }

            // the walker's order: a node, its sub-parts subtrees in turn
            var order = new List<ArtNode>();
            var seen = new HashSet<int>();
            var walk = new Stack<ArtNode>();
            walk.Push(root);
            while (walk.Count > 0)
            {
                var node = walk.Pop();
                if (!seen.Add(node.Offset)) continue;
                order.Add(node);
                for (int i = node.Children.Count - 1; i >= 0; i--) walk.Push(node.Children[i]);
            }

            return ContentResult<ArtFile>.Success(
                new ArtFile(bytes, word00, bounds, size, rootOffset, I32(bytes, 0x24), parameters, root, order));
        }

        static IReadOnlyList<ArtMeshReference> NameBank(byte[] bytes, int at, int slots, string label,
                                                        ref ContentProblem problem)
        {
            var bank = new List<ArtMeshReference>(slots);
            for (int i = 0; i < slots; i++)
            {
                int slot = at + i * NameSlotBytes;
                string name = Name(bytes, slot);
                if (name == null)
                {
                    problem = new ContentProblem(ContentError.BadFormat,
                        "the name in slot " + i + " at 0x" + slot.ToString("x") + " is not printable ASCII", label,
                        null, i);
                    return null;
                }
                bank.Add(new ArtMeshReference(slot, name));
            }
            return bank;
        }

        static IReadOnlyList<ArtPart> PartBank(byte[] bytes, int at, int slots, string label,
                                               ref ContentProblem problem)
        {
            var bank = new List<ArtPart>(slots);
            for (int i = 0; i < slots; i++)
            {
                int slot = at + i * PartSlotBytes;
                string name = Name(bytes, slot);
                if (name == null)
                {
                    problem = new ContentProblem(ContentError.BadFormat,
                        "the name in slot " + i + " at 0x" + slot.ToString("x") + " is not printable ASCII", label,
                        null, i);
                    return null;
                }
                bank.Add(new ArtPart(slot, name, U16(bytes, slot + 0x0C),
                    new ArtPoint(I32(bytes, slot + 0x0E), I32(bytes, slot + 0x12), I32(bytes, slot + 0x16))));
            }
            return bank;
        }

        /// <summary>
        /// A 12-byte NUL-terminated field, uppercasing nothing: the loader uppercases it in its own
        /// buffer (FUN_0002578A), the file keeps the mixed case.  Null when a byte is not printable.
        /// </summary>
        static string Name(byte[] bytes, int at)
        {
            var text = new StringBuilder(SlotBytes);
            for (int i = 0; i < SlotBytes; i++)
            {
                byte b = bytes[at + i];
                if (b == 0) break;
                if (b < 0x20 || b > 0x7E) return null;
                text.Append((char)b);
            }
            for (int i = text.Length; i < SlotBytes; i++)
                if (bytes[at + i] != 0) return null;                 // text after the NUL
            string name = text.ToString();
            int dot = name.IndexOf('.');
            string mesh = dot < 0 ? name : name.Substring(0, dot);
            if (name.Length != 0 && (mesh.Length < 1 || mesh.Length > ContentFormats.DirectoryEntryNameBytes))
                return null;                                         // no archive entry could match it
            return name;
        }

        /// <summary>A four-byte tag with its bytes reversed (`niam` reads `main`); empty allowed.</summary>
        static string Tag(byte[] bytes, int at)
        {
            var text = new StringBuilder(4);
            for (int i = 3; i >= 0; i--)
            {
                byte b = bytes[at + i];
                if (b == 0) continue;
                if (b < 0x20 || b > 0x7E) return null;
                text.Append((char)b);
            }
            return text.ToString();
        }

        static int U16(byte[] bytes, int at) => bytes[at] | (bytes[at + 1] << 8);

        static int I32(byte[] bytes, int at) =>
            bytes[at] | (bytes[at + 1] << 8) | (bytes[at + 2] << 16) | (bytes[at + 3] << 24);
    }
}
