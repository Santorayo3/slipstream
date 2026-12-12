// Where a ship's colour comes from (docs/formats/mat.md, "the .SHP shade"): the .MAT record is a shade
// ramp of palette indices - `RedMetal` 48..63, `GreenMetal` 112..127 - and the renderer walks that ramp
// with the face's own light term (`FUN_0001CE38`), so a hull is always inside its own colour family while
// the normal decides how far into the ramp a face sits.  `ShipShading` is that transcription.
//
// These tests hold two things: the formula (unlit and fully lit faces land on the ramp's ends) and the
// fact the game relies on - each racer's faces name *different* materials, which is why ten opponents do
// not share one colour.  Before this, the viewer looked up the nearest palette entry to the record's three
// ramp bytes and every ship came out the same colour.
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Game;
using UnityEngine;

namespace Slipstream.Tests
{
    public class ShipColourTests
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

        static MaterialFile Cars()
        {
            var parsed = MaterialFile.Parse(Entry("CARS", ".MAT"), "CARS.MAT");
            Assert.IsTrue(parsed.Ok, parsed.Problem?.ToString());
            return parsed.Value;
        }

        static ShpFile Ship(string name)
        {
            var parsed = ShpFile.Parse(Entry(name, ".SHP"), name + ".SHP");
            Assert.IsTrue(parsed.Ok, parsed.Problem?.ToString());
            return parsed.Value;
        }

        /// <summary>
        /// Opens the content source for the runtime-path check: the project's settings when they name a
        /// source, otherwise <c>res/game</c> - the same rule as <c>AssetPipelineTests.OpenContent</c>.
        /// </summary>
        static bool OpenStore()
        {
            if (ContentRuntime.Ready) return true;

            var settings = UnityEditor.AssetDatabase.LoadAssetAtPath<ContentSettings>(ContentSetup.SettingsPath);
            if (settings != null && !string.IsNullOrEmpty(settings.ResolveSourcePath()))
                return ContentPreview.EnsureStarted(settings);

            if (Archive() == null) return false;

            var probe = ScriptableObject.CreateInstance<ContentSettings>();
            probe.hideFlags = HideFlags.DontSave;
            probe.SetPaths(Path.Combine(BuildAudit.RepositoryRoot(), "res", "game"), null);
            return ContentPreview.EnsureStarted(probe);
        }

        static readonly string[] Racers =
        {
            "racer0", "racer1", "racer2", "racer3", "racer4", "racer5", "racer6", "racer7", "racer8", "racer9"
        };

        [Test]
        public void AFaceIsPaintedAtAnEntryOfItsOwnRamp()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var cars = Cars();

            // `RedMetal` is 48..63 with `ambient*f18 = 3128` and `f1A` = 1.0, so a face whose normal points
            // down (or sideways) is 48 + 15 * 3128/16384 = 50 and a face pointing straight up is the ramp's
            // top, 63.
            var red = cars.Find("RedMetal");
            Assert.IsTrue(red.HasValue);
            Assert.AreEqual(48, red.Value.ShadeBase);
            Assert.AreEqual(63, red.Value.ShadeTop);
            Assert.AreEqual(50, ShipShading.RampIndex(red.Value, -1f));
            Assert.AreEqual(50, ShipShading.RampIndex(red.Value, 0f));
            Assert.AreEqual(63, ShipShading.RampIndex(red.Value, 1f));

            // every ship material stays inside its own ramp and never walks backwards
            foreach (var record in cars.Materials)
            {
                int previous = int.MinValue;
                for (int step = 0; step <= 8; step++)
                {
                    int index = ShipShading.RampIndex(record, step / 8f);
                    Assert.That(index, Is.InRange(record.ShadeBase, Mathf.Max(record.ShadeBase, record.ShadeTop)),
                                record.Name + " leaves its ramp");
                    Assert.That(index, Is.GreaterThanOrEqualTo(previous), record.Name + " is not monotone");
                    previous = index;
                }

                // the branch the shader does not model: no material a racer's faces name sets the
                // constant-shade factor (the navigation markers do - they are not ship parts)
                foreach (string racer in Racers)
                    foreach (var name in Ship(racer).MaterialNames)
                    {
                        var used = cars.Find(name.Name);
                        if (!used.HasValue) continue;
                        Assert.AreEqual(0, used.Value.Factor16, name.Name + " takes the constant-shade branch");
                    }
            }

            // a record with no lighting factors at all (the lasers) is painted at the full light
            var laser = cars.Find("RedLaser");
            Assert.IsTrue(laser.HasValue);
            Assert.AreEqual(ShipShading.AmbientLight + ShipShading.DiffuseLight, ShipShading.ShadeConstant(laser.Value));
            Assert.AreEqual(0, ShipShading.ShadeGain(laser.Value));
        }

        [Test]
        public void EachRacerNamesItsOwnMaterialFamily()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var cars = Cars();

            // the hull material of each ship, measured: this is where the opponents' colours come from
            var hull = new Dictionary<string, string>
            {
                { "racer0", "REDMETAL" }, { "racer1", "SHINYBLACK" }, { "racer2", "GREENMETAL" },
                { "racer3", "PURPLEMETAL" }, { "racer4", "ORANGEMETAL" }, { "racer5", "SHINYBLACK" },
                { "racer6", "BLUEMETAL" }, { "racer7", "BLUEMETAL" }, { "racer8", "FLAT RED" },
                { "racer9", "ORANGEMETAL" },
            };

            var bases = new HashSet<int>();
            foreach (string racer in Racers)
            {
                var shape = Ship(racer);
                var record = cars.Find(hull[racer]);
                Assert.IsTrue(record.HasValue, racer + " has no " + hull[racer]);

                bool used = false;
                foreach (var name in shape.MaterialNames)
                    if (string.Equals(name.Name, hull[racer], System.StringComparison.OrdinalIgnoreCase)) used = true;
                Assert.IsTrue(used, racer + ".shp's faces do not name " + hull[racer]);

                bases.Add(record.Value.ShadeBase);
            }

            // red, black, green, purple, orange, blue: the ten racers do not share one colour
            Assert.GreaterOrEqual(bases.Count, 5, "the ten racers use only " + bases.Count + " colour families");

            // and the family each one lands in, as measured
            Assert.AreEqual(48, cars.Find("REDMETAL").Value.ShadeBase);
            Assert.AreEqual(112, cars.Find("GREENMETAL").Value.ShadeBase);
            Assert.AreEqual(96, cars.Find("PURPLEMETAL").Value.ShadeBase);
            Assert.AreEqual(64, cars.Find("BLUEMETAL").Value.ShadeBase);
            Assert.AreEqual(128, cars.Find("ORANGEMETAL").Value.ShadeBase);
        }

        [Test]
        public void TheBuiltShipCarriesItsRampToTheMaterial()
        {
            if (!OpenStore())
                Assert.Ignore("no content source (res/game or the settings asset)");

            var host = new GameObject("ship colour probe");
            host.SetActive(false);
            try
            {
                var hydrator = host.AddComponent<ShipMeshHydrator>();
                hydrator.ForceRuntimePath = true;
                hydrator.Configure("racer0.shp", "cars.mat", "norway.pal");
                hydrator.LoadContentAsync().GetAwaiter().GetResult();

                var mesh = hydrator.BuiltMesh;
                Assert.IsNotNull(mesh, "the runtime path built no mesh: " + hydrator.LastProblem);
                var materials = host.GetComponent<MeshRenderer>().sharedMaterials;

                int redSlot = -1;
                for (int i = 0; i < hydrator.Groups.Count; i++)
                    if (hydrator.Groups[i].Name == "REDMETAL") redSlot = i;
                Assert.GreaterOrEqual(redSlot, 0, "RACER0 has no REDMETAL slot");

                var material = materials[redSlot];
                Assert.AreEqual(48f, material.GetFloat("_PaletteIndex"), "the ramp's base");
                Assert.AreEqual(63f, material.GetFloat("_PaletteTop"), "the ramp's top");
                Assert.AreEqual(1f, material.GetFloat("_ShipLit"), "the .SHP shading path is on");
                Assert.AreEqual(ShipShading.AmbientLight / 16384f, material.GetFloat("_ShipShade"), 1e-6f);
                Assert.AreEqual(1f, material.GetFloat("_ShipGain"), 1e-6f);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
