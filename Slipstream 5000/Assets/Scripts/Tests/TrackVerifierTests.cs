using System;
using System.IO;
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
