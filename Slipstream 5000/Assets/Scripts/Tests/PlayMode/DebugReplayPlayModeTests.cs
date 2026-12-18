// The debug replay (Slipstream.Game.DebugReplay, docs/formats/results.md "A recorded
// replay"): a race recorded to a file and played back on the original machine without having
// been driven.  The test records its own racing with the program's own AI at the controls -
// the lap limit [0x5440E] = 1 and the AI switch [0x50254] = 1, written into the fixture, then
// the race loop returns - saves the recording (slip_replay_save), starts the replay the way
// the debug key does (DebugReplay.Begin: the recording's race is published and 20_Race loads)
// and checks that the machine boots from the race fixture with the recording installed:
// [0x543D9] = 1 and [0x592D0] = the restored record copy at 0x54A68 from the first parked
// frame, the presentation's records are the replayed race's, the replay consumes the whole
// recording and ends at 0x591CE ([0x592D4] = 1), the results screen shows the recorded race's
// final table, and the screen's Replay plays the recorded race again on the same machine.
using System;
using System.Collections;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Slipstream.PlayMode.Tests
{
    public class DebugReplayPlayModeTests
    {
        const uint ReplayFlag = 0x543D9;
        const uint RecordTable = 0x592D0;
        const uint RaceReturn = 0x592D4;
        const uint RecordCopy = 0x54A68;
        const uint LapLimit = 0x5440E;
        const uint AiSwitch = 0x50254;
        const int MaxFrames = 20000;

        static string Archive()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "res", "game", "SLIPCD.RES"));
            return File.Exists(path) ? path : null;
        }

        static void OpenContent()
        {
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-debug-replay-" +
                                                              Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
        }

        static uint U32(OriginalMachine machine, uint address)
        {
            var raw = new byte[4];
            Assert.IsTrue(machine.Read(address, raw, 4), "read 0x" + address.ToString("x"));
            return (uint)(raw[0] | (raw[1] << 8) | (raw[2] << 16) | (raw[3] << 24));
        }

        static ushort U16(OriginalMachine machine, uint address)
        {
            var raw = new byte[2];
            Assert.IsTrue(machine.Read(address, raw, 2), "read 0x" + address.ToString("x"));
            return (ushort)(raw[0] | (raw[1] << 8));
        }

        [UnityTest]
        public IEnumerator TheDebugReplayPlaysARecordedRaceBackWithoutPlayingIt()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            string fixture = MachineHost.FixturePath(RaceBootMode.SingleRace);
            if (string.IsNullOrEmpty(fixture) || !File.Exists(fixture))
                Assert.Ignore("no Single Race fixture at " + fixture);

            string replayPath = Path.Combine(Path.GetTempPath(), "slipstream-debug-replay-" +
                                                               Guid.NewGuid().ToString("N").Substring(0, 8) +
                                                               ".slipreplay");
            try
            {
                MachineHost.Stop();

                // 1. record a race: the program's own AI at the controls, one lap (what tools/replayrec
                //    does for the file the debug key loads)
                ConfigurationSettings.Use(ConfigurationSettings.Defaults());
                OpenContent();
                string source = Path.GetDirectoryName(Archive());
                OriginalMachine.SetLog(Path.Combine(Application.persistentDataPath,
                                                    "slipstream-debug-replay-record.log"));
                int recorded = 0;
                using (var recorder = new OriginalMachine())
                {
                    Assert.IsTrue(recorder.OpenState(Path.Combine(source, "SLIPSTRM.EXE"), source, fixture),
                                  "the fixture opens: " + recorder.Status);
                    Assert.IsTrue(recorder.SetRaceConfig(RaceConfig.Track(RaceBootMode.SingleRace,
                                                                          RaceSession.DefaultTrackId)),
                                  "the race words: " + recorder.Status);
                    Assert.IsTrue(recorder.WriteWord(LapLimit, 1), "the lap limit [0x5440E] is written");
                    Assert.IsTrue(recorder.WriteWord(AiSwitch, 1), "the program's AI switch [0x50254] is written");
                    for (; recorded < MaxFrames; recorded++)
                    {
                        if (!recorder.Step()) break;
                        if (recorded % 64 == 0) yield return null;
                    }
                    Assert.IsTrue(recorder.Ended, "the race ran to its end: " + recorder.NativeError);
                    Assert.Greater(recorded, 1, "the race ran frames");
                    Assert.IsTrue(recorder.SaveReplay(replayPath), "the recording is saved: " + recorder.Status);
                }

                Assert.IsTrue(DebugReplay.TryReadHeader(replayPath, out DebugReplay.Header header, out string problem),
                              problem);
                Assert.AreEqual(RaceSession.DefaultTrackId, header.Track, "the recording's track");
                Assert.AreEqual((int)RaceBootMode.SingleRace, header.Mode, "the recording's mode");
                Assert.AreEqual(1, header.Laps, "the recording's lap limit");
                Assert.AreEqual(1, header.AiPlayer, "the recording's AI switch");
                Assert.Greater(header.Frames, 1, "the recording's records");
                byte[] table = DebugReplay.ReadFinalTable(replayPath, out int tableCount);
                Assert.IsNotNull(table, "the recording's final table");
                Assert.GreaterOrEqual(tableCount, 2, "the final table's records");

                // 2. the debug key's path: the recording's race is published and 20_Race loads
                GameBootstrap.DeferSceneLoad = true;
                try
                {
                    Assert.IsTrue(DebugReplay.Begin(replayPath), "the recording starts");
                }
                finally
                {
                    GameBootstrap.DeferSceneLoad = false;
                }
                Assert.IsTrue(GameBootstrap.Instance.PendingRace.HasValue, "the recording's race is waiting");
                Assert.AreEqual(RaceSession.DefaultTrackId, GameBootstrap.Instance.PendingRace.Value.TrackId);

                var loading = SceneManager.LoadSceneAsync("20_Race", LoadSceneMode.Additive);
                Assert.IsNotNull(loading, "20_Race is in the build settings");
                while (!loading.isDone) yield return null;
                yield return null;

                var scene = SceneManager.GetSceneByName("20_Race");
                Assert.IsTrue(scene.IsValid() && scene.isLoaded);
                RaceSession session = null;
                foreach (var root in scene.GetRootGameObjects())
                {
                    session = root.GetComponentInChildren<RaceSession>(true);
                    if (session != null) break;
                }
                Assert.IsNotNull(session);

                var runner = session.Runner;
                Assert.IsNotNull(runner);
                float until = Time.realtimeSinceStartup + 300f;
                while (!session.PlayerAtStart && Time.realtimeSinceStartup < until)
                {
                    runner.StepOnce();
                    yield return null;
                }
                if (!session.PlayerAtStart) Assert.Fail("the recorded replay did not place the player: " + session.Status);
                yield return null;

                var machine = session.Machine;
                Assert.IsNotNull(machine, "the original machine runs the recorded replay");
                Assert.AreEqual(RaceSource.Original, session.Source, "the original machine is the source");
                StringAssert.Contains("recorded replay", session.Status);
                Assert.AreEqual(1u, U32(machine, ReplayFlag), "[0x543D9] = 1: the race loop's replay branch");
                Assert.AreEqual(RecordCopy, U32(machine, RecordTable),
                                "[0x592D0] is the restored record copy (0x54A68) from the first frame");
                var live = new byte[Slipstream.Sim.DriverRecordTable.Bytes];
                Assert.IsTrue(machine.Read(RecordCopy + 2, live, live.Length), "read the restored table");
                CollectionAssert.AreEqual(live, session.State.Drivers.Raw,
                                          "the presentation's records are the replayed race's");

                // 3. the recording runs out: 0x20F27's carry at the last record, 0x58E6A -> 0x591CE
                int steps = 0;
                float replayUntil = Time.realtimeSinceStartup + 400f;
                while (!session.RaceOver && Time.realtimeSinceStartup < replayUntil)
                {
                    runner.StepOnce();
                    if (++steps % 8 == 0) yield return null;
                }
                Assert.IsTrue(session.RaceOver, "the recorded replay ran to its end");
                yield return null;
                Assert.IsNotNull(session.Results, "the scene's results screen");
                Assert.IsTrue(session.Results.IsOpen, "the results screen is shown when the recording runs out");
                Assert.AreEqual(1, U16(machine, RaceReturn),
                                "the replay ended on its exhausted recording ([0x592D4] = 1)");

                // the screen shows the recorded race's final table (the array loaded at 0x54444)
                Assert.AreEqual(tableCount, session.State.Drivers.Count, "the recorded race's record count");
                var expected = new byte[Slipstream.Sim.DriverRecordTable.Bytes];
                Buffer.BlockCopy(table, 2, expected, 0, expected.Length);
                CollectionAssert.AreEqual(expected, session.State.Drivers.Raw, "the recorded race's final table");
                Assert.GreaterOrEqual(session.Results.Rows.Count, 2, "the table has its rows");

                // 4. the screen's own Replay plays the recording again on the same machine
                session.Results.ConfirmButton(1);
                Assert.IsFalse(session.RaceOver, "the replay started again");
                Assert.IsFalse(session.Results.IsOpen, "the results screen is hidden while it runs");
                Assert.IsTrue(runner.enabled, "the runner runs again");
                Assert.AreEqual(1u, U32(machine, ReplayFlag), "[0x543D9] = 1 again");
                Assert.AreEqual(RecordCopy, U32(machine, RecordTable), "the restored copy is the live table again");
                replayUntil = Time.realtimeSinceStartup + 400f;
                steps = 0;
                while (!session.RaceOver && Time.realtimeSinceStartup < replayUntil)
                {
                    runner.StepOnce();
                    if (++steps % 8 == 0) yield return null;
                }
                Assert.IsTrue(session.RaceOver, "the second replay ran to its end");
                yield return null;
                Assert.IsTrue(session.Results.IsOpen, "the results screen is shown again");
                Assert.AreEqual(1, U16(machine, RaceReturn), "the second replay ended on the recording too");
                CollectionAssert.AreEqual(expected, session.State.Drivers.Raw, "the same final table again");

                if (GameBootstrap.Instance != null && GameBootstrap.Instance.Music != null)
                    GameBootstrap.Instance.Music.Stop();
                var unload = SceneManager.UnloadSceneAsync(scene);
                if (unload != null) while (!unload.isDone) yield return null;
                yield return null;
                MachineHost.Stop();
                ContentRuntime.Shutdown();
                ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            }
            finally
            {
                try { if (File.Exists(replayPath)) File.Delete(replayPath); }
                catch (Exception) { }
            }
        }
    }
}
