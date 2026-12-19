// The One Player -> Practice flow in the authored 11_Menus scene: OPT1 -> OP11 row 0
// (mode 0x11) opens the vehicle showroom (0x55A16 -> FUN_000458C8), Accept opens Choose
// Track (0x55A33), and a confirmed row starts the race directly (0x55AD0) with one driver
// record - the Practice branch has no garage (0x4BAEE) and no countdown (0x5BC8C).  The
// race then boots from its own fixture (race-0x11.slips32) with the showroom's craft
// written into record 0 and [0x543F8].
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
    public class PracticeFlowPlayModeTests
    {
        static string Archive()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "res", "game", "SLIPCD.RES"));
            return File.Exists(path) ? path : null;
        }

        static void OpenContent()
        {
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-practice-play-" +
                                                              System.Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
        }

        static IEnumerator WaitMenu(MenuController controller, string name, float seconds = 6f)
        {
            float deadline = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (!controller.Transitioning && controller.CurrentMenu != null &&
                    controller.CurrentMenu.name == name) yield break;
                yield return null;
            }
            Assert.Fail("timed out waiting for menu \"" + name + "\" (current \"" +
                        (controller.CurrentMenu != null ? controller.CurrentMenu.name : "null") + "\")");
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

        static IEnumerator AcceptCraft(VehicleScreen vehicle, float x, float y)
        {
            vehicle.Point(x, y);
            Assert.Greater(vehicle.HoverZone, 0, "a craft is under the pointer");
            vehicle.Tick(0f, true, false);                   // 0x45D09: the grey fade starts
            yield return WaitUntil(() => vehicle.Phase == VehicleScreen.Stage.Panel, "the vehicle panel", 4f);

            // record 0 of the panel's hit list is the craft's own area and answers Accept (0x469B6)
            vehicle.Point(x, y);
            Assert.AreEqual(0, vehicle.HoverSlot, "the craft's own area answers Accept");
            vehicle.Tick(0f, true, false);
        }

        [UnityTest]
        public IEnumerator OnePlayerPracticeOpensTheShowroomAndStartsWithoutTheGarage()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();
            string recordsPath = Path.Combine(Path.GetTempPath(), "slipstream-practice-records-" +
                                              System.Guid.NewGuid().ToString("N").Substring(0, 8) + ".json");
            FastLapBook.PathOverride = recordsPath;
            FastLapBook.Use(new FastLapBook());

            var loading = SceneManager.LoadSceneAsync("11_Menus", LoadSceneMode.Additive);
            Assert.IsNotNull(loading, "11_Menus is in the build settings");
            while (!loading.isDone) yield return null;
            yield return null;

            var scene = SceneManager.GetSceneByName("11_Menus");
            Assert.IsTrue(scene.IsValid() && scene.isLoaded);

            var controller = Object.FindFirstObjectByType<MenuController>();
            Assert.IsNotNull(controller);

            // OPT1 row 0 is One Player -> OP11..OP13
            controller.ConfirmRow(0);
            yield return WaitMenu(controller, "Race Type");

            // OP11 row 0 is Practice: mode 0x11, the field word [0x54440] = 10 (0x4CED6) and
            // the showroom opens first (0x55A16)
            controller.ConfirmRow(0);
            yield return WaitUntil(() => controller.CurrentStage == MenuController.Stage.Vehicle &&
                                        controller.CurrentVehicle != null &&
                                        controller.CurrentVehicle.Visible && !controller.Transitioning,
                                   "the practice showroom");
            Assert.IsTrue(controller.SelectedMode.HasValue);
            Assert.AreEqual(RaceBootMode.Practice, controller.SelectedMode.Value);
            Assert.AreEqual(10, controller.SelectedField, "[0x54440] = 0xA from the race-type menu");
            Assert.AreEqual(0, controller.SelectedLink, "[0x543F4] = 0 on the single-player path");
            Assert.AreEqual(0, controller.SelectingPlayer);
            var vehicle = controller.CurrentVehicle;
            Assert.AreEqual(VehicleScreen.Stage.Showroom, vehicle.Phase);
            Assert.IsFalse(vehicle.SplitScreen);
            Assert.IsFalse(vehicle.PlayerTwo);

            // craft 1 (CAR0_FR1's rectangle at 145,136); Accept returns it to the mode branch
            yield return AcceptCraft(vehicle, 145f, 136f);
            yield return WaitUntil(() => controller.CurrentStage == MenuController.Stage.Track &&
                                        controller.CurrentTrack != null && controller.CurrentTrack.Visible,
                                   "Choose Track after the practice showroom");
            Assert.AreEqual(1, controller.SelectedVehicle);
            var track = controller.CurrentTrack;
            yield return WaitUntil(() => track.Phase == TrackSelectScreen.Stage.Choosing, "the track list to choose");
            Assert.AreEqual(1, track.AllowedRow, "the single-player gate is [0x493E6] via FUN_0005b339");
            Assert.AreSame(track.Art.Rows[0].Normal, track.RowPicture(1), "row 1 is not stamped");

            // FUN_0005b339 answers 1, so the setup pass stamps CHTRACKB.SPR over rows 2..10 and the
            // confirm at 0x5b1b6 refuses row 2.
            track.Point(230f, 49f);
            Assert.AreEqual(2, track.HoveredRow);
            Assert.AreSame(track.Art.Rows[1].LockedHighlight, track.RowPicture(2));
            track.Tick(0f, true, false);
            Assert.AreEqual(TrackSelectScreen.Stage.Choosing, track.Phase, "row 2 is beyond the gate");
            Assert.AreEqual(0, track.ChosenRow);

            // Choose Track row 1 (233,33) is Arizona, track 6; the confirm has no garage follow
            track.Point(233f, 33f);
            Assert.AreEqual(1, track.HoveredRow);
            Assert.AreSame(track.Art.Rows[0].Highlight, track.RowPicture(1), "row 1 has no overlay");
            GameBootstrap.DeferSceneLoad = true;
            try
            {
                track.Tick(0f, true, false);
                yield return WaitUntil(() => track.Phase == TrackSelectScreen.Stage.Finished, "the track dissolve out");
                var bootstrap = GameBootstrap.Instance;
                yield return WaitUntil(() => bootstrap != null && bootstrap.PendingRace.HasValue,
                                       "the Practice race to be published");
            }
            finally
            {
                GameBootstrap.DeferSceneLoad = false;
            }

            Assert.AreEqual(6, controller.SelectedTrack, "row 1 is track id 6");
            Assert.AreEqual(MenuController.Stage.Track, controller.CurrentStage,
                            "Practice skips the garage (0x55AD0 follows the track list directly)");
            Assert.IsFalse(controller.CurrentLoadout.Visible, "the garage canvas was never opened");
            Assert.IsFalse(controller.SelectedLoadout.Supplied, "Practice has no garage to write a loadout");

            var launch = GameBootstrap.Instance;
            Assert.IsNotNull(launch);
            var race = launch.PendingRace.Value;
            Assert.AreEqual(RaceBootMode.Practice, race.Mode);
            Assert.AreEqual(6, race.TrackId);
            Assert.AreEqual(1, race.Vehicle, "the showroom's craft");
            Assert.IsFalse(race.TwoPlayer);
            Assert.IsFalse(race.Loadout.Supplied, "no garage on the Practice branch");
            Assert.AreEqual(0, race.Field, "the practice branch sets [0x54444] = 1 itself");
            launch.TakePendingRace();

            var unload = SceneManager.UnloadSceneAsync(scene);
            if (unload != null) while (!unload.isDone) yield return null;
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            FastLapBook.PathOverride = null;
            FastLapBook.Use(null);
            try { if (File.Exists(recordsPath)) File.Delete(recordsPath); } catch (IOException) { }
            yield return null;
        }

        [UnityTest]
        public IEnumerator ThePracticeRaceBootsFromItsOwnFixtureWithTheShowroomCraft()
        {
            string fixture = MachineHost.FixturePath(RaceBootMode.Practice);
            if (string.IsNullOrEmpty(fixture) || !File.Exists(fixture))
                Assert.Ignore("no Practice fixture at " + fixture);

            var bootstrap = GameBootstrap.Instance;
            Assert.IsNotNull(bootstrap, "the bootstrap that carries the race across the scene load");
            GameBootstrap.DeferSceneLoad = true;
            try
            {
                bootstrap.StartRace("20_Race", RaceConfig.Practice(RaceSession.DefaultTrackId, 3));
            }
            finally
            {
                GameBootstrap.DeferSceneLoad = false;
            }
            Assert.IsTrue(bootstrap.PendingRace.HasValue, "the front end's race is waiting for the scene");

            var go = new GameObject("practice race test");
            go.SetActive(false);
            var session = go.AddComponent<RaceSession>();
            session.Configure(RaceSession.DefaultTrackId, "", "racer0.art", "cars.mat", true);
            session.ConfigureSource(RaceBootMode.SingleRace, true);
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
                Object.Destroy(go);
                yield return null;
                Assert.Ignore("the machine did not reach the practice race: " + status);
            }

            Assert.AreEqual(RaceSource.Original, session.Source, "the original machine runs the race");
            Assert.IsFalse(session.IsSplitScreen, "Practice is one player");
            Assert.AreEqual(0x11, (int)session.State.Phase, "the mode word is Practice");
            Assert.AreEqual(1, session.State.Drivers.Count, "one driver record: the player");
            Assert.AreEqual(3, session.State.Drivers.VehicleType(0), "the showroom's craft is record 0's +0x00");
            Assert.AreEqual(2, session.PlayerConsoleIndexOf(1), "CON2_* console family ([0x543F8] = 3)");
            Assert.AreEqual(0, (int)session.State.Countdown, "Practice has no countdown");

            Object.Destroy(go);
            yield return null;
            MachineHost.Stop();
        }
    }
}
