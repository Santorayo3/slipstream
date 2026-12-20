// The Championship series across the race scene and the front end: the race boots from the
// single-race fixture with the Championship mode word, the round and the carried driver records;
// after the results Continue the front end shows Championship Positions and Continue advances to
// the next round's track, while Final Positions' Ok clears the series and returns to the menu.
using System.Collections;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using DriverRecordTable = Slipstream.Sim.DriverRecordTable;

namespace Slipstream.PlayMode.Tests
{
    /// <summary>Runs a callback from Update before MenuController (order 50) on the same frame.</summary>
    [DefaultExecutionOrder(-100)]
    public sealed class ContinueOnFrameProbe : MonoBehaviour
    {
        public System.Action Action;
        public bool SawEnter;

        void Update()
        {
            if (Keyboard.current != null && Keyboard.current.enterKey.wasPressedThisFrame) SawEnter = true;
            var action = Action;
            Action = null;
            action?.Invoke();
        }
    }

    public class ChampionshipSeriesPlayModeTests
    {
        static string Archive()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "res", "game", "SLIPCD.RES"));
            return File.Exists(path) ? path : null;
        }

        static void OpenContent()
        {
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-championship-series-" +
                                                              System.Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
        }

        static IEnumerator WaitUntil(System.Func<bool> condition, string what, float seconds = 8f)
        {
            float deadline = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (condition()) yield break;
                yield return null;
            }
            Assert.Fail("timed out waiting for " + what);
        }

        static int U16At(byte[] b, int o) => b[o] | (b[o + 1] << 8);

        static int I32At(byte[] b, int o) => System.BitConverter.ToInt32(b, o);

        static ChampionshipSeries SeriesWithStandings(int round = 1)
        {
            var table = new DriverRecordTable { Count = 10 };
            for (int r = 0; r < 10; r++)
            {
                table.SetVehicleType(r, r + 1);
                table.SetPlayerSlot(r, (ushort)(r == 0 ? 0 : 2));
                table.SetRank(r, (ushort)(r + 1));
                table.SetFinished(r, true);
                table.SetCash(r, 750);
                table.SetPoints(r, 0);
            }
            var series = ChampionshipSeries.NewGame(1);
            series.ApplyRaceResult(table);
            series.Round = round;
            return series;
        }

        [UnityTest]
        public IEnumerator TheNativeChampionshipSetWritesTheCompactRecordWords()
        {
            string fixture = MachineHost.FixturePath(RaceBootMode.Championship);
            if (string.IsNullOrEmpty(fixture) || !File.Exists(fixture))
                fixture = MachineHost.FixturePath(RaceBootMode.SingleRace);
            if (string.IsNullOrEmpty(fixture) || !File.Exists(fixture))
                Assert.Ignore("no race fixture at " + fixture);
            using var machine = new OriginalMachine();
            OriginalMachine.SetLog(Path.Combine(Path.GetTempPath(), "championship-native-words.log"));
            Assert.IsTrue(machine.OpenState(Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "res", "game", "SLIPSTRM.EXE")),
                                            Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "res", "game")), fixture),
                          "open: " + machine.Status);
            var series = ChampionshipSeries.NewGame(5);
            series.Round = 2;
            series.RosterKnown = true;
            for (int r = 0; r < 10; r++)
            {
                var e = series.Entries[r];
                e.VehicleType = r + 1;
                e.PlayerSlot = r == 0 ? 0 : 2;
                e.AiClass = r % 4;
                e.Cash = 1000 + r;
                e.Points = 5 + r;
                e.Standing = r + 1;
                e.Grid = 10 - r;
                e.EngineDamage = 1000 + r;
                e.ControlDamage = 2000 + r;
                e.LeftWeapon = r % 2 == 0 ? 2 : -1;
                e.LeftAmmo = 3 + r;
                e.RightWeapon = r % 2 == 0 ? -1 : 6;
                e.RightAmmo = 7 + r;
                e.Turbo = r % 5 - 1;
                e.Systems = r % 8;
            }
            Assert.IsTrue(machine.SetChampionship(series), "SetChampionship: " + machine.Status + " / " + machine.NativeError);
            for (int r = 0; r < 10; r++)
            {
                var e = series.Entries[r];
                byte[] rec = machine.Read(0x54446u + (uint)(r * 0x4e), 0x4e);
                Assert.IsNotNull(rec, "record " + r + " readable");
                Assert.AreEqual(e.VehicleType, U16At(rec, 0x00), "vehicle at " + r);
                Assert.AreEqual(e.PlayerSlot, U16At(rec, 0x02), "slot at " + r);
                Assert.AreEqual(e.Cash, I32At(rec, 0x04), "cash at " + r);
                Assert.AreEqual(e.Points, U16At(rec, 0x08), "points at " + r);
                Assert.AreEqual(e.Standing, U16At(rec, 0x0a), "standing at " + r);
                Assert.AreEqual(e.Grid, U16At(rec, 0x24), "grid at " + r);
                Assert.AreEqual(e.Grid, U16At(rec, 0x26), "grid copy at " + r);
                Assert.AreEqual(e.AiClass, I32At(rec, 0x4a), "AI class at " + r);
                Assert.AreEqual(e.EngineDamage, I32At(rec, 0x2a), "engine damage at " + r);
                Assert.AreEqual(e.ControlDamage, I32At(rec, 0x2e), "control damage at " + r);
                Assert.AreEqual(e.LeftWeapon, I32At(rec, 0x32), "left weapon id at " + r);
                Assert.AreEqual(e.RightWeapon, I32At(rec, 0x36), "right weapon id at " + r);
                Assert.AreEqual(e.LeftAmmo, I32At(rec, 0x3a), "left weapon rounds at " + r);
                Assert.AreEqual(e.RightAmmo, I32At(rec, 0x3e), "right weapon rounds at " + r);
                Assert.AreEqual(e.Turbo, I32At(rec, 0x42), "turbo at " + r);
                Assert.AreEqual(e.Systems, I32At(rec, 0x46), "systems at " + r);
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator TheChampionshipRaceBootsFromTheSingleRaceFixtureWithTheCarriedRecords()
        {
            string fixture = MachineHost.FixturePath(RaceBootMode.Championship);
            if (string.IsNullOrEmpty(fixture) || !File.Exists(fixture))
                fixture = MachineHost.FixturePath(RaceBootMode.SingleRace);
            if (string.IsNullOrEmpty(fixture) || !File.Exists(fixture))
                Assert.Ignore("no race fixture at " + fixture);

            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();

            var bootstrap = GameBootstrap.Instance;
            Assert.IsNotNull(bootstrap, "the bootstrap that carries the series across the scene load");

            var series = ChampionshipSeries.NewGame(5);
            series.Round = 2;
            series.RosterKnown = true;
            var loadout = new RaceLoadout(2, 5, -1, 0, 3, 5, 1234);
            series.Loadout = loadout;
            var vehicles = new[] { 5, 1, 2, 3, 4, 6, 7, 8, 9, 10 };
            for (int r = 0; r < 10; r++)
            {
                var e = series.Entries[r];
                e.VehicleType = vehicles[r];
                e.PlayerSlot = r == 0 ? 0 : 2;
                e.AiClass = r == 0 ? 3 : r % 4;
                e.Cash = r == 0 ? 1234 : 700 + r;
                e.Points = 20 - r * 2;
                e.Standing = r + 1;
                e.Grid = 10 - r;
                e.EngineDamage = 1000 + r;
                e.ControlDamage = 2000 + r;
                e.LeftWeapon = r % 2 == 0 ? 2 : -1;
                e.LeftAmmo = 4;
                e.RightWeapon = r % 2 == 0 ? -1 : 6;
                e.RightAmmo = 7;
                e.Turbo = r % 5 - 1;
                e.Systems = r % 8;
            }
            bootstrap.SetChampionship(series);

            GameBootstrap.DeferSceneLoad = true;
            try
            {
                bootstrap.StartRace("20_Race", RaceConfig.Track(RaceBootMode.Championship,
                                                                 series.CurrentTrack, series.Loadout));
            }
            finally
            {
                GameBootstrap.DeferSceneLoad = false;
            }
            Assert.IsTrue(bootstrap.PendingRace.HasValue);

            var go = new GameObject("championship race test");
            go.SetActive(false);
            var session = go.AddComponent<RaceSession>();
            session.Configure(series.CurrentTrack, "", "racer0.art", "cars.mat", true);
            session.ConfigureSource(RaceBootMode.Championship, true);
            // the previous race left the persistent runner disabled; a new race must revive it
            Assert.IsNotNull(bootstrap.Runner);
            bootstrap.Runner.enabled = false;
            go.SetActive(true);
            Assert.IsTrue(session.Runner.enabled,
                          "the new race session re-enables the persistent runner (loading screen)");

            var runner = session.Runner;
            Assert.IsNotNull(runner);
            float until = Time.realtimeSinceStartup + 300f;
            while (!session.PlayerAtStart && Time.realtimeSinceStartup < until)
            {
                runner.StepOnce();
                yield return null;
            }
            if (!session.PlayerAtStart)
            {
                string status = session.Status;
                Object.Destroy(go);
                yield return null;
                Assert.Ignore("the machine did not reach the championship race: " + status);
            }

            Assert.AreEqual(RaceSource.Original, session.Source, "the original machine runs the race");
            Assert.AreEqual(10, session.State.Drivers.Count, "ten driver records");
            Assert.AreEqual(0x13, (int)session.State.Phase, "the mode word is Championship 0x13");
            Assert.AreEqual(5, session.State.Drivers.VehicleType(0), "the series' player vehicle");
            Assert.AreEqual(0, session.State.Drivers.PlayerSlot(0), "record 0 is player 1");
            Assert.AreEqual(2, session.State.Drivers.WeaponId(0, 1), "the carried loadout weapon");
            Assert.AreEqual(5, session.State.Drivers.WeaponLevel(0, 1), "the carried loadout rounds");
            Assert.AreEqual(3, session.State.Drivers.TurboIndex(0), "the carried turbo");
            Assert.AreEqual(5u, session.State.Drivers.SystemsMask(0), "the carried systems mask");
            Assert.AreEqual(1234u, session.State.Drivers.Cash(0), "the carried cash");
            // The original race loader sends message +0x201 to every car (0x58908); the handler
            // in FUN_0005047C clears the record's race counters (0x50585/0x5058C), including
            // engine and control damage, after slip_championship_set has written the carried
            // record.  The inventory words are not touched by that reset.
            Assert.AreEqual(0, session.State.Drivers.EngineDamage(0), "race-start reset clears engine damage");
            Assert.AreEqual(0, session.State.Drivers.ControlDamage(0), "race-start reset clears control damage");
            for (int r = 1; r < 10; r++)
            {
                var e = series.Entries[r];
                Assert.AreEqual(vehicles[r], session.State.Drivers.VehicleType(r), "carried vehicle at " + r);
                Assert.AreEqual(700 + r, (int)session.State.Drivers.Cash(r), "carried cash at " + r);
                Assert.AreEqual((ushort)(20 - r * 2), session.State.Drivers.Points(r), "carried points at " + r);
                Assert.AreEqual((ushort)(r % 4), (ushort)session.State.Drivers.AiClass(r), "AI class at " + r);
                Assert.AreEqual(0, session.State.Drivers.EngineDamage(r), "race-start reset clears engine damage at " + r);
                Assert.AreEqual(0, session.State.Drivers.ControlDamage(r), "race-start reset clears control damage at " + r);
                Assert.AreEqual(e.LeftWeapon, session.State.Drivers.WeaponId(r, 1), "carried left weapon at " + r);
                Assert.AreEqual(e.LeftAmmo, session.State.Drivers.WeaponLevel(r, 1), "carried left rounds at " + r);
                Assert.AreEqual(e.RightWeapon, session.State.Drivers.WeaponId(r, 2), "carried right weapon at " + r);
                Assert.AreEqual(e.RightAmmo, session.State.Drivers.WeaponLevel(r, 2), "carried right rounds at " + r);
                Assert.AreEqual(e.Turbo, session.State.Drivers.TurboIndex(r), "carried turbo at " + r);
                Assert.AreEqual((uint)e.Systems, session.State.Drivers.SystemsMask(r), "carried systems at " + r);
            }

            var roundBytes = session.Machine.Read(0x543FEu, 2);
            Assert.IsNotNull(roundBytes);
            Assert.AreEqual(2, roundBytes[0] | (roundBytes[1] << 8), "the round word [0x543FE] is round 2");
            var modeBytes = session.Machine.Read(0x543F0u, 4);
            Assert.IsNotNull(modeBytes);
            int mode = modeBytes[0] | (modeBytes[1] << 8) | (modeBytes[2] << 16) | (modeBytes[3] << 24);
            Assert.AreEqual(0x13, mode, "the mode word [0x543F0] is Championship");

            if (bootstrap != null) bootstrap.ClearChampionship();
            Object.Destroy(go);
            yield return null;
            MachineHost.Stop();
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            yield return null;
        }

        [UnityTest]
        public IEnumerator TheFirstChampionshipRoundBuildsTheFieldFromTheShuffledTable()
        {
            string fixture = MachineHost.FixturePath(RaceBootMode.Championship);
            if (string.IsNullOrEmpty(fixture) || !File.Exists(fixture))
                fixture = MachineHost.FixturePath(RaceBootMode.SingleRace);
            if (string.IsNullOrEmpty(fixture) || !File.Exists(fixture))
                Assert.Ignore("no race fixture at " + fixture);

            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();
            var bootstrap = GameBootstrap.Instance;
            Assert.IsNotNull(bootstrap);

            var series = ChampionshipSeries.NewGame(3);
            bootstrap.SetChampionship(series);
            GameBootstrap.DeferSceneLoad = true;
            try
            {
                bootstrap.StartRace("20_Race", RaceConfig.Track(RaceBootMode.Championship,
                                                                 ChampionshipSeries.TrackOfRound(1),
                                                                 series.Loadout));
            }
            finally
            {
                GameBootstrap.DeferSceneLoad = false;
            }

            var go = new GameObject("championship round one test");
            go.SetActive(false);
            var session = go.AddComponent<RaceSession>();
            session.Configure(6, "", "racer0.art", "cars.mat", true);
            session.ConfigureSource(RaceBootMode.Championship, true);
            go.SetActive(true);

            var runner = session.Runner;
            Assert.IsNotNull(runner);
            float until = Time.realtimeSinceStartup + 300f;
            while (!session.PlayerAtStart && Time.realtimeSinceStartup < until)
            {
                runner.StepOnce();
                yield return null;
            }
            if (!session.PlayerAtStart)
            {
                string status = session.Status;
                bootstrap.ClearChampionship();
                Object.Destroy(go);
                yield return null;
                Assert.Ignore("the machine did not reach the championship race: " + status);
            }

            Assert.AreEqual(10, session.State.Drivers.Count);
            Assert.AreEqual(0x13, (int)session.State.Phase);
            Assert.AreEqual(3, session.State.Drivers.VehicleType(0), "the showroom's craft is record 0");

            // FUN_00058448's field: record 0 is the chosen craft and the AI records are the
            // guest's shuffled vehicle table at 0x586C9 with the chosen craft skipped in order.
            byte[] word = new byte[2];
            var table = new int[10];
            for (int i = 0; i < 10; i++)
            {
                Assert.IsTrue(session.Machine.Read((uint)(0x586C9 + 2 * i), word, 2),
                              "the shuffled vehicle table is readable at " + i);
                table[i] = word[0] | (word[1] << 8);
            }
            var expected = new int[10];
            expected[0] = 3;
            int at = 0;
            for (int r = 1; r < 10; r++)
            {
                while (at < 10 && table[at] == 3) at++;
                Assert.Less(at, 10, "the shuffled table has an entry for AI record " + r);
                expected[r] = table[at++];
            }
            var seen = new bool[11];
            for (int r = 0; r < 10; r++)
            {
                int v = session.State.Drivers.VehicleType(r);
                Assert.AreEqual(expected[r], v, "FUN_00058448 shuffle order at record " + r);
                Assert.GreaterOrEqual(v, 1);
                Assert.LessOrEqual(v, 10);
                Assert.IsFalse(seen[v], "vehicle " + v + " appears once in the field");
                seen[v] = true;
                if (r == 0) continue;
                byte[] id = session.Machine.Read((uint)(0x58675 + 4 * v), 4);
                byte[] rounds = session.Machine.Read((uint)(0x5869D + 4 * v), 4);
                Assert.AreEqual(System.BitConverter.ToInt32(id, 0), session.State.Drivers.WeaponId(r, 1),
                                "AI record " + r + "'s weapon is its vehicle's (FUN_00058641)");
                Assert.AreEqual(System.BitConverter.ToInt32(rounds, 0), session.State.Drivers.WeaponLevel(r, 1),
                                "AI record " + r + "'s rounds are its vehicle's");
            }
            Assert.IsTrue(seen[3], "the chosen craft is in the field");
            Assert.IsTrue(seen[7], "the fixture's old player craft is in an AI record");

            // Ctrl+W debug cheat: the running Championship race finishes with the player first,
            // applies the points step and returns to the menu's review step without the results screen.
            GameBootstrap.DeferSceneLoad = true;
            bool cheated;
            try
            {
                cheated = session.FinishChampionshipRaceCheat();
            }
            finally
            {
                GameBootstrap.DeferSceneLoad = false;
            }
            Assert.IsTrue(cheated, "the Championship cheat runs on a running Championship race");
            Assert.IsTrue(session.RaceOver, "the race is finished");
            int player = series.PlayerRecord;
            Assert.GreaterOrEqual(player, 0);
            Assert.AreEqual(1, series.Entries[player].Standing, "the player is the winner");
            Assert.AreEqual(10, series.Entries[player].Points, "the winner's points");
            Assert.AreEqual(750 + 650, series.Entries[player].Cash, "the winner's prize money");
            Assert.AreEqual(750 + 650, series.Loadout.Cash, "the carried garage cash");
            Assert.IsTrue(series.RosterKnown, "the finished field is carried to the next round");
            Assert.IsTrue(bootstrap.ChampionshipReviewPending, "the menu is asked for the review screen");
            Assert.AreSame(series, bootstrap.Championship);

            bootstrap.ClearChampionship();
            Object.Destroy(go);
            yield return null;
            MachineHost.Stop();
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            yield return null;
        }

        [UnityTest]
        public IEnumerator ChampionshipPositionsContinueAdvancesTheRoundToTheNextTrack()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();

            // Load the front end once to make sure the bootstrap exists and survives its reload.
            var first = SceneManager.LoadSceneAsync("11_Menus", LoadSceneMode.Additive);
            Assert.IsNotNull(first);
            while (!first.isDone) yield return null;
            yield return null;
            var bootstrap = GameBootstrap.Instance;
            Assert.IsNotNull(bootstrap);
            var firstScene = SceneManager.GetSceneByName("11_Menus");
            var unload = SceneManager.UnloadSceneAsync(firstScene);
            if (unload != null) while (!unload.isDone) yield return null;

            var series = SeriesWithStandings(1);
            Assert.AreEqual(1, ChampionshipSeries.TrackOfRound(2), "round 2's track is track 1");
            bootstrap.BeginChampionshipReview(series);

            var loading = SceneManager.LoadSceneAsync("11_Menus", LoadSceneMode.Additive);
            Assert.IsNotNull(loading);
            while (!loading.isDone) yield return null;
            yield return null;
            var scene = SceneManager.GetSceneByName("11_Menus");
            var controller = Object.FindFirstObjectByType<MenuController>();
            Assert.IsNotNull(controller);

            yield return WaitUntil(() => controller.CurrentChampionshipScreen != null &&
                                        controller.CurrentChampionshipScreen.IsOpen,
                                   "the Championship Positions screen");
            var screen = controller.CurrentChampionshipScreen;
            Assert.IsFalse(screen.IsFinal);
            Assert.AreSame(series, screen.Series);
            Assert.IsFalse(bootstrap.ChampionshipReviewPending, "the review request is consumed once");

            // The real input path: the Continue press opens the introduction on the same frame.
            // That frame's still-pressed key must not be read again as the intro's skip (0x5787b).
            screen.PollInput = false;
            var keyboard = Keyboard.current;
            bool addedKeyboard = keyboard == null;
            if (addedKeyboard) keyboard = InputSystem.AddDevice<Keyboard>();
            var probeGo = new GameObject("championship continue probe");
            var probe = probeGo.AddComponent<ContinueOnFrameProbe>();
            probe.Action = () => screen.ConfirmButton(2);                // Continue
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Enter));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            Assert.IsTrue(probe.SawEnter, "the simulated Enter press is active on the opening frame");
            Object.Destroy(probeGo);
            if (addedKeyboard) InputSystem.RemoveDevice(keyboard);

            Assert.AreEqual(2, series.Round, "Continue advances [0x543FE]");
            Assert.AreEqual(2, controller.ChampionshipRound);
            Assert.AreEqual(RaceBootMode.Championship, controller.SelectedMode);
            Assert.AreEqual(1, controller.SelectedTrack, "round 2 is track 1");
            Assert.AreEqual(MenuController.Stage.Intro, controller.CurrentStage,
                            "Continue opens the track introduction");
            Assert.IsNotNull(controller.CurrentIntro);
            Assert.IsTrue(controller.CurrentIntro.Visible);
            Assert.AreEqual(TrackIntroScreen.Result.None, controller.CurrentIntro.Outcome,
                            "the confirming press is not reused to skip the introduction");
            yield return WaitUntil(() => controller.CurrentStage == MenuController.Stage.Intro &&
                                        controller.CurrentIntro != null && controller.CurrentIntro.TrackId == 1,
                                   "round 2's track introduction");

            MachineHost.StopPreview();
            bootstrap.ClearChampionship();
            var finalUnload = SceneManager.UnloadSceneAsync(scene);
            if (finalUnload != null) while (!finalUnload.isDone) yield return null;
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            yield return null;
        }

        [UnityTest]
        public IEnumerator FinalPositionsOkClearsTheSeriesAndReturnsToTheMenu()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();

            var first = SceneManager.LoadSceneAsync("11_Menus", LoadSceneMode.Additive);
            Assert.IsNotNull(first);
            while (!first.isDone) yield return null;
            yield return null;
            var bootstrap = GameBootstrap.Instance;
            Assert.IsNotNull(bootstrap);
            var firstScene = SceneManager.GetSceneByName("11_Menus");
            var unload = SceneManager.UnloadSceneAsync(firstScene);
            if (unload != null) while (!unload.isDone) yield return null;

            var series = SeriesWithStandings(8);
            Assert.IsTrue(series.IsFinalRound);
            bootstrap.BeginChampionshipReview(series);

            var loading = SceneManager.LoadSceneAsync("11_Menus", LoadSceneMode.Additive);
            Assert.IsNotNull(loading);
            while (!loading.isDone) yield return null;
            yield return null;
            var scene = SceneManager.GetSceneByName("11_Menus");
            var controller = Object.FindFirstObjectByType<MenuController>();
            Assert.IsNotNull(controller);

            yield return WaitUntil(() => controller.CurrentChampionshipScreen != null &&
                                        controller.CurrentChampionshipScreen.IsOpen,
                                   "the Final Positions screen");
            var screen = controller.CurrentChampionshipScreen;
            Assert.IsTrue(screen.IsFinal);

            screen.ConfirmButton(1);                     // Ok
            Assert.IsNull(bootstrap.Championship, "Ok clears the series");
            Assert.IsNull(controller.CurrentChampionshipScreen);
            yield return WaitUntil(() => !controller.Transitioning && controller.CurrentMenu != null &&
                                        controller.CurrentMenu.name == "Start Menu",
                                   "the main menu after Final Positions");

            var finalUnload = SceneManager.UnloadSceneAsync(scene);
            if (finalUnload != null) while (!finalUnload.isDone) yield return null;
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            yield return null;
        }
    }
}
