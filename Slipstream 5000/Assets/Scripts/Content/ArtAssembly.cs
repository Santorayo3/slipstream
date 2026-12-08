// The .ART tree as an assembly: every mesh the game would place, with where it goes in the model.
// See docs/formats/art.md for the decode and docs/assemblies.md for what is and is not claimed.
//
// ArtFile decodes the file (nodes, four banks, mounts); this class adds the two things an assembly
// needs and a byte map does not: the *world* position of every placed mesh (the node's offset
// accumulated down the tree plus the slot's own position) and a stable slot identity (bank + index),
// because a bank may name the same mesh twice (DRONE does: "DRONE" fills three slots).
//
// Engine-free on purpose: positions stay in the file's integers, so the arithmetic is exact and the
// Unity side is the only place a float appears.
using System;
using System.Collections.Generic;

namespace Slipstream.Content
{
    /// <summary>One mesh the assembly places, at its world position in the .ART's own integer units.</summary>
    public sealed class AssemblyPlacement
    {
        public AssemblyPlacement(string nodeTag, string nodePath, int bank, int slot, string meshName,
                                 long x, long y, long z)
        {
            NodeTag = nodeTag;
            NodePath = nodePath;
            Bank = bank;
            Slot = slot;
            MeshName = meshName;
            X = x;
            Y = y;
            Z = z;
        }

        /// <summary>The node's own tag ("main", "jet1", ...).</summary>
        public string NodeTag { get; }

        /// <summary>The node's path from the root, "main/jet1".</summary>
        public string NodePath { get; }

        /// <summary>1..4: the two name banks without a position, then the two banks with one.</summary>
        public int Bank { get; }

        /// <summary>The slot inside that bank, 0-based.</summary>
        public int Slot { get; }

        /// <summary>The `.SHP` entry name (no extension), as the assembly names it.</summary>
        public string MeshName { get; }

        /// <summary>World position in the file's units: the node offsets down the path plus the slot's own.</summary>
        public long X { get; }
        public long Y { get; }
        public long Z { get; }

        public override string ToString() =>
            "bank" + Bank + "[" + Slot + "] " + MeshName + " at " + NodePath + " (" + X + ", " + Y + ", " + Z + ")";
    }

    /// <summary>One mount point (a laser, the weapon, the head, the smoke) at its world position.</summary>
    public sealed class AssemblyMount
    {
        public AssemblyMount(string nodePath, int slot, string tag, long x, long y, long z)
        {
            NodePath = nodePath;
            Slot = slot;
            Tag = tag;
            X = x;
            Y = y;
            Z = z;
        }

        public string NodePath { get; }

        /// <summary>The slot in the node's mount tail, 0-based.</summary>
        public int Slot { get; }

        /// <summary>The four-character tag, decoded back to front ("lasl", "weap", ...); may be empty.</summary>
        public string Tag { get; }

        public long X { get; }
        public long Y { get; }
        public long Z { get; }

        public bool IsEmpty => string.IsNullOrEmpty(Tag) && X == 0 && Y == 0 && Z == 0;

        public override string ToString() => "mount '" + Tag + "' at " + NodePath + " (" + X + ", " + Y + ", " + Z + ")";
    }

    public sealed class ArtAssembly
    {
        ArtAssembly(ArtFile model, IReadOnlyList<AssemblyPlacement> placements, IReadOnlyList<AssemblyMount> mounts,
                    int nodeCount, int depth)
        {
            Model = model;
            Placements = placements;
            Mounts = mounts;
            NodeCount = nodeCount;
            Depth = depth;
        }

        public ArtFile Model { get; }
        public IReadOnlyList<AssemblyPlacement> Placements { get; }
        public IReadOnlyList<AssemblyMount> Mounts { get; }
        public int NodeCount { get; }

        /// <summary>The longest node path (1 for a single-node model such as <c>DRONE</c>).</summary>
        public int Depth { get; }

        /// <summary>How many placements carry a mesh a cache has to hold (names repeat across slots).</summary>
        public IReadOnlyList<string> DistinctMeshNames
        {
            get
            {
                var seen = new List<string>();
                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var placement in Placements)
                    if (set.Add(placement.MeshName)) seen.Add(placement.MeshName);
                return seen;
            }
        }

        public static ArtAssembly Create(ArtFile model)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));

            var placements = new List<AssemblyPlacement>();
            var mounts = new List<AssemblyMount>();
            int depth = 0;
            int nodes = Walk(model.Root, "", 0, 0, 0, model.Root.Tag, placements, mounts, ref depth);
            return new ArtAssembly(model, placements, mounts, nodes, depth);
        }

        /// <summary>
        /// The node's offsets are relative to its parent's: a rotor's position is where it sits in the pod
        /// that carries it, not a second copy of the pod's.  Proven by the data rather than assumed -
        /// `RACER8`'s two drivers are both at (0, 205, 0) under shields that stand at (0, -8, 1172) and
        /// (0, -8, -308), and `RACER1`'s rotors both sit at (0, 0, 840) under pods at +x and -x.
        /// </summary>
        static int Walk(ArtNode node, string parentPath, long x, long y, long z, string tagPath,
                        List<AssemblyPlacement> placements, List<AssemblyMount> mounts, ref int depth)
        {
            string path = parentPath.Length == 0 ? node.Tag : parentPath + "/" + node.Tag;
            long wx = x + node.Position.X, wy = y + node.Position.Y, wz = z + node.Position.Z;

            int walked = 1;
            int nodeDepth = path.Split('/').Length;
            if (nodeDepth > depth) depth = nodeDepth;

            for (int i = 0; i < node.Meshes.Count; i++)
            {
                var reference = node.Meshes[i];
                if (reference.IsEmpty) continue;
                placements.Add(new AssemblyPlacement(node.Tag, path, 1, i, reference.MeshName, wx, wy, wz));
            }
            for (int i = 0; i < node.Meshes2.Count; i++)
            {
                var reference = node.Meshes2[i];
                if (reference.IsEmpty) continue;
                placements.Add(new AssemblyPlacement(node.Tag, path, 2, i, reference.MeshName, wx, wy, wz));
            }
            for (int i = 0; i < node.Parts.Count; i++)
            {
                var part = node.Parts[i];
                if (part.IsEmpty) continue;
                placements.Add(new AssemblyPlacement(node.Tag, path, 3, i, part.MeshName,
                                                     wx + part.Position.X, wy + part.Position.Y, wz + part.Position.Z));
            }
            for (int i = 0; i < node.Parts2.Count; i++)
            {
                var part = node.Parts2[i];
                if (part.IsEmpty) continue;
                placements.Add(new AssemblyPlacement(node.Tag, path, 4, i, part.MeshName,
                                                     wx + part.Position.X, wy + part.Position.Y, wz + part.Position.Z));
            }
            for (int i = 0; i < node.Mounts.Count; i++)
            {
                var mount = node.Mounts[i];
                mounts.Add(new AssemblyMount(path, i, mount.Tag,
                                             wx + mount.Position.X, wy + mount.Position.Y, wz + mount.Position.Z));
            }

            foreach (var child in node.Children)
                walked += Walk(child, path, wx, wy, wz, tagPath, placements, mounts, ref depth);
            return walked;
        }
    }
}
