// The REFINERY cheat and the name-entry debug key (Ctrl+F8) on the authored 11_Menus scene:
// typing the word at a menu list toggles [0x53FC8], reveals the 0x4D463 confirmation line,
// bypasses the Choose Track gate (0x5B1A4) and makes the garage's purchases free (0x4C3B2 /
// 0x4C603 / 0x4C8C2); Ctrl+F8 on the Start Menu opens the Best Drivers name entry on a test row.
using System.Collections;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Game;
using Slipstream.Sim;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Slipstream.PlayMode.Tests
{
    public class CheatPlayModeTests
    {
        static readonly Key[] WordKeys =
        {
            Key.R, Key.E, Key.F, Key.I, Key.N, Key.E, Key.R, Key.Y,
        };

        Scene _scene;
        ContentSettings _settings;
        string _recordsPath;

        static string Archive()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "res", "game", "SLIPCD.RES"));
            return File.Exists(path) ? path : null;
        }

        [SetUp]
        public void SetUp()
        {
            CheatState.Reset();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            CheatState.Reset();
            FastLapBook.PathOverride = null;
            FastLapBook.Use(null);
            try { if (!string.IsNullOrEmpty(_recordsPath) && File.Exists(_recordsPath)) File.Delete(_recordsPath); }
            catch (IOException) { }
            _recordsPath = null;
            if (_scene.IsValid() && _scene.isLoaded)
            {
                var unload = SceneManager.UnloadSceneAsync(_scene);
                if (unload != null) while (!unload.isDone) yield return null;
            }
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            if (_settings != null) Object.Destroy(_settings);
            yield return null;
        }

        IEnumerator LoadMenus()
        {
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            _settings = ScriptableObject.CreateInstance<ContentSettings>();
            _settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-cheat-play-" +
                                                              System.Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(_settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());

            var loading = SceneManager.LoadSceneAsync("11_Menus", LoadSceneMode.Additive);
            Assert.IsNotNull(loading, "11_Menus is in the build settings");
            while (!loading.isDone) yield return null;
            yield return null;
            _scene = SceneManager.GetSceneByName("11_Menus");
            Assert.IsTrue(_scene.IsValid() && _scene.isLoaded);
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

        static T FindInScene<T>(Scene scene) where T : Component
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                var found = root.GetComponentInChildren<T>(true);
                if (found != null) return found;
            }
            return null;
        }

        static IEnumerator Press(Keyboard keyboard, Key key)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
        }

        [UnityTest]
        public IEnumerator TheRefineryWordOnTheStartMenuTogglesTheMessage()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            yield return LoadMenus();

            var controller = Object.FindFirstObjectByType<MenuController>();
            Assert.IsNotNull(controller);
            yield return WaitUntil(() => !controller.Transitioning && controller.CurrentMenu != null &&
                                        controller.CurrentMenu.name == "Start Menu",
                                   "the Start Menu");
            var startMenu = controller.CurrentMenu;
            Assert.IsFalse(startMenu.CheatMessageVisible, "the 0x4D2DF line is only drawn while [0x53FC8] is set");
            Assert.AreEqual(CheatState.Message, startMenu.CheatMessageText,
                            "the authored label carries the 0x4D463 string");

            var label = startMenu.transform.Find("Screen/Cheat Message");
            Assert.IsNotNull(label, "the cheat message is scene-authored under Screen");
            var rect = (RectTransform)label;
            Assert.AreEqual(new Vector2(0f, -0xBE), rect.anchoredPosition,
                            "FUN_00029DF4's pen row is EDX = 0xBE");
            Assert.AreEqual(new Vector2(320f, 8f), rect.sizeDelta,
                            "mode 2 centred across x 0..0x13F in SMALL.FNT (7x8)");
            var text = label.GetComponent<TMP_Text>();
            Assert.AreEqual(8f, text.fontSize);
            Assert.IsFalse(text.enabled);

            var keyboard = Keyboard.current;
            bool addedKeyboard = keyboard == null;
            if (addedKeyboard) keyboard = InputSystem.AddDevice<Keyboard>();
            try
            {
                foreach (Key key in WordKeys) yield return Press(keyboard, key);
                Assert.IsTrue(CheatState.Enabled, "typing REFINERY sets [0x53FC8]");
                Assert.IsTrue(startMenu.CheatMessageVisible, "the confirmation message appears");
                Assert.AreEqual("Cheating will get you everywhere.", startMenu.CheatMessageText);
                Assert.IsTrue(text.enabled);

                foreach (Key key in WordKeys) yield return Press(keyboard, key);
                Assert.IsFalse(CheatState.Enabled, "typing REFINERY again toggles the flag off");
                Assert.IsFalse(startMenu.CheatMessageVisible);
                Assert.IsFalse(text.enabled);
            }
            finally
            {
                if (addedKeyboard) InputSystem.RemoveDevice(keyboard);
            }
        }

        [UnityTest]
        public IEnumerator TheCheatBypassesTheTrackGateAndMakesGaragePurchasesFree()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            yield return LoadMenus();

            var controller = Object.FindFirstObjectByType<MenuController>();
            Assert.IsNotNull(controller);
            yield return WaitUntil(() => !controller.Transitioning && controller.CurrentMenu != null &&
                                        controller.CurrentMenu.name == "Start Menu",
                                   "the Start Menu");
            var track = FindInScene<TrackSelectScreen>(_scene);
            var loadout = FindInScene<VehicleLoadoutScreen>(_scene);
            Assert.IsNotNull(track);
            Assert.IsNotNull(loadout);
            Assert.IsTrue(track.Ready, "the track screen set up");
            Assert.IsTrue(loadout.Ready, loadout.Problem);
            controller.enabled = false;

            // 0x5B1A4: with [0x53FC8] set the confirm skips the [0x493E6] gate; the setup pass still
            // stamped CHTRACKB over row 2, so it stays visibly locked yet can be confirmed.
            CheatState.Set(true);
            track.AllowedRow = 1;
            track.SetVisible(true);
            track.Reset();
            track.Tick(1.1f, false, false);
            Assert.AreEqual(TrackSelectScreen.Stage.Choosing, track.Phase);
            track.Point(230f, 49f);
            Assert.AreEqual(2, track.HoveredRow);
            Assert.AreSame(track.Art.Rows[1].LockedHighlight, track.RowPicture(2));
            track.Tick(0f, true, false);
            Assert.AreEqual(TrackSelectScreen.Stage.Leaving, track.Phase, "the cheat bypasses the gate");
            Assert.AreEqual(2, track.ChosenRow);
            track.SetVisible(false);

            // Garage: Cash 0 cannot buy Tech Tech 301 (2010) until the cheat is on, and then the
            // purchase succeeds without deducting any cash (0x4C603 / 0x4C8C2 / 0x4C3B2).
            CheatState.Set(false);
            loadout.Reset();
            loadout.SetProfile(new RaceLoadout(-1, 0, -1, 0, 0, 0, 0));
            loadout.SetVisible(true);
            loadout.Point(63f, 120f);
            Assert.AreEqual(2, loadout.HoveredRow, "the Turbo row");
            loadout.Tick(0f, true, false);
            Assert.AreEqual(VehicleLoadoutScreen.Stage.Turbos, loadout.Phase);

            var cell = GarageArt.Cells(GarageGrid.Turbos)[4];
            float tileX = (cell[0] + cell[2]) * 0.5f;
            float tileY = (cell[1] + cell[3]) * 0.5f;
            loadout.Point(tileX, tileY);
            Assert.AreEqual(4, loadout.HoveredTile, "Tech Tech 301");
            loadout.Tick(0.3f, false, false);
            loadout.Tick(0f, true, false);
            Assert.AreEqual(VehicleLoadoutScreen.Stage.Turbos, loadout.Phase,
                            "cash 0 refuses the purchase without the cheat");
            Assert.AreEqual(0, loadout.Cash);
            Assert.AreEqual(0, loadout.Turbo);

            CheatState.Set(true);
            loadout.Tick(0f, true, false);
            Assert.AreEqual(VehicleLoadoutScreen.Stage.Menu, loadout.Phase, "the cheat lets it through");
            Assert.AreEqual(4, loadout.Turbo);
            Assert.AreEqual(0, loadout.Cash, "the original skips the deduction at 0x4C8C2");
            loadout.SetVisible(false);
            controller.enabled = true;
        }

        [UnityTest]
        public IEnumerator TheDebugCtrlF8ShortcutOpensTheBestDriversNameEntry()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            _recordsPath = Path.Combine(Path.GetTempPath(), "slipstream-debug-name-" +
                                        System.Guid.NewGuid().ToString("N").Substring(0, 8) + ".json");
            if (File.Exists(_recordsPath)) File.Delete(_recordsPath);
            FastLapBook.PathOverride = _recordsPath;
            FastLapBook.Use(new FastLapBook());
            var book = FastLapBook.EnsureLoaded();
            var original = book.Track(1).entries[0];

            yield return LoadMenus();
            var controller = FindInScene<MenuController>(_scene);
            Assert.IsNotNull(controller);
            Assert.IsTrue(controller.enabled, "the scene's menu controller is running");
            yield return WaitUntil(() => !controller.Transitioning && controller.CurrentMenu != null &&
                                        controller.CurrentMenu.name == "Start Menu",
                                   "the Start Menu");
            var bestDrivers = FindInScene<BestDriversScreen>(_scene);
            Assert.IsNotNull(bestDrivers);
            Assert.IsFalse(bestDrivers.Naming);
            Assert.AreSame(original, book.Track(1).entries[0]);

            var keyboard = Keyboard.current;
            bool addedKeyboard = keyboard == null;
            if (addedKeyboard) keyboard = InputSystem.AddDevice<Keyboard>();
            try
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftCtrl, Key.F8));
                yield return WaitUntil(() => bestDrivers.Naming,
                                       "Ctrl+F8 to open the Best Drivers name entry");
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;

                Assert.IsTrue(bestDrivers.IsOpen);
                Assert.AreEqual(0, bestDrivers.TrackIndex, "the debug entry is on track 0 (Chicago)");
                var debugEntry = book.Track(1).entries[0];
                Assert.AreNotSame(original, debugEntry, "the first row is a fresh test record");
                Assert.AreSame(debugEntry, bestDrivers.NamingEntry);
                Assert.AreEqual("", debugEntry.name, "the test entry starts empty");
                Assert.IsTrue(debugEntry.isNew, "the caret blinks for the entry");
                Assert.AreEqual(0, bestDrivers.Cursor);

                bestDrivers.NameEntryNavigate(0, 1);
                Assert.AreEqual("A", debugEntry.name, "the gamepad name entry edits the debug record");

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
                yield return WaitUntil(() => !bestDrivers.IsOpen && !bestDrivers.Naming,
                                       "Escape to leave the debug name entry");
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                Assert.AreSame(original, book.Track(1).entries[0],
                               "the row's original record comes back after the debug entry");
            }
            finally
            {
                if (keyboard != null)
                {
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    if (addedKeyboard) InputSystem.RemoveDevice(keyboard);
                }
            }
        }
    }
}
