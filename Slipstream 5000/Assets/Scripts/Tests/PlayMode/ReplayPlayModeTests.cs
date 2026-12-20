// The results screen's Replay, on the real 20_Race scene and the original machine
// (docs/formats/results.md section 1.2).  The original's Replay (0x5A80C) is not a fresh race:
// the key recorder installed before the race captured the controls, and the race loop re-entered
// with [0x543D9] = 1 restores the saved driver records and RNG state and plays them back.  The
// test races a full lap with the program's own AI driving the player's craft (the lap limit poked
// to 1 so one lap ends the race), presses Replay on the results screen and checks that the same
// machine replays the same race: the results close, the runner resumes, [0x592D0] switches to the
// restored record copy (0x54A68) and the state contract follows it, the replay consumes every
// recorded frame (its loop ends at 0x591CE with [0x592D4] = 1), the recorder is not rewritten and
// the results screen is shown again with the same table.
using System;
using System.Collections;
using System.Collections.Generic;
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
    public class ReplayPlayModeTests
    {
        const uint RecorderInstalled = 0x5BC88;
        const uint RecorderBase = 0x20DA4;
        const uint RecorderCursor = 0x20DA8;
        const uint PlayCursor = 0x20DC8;
        const uint RecordSize = 0x20DAC;
        const uint ReplayFlag = 0x543D9;
        const uint RecordTable = 0x592D0;
        const uint RecordCopy = 0x54A68;
        const uint RaceReturn = 0x592D4;

        Scene _scene;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (GameBootstrap.Instance != null && GameBootstrap.Instance.Music != null)
                GameBootstrap.Instance.Music.Stop();
            if (_scene.IsValid() && _scene.isLoaded)
            {
                var unload = SceneManager.UnloadSceneAsync(_scene);
                if (unload != null) while (!unload.isDone) yield return null;
            }
            yield return null;
            MachineHost.Stop();
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
        }

        static string Archive()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "res", "game", "SLIPCD.RES"));
            return File.Exists(path) ? path : null;
        }

        static void OpenContent()
        {
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-replay-" +
                                                              Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
        }

        static void PublishSingleRace()
        {
            var bootstrap = GameBootstrap.Instance;
            Assert.IsNotNull(bootstrap, "the bootstrap that carries the race across the scene load");
            GameBootstrap.DeferSceneLoad = true;
            try
            {
                bootstrap.StartRace("20_Race", RaceConfig.Track(RaceBootMode.SingleRace, RaceSession.DefaultTrackId));
            }
            finally
            {
                GameBootstrap.DeferSceneLoad = false;
            }
            Assert.IsTrue(bootstrap.PendingRace.HasValue, "the race is waiting for the scene");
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

        static RaceState Copy(RaceState state)
        {
            var copy = new RaceState();
            state.CopyTo(copy);
            return copy;
        }

        static List<string> Describe(IReadOnlyList<RaceResultsModel.Row> rows)
        {
            var lines = new List<string>();
            foreach (var row in rows)
                lines.Add(row.Rank + "|" + row.Name + "|" + row.Time + "|" + row.Slot + "|" +
                          row.VehicleType + "|" + row.Finished);
            return lines;
        }

        [UnityTest]
        public IEnumerator TheReplayRerunsTheRecordedRaceOnTheSameMachine()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            string fixture = MachineHost.FixturePath(RaceBootMode.SingleRace);
            if (string.IsNullOrEmpty(fixture) || !File.Exists(fixture))
                Assert.Ignore("no Single Race fixture at " + fixture);

            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();
            PublishSingleRace();

            var loading = SceneManager.LoadSceneAsync("20_Race", LoadSceneMode.Additive);
            Assert.IsNotNull(loading, "20_Race is in the build settings");
            while (!loading.isDone) yield return null;
            yield return null;

            _scene = SceneManager.GetSceneByName("20_Race");
            var scene = _scene;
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
            if (!session.PlayerAtStart) Assert.Fail("the race did not place the player: " + session.Status);
            yield return null;

            var machine = session.Machine;
            Assert.IsNotNull(machine, "the original machine runs the race");
            if (U32(machine, RecorderInstalled) != 0xFFFFFFFF)
                Assert.Ignore("the Single Race fixture at " + fixture + " predates the key recorder");

            // One lap ends the race with the program's own AI driving the player's craft: the lap
            // limit [0x5440E] is poked to 1 and the program's AI switch [0x50254] set, so the
            // finish rule (FUN_0005A4EC) runs on the replayed trajectory too (not a poke).
            Assert.IsTrue(machine.Poke(machine.Polls + 100, 0x5440Eu, 2, 1), "the lap limit poke is queued");
            Assert.IsTrue(machine.Poke(machine.Polls + 100, MachineHost.AiPlayerAddress, 2, 1),
                          "the AI switch poke is queued");

            float raceUntil = Time.realtimeSinceStartup + 300f;
            int batch = 0;
            while (!session.RaceOver && Time.realtimeSinceStartup < raceUntil)
            {
                runner.StepOnce();
                if (++batch % 16 == 0) yield return null;
            }
            Assert.IsTrue(session.RaceOver, "the first race ended (a lap with the AI driver)");
            yield return null;
            Assert.IsNotNull(session.Results, "the scene's results screen");
            Assert.IsTrue(session.Results.IsOpen, "the results screen is shown");
            Assert.AreEqual(0, U16(machine, RaceReturn), "the race loop returned normally ([0x592D4] = 0)");

            var firstState = Copy(session.State);
            var firstRows = Describe(session.Results.Rows);
            Assert.GreaterOrEqual(firstRows.Count, 2, "the table has the finishing places");
            uint cursor = U32(machine, RecorderCursor);
            uint baseAddress = U32(machine, RecorderBase);
            uint recordSize = U32(machine, RecordSize);
            Assert.AreEqual(6u, recordSize, "the single-player recorder writes 6-byte records");
            Assert.Greater(cursor, baseAddress, "the race recorded controls");
            Assert.AreEqual(0u, (cursor - baseAddress) % (2 + recordSize), "a whole number of records");
            Assert.AreEqual(0x54444u, U32(machine, RecordTable), "the first race works on 0x54444");

            // Replay (the results screen's row 1): the same machine re-enters the race loop
            session.Results.ConfirmButton(1);
            Assert.IsFalse(session.RaceOver, "the replay has started");
            Assert.IsFalse(session.Results.IsOpen, "the results screen is hidden while the replay runs");
            Assert.IsTrue(runner.enabled, "the runner runs again");
            Assert.IsFalse(machine.Ended, "the machine is running the replayed race");
            Assert.AreEqual(1u, U32(machine, ReplayFlag), "[0x543D9] = 1 selects the replay branch");
            Assert.AreEqual(RecordCopy, U32(machine, RecordTable),
                            "[0x592D0] points at the restored driver-record snapshot copy");
            Assert.AreEqual(cursor, U32(machine, RecorderCursor), "the recording is not rewritten by the playback");

            float replayUntil = Time.realtimeSinceStartup + 300f;
            int replayFrames = 0;
            bool liveChecked = false;
            batch = 0;
            while (!session.RaceOver && Time.realtimeSinceStartup < replayUntil)
            {
                runner.StepOnce();
                replayFrames++;
                if (!liveChecked && replayFrames == 120)
                {
                    // the state contract follows [0x592D0]: the live records are the replayed copy
                    var live = new byte[Slipstream.Sim.DriverRecordTable.Bytes];
                    Assert.IsTrue(machine.Read(RecordCopy + 2, live, live.Length), "read the restored table");
                    CollectionAssert.AreEqual(live, session.State.Drivers.Raw,
                                              "the presentation's records are the replayed race's");
                    liveChecked = true;
                }
                if (++batch % 16 == 0) yield return null;
            }
            Assert.IsTrue(session.RaceOver, "the replayed race loop returned");
            Assert.IsTrue(liveChecked, "the replay ran far enough to sample the live table");
            yield return null;
            Assert.IsTrue(session.Results.IsOpen, "the results screen is shown again after the replay");
            Assert.AreEqual(1, U16(machine, RaceReturn),
                            "the replay ended on its exhausted recording (0x591CE: [0x592D4] = 1)");
            Assert.AreEqual(cursor, U32(machine, PlayCursor),
                            "the playback consumed every recorded frame up to the write cursor");
            Assert.AreEqual(cursor, U32(machine, RecorderCursor), "the recording is unchanged");
            Assert.AreEqual(RecordCopy, U32(machine, RecordTable), "the replayed race used the restored copy");

            // the screen's table is the array at 0x54444 (the first race's final records); the
            // replay is deterministic, so the table and the driver records equal the first race's
            Assert.AreEqual(firstState.Drivers.Count, session.State.Drivers.Count, "driver count");
            CollectionAssert.AreEqual(firstState.Drivers.Raw, session.State.Drivers.Raw, "driver records");
            CollectionAssert.AreEqual(firstRows, Describe(session.Results.Rows),
                                      "the results table is the replayed race's, identical to the first");
        }
    }
}
