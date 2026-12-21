// The Two Players -> Split Screen menu flow in the authored 11_Menus scene: OPT2 opens the
// link-type menu (Split Screen alone in the port: Serial / Modem / Network are removed),
// Split Screen opens OP21..22, the mode row writes 0x12 / 2-or-10, both showrooms choose a craft
// (player 2's refuses player 1's), the track list chooses once and both garages take a turn.
// Player 2's Start Race publishes the split-screen RaceConfig and asks for 20_Race.
using System.Collections;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Slipstream.PlayMode.Tests
{
    public class TwoPlayerFlowPlayModeTests
    {
        static string Archive()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "res", "game", "SLIPCD.RES"));
            return File.Exists(path) ? path : null;
        }

        static void OpenContent()
        {
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-two-player-play-" +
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

            // record 3 of the panel's hit list is the craft's own area - the table at 0x469BE,
            // which is the panel's rectangle for the selected craft, not its showroom one - and
            // answers Accept (0x4604D, 0x469B6)
            var record = VehicleArt.PanelCraftRects[vehicle.SelectedZone - 1];
            vehicle.Point(record.x + record.width / 2, record.y + record.height / 2);
            Assert.IsTrue(vehicle.PointerOnCraft, "the craft's own area is under the pointer");
            Assert.AreEqual(0, vehicle.HoverSlot, "the craft's own area answers Accept");
            vehicle.Tick(0f, true, false);
        }

        [UnityTest]
        public IEnumerator TwoPlayersSplitScreenSelectsBothVehiclesThenBothLoadouts()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();

            var loading = SceneManager.LoadSceneAsync("11_Menus", LoadSceneMode.Additive);
            Assert.IsNotNull(loading, "11_Menus is in the build settings");
            while (!loading.isDone) yield return null;
            yield return null;

            var scene = SceneManager.GetSceneByName("11_Menus");
            Assert.IsTrue(scene.IsValid() && scene.isLoaded);

            var controller = Object.FindFirstObjectByType<MenuController>();
            Assert.IsNotNull(controller);

            // OPT2 (row 1) opens the link-type menu: the port keeps Split Screen alone (Serial,
            // Modem and Network are removed from the scene, not implemented)
            controller.ConfirmRow(1);
            yield return WaitMenu(controller, "Two Players");
            Assert.AreEqual(1, controller.CurrentMenu.RowCount, "the Two Players menu holds one row");
            Assert.AreEqual("Split Screen", controller.CurrentMenu.RowLabelText(0),
                            "the only row left is Split Screen");

            // LNK1 (row 0) is Split Screen -> OP21..22
            controller.ConfirmRow(0);
            yield return WaitMenu(controller, "Two Player Type");

            // OP22 (row 1) is Single Race: mode 0x12, ten driver records (0x4CE6D)
            controller.ConfirmRow(1);
            yield return WaitUntil(() => controller.CurrentStage == MenuController.Stage.Vehicle &&
                                        controller.CurrentVehicle != null &&
                                        controller.CurrentVehicle.Visible && !controller.Transitioning,
                                   "player 1's showroom");

            Assert.IsTrue(controller.SelectedMode.HasValue);
            Assert.AreEqual(RaceBootMode.SingleRace, controller.SelectedMode.Value);
            Assert.AreEqual(10, controller.SelectedField, "OP22 Single Race writes ten driver records");
            Assert.AreEqual(1, controller.SelectedLink, "[0x543F4] = Split Screen");
            Assert.AreEqual(1, controller.SelectingPlayer);

            var vehicle = controller.CurrentVehicle;
            Assert.AreEqual(VehicleScreen.Stage.Showroom, vehicle.Phase);
            Assert.IsTrue(vehicle.SplitScreen, "the title may alternate on the split-screen path");
            Assert.IsFalse(vehicle.PlayerTwo, "player 1's showroom names PLAYER ONE");
            Assert.AreEqual(0, vehicle.ReservedZone, "player 1 has no reserved craft");
            Assert.IsFalse(vehicle.ReservedVisible, "no CAR<n>P1 marker on player 1's showroom");

            // player 1 takes craft 1 (CAR0_FR1's rectangle at 145,136)
            yield return AcceptCraft(vehicle, 145f, 136f);
            yield return WaitUntil(() => controller.SelectingPlayer == 2, "player 2's showroom");
            yield return null;

            Assert.AreEqual(1, controller.SelectedVehicle);
            // a few frames back in the showroom: without RampTarget = 0 the p1 fade's target of
            // 0x4000 would ramp the second showroom straight back to grey (0x45A36 clears it)
            for (int i = 0; i < 6; i++) yield return null;
            Assert.AreEqual(0, vehicle.Level, "player 2's showroom is back in full colour");
            Assert.AreEqual(VehicleScreen.Stage.Showroom, vehicle.Phase);
            Assert.IsTrue(vehicle.PlayerTwo, "player 2's showroom names PLAYER TWO");
            Assert.AreEqual(1, vehicle.ReservedZone, "[0x457F4] = player 1's vehicle");
            Assert.IsTrue(vehicle.ReservedVisible, "CAR0P1.SPR marks the craft player 1 took");

            // the craft already taken answers zone 0 (0x45ADD); Escape in player 2's showroom returns
            // to player 1's (0x55B21 -> 0x55ADF)
            vehicle.Point(145f, 136f);
            Assert.AreEqual(0, vehicle.HoverZone, "player 2 cannot hover player 1's craft");

            vehicle.Tick(0f, false, true);
            yield return WaitUntil(() => controller.SelectingPlayer == 1, "player 1's showroom after player 2 cancels");
            yield return null;
            Assert.IsFalse(vehicle.PlayerTwo);
            Assert.AreEqual(0, vehicle.ReservedZone);
            Assert.IsFalse(vehicle.ReservedVisible, "player 1's showroom has no reserved marker");
            Assert.IsTrue(controller.SelectedVehicle == 1, "player 1 still has the craft they accepted");

            yield return AcceptCraft(vehicle, 145f, 136f);
            yield return WaitUntil(() => controller.SelectingPlayer == 2, "player 2's showroom again");
            yield return null;
            Assert.IsTrue(vehicle.PlayerTwo);
            Assert.AreEqual(1, vehicle.ReservedZone);
            Assert.IsTrue(vehicle.ReservedVisible);

            vehicle.Point(58f, 131f);
            Assert.AreEqual(2, vehicle.HoverZone, "player 2 hovers craft 2");
            yield return AcceptCraft(vehicle, 58f, 131f);

            yield return WaitUntil(() => controller.CurrentStage == MenuController.Stage.Track &&
                                        controller.CurrentTrack != null && controller.CurrentTrack.Visible &&
                                        !controller.Transitioning,
                                   "the track list");
            Assert.AreEqual(2, controller.SecondVehicle);

            // the track list is opened once after both vehicles; row 2 (230,49) is track 1 (0x54E10)
            var track = controller.CurrentTrack;
            yield return WaitUntil(() => track.Phase == TrackSelectScreen.Stage.Choosing, "the track list to choose");
            Assert.AreEqual(TrackSelect.RowCount, track.AllowedRow,
                            "[0x543F4] != 0 makes FUN_0005b339 answer 10");
            Assert.AreSame(track.Art.Rows[1].Normal, track.RowPicture(2), "row 2 is not stamped in split screen");
            track.Point(230f, 49f);
            Assert.AreEqual(2, track.HoveredRow);
            Assert.AreSame(track.Art.Rows[1].Highlight, track.RowPicture(2));
            track.Tick(0f, true, false);

            yield return WaitUntil(() => controller.CurrentStage == MenuController.Stage.Loadout &&
                                        controller.CurrentLoadout != null && controller.CurrentLoadout.Visible,
                                   "player 1's garage");
            Assert.AreEqual(1, controller.SelectedTrack);
            Assert.AreEqual(1, controller.SelectingPlayer);

            var loadout = controller.CurrentLoadout;
            Assert.AreEqual(1, loadout.Vehicle, "player 1's garage hangs player 1's craft");
            Assert.AreEqual(VehicleLoadoutScreen.Stage.Menu, loadout.Phase);

            // player 1's Start Race (row 4 at y 167..189) keeps the loadout and opens player 2's garage
            loadout.Point(63f, 181f);
            Assert.AreEqual(VehicleLoadoutScreen.StartRow, loadout.HoveredRow);
            loadout.Tick(0f, true, false);

            Assert.AreEqual(2, controller.SelectingPlayer);
            Assert.AreEqual(2, loadout.Vehicle, "player 2's garage hangs player 2's craft");
            Assert.AreEqual(VehicleLoadoutScreen.Stage.Menu, loadout.Phase);
            Assert.AreEqual(VehicleLoadoutScreen.StartCash, loadout.Cash, "player 2's record starts fresh");
            Assert.IsTrue(controller.SelectedLoadout.Supplied, "player 1's loadout was captured");
            Assert.IsFalse(controller.SplitScreenReady);

            // player 2's Start Race publishes the split-screen race and asks for the race scene
            GameBootstrap.DeferSceneLoad = true;
            try
            {
                loadout.Point(63f, 181f);
                loadout.Tick(0f, true, false);
            }
            finally
            {
                GameBootstrap.DeferSceneLoad = false;
            }

            Assert.IsTrue(controller.SplitScreenReady);
            Assert.IsTrue(controller.SecondLoadout.Supplied);
            Assert.AreEqual(VehicleLoadoutScreen.StartCash, controller.SecondLoadout.Cash);

            var bootstrap = GameBootstrap.Instance;
            Assert.IsNotNull(bootstrap);
            Assert.IsTrue(bootstrap.PendingRace.HasValue, "the split screen asks for the race scene");
            var race = bootstrap.PendingRace.Value;
            Assert.IsTrue(race.TwoPlayer, "the two-player race ([0x543F4] = 1)");
            Assert.AreEqual(RaceBootMode.SingleRace, race.Mode);
            Assert.AreEqual(1, race.TrackId, "the confirmed track");
            Assert.AreEqual(1, race.Vehicle, "player 1's craft");
            Assert.AreEqual(2, race.SecondVehicle, "player 2's craft");
            Assert.AreEqual(10, race.Field, "OP22 Single Race: ten driver records");
            Assert.IsTrue(race.Loadout.Supplied, "player 1's loadout");
            Assert.IsTrue(race.SecondLoadout.Supplied, "player 2's loadout");
            bootstrap.TakePendingRace();

            var unload = SceneManager.UnloadSceneAsync(scene);
            if (unload != null) while (!unload.isDone) yield return null;
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            yield return null;
        }

        /// <summary>
        /// FUN_00047150 alternates TITL with PLY1/PLY2 only when [0x543F4] == 1 (0x47151), and the tag
        /// is PLY1 when [0x457F4] is zero and PLY2 when set (0x4717e..0x4718e).
        /// </summary>
        [UnityTest]
        public IEnumerator TheTitleAlternatesOnlyOnTheSplitScreenPath()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();

            var loading = SceneManager.LoadSceneAsync("11_Menus", LoadSceneMode.Additive);
            Assert.IsNotNull(loading, "11_Menus is in the build settings");
            while (!loading.isDone) yield return null;
            yield return null;

            var scene = SceneManager.GetSceneByName("11_Menus");
            var controller = Object.FindFirstObjectByType<MenuController>();
            if (controller != null) controller.enabled = false;

            VehicleScreen vehicle = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                vehicle = root.GetComponentInChildren<VehicleScreen>(true);
                if (vehicle != null) break;
            }
            Assert.IsNotNull(vehicle);
            vehicle.SetVisible(true);

            // single player: [0x543F4] == 0, the title does not alternate
            vehicle.SplitScreen = false;
            vehicle.PlayerTwo = false;
            vehicle.Reset();
            vehicle.Tick(1.6f, false, false);
            Assert.AreEqual("SELECT YOUR VEHICLE", vehicle.TitleText, "single player keeps TITL");

            // split screen, player 1: TITL <-> PLAYER ONE
            vehicle.SplitScreen = true;
            vehicle.PlayerTwo = false;
            vehicle.Reset();
            Assert.AreEqual("SELECT YOUR VEHICLE", vehicle.TitleText, "the title starts at TITL (0x46FCC)");
            vehicle.Tick(1.6f, false, false);
            Assert.AreEqual("PLAYER ONE", vehicle.TitleText);
            vehicle.Tick(1.6f, false, false);
            Assert.AreEqual("SELECT YOUR VEHICLE", vehicle.TitleText);

            // split screen, player 2: TITL <-> PLAYER TWO
            vehicle.PlayerTwo = true;
            vehicle.Reset();
            vehicle.Tick(1.6f, false, false);
            Assert.AreEqual("PLAYER TWO", vehicle.TitleText);

            var unload = SceneManager.UnloadSceneAsync(scene);
            if (unload != null) while (!unload.isDone) yield return null;
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            yield return null;
        }
    }
}
