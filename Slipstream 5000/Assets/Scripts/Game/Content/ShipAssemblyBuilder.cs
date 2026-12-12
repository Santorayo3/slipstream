// A decoded .ART tree as a real GameObject hierarchy (docs/assemblies.md).
//
// The assembly is authored, not regenerated: every node is a child transform, every drawn mesh is a
// child with a MeshFilter/MeshRenderer, and every mount point is an empty transform named after its
// tag - so a laser can be parented to `main/mount lasl` in the Editor and the same anchor exists in
// the player after the strip.
//
// Three deliberate choices, all marked:
//   * a node's position is relative to its parent's (ArtAssembly accumulates the path);
//   * the file's positions use a unit ~1.199x the .SHP's 1/64 (art.md, "Measured cross-checks"), so a
//     position is divided by that factor before it meets a vertex.  The factor's cause is unknown, so
//     it is a presentation constant here, not a format claim;
//   * bank 1's slot 0 is the ship.  The four banks are not four parts of one hull: bank 1 is the
//     articulated model's six-level LOD chain, bank 2 the second chain the other draw entry uses, and
//     banks 3/4 the crash fragments a debris record picks from (art.md, "The banks are levels of
//     detail").  The port always draws the most detailed level.
// The axis convention is the mesh builder's and the game's: a model's +Z is its nose and +X its right
// (the entity matrix's columns 2 and 0, docs/formats/shp.md "The Unity side"), so a file position
// stays (x, y, z) - a mount and the mesh it belongs to stay in one frame with the track's own axes.
using System;
using System.Collections.Generic;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    public static class ShipAssemblyBuilder
    {
        /// <summary>
        /// The ratio between the `.ART` header box and the body mesh's box, measured on nine of the ten
        /// racers (1.1985..1.2005; art.md).  Applied to positions only - vertices are already 1/64.
        /// </summary>
        public const float ArtUnitsPerMeshUnit = 1.199f;

        /// <summary>
        /// The bank-1 slot the renderer takes.  The original picks a slot per model from the eight
        /// thresholds at the `.ART` header's `+0x28`: `FUN_00011E2F` compares them with the model's
        /// camera-space depth (`FUN_0002701E`'s ECX, scaled by `[0x180FC]`) and takes the first slot whose
        /// threshold is larger, so **slot 0 is the nearest, most detailed mesh**; `FUN_00011EBA` reads
        /// `word[record + 0x3C + 2*slot]`, i.e. bank 1's handle at that slot.  The port has the headroom
        /// and always takes slot 0 - RACER0's six levels are 466, 270, 118, 66, 38 and 22 triangles.
        /// </summary>
        public const int HighestDetail = 0;

        /// <summary>
        /// One `.ART` unit in `.TRC` pool words: the mesh's 1/64, reduced by the measured ratio.  A
        /// prefab is therefore authored in the same unit the track's pool words carry (a pool word is
        /// 1/1024 world units), and the craft root supplies that last factor
        /// (`RaceSession.CraftScale`, docs/assemblies.md).
        /// </summary>
        public const float WorldUnitsPerArtUnit = 1f / ArtUnitsPerMeshUnit / 64f;

        public delegate Mesh MeshSource(string meshName);
        public delegate Material[] MaterialSource(string meshName);

        public static Vector3 ToLocal(ArtPoint position) => ToLocal(position.X, position.Y, position.Z);

        /// <summary>A file position as a local offset, in the mesh builder's axis order and unit.</summary>
        public static Vector3 ToLocal(long x, long y, long z) =>
            new Vector3(x, y, z) * WorldUnitsPerArtUnit;

        /// <summary>
        /// Builds the hierarchy.  A mesh the <paramref name="meshes"/> source cannot supply is still an
        /// anchor (an empty GameObject with the slot's name), so a missing part is visible and named
        /// instead of silently dropped; every such name lands in <paramref name="problems"/>.
        /// </summary>
        public static GameObject Build(ArtAssembly assembly, string name, MeshSource meshes, MaterialSource materials,
                                       List<string> problems = null)
        {
            if (assembly == null) throw new ArgumentNullException(nameof(assembly));

            var root = new GameObject(string.IsNullOrEmpty(name) ? assembly.Model.Root.Tag : name);
            Fill(root.transform, assembly, meshes, materials, problems);
            return root;
        }

        /// <summary>
        /// Adds the assembly's node hierarchy under <paramref name="root"/>.  The bake and the runtime
        /// hydrator both go through here, so the authored prefab and the player's rebuild cannot differ.
        /// Each node gets one drawn mesh - bank 1's level <see cref="HighestDetail"/> - and its mounts.
        /// </summary>
        public static void Fill(Transform root, ArtAssembly assembly, MeshSource meshes, MaterialSource materials,
                                List<string> problems = null)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            if (assembly == null) throw new ArgumentNullException(nameof(assembly));
            AddNode(root, assembly.Model.Root, meshes, materials, problems);
        }

        static void AddNode(Transform parent, ArtNode node, MeshSource meshes, MaterialSource materials,
                            List<string> problems)
        {
            var host = new GameObject(node.Tag);
            host.transform.SetParent(parent, false);
            host.transform.localPosition = ToLocal(node.Position);

            // Bank 1 is the articulated model's LOD chain (art.md, "The banks are levels of detail");
            // bank 2 is the second chain the other draw entry uses, and banks 3 and 4 are the crash
            // fragments FUN_00012183 picks a debris record from - none of them is part of the ship.
            AddLod(host.transform, node.Meshes, meshes, materials, problems);
            AddMounts(host.transform, node);

            foreach (var child in node.Children) AddNode(host.transform, child, meshes, materials, problems);
        }

        static void AddLod(Transform parent, IReadOnlyList<ArtMeshReference> slots, MeshSource meshes,
                           MaterialSource materials, List<string> problems)
        {
            if (slots.Count <= HighestDetail) return;
            var slot = slots[HighestDetail];
            if (slot.IsEmpty) return;
            var part = Attach(parent, MeshObjectName(1, HighestDetail, slot.MeshName), Vector3.zero, meshes,
                              materials, slot.MeshName, problems);
            if (part != null) part.name = MeshObjectName(1, HighestDetail, slot.MeshName);
        }

        static void AddMounts(Transform parent, ArtNode node)
        {
            for (int i = 0; i < node.Mounts.Count; i++)
            {
                var mount = node.Mounts[i];
                var anchor = new GameObject(MountObjectName(i, mount.Tag));
                anchor.transform.SetParent(parent, false);
                anchor.transform.localPosition = ToLocal(mount.Position);
            }
        }

        static GameObject Attach(Transform parent, string objectName, Vector3 local, MeshSource meshes,
                                 MaterialSource materials, string meshName, List<string> problems)
        {
            var host = new GameObject(objectName);
            host.transform.SetParent(parent, false);
            host.transform.localPosition = local;

            var mesh = meshes != null ? meshes(meshName) : null;
            if (mesh == null)
            {
                if (problems != null) problems.Add(meshName + ": no mesh for this slot");
                return host;
            }

            host.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = host.AddComponent<MeshRenderer>();
            var slots = materials != null ? materials(meshName) : null;
            if (slots != null) renderer.sharedMaterials = slots;
            return host;
        }

        /// <summary>"bank1[0] RACER0" - the bank and the slot come first because a bank may name one mesh twice.</summary>
        public static string MeshObjectName(int bank, int slot, string meshName) =>
            "bank" + bank + "[" + slot + "] " + meshName;

        /// <summary>"mount[1] lasl" (the empty sixth slot of every racer reads "mount[5] (empty)").</summary>
        public static string MountObjectName(int slot, string tag) =>
            "mount[" + slot + "] " + (string.IsNullOrEmpty(tag) ? "(empty)" : tag);
    }
}
