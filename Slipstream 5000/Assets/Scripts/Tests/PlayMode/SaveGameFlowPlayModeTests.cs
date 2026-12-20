// The Saved Game screen as MenuController drives it: main menu OPT3 -> FUN_00053318 load ->
// 0x5596e -> Championship Positions, and Championship Positions Save Game/Escape ->
// FUN_00053536 -> 0x55dad (next round) or back to the positions on Cancel.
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
using DriverRecordTable = Slipstream.Sim.DriverRecordTable;

namespace Slipstream.PlayMode.Tests
{
    public class SaveGameFlowPlayModeTests
    {
        Scene _scene;
        string _path;

        static string Archive()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "res", "game", "SLIPCD.RES"));
            return File.Exists(path) ? path : null;
        }

        static void OpenContent()
        {
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-save-flow-" +
                                                              Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
        }

        static IEnumerator WaitUntil(Func<bool> condition, string what, float seconds = 8f)
        {
            float deadline = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (condition()) yield break;
                yield return null;
            }
            Assert.Fail("timed out waiting for " + what);
        }

        IEnumerator LoadMenus()
        {
            var loading = SceneManager.LoadSceneAsync("11_Menus", LoadSceneMode.Additive);
            Assert.IsNotNull(loading, "11_Menus is in the build settings");
            while (!loading.isDone) yield return null;
            yield return null;
            _scene = SceneManager.GetSceneByName("11_Menus");
            Assert.IsTrue(_scene.IsValid() && _scene.isLoaded);
        }

        IEnumerator CreatePersistentBootstrap()
        {
            var first = SceneManager.LoadSceneAsync("11_Menus", LoadSceneMode.Additive);
            Assert.IsNotNull(first);
            while (!first.isDone) yield return null;
            yield return null;
            Assert.IsNotNull(GameBootstrap.Instance);
            var firstScene = SceneManager.GetSceneByName("11_Menus");
            var unload = SceneManager.UnloadSceneAsync(firstScene);
            if (unload != null) while (!unload.isDone) yield return null;
            yield return null;
        }

        static ChampionshipSeries SeriesForLoad()
        {
            var series = ChampionshipSeries.NewGame(7);
            var drivers = new DriverRecordTable { Count = 10 };
            for (int r = 0; r < 10; r++)
            {
                drivers.SetVehicleType(r, r == 0 ? 7 : r + 1);
                drivers.SetPlayerSlot(r, (ushort)(r == 0 ? 0 : 2));
                drivers.SetAiClass(r, r == 0 ? 3u : (uint)(r % 4));
                drivers.SetCash(r, (uint)(1000 + r * 25));
                drivers.SetPoints(r, (ushort)(r * 3));
                drivers.SetRank(r, (ushort)(r + 1));
                drivers.SetFinished(r, true);
                drivers.SetEngineDamage(r, 100 + r);
                drivers.SetControlDamage(r, 200 + r);
                drivers.SetWeaponId(r, 1, r == 0 ? 2 : -1);
                drivers.SetWeaponId(r, 2, r == 0 ? 4 : -1);
                drivers.SetWeaponLevel(r, 1, 5);
                drivers.SetWeaponLevel(r, 2, 7);
                drivers.SetTurboIndex(r, r == 0 ? 3 : -1);
                drivers.SetSystemsMask(r, 5);
            }
            series.ApplyRaceResult(drivers);
            series.Round = 3;
            return series;
        }

        [SetUp]
        public void SetUp()
        {
            _path = Path.Combine(Path.GetTempPath(), "slipstream-flow-save-" + Guid.NewGuid().ToString("N") + ".sav");
            if (File.Exists(_path)) File.Delete(_path);
            SaveGameFile.PathOverride = _path;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            SaveGameFile.PathOverride = null;
            MachineHost.StopPreview();
            if (_scene.IsValid() && _scene.isLoaded)
            {
                var unload = SceneManager.UnloadSceneAsync(_scene);
                if (unload != null) while (!unload.isDone) yield return null;
            }
            if (GameBootstrap.Instance != null) GameBootstrap.Instance.ClearChampionship();
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            try { if (File.Exists(_path)) File.Delete(_path); }
            catch (IOException) { }
            yield return null;
        }

        [UnityTest]
        public IEnumerator MainMenuSavedGameLoadsAndCancelsIntoChampionshipPositions()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();
            yield return CreatePersistentBootstrap();
            var bootstrap = GameBootstrap.Instance;

            var series = SeriesForLoad();
            Assert.IsTrue(SaveGameFile.TrySaveSlot(0, "Loaded Season", SaveGameBridge.ToPayload(series),
                                                   out string problem, _path), problem);
            bootstrap.ClearChampionship();

            yield return LoadMenus();
            var controller = UnityEngine.Object.FindFirstObjectByType<MenuController>();
            Assert.IsNotNull(controller);
            yield return WaitUntil(() => controller.CurrentMenu != null &&
                                        controller.CurrentMenu.name == "Start Menu" && !controller.Transitioning,
                                   "the Start Menu");
            var savedGame = controller.SavedGame;
            Assert.IsNotNull(savedGame, "MenuController.savedGame is wired in 11_Menus");
            Assert.IsTrue(savedGame.Ready, savedGame.Problem);
            savedGame.PollInput = false;

            // OPT3 opens FUN_00053318; Escape cancels straight back to the start menu.
            controller.ConfirmRow(2);
            Assert.IsTrue(savedGame.IsOpen);
            Assert.AreEqual(SaveGameScreen.Mode.Load, savedGame.ScreenMode);
            Assert.IsTrue(savedGame.HasSaveFile);
            Assert.IsFalse(controller.CurrentMenu.Visible, "the Saved Game canvas covers the menu");
            savedGame.Tick(0f, false, true);
            Assert.IsFalse(savedGame.IsOpen);
            Assert.IsNotNull(controller.CurrentMenu);
            Assert.AreEqual("Start Menu", controller.CurrentMenu.name);
            Assert.IsTrue(controller.CurrentMenu.Visible);
            yield return WaitUntil(() => !controller.Transitioning && controller.CurrentMenu != null &&
                                        controller.CurrentMenu.name == "Start Menu",
                                   "the Start Menu after the load cancel");

            // Load slot 1: 0x5596e sets Championship mode/link 0 and jumps to 0x55d98.
            controller.ConfirmRow(2);
            Assert.IsTrue(savedGame.IsOpen);
            savedGame.Point(241f, 95f);                 // zone 1
            Assert.AreEqual(1, savedGame.HoveredZone);
            savedGame.Tick(0f, true, false);
            Assert.AreEqual(SaveGameScreen.Phase.Loading, savedGame.CurrentPhase);
            for (int frame = 0; frame < 9 && savedGame.IsOpen; frame++) savedGame.Tick(0.07f, false, false);
            Assert.IsFalse(savedGame.IsOpen, "the LOAD animation settles and the screen returns");

            yield return WaitUntil(() => controller.CurrentChampionshipScreen != null &&
                                        controller.CurrentChampionshipScreen.IsOpen,
                                   "Championship Positions after the load");
            var restored = bootstrap.Championship;
            Assert.IsNotNull(restored);
            Assert.AreEqual(3, restored.Round);
            Assert.AreEqual(10, restored.DriverCount);
            Assert.IsTrue(restored.RosterKnown);
            Assert.AreEqual(7, restored.PlayerVehicle);
            Assert.AreEqual(0, restored.PlayerRecord);
            Assert.AreEqual(series.Round, restored.Round);
            Assert.AreEqual(series.Entries[0].Cash, restored.Entries[0].Cash);
            Assert.AreEqual(series.Entries[0].Points, restored.Entries[0].Points);
            Assert.AreEqual(series.Entries[0].Standing, restored.Entries[0].Standing);
            Assert.AreEqual(series.Entries[0].Grid, restored.Entries[0].Grid);
            Assert.AreEqual(series.Entries[0].EngineDamage, restored.Entries[0].EngineDamage);
            Assert.AreEqual(series.Entries[0].LeftWeapon, restored.Entries[0].LeftWeapon);
            Assert.AreEqual(series.Entries[0].LeftAmmo, restored.Entries[0].LeftAmmo);
            Assert.AreEqual(series.Entries[0].Turbo, restored.Entries[0].Turbo);
            Assert.AreEqual(series.Entries[0].Systems, restored.Entries[0].Systems);
            Assert.AreEqual(series.Entries[9].VehicleType, restored.Entries[9].VehicleType);
            Assert.AreEqual(series.Entries[9].AiClass, restored.Entries[9].AiClass);
            Assert.AreEqual(2, restored.Loadout.LeftWeapon);
            Assert.AreEqual(5, restored.Loadout.LeftAmmo);
            Assert.AreEqual(4, restored.Loadout.RightWeapon);
            Assert.AreEqual(7, restored.Loadout.RightAmmo);
            Assert.AreEqual(3, restored.Loadout.Turbo);
            Assert.AreEqual(5, restored.Loadout.Systems);
            Assert.AreEqual(series.Entries[0].Cash, restored.Loadout.Cash);

            Assert.AreEqual(RaceBootMode.Championship, controller.SelectedMode);
            Assert.AreEqual(10, controller.SelectedField);
            Assert.AreEqual(0, controller.SelectedLink);
            Assert.AreEqual(3, controller.ChampionshipRound);
            Assert.AreEqual(7, controller.SelectedVehicle);
            Assert.AreEqual(2, controller.SelectedLoadout.LeftWeapon);
            Assert.IsFalse(controller.CurrentChampionshipScreen.IsFinal);
            Assert.AreSame(restored, controller.CurrentChampionshipScreen.Series);
            Assert.AreEqual(10, controller.CurrentChampionshipScreen.Rows.Count);
        }

        [UnityTest]
        public IEnumerator CorruptNoPlayerAndUnreadableSlotsReturnToTheStartMenu()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();
            yield return CreatePersistentBootstrap();
            var bootstrap = GameBootstrap.Instance;

            // 1. A file with a bad header: 0x53efb reports no names, so NOGA is shown and a confirm
            //    outside the six tower zones cancels (0x5345e -> 0x5341b).
            File.WriteAllBytes(_path, new byte[] { 9, 9, 9, 9, 1, 2, 3, 4 });
            yield return LoadMenus();
            var controller = UnityEngine.Object.FindFirstObjectByType<MenuController>();
            yield return WaitUntil(() => controller.CurrentMenu != null &&
                                        controller.CurrentMenu.name == "Start Menu" && !controller.Transitioning,
                                   "the Start Menu");
            var savedGame = controller.SavedGame;
            savedGame.PollInput = false;
            controller.ConfirmRow(2);
            Assert.IsTrue(savedGame.IsOpen);
            Assert.IsFalse(savedGame.HasSaveFile, "a corrupt header is the no-file load screen");
            savedGame.Point(241f, 95f);
            savedGame.Tick(0f, true, false);
            Assert.IsFalse(savedGame.IsOpen);
            Assert.AreEqual("Start Menu", controller.CurrentMenu.name);
            yield return WaitUntil(() => !controller.Transitioning && controller.CurrentMenu != null &&
                                        controller.CurrentMenu.name == "Start Menu",
                                   "the Start Menu after the corrupt file cancel");

            // 2. Valid header, slot 1 pointing past the end of the file: the hover sees the real
            //    slot name rule (offset word != 0), the load fails safely and stays up.
            byte[] outside = SaveGameFile.CreateTemplate();
            outside[4] = 0xFF;
            outside[5] = 0x7F;
            File.WriteAllBytes(_path, outside);
            controller.ConfirmRow(2);
            Assert.IsTrue(savedGame.HasSaveFile, "the header and six-slot table are valid");
            savedGame.Point(241f, 95f);
            savedGame.Tick(0f, true, false);
            Assert.IsTrue(savedGame.IsOpen, "the out-of-range slot fails to load and loops");
            Assert.AreEqual(SaveGameScreen.Phase.Idle, savedGame.CurrentPhase);
            savedGame.Tick(0f, false, true);
            Assert.IsFalse(savedGame.IsOpen);
            yield return WaitUntil(() => !controller.Transitioning && controller.CurrentMenu != null &&
                                        controller.CurrentMenu.name == "Start Menu",
                                   "the Start Menu after the bad slot cancel");

            // 3. A valid payload without a player record (slot +0x02 == 0): 0x5596e's scan finds
            //    nobody and jumps to the menu loop without opening the positions screen.
            var records = new[]
            {
                new SaveGameRecord { VehicleType = 2, PlayerSlot = 2, Cash = 100, Standing = 1 },
                new SaveGameRecord { VehicleType = 3, PlayerSlot = 1, Cash = 100, Standing = 2 },
            };
            Assert.IsTrue(SaveGameFile.TrySaveSlot(0, "No Player",
                                                   new SaveGamePayload { Round = 2, Records = records },
                                                   out string problem, _path), problem);
            controller.ConfirmRow(2);
            Assert.IsTrue(savedGame.IsOpen);
            Assert.IsTrue(savedGame.HasSaveFile);
            savedGame.Point(241f, 95f);
            savedGame.Tick(0f, true, false);
            for (int frame = 0; frame < 9 && savedGame.IsOpen; frame++) savedGame.Tick(0.07f, false, false);
            Assert.IsFalse(savedGame.IsOpen);
            Assert.IsNull(bootstrap.Championship, "the no-player payload is not installed");
            Assert.IsNull(controller.CurrentChampionshipScreen);
            Assert.IsNotNull(controller.CurrentMenu);
            Assert.AreEqual("Start Menu", controller.CurrentMenu.name);
            yield return WaitUntil(() => !controller.Transitioning && controller.CurrentMenu != null &&
                                        controller.CurrentMenu.name == "Start Menu",
                                   "the Start Menu after the no-player load");
        }

        [UnityTest]
        public IEnumerator ChampionshipPositionsSaveCancelsAndThenContinuesTheSeries()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();
            yield return CreatePersistentBootstrap();
            var bootstrap = GameBootstrap.Instance;

            var series = SeriesForLoad();
            series.Round = 2;
            int[] beforeGrid = new int[10];
            for (int r = 0; r < 10; r++) beforeGrid[r] = series.Entries[r].Grid;
            bootstrap.BeginChampionshipReview(series);

            yield return LoadMenus();
            var controller = UnityEngine.Object.FindFirstObjectByType<MenuController>();
            yield return WaitUntil(() => controller.CurrentChampionshipScreen != null &&
                                        controller.CurrentChampionshipScreen.IsOpen,
                                   "the Championship Positions screen");
            var screen = controller.CurrentChampionshipScreen;
            Assert.IsFalse(screen.IsFinal);
            Assert.AreSame(series, screen.Series);
            screen.PollInput = false;
            var savedGame = controller.SavedGame;
            Assert.IsNotNull(savedGame);
            savedGame.PollInput = false;
            Assert.IsFalse(File.Exists(_path));

            // Row 1 Save Game closes the positions screen and opens FUN_00053536 in Save mode.
            screen.ConfirmButton(1);
            Assert.IsTrue(savedGame.IsOpen);
            Assert.AreEqual(SaveGameScreen.Mode.Save, savedGame.ScreenMode);
            Assert.AreSame(series, savedGame.Series);
            Assert.IsNull(controller.CurrentChampionshipScreen, "the positions screen is hidden under the save");
            Assert.IsFalse(savedGame.HasSaveFile);

            // The save screen's main loop has no Escape (only name entry and zone 7).
            savedGame.Tick(0f, false, true);
            Assert.IsTrue(savedGame.IsOpen);
            Assert.AreEqual(SaveGameScreen.Phase.Idle, savedGame.CurrentPhase);
            Assert.AreEqual(2, series.Round, "nothing saved and no round advanced");

            // Zone 7 Cancel returns to FUN_0005623e's positions screen.
            savedGame.Point(160f, 100f);
            Assert.AreEqual(SaveGameScreen.CancelZone, savedGame.HoveredZone);
            savedGame.Tick(0f, true, false);
            Assert.IsFalse(savedGame.IsOpen);
            Assert.IsFalse(bootstrap.ChampionshipReviewPending);
            yield return WaitUntil(() => controller.CurrentChampionshipScreen != null &&
                                        controller.CurrentChampionshipScreen.IsOpen,
                                   "Championship Positions after the save cancel");
            var positionsAgain = controller.CurrentChampionshipScreen;
            Assert.AreSame(series, positionsAgain.Series);
            Assert.AreEqual(2, series.Round, "Cancel leaves the series and round alone");
            Assert.IsFalse(File.Exists(_path), "Cancel wrote no file");
            positionsAgain.PollInput = false;

            // Save Game -> slot 1 -> name -> Enter: the file holds round 2, then 0x55dad advances
            // to round 3 and reverses the grid.
            positionsAgain.ConfirmButton(1);
            Assert.IsTrue(savedGame.IsOpen);
            savedGame.Point(241f, 95f);                 // zone 1
            savedGame.Tick(0f, true, false);
            Assert.AreEqual(SaveGameScreen.Phase.NameEntry, savedGame.CurrentPhase);
            Assert.AreEqual("Save1", savedGame.NameText, "the entry opens with Save + the slot number");
            for (int i = 0; i < "Save1".Length; i++) savedGame.Backspace();
            foreach (char c in "Mid Season") savedGame.Type(c);
            savedGame.Tick(0f, true, false);
            Assert.IsFalse(savedGame.IsOpen);
            Assert.IsTrue(savedGame.LastSaveOk);
            Assert.AreEqual(3, series.Round, "a successful save falls through 0x55dad like Continue");
            Assert.AreEqual(3, controller.ChampionshipRound);
            Assert.AreEqual(RaceBootMode.Championship, controller.SelectedMode);
            Assert.AreEqual(MenuController.Stage.Intro, controller.CurrentStage,
                            "0x55c8f opens the next round's track introduction");
            Assert.IsNull(controller.CurrentChampionshipScreen);
            for (int r = 0; r < 10; r++)
                Assert.AreEqual(ChampionshipSeries.GridReverseBase - beforeGrid[r], series.Entries[r].Grid,
                                "0x55dd0 reverses grid rank at record " + r);

            var file = SaveGameFile.Load(_path);
            Assert.IsTrue(file.Valid);
            Assert.AreEqual("Mid Season", file.Slots[0].Name);
            Assert.IsTrue(file.TryReadPayload(0, out var saved));
            Assert.AreEqual(2, saved.Round, "the payload was written before 0x55dad advanced the round");
            var restored = SaveGameBridge.FromPayload(saved);
            Assert.AreEqual(2, restored.Round);
            Assert.AreEqual(7, restored.PlayerVehicle);
            Assert.AreEqual(10, restored.DriverCount);
            for (int r = 0; r < 10; r++)
            {
                Assert.AreEqual(beforeGrid[r], restored.Entries[r].Grid, "saved grid rank at record " + r);
                Assert.AreEqual(series.Entries[r].Cash, restored.Entries[r].Cash);
                Assert.AreEqual(series.Entries[r].Points, restored.Entries[r].Points);
                Assert.AreEqual(series.Entries[r].Standing, restored.Entries[r].Standing);
            }
        }
    }
}
