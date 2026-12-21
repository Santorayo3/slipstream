// The four banks of an .ART node are not four parts of one hull (docs/formats/art.md, "The banks are
// levels of detail"): bank 1 is the articulated model's level-of-detail chain - FUN_00011E2F picks a
// slot from the eight thresholds at the header's +0x28 and FUN_00011EBA reads that slot out of bank 1 -
// bank 2 is the second chain the other draw entry uses, and banks 3/4 are the crash fragments
// FUN_00012183 picks a debris record from.
//
// The port has the headroom and has no LOD at all: every node draws bank 1's slot 0, the nearest and
// most detailed mesh.  These tests pin the two halves of that claim - slot 0 really is the most
// detailed mesh of its node, and the built ship draws exactly one mesh per node.
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Game;
using UnityEditor;
using UnityEngine;

namespace Slipstream.Tests
{
    public class ShipLodTests
    {
        static string Archive()
        {
            string path = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game", "SLIPCD.RES");
            return File.Exists(path) ? path : null;
        }

        static byte[] Entry(string name, string extension)
        {
            using (var archive = ResArchive.Open(Archive()).Value)
            {
                var read = archive.Read(ContentId.FromEntry(name, extension));
                Assert.IsTrue(read.Ok, read.Problem?.ToString());
                return read.Value;
            }
        }

        static ArtFile Model(string name)
        {
            var parsed = ArtFile.Parse(Entry(name, ".ART"), name + ".ART");
            Assert.IsTrue(parsed.Ok, parsed.Problem?.ToString());
            return parsed.Value;
        }

        static ShpFile Shape(string meshName)
        {
            var parsed = ShpFile.Parse(Entry(meshName, ".SHP"), meshName + ".SHP");
            Assert.IsTrue(parsed.Ok, parsed.Problem?.ToString());
            return parsed.Value;
        }

        /// <summary>Triangles in a .SHP: every face is a fan of its corner count.</summary>
        static int Triangles(string meshName)
        {
            int count = 0;
            foreach (var face in Shape(meshName).Faces) count += face.VertexCount - 2;
            return count;
        }

        static void Walk(ArtNode node, List<ArtNode> into)
        {
            into.Add(node);
            foreach (var child in node.Children) Walk(child, into);
        }

        /// <summary>The bank's non-empty name slots, in slot order (the reader always returns eight).</summary>
        static List<string> Named(IReadOnlyList<ArtMeshReference> slots)
        {
            var names = new List<string>();
            foreach (var slot in slots)
                if (!slot.IsEmpty) names.Add(slot.MeshName);
            return names;
        }

        static List<ArtNode> Nodes(ArtFile model)
        {
            var nodes = new List<ArtNode>();
            Walk(model.Root, nodes);
            return nodes;
        }

        /// <summary>
        /// Opens the content source for the runtime-path check: the project's settings when they name a
        /// source, otherwise <c>res/game</c> - the same rule as <c>AssetPipelineTests.OpenContent</c>.
        /// </summary>
        static bool OpenStore()
        {
            if (ContentRuntime.Ready) return true;

            var settings = AssetDatabase.LoadAssetAtPath<ContentSettings>(ContentSetup.SettingsPath);
            if (settings != null && !string.IsNullOrEmpty(settings.ResolveSourcePath()))
                return ContentPreview.EnsureStarted(settings);

            if (Archive() == null) return false;

            var probe = ScriptableObject.CreateInstance<ContentSettings>();
            probe.hideFlags = HideFlags.DontSave;
            probe.SetPaths(Path.Combine(BuildAudit.RepositoryRoot(), "res", "game"), null);
            return ContentPreview.EnsureStarted(probe);
        }

        static readonly string[] Assemblies =
        {
            "racer0", "racer1", "racer2", "racer3", "racer4", "racer5", "racer6", "racer7", "racer8", "racer9", "drone"
        };

        [Test]
        public void BankOneIsADescendingLodLadderOfOneShape()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var root = Model("racer0").Root;
            var levels = Named(root.Meshes);
            Assert.AreEqual(6, levels.Count, "RACER0's main node fills six of bank 1's eight slots");

            // 466, 270, 118, 66, 38, 22 - the ladder falls away from slot 0
            var triangles = new List<int>();
            foreach (string level in levels) triangles.Add(Triangles(level));
            CollectionAssert.AreEqual(new[] { 466, 270, 118, 66, 38, 22 }, triangles,
                                      "slot 0 is the most detailed mesh of the node");

            // ... and the six are the same hull, so they can be swapped for each other: the wingspan (X)
            // and the length (Z) stay put - only vertical detail (Y) is dropped by the coarse levels
            var body = Shape(levels[0]).WorldBounds;
            float bodyHeight = Mathf.Abs(body[3] - body[2]);
            for (int i = 1; i < levels.Count; i++)
            {
                var bounds = Shape(levels[i]).WorldBounds;
                for (int axis = 0; axis < 6; axis += 4)
                {
                    float span = Mathf.Abs(body[axis + 1] - body[axis]);
                    Assert.That(bounds[axis], Is.EqualTo(body[axis]).Within(0.15f * span),
                                "slot " + i + " covers the same box as slot 0 on axis " + axis);
                    Assert.That(bounds[axis + 1], Is.EqualTo(body[axis + 1]).Within(0.15f * span),
                                "slot " + i + " covers the same box as slot 0 on axis " + axis + 1);
                }
                Assert.LessOrEqual(Mathf.Abs(bounds[3] - bounds[2]), bodyHeight * 1.05f,
                                   "slot " + i + " is no taller than the detailed hull");
            }

            // bank 2 is coarser than slot 0, i.e. the other chain is not the detailed one
            Assert.Less(Triangles(Named(root.Meshes2)[0]), triangles[0]);
        }

        [Test]
        public void TheHeaderCarriesTheSwitchingDistances()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            // the twelve words at +0x28: six switching distances, two spare, then four for bank 2
            var expected = new[] { 41480, 68320, 107360, 146400, 195200, 4880000, 0, 0, 63440, 195200, 3904000, 0 };
            foreach (string name in Assemblies)
                CollectionAssert.AreEqual(expected, Model(name).Parameters, name + ".ART's header words");

            for (int i = 1; i < 6; i++)
                Assert.Greater(expected[i], expected[i - 1], "the switching distances ascend");
        }

        [Test]
        public void EveryNodeDrawsItsFirstSlot()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            int drawn = 0;
            foreach (string name in Assemblies)
            {
                foreach (var node in Nodes(Model(name)))
                {
                    Assert.LessOrEqual(node.Meshes.Count, 8, "a bank holds eight slots");
                    bool any = false;
                    for (int i = 0; i < node.Meshes.Count; i++) any |= !node.Meshes[i].IsEmpty;
                    if (!any) continue;

                    Assert.IsFalse(node.Meshes[0].IsEmpty,
                                   name + ".ART's '" + node.Tag + "' has meshes but no slot 0");
                    drawn++;
                }
            }

            Assert.AreEqual(47, drawn, "one drawn mesh per node across the eleven assemblies");
        }

        [Test]
        public void TheAssembledRacerDrawsTheTopLevelOfEveryNode()
        {
            if (!OpenStore())
                Assert.Ignore("no content source (res/game or the settings asset)");

            var host = new GameObject("lod probe");
            host.SetActive(false);
            try
            {
                var hydrator = host.AddComponent<ShipAssemblyHydrator>();
                hydrator.ForceRuntimePath = true;
                hydrator.Configure("racer0.art");
                hydrator.LoadContentAsync().GetAwaiter().GetResult();

                Assert.IsNotNull(hydrator.Assembly, "the runtime path assembled nothing: " + hydrator.LastProblem);
                Assert.IsEmpty(hydrator.Problems, string.Join("; ", hydrator.Problems));

                var meshes = new List<Transform>();
                foreach (var filter in host.GetComponentsInChildren<MeshFilter>(true))
                    meshes.Add(filter.transform);

                Assert.AreEqual(4, meshes.Count, "one mesh per node: main, fan1, shld, drv1");
                var names = new List<string>();
                foreach (var mesh in meshes) names.Add(mesh.name);
                CollectionAssert.AreEquivalent(
                    new[] { "bank1[0] RACER0", "bank1[0] RACER0F0", "bank1[0] RACER0SH", "bank1[0] RACER0H" }, names,
                    "the drawn mesh is bank 1's slot 0, with no second chain and no fragments");

                // and the body really is the detailed one: all 466 triangles of RACER0's slot 0, the sixteen
                // two-sided lining quads included (the cull picks their visible side, `ShpMeshBuilder`)
                var body = meshes.Find(t => t.name == "bank1[0] RACER0");
                Assert.AreEqual(466, body.GetComponent<MeshFilter>().sharedMesh.triangles.Length / 3,
                                "the hull is RACER0, the most detailed bank-1 slot");
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
