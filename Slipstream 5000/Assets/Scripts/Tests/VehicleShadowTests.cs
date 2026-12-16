// The vehicle shadows (docs/race-screen.md, "The vehicle shadows"): the .ART node's bank 2 is the
// silhouette mesh the original draws black under the craft, and the shadow is laid on the plane
// below the craft's origin by projecting along the world's vertical.
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;

namespace Slipstream.Tests
{
    public class VehicleShadowTests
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

        static TrackModel Track(string name)
        {
            string main = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game", "SLIPSTRM.RES");
            foreach (string archive in new[] { main, Archive() })
            {
                byte[] trd = null, trc = null;
                try
                {
                    using (var file = ResArchive.Open(archive).Value)
                    {
                        trd = file.Read(ContentId.FromEntry(name, ".TRD")).Value;
                        trc = file.Read(ContentId.FromEntry(name, ".TRC")).Value;
                    }
                }
                catch
                {
                    continue;
                }
                if (trd == null || trc == null) continue;
                return TrackModel.Parse(name, trd, trc);
            }
            Assert.Fail(name + " is not in the game archives");
            return null;
        }

        [Test]
        public void TheSecondBankOfTheModelIsTheShadowCopy()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var art = ArtFile.Parse(Entry("RACER0", ".ART"), "RACER0.ART");
            Assert.IsTrue(art.Ok, art.Problem?.ToString());

            // bank 2 (node +0x4C's 8 slots, the runtime record's shadow chain) names the shadow meshes:
            // three slots on RACER0 - the header's second threshold table has three distances - the
            // simplified copies RACER0S, RACER0SS and RACER0SD
            var slots = art.Value.Root.Meshes2;
            Assert.AreEqual("RACER0S", slots[0].MeshName);
            Assert.AreEqual("RACER0SS", slots[1].MeshName);
            Assert.AreEqual("RACER0SD", slots[2].MeshName);

            var shape = ShpFile.Parse(Entry("RACER0S", ".SHP"), "RACER0S.SHP");
            Assert.IsTrue(shape.Ok, shape.Problem?.ToString());
            // measured: 50 vertices, 24 faces - a simplified craft, not a flat sheet
            Assert.AreEqual(50, shape.Value.Vertices.Count);
            Assert.AreEqual(24, shape.Value.Faces.Count);

            // the DRONE is the one whose shadow copy is already almost flat: 18 vertices, 10 faces
            var drone = ArtFile.Parse(Entry("DRONE", ".ART"), "DRONE.ART");
            Assert.IsTrue(drone.Ok, drone.Problem?.ToString());
            Assert.AreEqual("DRONES", drone.Value.Root.Meshes2[0].MeshName);
            var droneShadow = ShpFile.Parse(Entry("DRONESS", ".SHP"), "DRONESS.SHP");
            Assert.IsTrue(droneShadow.Ok, droneShadow.Problem?.ToString());
            Assert.AreEqual(18, droneShadow.Value.Vertices.Count);
            Assert.AreEqual(10, droneShadow.Value.Faces.Count);
        }

        [Test]
        public void TheSilhouetteIsBuiltFromThePoolAtSixtyFourth()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var shape = ShpFile.Parse(Entry("RACER0S", ".SHP"), "RACER0S.SHP");
            Assert.IsTrue(shape.Ok, shape.Problem?.ToString());

            Vector3[] positions;
            int[] triangles;
            CraftShadow.BuildGeometry(shape.Value, out positions, out triangles);

            Assert.AreEqual(shape.Value.Vertices.Count, positions.Length);
            Assert.AreEqual(new Vector3(shape.Value.Vertices[0].X, shape.Value.Vertices[0].Y, shape.Value.Vertices[0].Z) *
                            ShpMeshBuilder.VertexScale, positions[0]);
            // one triangle per fan step of every face, no face dropped
            int expected = 0;
            foreach (var face in shape.Value.Faces) expected += Mathf.Max(0, face.Indices.Length - 2);
            Assert.AreEqual(expected * 3, triangles.Length);
        }

        [Test]
        public void TheShadowIsLaidOnThePlaneBelowTheCraft()
        {
            // The original projects every shadow vertex along the world's vertical onto the plane of
            // the road it is drawn on (FUN_0001CC70).  The port keeps that: x and z are the craft's
            // own transformed vertex, y is the plane (the craft's origin less the measured drop).
            var go = new GameObject("shadow plane test");
            go.transform.position = new Vector3(3f, 16.5f, -2f);
            go.transform.rotation = Quaternion.Euler(20f, 35f, 15f);

            Vector3 local = new Vector3(0.5f, 0f, 1.25f);
            Vector3 world = go.transform.TransformPoint(local);
            float planeY = go.transform.position.y - CraftShadow.PlaneDrop;

            Vector3 laid = CraftShadow.Project(world, planeY);
            Assert.AreEqual(world.x, laid.x, 1e-5f);
            Assert.AreEqual(world.z, laid.z, 1e-5f);
            Assert.AreEqual(planeY, laid.y, 1e-5f);
            Assert.AreEqual(0.405f, CraftShadow.PlaneDrop, 1e-6f);

            Object.DestroyImmediate(go);
        }

        [Test]
        public void TheShadowMaterialIsTheProjectsOwnUnlitBlack()
        {
            // A player build holds no built-in shader that no packed asset references, so Unity's
            // Unlit/Color is not there: the shadow's material has to come from a shader the port owns
            // and keeps in a Resources folder.  Without it the material fell back to the palette
            // shader, which samples a LUT the shadow has no palette for - the shadows came out white.
            var shader = Shader.Find(CraftShadow.ShadowShader);
            Assert.IsNotNull(shader, CraftShadow.ShadowShader + " must live in a Resources folder");
            Assert.AreEqual(CraftShadow.ShadowShader, shader.name);

            var material = new Material(shader);
            try
            {
                Assert.AreEqual(Color.black, material.color, "the material's own colour is the black");
                material.SetColor("_Color", Color.black);
                Assert.AreEqual(Color.black, material.color);
            }
            finally
            {
                Object.DestroyImmediate(material);
            }
        }

        [Test]
        public void TheShadowPlaneIsTheRoadUnderTheCraft()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            // A drone's position at the mirror frame of the recorded CAN run (harness dump at poll
            // 103 960 700).  The original's shadow for it lay on a plane 0.4046 world units below the
            // craft origin, tilted 1.6 degrees - the road panel's own plane.  The lookup must find
            // that same plane, not a wall beside the road.
            var track = Track("CAN");
            int x = 4567387, y = 1080556, z = 3173281;
            int slot = track.FindSlotAt(0, x, y, z);
            Assert.AreEqual(0x1ED4, slot);

            TrackVector3 anchor, normal;
            Assert.IsTrue(track.TryFindShadowPlane(slot, x, y, z, out anchor, out normal));
            Assert.GreaterOrEqual(normal.RawY, 0x200, "a wall is not a shadow plane (FUN_0001AB34)");
            Assert.AreEqual(16377, normal.RawY);

            long distance = ((long)(x - anchor.RawX) * normal.RawX + (long)(y - anchor.RawY) * normal.RawY +
                             (long)(z - anchor.RawZ) * normal.RawZ) >> 14;
            float drop = distance / (float)normal.RawY * (16384f / 65536f);
            Assert.AreEqual(0.4046f, drop, 0.01f);
        }

        [Test]
        public void ProjectingOntoTheRoadPlaneKeepsTheCraftAboveIt()
        {
            // A banked road panel: 20 degrees of slope.  The projection moves the vertex along the
            // world's vertical only, so its plan position is unchanged and its height is the road's.
            Vector3 normal = Quaternion.Euler(20f, 0f, 0f) * Vector3.up;
            Vector3 anchor = new Vector3(10f, 4f, -6f);

            Vector3 craft = new Vector3(12f, 5.4f, -4.5f);
            Vector3 laid = CraftShadow.ProjectOntoPlane(craft, anchor, normal);

            Assert.AreEqual(craft.x, laid.x, 1e-4f);
            Assert.AreEqual(craft.z, laid.z, 1e-4f);
            Assert.AreEqual(0f, Vector3.Dot(laid - anchor, normal), 1e-4f);
            Assert.Less(laid.y, craft.y);
        }

        [Test]
        public void EverySlotOriginGetsAProjectablePlane()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            foreach (string name in new[] { "CAN", "NORWAY" })
            {
                var track = Track(name);
                int found = 0;
                foreach (var slot in track.Slots)
                {
                    TrackVector3 origin = slot.Origin;
                    int at = track.FindSlotAt(0, origin.RawX, origin.RawY, origin.RawZ);
                    if (at == 0) continue;
                    TrackVector3 anchor, normal;
                    if (!track.TryFindShadowPlane(at, origin.RawX, origin.RawY, origin.RawZ, out anchor, out normal))
                        continue;
                    found++;
                    Assert.GreaterOrEqual(normal.RawY, 0x200, name + " slot " + at.ToString("x"));
                }
                Assert.Greater(found, track.Slots.Count * 3 / 4, name);
            }
        }
    }
}

