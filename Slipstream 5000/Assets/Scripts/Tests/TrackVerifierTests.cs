using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Game;
using UnityEditor;
using UnityEngine;

namespace Slipstream.Tests
{
    /// <summary>
    /// The track verifier through the Editor entry point (docs/track-verifier.md): the runtime hydrator
    /// build compared with the original's material/texture rules.  The shipped archive is required.
    /// </summary>
    public class TrackVerifierTests
    {
        static bool OpenContent()
        {
            if (ContentRuntime.Ready) return true;

            var settings = AssetDatabase.LoadAssetAtPath<ContentSettings>(ContentSetup.SettingsPath);
            if (settings != null && !string.IsNullOrEmpty(settings.ResolveSourcePath()))
                return ContentPreview.EnsureStarted(settings);

            string local = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game");
            if (!Directory.Exists(local)) return false;

            var probe = ScriptableObject.CreateInstance<ContentSettings>();
            probe.hideFlags = HideFlags.DontSave;
            probe.SetPaths(local, null);
            return ContentPreview.EnsureStarted(probe);
        }

        static string TempDirectory() =>
            Path.Combine(Path.GetTempPath(), "slipstream-verify-" + Guid.NewGuid().ToString("N"));

        static void Delete(string directory)
        {
            try { if (Directory.Exists(directory)) Directory.Delete(directory, true); } catch { }
        }

        [Test]
        public void LondonVerifierReportsNoIssuesAfterTheFillModesAreTranscribed()
        {
            if (!OpenContent()) Assert.Ignore("res/game/SLIPCD.RES is not present");
            string dir = TempDirectory();
            try
            {
                string summary = TrackVerifierWindow.Verify(8, dir);
                StringAssert.Contains("LONDON (track id 8)", summary);
                StringAssert.Contains("0 issue finding(s)", summary);

                string markdown = File.ReadAllText(Path.Combine(dir, "LONDON.md"));
                StringAssert.Contains("lontw4.spr", markdown);
                StringAssert.Contains("lontw3.spr", markdown);
                StringAssert.Contains("procedural noise fill: material shift 2, +0..3", markdown);
                StringAssert.DoesNotContain("ProceduralNoiseFill", markdown, "London's ground panels carry the noise fill");
                StringAssert.DoesNotContain("is not transcribed", markdown, "modes 0x90-0x93 have their tables");
                StringAssert.Contains("Panels with material \"Dummy\"", markdown);
                StringAssert.DoesNotContain("WrongTexture", markdown, "London's materials resolve to the original's detail-3 slots");

                string[] tsv = File.ReadAllLines(Path.Combine(dir, "LONDON.panels.tsv"));
                Assert.That(tsv.Length, Is.EqualTo(1162), "the panel table holds a header plus all 1161 placed panels");
            }
            finally { Delete(dir); }
        }

        /// <summary>
        /// The validator must catch the brightness divergence the LONDON report found: a flat panel
        /// painted with a constant mode shade instead of the slot's +0x20 light and the material's
        /// factors.  Corrupt the runtime mesh's baked shade channel to 0x1000 (the old constant) and
        /// check that TrackMeshVerifier reports WrongBrightness.
        /// </summary>
        [Test]
        public void VerifierCatchesAConstantModeShadeInsteadOfTheSlotLight()
        {
            if (!OpenContent()) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var store = ContentRuntime.Store;
            Assert.IsNotNull(store, "the content store is open");
            Func<string, byte[]> read = file =>
            {
                ContentId id;
                byte[] bytes;
                ContentProblem problem;
                return ContentId.TryParse(file, out id) && store.TryRead(id, out bytes, out problem) ? bytes : null;
            };
            byte[] trd = read("london.trd"), trc = read("london.trc"), mat = read("london.mat");
            Assert.IsNotNull(trd); Assert.IsNotNull(trc); Assert.IsNotNull(mat);
            var graph = TrackSlotGraph.Parse(trd, "LONDON.TRD");
            var scenery = TrackScenery.Parse(trd, "LONDON.TRD");
            var materials = MaterialFile.Parse(mat, "LONDON.MAT");
            Assert.IsTrue(graph.Ok && scenery.Ok && materials.Ok);
            var geometry = TrackGeometry.Parse(trc, TrackMeshBuilder.BoxOffsets(graph.Value, scenery.Value),
                                               "LONDON.TRC", materials.Value);
            Assert.IsTrue(geometry.Ok);

            var host = new GameObject("brightness verifier probe");
            host.hideFlags = HideFlags.HideAndDontSave;
            Mesh wrongMesh = null;
            try
            {
                var hydrator = host.AddComponent<TrackMeshHydrator>();
                hydrator.Configure("london.trd", "london.mat", "london.pal");
                hydrator.ForceRuntimePath = true;
                hydrator.LoadContentAsync().GetAwaiter().GetResult();
                var built = hydrator.Built;
                Assert.IsNotNull(built, "the runtime build exists: " + hydrator.LastProblem);
                var renderer = host.GetComponent<MeshRenderer>();
                Assert.IsNotNull(renderer, "the runtime build has a renderer");

                wrongMesh = UnityEngine.Object.Instantiate(built.Mesh);
                var shade = wrongMesh.uv4;
                for (int i = 0; i < shade.Length; i++) shade[i] = new Vector2(0x1000f, 0x1000f);
                wrongMesh.uv4 = shade;
                var wrong = new TrackMeshResult(wrongMesh, built.Groups, built.Slots, built.Panels, built.Corners,
                                                built.SkippedPanels, built.ClampedPanels, built.CornerSources,
                                                built.PanelInstances);
                var report = TrackMeshVerifier.Verify(
                    "LONDON", 8, trd, trc, mat,
                    graph.Value, scenery.Value, geometry.Value, materials.Value,
                    wrong, hydrator.Groups, renderer.sharedMaterials, store.Registry, read, "verifier probe");
                Assert.IsTrue(report.Findings.Any(f => f.Category == TrackVerifyCategory.WrongBrightness),
                              "a constant 0x1000 shade is reported as WrongBrightness");
                Assert.Greater(report.IssueFindings, 0, "the report counts a wrong-brightness issue");
            }
            finally
            {
                if (wrongMesh != null) UnityEngine.Object.DestroyImmediate(wrongMesh);
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void VerifierCatchesTheWrongLodMemberOnCanada()
        {
            if (!OpenContent()) Assert.Ignore("res/game/SLIPCD.RES is not present");
            string dir = TempDirectory();
            try
            {
                string summary = TrackVerifierWindow.Verify(6, dir);
                StringAssert.Contains("canbkd2.spr instead of CANBKD3.SPR", summary);
                StringAssert.DoesNotContain("ProceduralNoiseFill", summary,
                    "CAN's shifted flat materials (TrackOuter1, DamSide) carry the noise fill");
                string markdown = File.ReadAllText(Path.Combine(dir, "CAN.md"));
                StringAssert.Contains("procedural noise fill: material shift 1", markdown);
            }
            finally { Delete(dir); }
        }

        /// <summary>
        /// The procedural-noise rule is checked on every track, not only LONDON: TOKYO's 93 `Pavement`
        /// flat panels (material 26, shift 1) are noise-filled in the original and must carry `_NoiseMask`.
        /// </summary>
        [Test]
        public void VerifierChecksTheProceduralNoiseFillOnOtherTracks()
        {
            if (!OpenContent()) Assert.Ignore("res/game/SLIPCD.RES is not present");
            string dir = TempDirectory();
            try
            {
                string summary = TrackVerifierWindow.Verify(3, dir);
                StringAssert.Contains("TOKYO (track id 3)", summary);
                StringAssert.DoesNotContain("ProceduralNoiseFill", summary);
                string markdown = File.ReadAllText(Path.Combine(dir, "TOKYO.md"));
                StringAssert.Contains("procedural noise fill: material shift 1", markdown);
            }
            finally { Delete(dir); }
        }
    }
}
