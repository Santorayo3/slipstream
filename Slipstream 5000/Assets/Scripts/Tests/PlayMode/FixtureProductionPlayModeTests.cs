// The game produces its own race/preview fixtures from the user's SLIPSTRM.EXE when a
// missing one is needed: FixtureBuilder captures the original machine's state at the
// race setup (0x586F2) and the preview (0x57A79) with the native plugin.
using System;
using System.Collections;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.TestTools;

namespace Slipstream.PlayMode.Tests
{
    public class FixtureProductionPlayModeTests
    {
        string _tempDir;
        string _oldRaceFixture;
        string _oldPreviewFixture;

        static string Archive()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "res", "game", "SLIPCD.RES"));
            return File.Exists(path) ? path : null;
        }

        static void OpenContent()
        {
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-fixture-production-" +
                                                              Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
        }

        static IEnumerator WaitUntil(Func<bool> condition, string what, float seconds = 120f)
        {
            float deadline = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (condition()) yield break;
                yield return null;
            }
            Assert.Fail("timed out waiting for " + what);
        }

        string TempDirectory()
        {
            if (string.IsNullOrEmpty(_tempDir))
            {
                _tempDir = Path.Combine(Path.GetTempPath(), "slipstream-fixture-production-" +
                                                          Guid.NewGuid().ToString("N").Substring(0, 8));
                Directory.CreateDirectory(_tempDir);
            }
            return _tempDir;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            MachineHost.Stop();
            ContentRuntime.Shutdown();
            Environment.SetEnvironmentVariable("SLIP_RACE_FIXTURE", _oldRaceFixture);
            Environment.SetEnvironmentVariable("SLIP_PREVIEW_FIXTURE", _oldPreviewFixture);
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            try { if (!string.IsNullOrEmpty(_tempDir) && Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            _tempDir = null;
            yield return null;
        }

        [UnityTest]
        public IEnumerator TheGameCapturesAMissingChampionshipRaceFixtureAndBootsFromIt()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            string fixture = Path.Combine(TempDirectory(), "race-0x13.slips32");
            _oldRaceFixture = Environment.GetEnvironmentVariable("SLIP_RACE_FIXTURE");
            Environment.SetEnvironmentVariable("SLIP_RACE_FIXTURE", fixture);

            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();
            string source = Path.GetDirectoryName(Archive());
            string exe = Path.Combine(source, "SLIPSTRM.EXE");
            var series = ChampionshipSeries.NewGame(1);
            Assert.IsTrue(MachineHost.StartFromFixture(exe, source, fixture,
                                                       RaceConfig.Track(RaceBootMode.Championship,
                                                                        RaceSession.DefaultTrackId),
                                                       false, series),
                          MachineHost.Error);

            yield return WaitUntil(() => MachineHost.Ready ||
                                        (!MachineHost.Booting && MachineHost.Error.Length > 0),
                                   "the captured championship fixture to boot");
            Assert.IsTrue(MachineHost.Ready, "championship fixture boot: " + MachineHost.Error);
            Assert.IsTrue(File.Exists(fixture), "the game wrote " + fixture);
            Assert.Greater(new FileInfo(fixture).Length, 1024, "the captured fixture is a whole machine state");

            byte[] mode = MachineHost.Current.Read(0x543F0, 4);
            Assert.IsNotNull(mode);
            Assert.AreEqual(0x13, mode[0] | (mode[1] << 8) | (mode[2] << 16) | (mode[3] << 24),
                            "the captured fixture carries the Championship mode word");
            byte[] round = MachineHost.Current.Read(0x543FE, 4);
            Assert.IsNotNull(round);
            Assert.AreEqual(1, round[0] | (round[1] << 8) | (round[2] << 16) | (round[3] << 24),
                            "the captured fixture carries round 1");
        }

        [UnityTest]
        public IEnumerator TheGameCapturesAMissingPracticeFixtureAndBootsFromIt()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            string fixture = Path.Combine(TempDirectory(), "race-0x11.slips32");
            _oldRaceFixture = Environment.GetEnvironmentVariable("SLIP_RACE_FIXTURE");
            Environment.SetEnvironmentVariable("SLIP_RACE_FIXTURE", fixture);

            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();
            string source = Path.GetDirectoryName(Archive());
            string exe = Path.Combine(source, "SLIPSTRM.EXE");
            Assert.IsTrue(MachineHost.StartFromFixture(exe, source, fixture,
                                                       RaceConfig.Practice(RaceSession.DefaultTrackId, 3)),
                          MachineHost.Error);

            yield return WaitUntil(() => MachineHost.Ready ||
                                        (!MachineHost.Booting && MachineHost.Error.Length > 0),
                                   "the captured practice fixture to boot");
            Assert.IsTrue(MachineHost.Ready, "practice fixture boot: " + MachineHost.Error);
            Assert.IsTrue(File.Exists(fixture), "the game wrote " + fixture);
            Assert.Greater(new FileInfo(fixture).Length, 1024, "the captured fixture is a whole machine state");

            byte[] mode = MachineHost.Current.Read(0x543F0, 4);
            Assert.IsNotNull(mode);
            Assert.AreEqual(0x11, mode[0] | (mode[1] << 8) | (mode[2] << 16) | (mode[3] << 24),
                            "the captured fixture carries the Practice mode word");
            byte[] count = MachineHost.Current.Read(0x54444, 2);
            Assert.IsNotNull(count);
            Assert.AreEqual(1, count[0] | (count[1] << 8), "the Practice fixture has one driver record");
        }

        [UnityTest]
        public IEnumerator TheGameCapturesAMissingPreviewFixture()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            string fixture = Path.Combine(TempDirectory(), "preview.slips32");
            _oldPreviewFixture = Environment.GetEnvironmentVariable("SLIP_PREVIEW_FIXTURE");
            Environment.SetEnvironmentVariable("SLIP_PREVIEW_FIXTURE", fixture);

            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();
            string source = Path.GetDirectoryName(Archive());
            string exe = Path.Combine(source, "SLIPSTRM.EXE");
            Assert.IsTrue(MachineHost.StartPreview(exe, source, 6), MachineHost.PreviewError);

            yield return WaitUntil(() => MachineHost.PreviewReady ||
                                        (!MachineHost.PreviewBooting && MachineHost.PreviewError.Length > 0),
                                   "the captured preview fixture to boot");
            Assert.IsTrue(MachineHost.PreviewReady, "preview fixture boot: " + MachineHost.PreviewError);
            Assert.IsTrue(File.Exists(fixture), "the game wrote " + fixture);
            Assert.Greater(new FileInfo(fixture).Length, 1024, "the captured fixture is a whole machine state");
            Assert.IsNotNull(MachineHost.CurrentPreview, "the preview machine is running");
        }
    }
}
