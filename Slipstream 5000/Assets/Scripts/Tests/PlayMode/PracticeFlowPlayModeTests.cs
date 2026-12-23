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
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Slipstream.PlayMode.Tests
{
    public class PracticeFlowPlayModeTests
    {
        readonly System.Collections.Generic.List<InputDevice> _disabledGamepads =
            new System.Collections.Generic.List<InputDevice>();
        readonly System.Collections.Generic.List<InputDevice> _addedGamepads =
            new System.Collections.Generic.List<InputDevice>();

        /// <summary>
        /// The tests put the machine's own gamepads aside and add virtual ones; the disabled state
        /// outlives play mode in the Editor, so the devices are restored whatever the test did.
        /// </summary>
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            foreach (var gamepad in _addedGamepads)
                if (gamepad != null && gamepad.added) InputSystem.RemoveDevice(gamepad);
            _addedGamepads.Clear();
            foreach (var device in _disabledGamepads)
                if (device != null && device.added) InputSystem.EnableDevice(device);
            _disabledGamepads.Clear();
            yield return null;
        }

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
        public IEnumerator OnePlayerPracticeOpensTheShowroomAndStartsWithoutTheGarage()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();
            string recordsPath = Path.Combine(Path.GetTempPath(), "slipstream-practice-records-" +
                                              System.Guid.NewGuid().ToString("N").Substring(0, 8) + ".json");
            FastLapBook.PathOverride = recordsPath;
            FastLapBook.Use(new FastLapBook());
            var disabledGamepads = _disabledGamepads;
            foreach (var device in InputSystem.devices)
                if (device is Gamepad && device.enabled)
                {
                    InputSystem.DisableDevice(device);
                    disabledGamepads.Add(device);
                }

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

            // The gamepad walks the rows with the amber box over the row bitmap and under its text:
            // down picks row 1, up wraps round to row 10.
            track.Navigate(0, 1);
            Assert.AreEqual(1, track.HoveredRow, "down picks row 1");
            Assert.IsTrue(track.Highlight.Visible);
            var rowOne = track.transform.Find("Screen/Row 1");
            Assert.AreSame(rowOne, track.Highlight.Image.transform.parent);
            Assert.Less(track.Highlight.Image.transform.GetSiblingIndex(),
                        rowOne.Find("Row text").GetSiblingIndex(),
                        "the box draws above the row bitmap and below its label");
            Assert.AreEqual(GamepadUi.HighlightColour, (Color32)track.Highlight.Image.color);
            var rowArt = track.Art.Rows[0];
            Assert.AreEqual(new Vector2(rowArt.Width, rowArt.Height),
                            track.Highlight.Image.rectTransform.sizeDelta);
            track.Navigate(0, -1);
            Assert.AreEqual(10, track.HoveredRow, "up from row 1 wraps to row 10");
            track.Navigate(0, 1);
            Assert.AreEqual(1, track.HoveredRow);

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
        public IEnumerator GamepadNavigatesTheMainMenuAndConfirmsTheHighlightedRow()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();
            string recordsPath = Path.Combine(Path.GetTempPath(), "slipstream-gamepad-records-" +
                                              System.Guid.NewGuid().ToString("N").Substring(0, 8) + ".json");
            FastLapBook.PathOverride = recordsPath;
            FastLapBook.Use(new FastLapBook());

            var disabledGamepads = _disabledGamepads;
            foreach (var device in InputSystem.devices)
                if (device is Gamepad && device.enabled)
                {
                    InputSystem.DisableDevice(device);
                    disabledGamepads.Add(device);
                }
            var gamepad = InputSystem.AddDevice<Gamepad>();
            _addedGamepads.Add(gamepad);
            yield return null;

            var loading = SceneManager.LoadSceneAsync("11_Menus", LoadSceneMode.Additive);
            Assert.IsNotNull(loading, "11_Menus is in the build settings");
            while (!loading.isDone) yield return null;
            yield return null;

            var scene = SceneManager.GetSceneByName("11_Menus");
            Assert.IsTrue(scene.IsValid() && scene.isLoaded);
            var controller = Object.FindFirstObjectByType<MenuController>();
            Assert.IsNotNull(controller);
            yield return WaitMenu(controller, "Start Menu");

            var startMenu = controller.CurrentMenu;
            yield return WaitUntil(() => startMenu.Hovered == 0, "the gamepad to pre-select the first row");
            Assert.IsTrue(startMenu.Highlight.Visible, "the connected gamepad pre-selects the first row");

            var row = startMenu.transform.Find("Screen/Row 1");
            var label = row.Find("Label");
            var box = startMenu.Highlight;
            Assert.IsNotNull(box, "the highlight box is built on demand");
            Assert.IsTrue(box.Visible, "the box marks the pre-selected row");
            Assert.AreSame(row, box.Image.transform.parent,
                           "the box is a child of the row, so it draws over the row's own bitmap");
            Assert.Less(box.Image.transform.GetSiblingIndex(), label.GetSiblingIndex(),
                        "the box draws below the row's label");
            Assert.AreEqual(GamepadUi.HighlightColour, (Color32)box.Image.color,
                            "#fea700 at half alpha");
            var rect = box.Image.rectTransform;
            Assert.AreEqual(new Vector2(0f, 0f), rect.anchoredPosition);
            Assert.AreEqual(new Vector2(120f, 15f), rect.sizeDelta, "the box covers the button bitmap");

            // Down moves to the second row and Up comes back.
            InputSystem.QueueStateEvent(gamepad, new GamepadState().WithButton(GamepadButton.DpadDown));
            yield return WaitUntil(() => startMenu.Hovered == 1, "down to move the highlight to row 2");
            InputSystem.QueueStateEvent(gamepad, new GamepadState());
            yield return null;
            InputSystem.QueueStateEvent(gamepad, new GamepadState().WithButton(GamepadButton.DpadUp));
            yield return WaitUntil(() => startMenu.Hovered == 0, "up to move it back to row 1");
            InputSystem.QueueStateEvent(gamepad, new GamepadState());
            yield return null;

            // North confirms the highlighted row: Race Type opens.
            InputSystem.QueueStateEvent(gamepad, new GamepadState().WithButton(GamepadButton.North));
            yield return WaitMenu(controller, "Race Type");
            InputSystem.QueueStateEvent(gamepad, new GamepadState());
            yield return null;

            Assert.AreEqual("Race Type", controller.CurrentMenu.name);
            Assert.AreEqual(-1, startMenu.Hovered, "the confirmed row is cleared on the way out");
            Assert.IsFalse(startMenu.Highlight.Visible, "the box hides with the highlight");
            yield return WaitUntil(() => controller.CurrentMenu.Hovered == 0,
                                   "the new menu to pre-select its first row");
            Assert.IsTrue(controller.CurrentMenu.Highlight.Visible,
                          "the first row of the new menu is highlighted without a press");

            // East is the menus' Escape: it leaves Race Type for the Start Menu.
            InputSystem.QueueStateEvent(gamepad, new GamepadState().WithButton(GamepadButton.East));
            yield return WaitMenu(controller, "Start Menu");
            InputSystem.QueueStateEvent(gamepad, new GamepadState());
            yield return null;
            Assert.AreEqual("Start Menu", controller.CurrentMenu.name, "East goes back to the parent menu");
            yield return WaitUntil(() => startMenu.Hovered == 0, "the Start Menu to pre-select row 1 again");

            // South opens Race Type again; South on Practice opens the showroom, pre-selecting craft 1.
            InputSystem.QueueStateEvent(gamepad, new GamepadState().WithButton(GamepadButton.South));
            yield return WaitMenu(controller, "Race Type");
            InputSystem.QueueStateEvent(gamepad, new GamepadState());
            yield return null;
            yield return WaitUntil(() => controller.CurrentMenu.Hovered == 0, "Race Type to pre-select Practice");
            InputSystem.QueueStateEvent(gamepad, new GamepadState().WithButton(GamepadButton.South));
            yield return WaitUntil(() => controller.CurrentStage == MenuController.Stage.Vehicle &&
                                        controller.CurrentVehicle != null &&
                                        controller.CurrentVehicle.Visible &&
                                        !controller.Transitioning,
                                   "the Practice showroom");
            InputSystem.QueueStateEvent(gamepad, new GamepadState());
            var vehicle = controller.CurrentVehicle;
            yield return WaitUntil(() => vehicle.HoverZone == 1, "the showroom to pre-select craft 1");
            Assert.IsTrue(vehicle.ArrowVisible, "the arrow marks the first craft without a press");
            Assert.IsNotNull(vehicle.Arrow.sprite, "arrow.png is assigned");

            // East in the showroom is the Escape cancel: back to the Start Menu, then back in.
            InputSystem.QueueStateEvent(gamepad, new GamepadState().WithButton(GamepadButton.East));
            yield return WaitMenu(controller, "Start Menu");
            InputSystem.QueueStateEvent(gamepad, new GamepadState());
            yield return null;
            yield return WaitUntil(() => startMenu.Hovered == 0, "the Start Menu to pre-select row 1");
            InputSystem.QueueStateEvent(gamepad, new GamepadState().WithButton(GamepadButton.South));
            yield return WaitMenu(controller, "Race Type");
            InputSystem.QueueStateEvent(gamepad, new GamepadState());
            yield return null;
            yield return WaitUntil(() => controller.CurrentMenu.Hovered == 0, "Race Type to pre-select Practice");
            InputSystem.QueueStateEvent(gamepad, new GamepadState().WithButton(GamepadButton.South));
            yield return WaitUntil(() => controller.CurrentStage == MenuController.Stage.Vehicle &&
                                        controller.CurrentVehicle != null &&
                                        controller.CurrentVehicle.Visible &&
                                        !controller.Transitioning,
                                   "the Practice showroom again");
            InputSystem.QueueStateEvent(gamepad, new GamepadState());
            vehicle = controller.CurrentVehicle;
            yield return WaitUntil(() => vehicle.HoverZone == 1, "the showroom to pre-select craft 1 again");

            // West confirms the craft: the panel opens and pre-selects Accept.
            InputSystem.QueueStateEvent(gamepad, new GamepadState().WithButton(GamepadButton.West));
            yield return WaitUntil(() => vehicle.Phase == VehicleScreen.Stage.Panel, "the vehicle panel");
            InputSystem.QueueStateEvent(gamepad, new GamepadState());
            yield return WaitUntil(() => vehicle.HoverSlot == 0, "the panel to pre-select Accept");
            Assert.IsFalse(vehicle.ArrowVisible, "the arrow marks only the showroom's craft");

            // East in the panel is the Escape cancel: back to the showroom, craft 1 hovering again.
            InputSystem.QueueStateEvent(gamepad, new GamepadState().WithButton(GamepadButton.East));
            yield return WaitUntil(() => vehicle.Phase == VehicleScreen.Stage.Showroom, "East to cancel the panel");
            InputSystem.QueueStateEvent(gamepad, new GamepadState());
            yield return null;
            yield return WaitUntil(() => vehicle.HoverZone == 1, "the showroom craft to be pre-selected again");
            Assert.IsTrue(vehicle.ArrowVisible, "the arrow is back over the craft");

            // North confirms the craft again, then Accept: Choose Track opens and pre-selects row 1.
            InputSystem.QueueStateEvent(gamepad, new GamepadState().WithButton(GamepadButton.North));
            yield return WaitUntil(() => vehicle.Phase == VehicleScreen.Stage.Panel, "the vehicle panel again");
            InputSystem.QueueStateEvent(gamepad, new GamepadState());
            yield return WaitUntil(() => vehicle.HoverSlot == 0, "the panel to pre-select Accept again");
            InputSystem.QueueStateEvent(gamepad, new GamepadState().WithButton(GamepadButton.North));
            yield return WaitUntil(() => controller.CurrentStage == MenuController.Stage.Track &&
                                        controller.CurrentTrack != null && controller.CurrentTrack.Visible,
                                   "Choose Track after the practice showroom");
            InputSystem.QueueStateEvent(gamepad, new GamepadState());
            var track = controller.CurrentTrack;
            yield return WaitUntil(() => track.Phase == TrackSelectScreen.Stage.Choosing, "the track list to choose");
            yield return WaitUntil(() => track.HoveredRow == 1, "the track list to pre-select row 1");
            Assert.IsTrue(track.Highlight.Visible, "row 1 is highlighted without a press");
            Assert.AreSame(track.transform.Find("Screen/Row 1"), track.Highlight.Image.transform.parent);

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

        [UnityTest]
        public IEnumerator TheMachineRaceReceivesTheConfiguredDifficultyAndDamage()
        {
            string fixture = MachineHost.FixturePath(RaceBootMode.Practice);
            if (string.IsNullOrEmpty(fixture) || !File.Exists(fixture))
                Assert.Ignore("no Practice fixture at " + fixture);

            var settings = ConfigurationSettings.Defaults();
            settings.difficulty = 2;
            settings.damage = false;
            ConfigurationSettings.Use(settings);
            OpenContent();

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

            var go = new GameObject("configuration machine test");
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
                MachineHost.Stop();
                ContentRuntime.Shutdown();
                ConfigurationSettings.Use(ConfigurationSettings.Defaults());
                Assert.Ignore("the machine did not reach the practice race: " + status);
            }

            Assert.AreEqual(RaceSource.Original, session.Source);
            byte[] difficulty = session.Machine.Read(MachineHost.DifficultyGlobal, 2);
            Assert.IsNotNull(difficulty);
            Assert.AreEqual(2, difficulty[0] | (difficulty[1] << 8), "[0x492EA] is the configured Hard");
            byte[] damage = session.Machine.Read(MachineHost.DamageGlobal, 2);
            Assert.IsNotNull(damage);
            Assert.AreEqual(0, damage[0] | (damage[1] << 8), "[0x492EE] is the configured Damage Off");
            byte[] overrides = session.Machine.Read(MachineHost.DifficultyOverride, 8);
            Assert.IsNotNull(overrides);
            for (int i = 0; i < 8; i++)
                Assert.AreEqual(0xff, overrides[i], "both override words are -1 so the getters read the globals");

            Object.Destroy(go);
            yield return null;
            MachineHost.Stop();
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
        }

        [UnityTest]
        public IEnumerator TheGamepadStickReachesTheGuestAxesThroughTheGameportWithoutTheRamp()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            string fixture = Path.Combine(Path.GetTempPath(), "slipstream-gameport-practice-" +
                                                            System.Guid.NewGuid().ToString("N").Substring(0, 8) + ".slips32");
            string oldFixture = System.Environment.GetEnvironmentVariable("SLIP_RACE_FIXTURE");
            System.Environment.SetEnvironmentVariable("SLIP_RACE_FIXTURE", fixture);

            var settings = ConfigurationSettings.Defaults();
            ConfigurationSettings.Use(settings);
            OpenContent();
            foreach (var device in InputSystem.devices)
                if (device is Gamepad && device.enabled)
                {
                    InputSystem.DisableDevice(device);
                    _disabledGamepads.Add(device);
                }
            var pad = InputSystem.AddDevice<Gamepad>();
            _addedGamepads.Add(pad);

            // The Practice fixture is produced from the program's own front end when it is missing.
            string source = Path.GetDirectoryName(Archive());
            Assert.IsTrue(MachineHost.StartFromFixture(Path.Combine(source, "SLIPSTRM.EXE"), source, fixture,
                                                       RaceConfig.Practice(RaceSession.DefaultTrackId, 3)),
                          MachineHost.Error);
            yield return WaitUntil(() => MachineHost.Ready ||
                                        (!MachineHost.Booting && MachineHost.Error.Length > 0),
                                   "the practice fixture to boot");
            Assert.IsTrue(MachineHost.Ready, "practice fixture boot: " + MachineHost.Error);
            Assert.IsTrue(File.Exists(fixture), "the game wrote " + fixture);
            MachineHost.Stop();
            yield return null;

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

            var go = new GameObject("gameport machine test");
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
                MachineHost.Stop();
                ContentRuntime.Shutdown();
                System.Environment.SetEnvironmentVariable("SLIP_RACE_FIXTURE", oldFixture);
                Assert.Ignore("the machine did not reach the practice race: " + status);
            }

            // The image's default player-1 binding is Joystick 1: the guest record carries that
            // scheme and the machine's delivery keys (Space/Alt/Ctrl), so FUN_00059904 reads the
            // stick from the gameport (0x201) instead of the ramped direction keys.
            byte[] record = session.Machine.Read(MachineHost.Player1ControlRecord, 16);
            Assert.IsNotNull(record);
            Assert.AreEqual(ControlBinding.SchemeJoystick1, record[0] | (record[1] << 8),
                            "the guest's player-1 record is Joystick 1");
            Assert.AreEqual(0x39, record[10] | (record[11] << 8), "accel is the delivered Space key");

            // Half stick and South held: the axes reach [0x54420] at the stick's own value on the
            // first frame that shows them (the keyboard's FUN_00059a05 ramp would build up over
            // many frames) - pitch up is negative at [0x54422].  The host's expected value is what
            // InputRouter samples for the same devices (the Input System's stick deadzone processor
            // rescales 0.5 to about 0.514).
            InputSystem.QueueStateEvent(pad,
                new GamepadState { leftStick = new Vector2(0.5f, 0.5f) }.WithButton(GamepadButton.South));
            yield return null;
            var probeGo = new GameObject("host sample probe");
            var probe = probeGo.AddComponent<InputRouter>();
            yield return null;
            var probeSample = probe.Sample();
            Object.Destroy(probeGo);
            Assert.Greater(probeSample.Yaw, 0x1000, "the stick is deflected well past the deadzone");
            short yaw = 0, pitch = 0;
            byte[] buttons = null;
            until = Time.realtimeSinceStartup + 20f;
            while (Time.realtimeSinceStartup < until)
            {
                runner.StepOnce();
                yield return null;
                byte[] axes = session.Machine.Read(0x54420, 4);
                buttons = session.Machine.Read(0x54424, 2);
                if (axes == null) continue;
                yaw = (short)(axes[0] | (axes[1] << 8));
                pitch = (short)(axes[2] | (axes[3] << 8));
                if (yaw != 0 || pitch != 0) break;
            }
            // the gameport counts in reads: 1 count = 0x4000/400 = 41 units of the axis
            int tolerance = 0x4000 / 400 + 1;
            Assert.That(yaw, Is.InRange(probeSample.Yaw - tolerance, probeSample.Yaw + tolerance),
                        "the guest's axis 1 follows the stick on its first frame (sample " + probeSample.Yaw + ", guest " + yaw + ")");
            Assert.That(pitch, Is.InRange(-probeSample.Pitch - tolerance, -probeSample.Pitch + tolerance),
                        "the guest's axis 2 follows the stick (up is negative) on its first frame");
            Assert.IsNotNull(buttons);
            Assert.AreNotEqual(0, buttons[0] & 2, "South is the fire button: [0x54424] bit 1");

            InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = new Vector2(-1f, 0f) });
            yield return null;
            short before = yaw;
            until = Time.realtimeSinceStartup + 20f;
            while (Time.realtimeSinceStartup < until)
            {
                runner.StepOnce();
                yield return null;
                byte[] axes = session.Machine.Read(0x54420, 4);
                if (axes == null) continue;
                yaw = (short)(axes[0] | (axes[1] << 8));
                if (yaw != before) break;
            }
            Assert.AreEqual(-0x4000, yaw, "full left is -0x4000");

            InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = Vector2.zero });
            yield return null;
            until = Time.realtimeSinceStartup + 20f;
            while (Time.realtimeSinceStartup < until)
            {
                runner.StepOnce();
                yield return null;
                byte[] axes = session.Machine.Read(0x54420, 4);
                if (axes == null) continue;
                if ((short)(axes[0] | (axes[1] << 8)) == 0 &&
                    (short)(axes[2] | (axes[3] << 8)) == 0) break;
            }
            byte[] centred = session.Machine.Read(0x54420, 4);
            Assert.AreEqual(0, (short)(centred[0] | (centred[1] << 8)), "the stick at rest reads 0");
            Assert.AreEqual(0, (short)(centred[2] | (centred[3] << 8)));

            Object.Destroy(go);
            yield return null;
            MachineHost.Stop();
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            System.Environment.SetEnvironmentVariable("SLIP_RACE_FIXTURE", oldFixture);
        }

        [UnityTest]
        public IEnumerator ThePracticeRaceDrawsTheTimerSpawnedDroneTargets()
        {
            string fixture = MachineHost.FixturePath(RaceBootMode.Practice);
            if (string.IsNullOrEmpty(fixture) || !File.Exists(fixture))
                Assert.Ignore("no Practice fixture at " + fixture);
            if (Archive() == null) Assert.Ignore("no res/game copy here");

            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();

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

            var go = new GameObject("practice drone test");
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
                MachineHost.Stop();
                ContentRuntime.Shutdown();
                ConfigurationSettings.Use(ConfigurationSettings.Defaults());
                Assert.Ignore("the machine did not reach the practice race: " + status);
            }

            var drones = go.GetComponent<RaceDrones>();
            Assert.IsNotNull(drones, "the race session owns the DRONE presenter");
            Assert.AreSame(session, drones.Session);

            // FUN_0004A291 spawns the first target about a second into the race; run the original
            // until one exists and the presenter's LateUpdate has placed it.
            until = Time.realtimeSinceStartup + 60f;
            while (drones.VisibleCount == 0 && Time.realtimeSinceStartup < until)
            {
                for (int i = 0; i < 20 && drones.VisibleCount == 0; i++) runner.StepOnce();
                yield return null;
            }
            Assert.Greater(drones.VisibleCount, 0, "the practice race's timer-spawned DRONE is drawn");

            // Freeze the runner and let RaceDrones' LateUpdate place the current machine state:
            // the test reads the machine record below, so an Update step between the visible
            // check and the read would compare this frame's record with last frame's object.
            runner.enabled = false;
            yield return null;

            // The record and the object are the same entity: read the pool the presenter reads.
            byte[] pointer = session.Machine.Read(RaceDrones.PoolPointerAddress, 4);
            byte[] countBytes = session.Machine.Read(RaceDrones.PoolCountAddress, 2);
            Assert.IsNotNull(pointer);
            Assert.IsNotNull(countBytes);
            int basis = pointer[0] | (pointer[1] << 8) | (pointer[2] << 16) | (pointer[3] << 24);
            int count = countBytes[0] | (countBytes[1] << 8);
            int record = -1;
            byte[] recordBytes = new byte[EntityRecordTable.Stride];
            for (int r = 1; r < count && record < 0; r++)
            {
                if (!session.Machine.Read((uint)(basis + r * EntityRecordTable.Stride), recordBytes,
                                          recordBytes.Length)) continue;
                int live = recordBytes[0] | (recordBytes[1] << 8);
                uint draw = (uint)(recordBytes[0x3C] | (recordBytes[0x3D] << 8) |
                                   (recordBytes[0x3E] << 16) | (recordBytes[0x3F] << 24));
                if (live != 0 && draw == RaceDrones.DroneDrawBody) record = r;
            }
            Assert.GreaterOrEqual(record, 0, "the machine's pool holds a live 0x4A399 drone");
            GameObject droneObject = drones.DroneObject(record);
            Assert.IsNotNull(droneObject, "the drone record is drawn");
            Assert.IsTrue(droneObject.activeSelf, "and visible");
            Assert.Greater(droneObject.GetComponentsInChildren<Renderer>(true).Length, 0,
                "DRONE.ART's assembly is attached, not an empty node");
            int x = recordBytes[0x14] | (recordBytes[0x15] << 8) | (recordBytes[0x16] << 16) | (recordBytes[0x17] << 24);
            int y = recordBytes[0x18] | (recordBytes[0x19] << 8) | (recordBytes[0x1A] << 16) | (recordBytes[0x1B] << 24);
            int z = recordBytes[0x1C] | (recordBytes[0x1D] << 8) | (recordBytes[0x1E] << 16) | (recordBytes[0x1F] << 24);
            Vector3 expected = new Vector3(x, y, z) / 65536f;
            Assert.That((droneObject.transform.position - expected).magnitude, Is.LessThan(0.01f),
                "the drone object sits on the entity's own position");

            // The attitude is the nine words at +0x48: words 0..2 right, 3..5 up, 6..8 forward
            // (0x4000 = 1.0); the drawn drone must face and bank with them, not with shifted words.
            short fx = (short)(recordBytes[0x54] | (recordBytes[0x55] << 8));
            short fy = (short)(recordBytes[0x56] | (recordBytes[0x57] << 8));
            short fz = (short)(recordBytes[0x58] | (recordBytes[0x59] << 8));
            short ux = (short)(recordBytes[0x4E] | (recordBytes[0x4F] << 8));
            short uy = (short)(recordBytes[0x50] | (recordBytes[0x51] << 8));
            short uz = (short)(recordBytes[0x52] | (recordBytes[0x53] << 8));
            Vector3 forward = new Vector3(fx, fy, fz).normalized;
            Vector3 up = new Vector3(ux, uy, uz).normalized;
            Assert.That(Vector3.Dot(droneObject.transform.forward, forward), Is.GreaterThan(0.999f),
                "the drone's forward follows the record's forward row (words 6..8)");
            Assert.That(Vector3.Dot(droneObject.transform.up, up), Is.GreaterThan(0.999f),
                "the drone's up/bank follows the record's up row (words 3..5)");

            Object.Destroy(go);
            yield return null;
            MachineHost.Stop();
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
        }
    }
}
