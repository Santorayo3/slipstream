// The scene-authored Saved Game screen (FUN_00053318 load / FUN_00053536 save / FUN_000536e2
// name entry) in 11_Menus.unity: its authored hierarchy, assets, palette/fonts, hover, the
// animation and LOAD prompt, name entry with the width/31-character rules, Escape/Cancel and
// the save file write (docs/formats/save-game.md).
using System;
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
using UnityEngine.UI;

namespace Slipstream.PlayMode.Tests
{
    public class SaveGameScreenPlayModeTests
    {
        Scene _scene;
        string _path;
        Gamepad _gamepad;
        readonly System.Collections.Generic.List<InputDevice> _disabled =
            new System.Collections.Generic.List<InputDevice>();

        static string Archive()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "res", "game", "SLIPCD.RES"));
            return File.Exists(path) ? path : null;
        }

        static void OpenContent()
        {
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-save-screen-" +
                                                              Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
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

        Transform Root(string name)
        {
            foreach (var go in _scene.GetRootGameObjects())
                if (go.name == name) return go.transform;
            return null;
        }

        [SetUp]
        public void SetUp()
        {
            _path = Path.Combine(Path.GetTempPath(), "slipstream-ui-save-" + Guid.NewGuid().ToString("N") + ".sav");
            if (File.Exists(_path)) File.Delete(_path);
            SaveGameFile.PathOverride = _path;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_gamepad != null && _gamepad.added) InputSystem.RemoveDevice(_gamepad);
            _gamepad = null;
            foreach (var device in _disabled)
                if (device != null && device.added) InputSystem.EnableDevice(device);
            _disabled.Clear();
            SaveGameFile.PathOverride = null;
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

        static ChampionshipSeries SeriesForSave()
        {
            var series = ChampionshipSeries.NewGame(7);
            series.Round = 3;
            series.DriverCount = 10;
            for (int r = 0; r < 10; r++)
            {
                var e = series.Entries[r];
                e.VehicleType = r == 0 ? 7 : r + 1;
                e.PlayerSlot = r == 0 ? 0 : 2;
                e.AiClass = r == 0 ? 3 : r % 4;
                e.Cash = 900 + r * 10;
                e.Points = r * 3;
                e.Standing = r + 1;
                e.Grid = 10 - r;
                e.EngineDamage = 11 + r;
                e.ControlDamage = 22 + r;
                e.LeftWeapon = r == 0 ? 2 : -1;
                e.RightWeapon = r == 0 ? 4 : -1;
                e.LeftAmmo = 5;
                e.RightAmmo = 7;
                e.Turbo = r == 0 ? 3 : -1;
                e.Systems = 5;
            }
            series.RosterKnown = true;
            return series;
        }

        [UnityTest]
        public IEnumerator TheAuthoredScreenRunsTheLoadAndAnimationStates()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();
            yield return LoadMenus();

            var root = Root("Saved Game");
            Assert.IsNotNull(root, "the Saved Game canvas is a root of 11_Menus");
            var screen = root.GetComponent<SaveGameScreen>();
            Assert.IsNotNull(screen);
            var menuController = UnityEngine.Object.FindFirstObjectByType<MenuController>();
            if (menuController != null) menuController.enabled = false;
            screen.PollInput = false;
            if (!screen.Ready) Assert.IsTrue(screen.SetUp(), screen.Problem);

            var canvas = root.GetComponent<Canvas>();
            Assert.IsNotNull(canvas);
            Assert.IsFalse(canvas.enabled, "the scene-authored canvas starts hidden");
            Assert.AreEqual(RenderMode.ScreenSpaceOverlay, canvas.renderMode);
            var scaler = root.GetComponent<CanvasScaler>();
            Assert.IsNotNull(scaler);
            Assert.AreEqual(CanvasScaler.ScaleMode.ScaleWithScreenSize, scaler.uiScaleMode);
            Assert.AreEqual(new Vector2(320f, 240f), scaler.referenceResolution);
            Assert.AreEqual(0f, scaler.matchWidthOrHeight);

            var screenRect = (RectTransform)root.Find("Screen");
            Assert.IsNotNull(screenRect);
            Assert.AreEqual(new Vector2(320f, 200f), screenRect.sizeDelta);
            var background = root.Find("Screen/Background").GetComponent<Image>();
            Assert.IsNotNull(background);
            Assert.IsNotNull(background.sprite);
            Assert.AreEqual("res_game.spr", background.sprite.texture.name);

            var slots = new Image[6];
            var highlights = new Image[6];
            for (int i = 0; i < 6; i++)
            {
                slots[i] = root.Find("Screen/Slot " + (i + 1)).GetComponent<Image>();
                highlights[i] = root.Find("Screen/Highlight " + (i + 1)).GetComponent<Image>();
                Assert.IsNotNull(slots[i], "Slot " + (i + 1));
                Assert.IsNotNull(highlights[i], "Highlight " + (i + 1));
                var sr = slots[i].rectTransform;
                Assert.AreEqual(new Vector2(SaveGameScreen.SlotRects[i][0], -SaveGameScreen.SlotRects[i][1]),
                                sr.anchoredPosition, "slot " + (i + 1) + " x/y");
                Assert.AreEqual(new Vector2(SaveGameScreen.SlotRects[i][2], SaveGameScreen.SlotRects[i][3]),
                                sr.sizeDelta, "slot " + (i + 1) + " size");
                var hr = highlights[i].rectTransform;
                Assert.AreEqual(new Vector2(SaveGameScreen.HighlightRects[i][0], -SaveGameScreen.HighlightRects[i][1]),
                                hr.anchoredPosition, "highlight " + (i + 1) + " x/y");
                Assert.AreEqual(new Vector2(SaveGameScreen.HighlightRects[i][2], SaveGameScreen.HighlightRects[i][3]),
                                hr.sizeDelta, "highlight " + (i + 1) + " size");
                Assert.AreEqual("res_gl" + (i + 1) + ".spr", highlights[i].sprite.texture.name);
                Assert.IsFalse(highlights[i].enabled);
            }

            var prompt1 = root.Find("Screen/Prompt Line 1").GetComponent<TMP_Text>();
            var prompt2 = root.Find("Screen/Prompt Line 2").GetComponent<TMP_Text>();
            var slotName = root.Find("Screen/Slot Name").GetComponent<TMP_Text>();
            var cancel = root.Find("Screen/Cancel").GetComponent<TMP_Text>();
            var entryPrompt1 = root.Find("Screen/Entry Prompt Line 1").GetComponent<TMP_Text>();
            var entryName = root.Find("Screen/Entry Name").GetComponent<TMP_Text>();
            var caret = root.Find("Screen/Caret").GetComponent<Image>();
            Assert.IsNotNull(prompt1);
            Assert.AreEqual(prompt1.font, prompt2.font);
            Assert.AreEqual(prompt1.font, slotName.font);
            Assert.AreEqual(prompt1.font, cancel.font);
            Assert.AreEqual(prompt1.font, entryPrompt1.font);
            Assert.IsNotNull(entryName.font);
            Assert.AreNotEqual(prompt1.color, entryName.color, "ink 0xF0 prompts vs 0xFF entry text");
            Assert.IsFalse(caret.enabled);

            // --- the no-file load screen (NOGA) ---
            Assert.IsTrue(screen.ShowLoad());
            Assert.IsTrue(screen.IsOpen);
            Assert.IsTrue(canvas.enabled);
            Assert.IsFalse(screen.HasSaveFile);
            Assert.AreEqual(SaveGameScreen.Mode.Load, screen.ScreenMode);
            Assert.AreEqual(SaveGameScreen.Phase.Idle, screen.CurrentPhase);
            Assert.AreEqual("You Haven't Saved", prompt1.text);
            Assert.IsTrue(prompt1.gameObject.activeSelf);
            Assert.AreEqual("Any Games Yet", prompt2.text);
            Assert.IsTrue(prompt2.gameObject.activeSelf);
            Assert.AreEqual(-58f, prompt1.rectTransform.anchoredPosition.y,
                            "two lines centre in 54..79 at 58, 67 (0x29ea8)");
            Assert.AreEqual(-67f, prompt2.rectTransform.anchoredPosition.y);
            Assert.AreEqual("Cancel", cancel.text);
            Assert.AreEqual(-95f, cancel.rectTransform.anchoredPosition.y, "CANC at y = 0x5F");
            Assert.IsFalse(slotName.gameObject.activeSelf);
            Assert.IsFalse(entryPrompt1.gameObject.activeSelf);
            Assert.IsFalse(entryName.gameObject.activeSelf);
            for (int i = 0; i < 6; i++)
            {
                Assert.IsTrue(slots[i].enabled);
                Assert.AreEqual(8, screen.SlotFrame(i));
                Assert.IsFalse(highlights[i].enabled);
            }

            int cancelled = 0;
            screen.Cancelled += () => cancelled++;

            screen.Point(241f, 95f);                    // zone 1
            Assert.AreEqual(1, screen.HoveredZone);
            Assert.AreEqual("You Haven't Saved", prompt1.text, "the no-file screen keeps NOGA over a slot");
            Assert.IsFalse(highlights[0].enabled, "0x53398 takes NOGA before 0x539d6's highlight");

            screen.Point(228f, 140f);                   // tower zone 129
            Assert.AreEqual(129, screen.HoveredZone);
            screen.Tick(0f, true, false);               // 0x53467 toggles target[0] ^= 8
            Assert.IsTrue(screen.IsOpen);
            Assert.AreEqual(0, cancelled);
            Assert.AreEqual(0, screen.SlotTarget(0));
            Assert.AreEqual(8, screen.SlotTarget(1));

            for (int frame = 0; frame < 8; frame++) screen.Tick(0.07f, false, false);
            Assert.AreEqual(0, screen.SlotFrame(0), "eight 60 ms steps bring the slot number to frame 0");
            Assert.IsFalse(slots[0].enabled, "frame 0 draws no slot number");
            Assert.IsTrue(slots[1].enabled, "the other slots stay at frame 8");
            Assert.AreEqual(8, screen.SlotFrame(1));

            screen.Point(241f, 95f);                    // any confirm outside 129..134 cancels
            screen.Tick(0f, true, false);
            Assert.AreEqual(1, cancelled);
            Assert.IsFalse(screen.IsOpen);
            Assert.IsFalse(canvas.enabled);

            // --- the valid-file load screen (CHSE), hover and Load animation ---
            var series = SeriesForSave();
            Assert.IsTrue(SaveGameFile.TrySaveSlot(1, "Round Three", SaveGameBridge.ToPayload(series),
                                                   out string problem, _path), problem);
            Assert.IsTrue(screen.ShowLoad());
            Assert.IsTrue(screen.HasSaveFile);
            Assert.AreEqual("Select A Saved Game", prompt1.text);
            Assert.IsTrue(prompt1.gameObject.activeSelf);
            Assert.IsFalse(prompt2.gameObject.activeSelf);
            Assert.AreEqual(-62f, prompt1.rectTransform.anchoredPosition.y, "one line centres at 62");

            screen.Point(75f, 100f);                    // zone 2 (slot index 1)
            Assert.AreEqual(2, screen.HoveredZone);
            Assert.IsTrue(highlights[1].enabled);
            Assert.IsFalse(highlights[0].enabled);
            Assert.IsTrue(slotName.gameObject.activeSelf);
            Assert.AreEqual("Round Three", slotName.text);
            Assert.AreEqual(-64f, slotName.rectTransform.anchoredPosition.y, "slot name at y = 0x40");
            Assert.IsFalse(prompt1.gameObject.activeSelf);

            screen.Point(160f, 100f);                   // zone 7 = Cancel panel
            Assert.AreEqual(7, screen.HoveredZone);
            Assert.IsFalse(highlights[1].enabled);
            Assert.IsFalse(slotName.gameObject.activeSelf);
            Assert.IsTrue(prompt1.gameObject.activeSelf);

            screen.Point(75f, 100f);
            SaveGamePayload loadedPayload = null;
            int loadedCount = 0;
            screen.Loaded += p => { loadedPayload = p; loadedCount++; };
            screen.Tick(0f, true, false);
            Assert.AreEqual(SaveGameScreen.Phase.Loading, screen.CurrentPhase);
            Assert.AreEqual("Loading...", prompt1.text);
            Assert.IsTrue(prompt1.gameObject.activeSelf);
            Assert.IsFalse(slotName.gameObject.activeSelf);
            Assert.IsFalse(highlights[1].enabled);
            Assert.AreEqual(0, screen.SlotTarget(1), "the selected slot number animates out during LOAD");
            Assert.AreEqual(0, loadedCount);

            for (int frame = 0; frame < 9 && screen.IsOpen; frame++) screen.Tick(0.07f, false, false);
            Assert.AreEqual(1, loadedCount);
            Assert.IsNotNull(loadedPayload);
            Assert.AreEqual(3, loadedPayload.Round);
            Assert.AreEqual(10, loadedPayload.Count);
            Assert.AreEqual(7, loadedPayload.Records[0].VehicleType);
            Assert.AreEqual(0, loadedPayload.Records[0].PlayerSlot);
            Assert.AreEqual(900, loadedPayload.Records[0].Cash);
            Assert.AreEqual(2, loadedPayload.Records[0].LeftWeapon);
            Assert.IsFalse(screen.IsOpen);
            Assert.IsFalse(canvas.enabled);

            // unused slot: the hover shows "[Unused Slot]" and a confirm stays on the screen
            Assert.IsTrue(screen.ShowLoad());
            screen.Point(241f, 95f);                    // zone 1, offset 0
            Assert.AreEqual("[Unused Slot]", slotName.text);
            screen.Point(75f, 100f);
            Assert.AreEqual("Round Three", slotName.text, "zone 2 is slot index 1");
            screen.Point(241f, 95f);
            Assert.AreEqual("[Unused Slot]", slotName.text);
            int before = loadedCount;
            screen.Tick(0f, true, false);
            Assert.IsTrue(screen.IsOpen);
            Assert.AreEqual(SaveGameScreen.Phase.Idle, screen.CurrentPhase);
            Assert.AreEqual(before, loadedCount);

            screen.Tick(0f, false, true);               // Escape cancels the load screen (0x5340d)
            Assert.AreEqual(2, cancelled);
            Assert.IsFalse(screen.IsOpen);
        }

        [UnityTest]
        public IEnumerator TheAuthoredScreenEntersTheNameAndSavesTheSeries()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();
            yield return LoadMenus();

            var root = Root("Saved Game");
            var screen = root.GetComponent<SaveGameScreen>();
            var menuController = UnityEngine.Object.FindFirstObjectByType<MenuController>();
            if (menuController != null) menuController.enabled = false;
            screen.PollInput = false;
            if (!screen.Ready) Assert.IsTrue(screen.SetUp(), screen.Problem);

            var prompt1 = root.Find("Screen/Prompt Line 1").GetComponent<TMP_Text>();
            var prompt2 = root.Find("Screen/Prompt Line 2").GetComponent<TMP_Text>();
            var slotName = root.Find("Screen/Slot Name").GetComponent<TMP_Text>();
            var cancel = root.Find("Screen/Cancel").GetComponent<TMP_Text>();
            var entryPrompt1 = root.Find("Screen/Entry Prompt Line 1").GetComponent<TMP_Text>();
            var entryName = root.Find("Screen/Entry Name").GetComponent<TMP_Text>();
            var caret = root.Find("Screen/Caret").GetComponent<Image>();
            var highlights = new Image[6];
            var slots = new Image[6];
            for (int i = 0; i < 6; i++)
            {
                highlights[i] = root.Find("Screen/Highlight " + (i + 1)).GetComponent<Image>();
                slots[i] = root.Find("Screen/Slot " + (i + 1)).GetComponent<Image>();
            }

            var series = SeriesForSave();
            int savedCount = 0;
            int cancelled = 0;
            screen.Saved += () => savedCount++;
            screen.Cancelled += () => cancelled++;

            Assert.IsTrue(screen.ShowSave(series));
            Assert.AreEqual(SaveGameScreen.Mode.Save, screen.ScreenMode);
            Assert.IsFalse(screen.HasSaveFile);
            Assert.AreEqual("Select Slot To Save To", prompt1.text);
            Assert.IsFalse(prompt2.gameObject.activeSelf);
            Assert.AreEqual(-62f, prompt1.rectTransform.anchoredPosition.y);

            screen.Point(260f, 90f);                    // zone 3 (slot index 2)
            Assert.AreEqual(3, screen.HoveredZone);
            Assert.IsTrue(highlights[2].enabled);
            Assert.IsTrue(slotName.gameObject.activeSelf);
            Assert.AreEqual("[Unused Slot]", slotName.text, "the save screen's dummy names");
            Assert.IsFalse(prompt1.gameObject.activeSelf);

            screen.Tick(0f, true, false);               // 0x536a3 -> 0x536e2 name entry
            Assert.AreEqual(SaveGameScreen.Phase.NameEntry, screen.CurrentPhase);
            Assert.AreEqual(0, screen.SlotTarget(2), "name entry toggles the selected slot number");
            Assert.IsTrue(entryPrompt1.gameObject.activeSelf);
            Assert.AreEqual("Enter Name For Game", entryPrompt1.text);
            Assert.AreEqual(-57f, entryPrompt1.rectTransform.anchoredPosition.y, "ENTR at 0x39");
            Assert.IsFalse(prompt1.gameObject.activeSelf);
            Assert.IsTrue(entryName.gameObject.activeSelf);
            Assert.AreEqual("Save3", entryName.text,
                            "the entry opens with Save + the slot number (slot 3 here)");
            Assert.AreEqual(5, screen.Cursor, "the caret sits after the default name");
            Assert.AreEqual(106f, entryName.rectTransform.anchoredPosition.x,
                            "typed text starts at 0x6A inside the 99..216 box");
            Assert.AreEqual(-68f, entryName.rectTransform.anchoredPosition.y, "typed text at 0x44");
            Assert.AreEqual(111f, entryName.rectTransform.sizeDelta.x);
            Assert.IsTrue(caret.enabled);
            Assert.IsTrue(screen.CaretOn);
            Assert.AreEqual(106f + screen.MeasureName("Save3"), caret.rectTransform.anchoredPosition.x);
            Assert.AreEqual(-68f, caret.rectTransform.anchoredPosition.y);
            Assert.AreEqual(new Vector2(1f, 9f), caret.rectTransform.sizeDelta);
            Assert.IsTrue(highlights[2].enabled, "name entry still draws the highlight (0x539d6 with SI=0)");

            // Clear the default name so the typing rules below start from an empty field.
            for (int i = 0; i < "Save3".Length; i++) screen.Backspace();
            Assert.AreEqual("", entryName.text);
            Assert.AreEqual(0, screen.Cursor);
            Assert.AreEqual(106f, caret.rectTransform.anchoredPosition.x);

            foreach (char c in "Rocket") screen.Type(c);
            Assert.AreEqual("Rocket", screen.NameText);
            Assert.AreEqual("Rocket", entryName.text);
            Assert.AreEqual(6, screen.Cursor);
            Assert.AreEqual(106f + screen.MeasureName("Rocket"), caret.rectTransform.anchoredPosition.x);

            screen.MoveCursor(-2);
            Assert.AreEqual(4, screen.Cursor);
            Assert.AreEqual(106f + screen.MeasureName("Rock"), caret.rectTransform.anchoredPosition.x);
            screen.Type('X');
            Assert.AreEqual("RockXet", screen.NameText);
            Assert.AreEqual(5, screen.Cursor);
            screen.Backspace();
            Assert.AreEqual("Rocket", screen.NameText);
            Assert.AreEqual(4, screen.Cursor);
            screen.MoveCursor(99);
            Assert.AreEqual(6, screen.Cursor);

            // Escape leaves name entry, restores the target, and does not close the save screen.
            screen.Tick(0f, false, true);
            Assert.AreEqual(SaveGameScreen.Phase.Idle, screen.CurrentPhase);
            Assert.IsTrue(screen.IsOpen);
            Assert.AreEqual(8, screen.SlotTarget(2));
            Assert.AreEqual(0, savedCount);
            Assert.AreEqual(0, cancelled);
            Assert.IsFalse(entryPrompt1.gameObject.activeSelf);
            Assert.IsFalse(entryName.gameObject.activeSelf);
            Assert.IsFalse(caret.enabled);
            Assert.IsFalse(prompt1.gameObject.activeSelf, "the pointer is still over slot 3");
            Assert.IsTrue(slotName.gameObject.activeSelf);
            Assert.AreEqual("[Unused Slot]", slotName.text);
            Assert.IsTrue(highlights[2].enabled, "the slot is still hovered");
            Assert.IsFalse(File.Exists(_path), "Escape cancels name entry and writes no file");

            // The 1000 ms caret blink runs on the animation's frame delta.
            screen.Tick(0f, true, false);
            Assert.AreEqual(SaveGameScreen.Phase.NameEntry, screen.CurrentPhase);
            Assert.IsTrue(screen.CaretOn);
            screen.Tick(1.1f, false, false);
            Assert.IsFalse(screen.CaretOn, "the caret toggles off every 1000 ms");
            Assert.IsFalse(caret.enabled);
            screen.Tick(0.95f, false, false);
            Assert.IsTrue(screen.CaretOn);
            Assert.IsTrue(caret.enabled);

            // The 0x537ae width gate and 0x283f4's 31-character cap.
            screen.Tick(0f, false, true);               // restart with the default name
            Assert.AreEqual(SaveGameScreen.Phase.Idle, screen.CurrentPhase);
            screen.Tick(0f, true, false);
            Assert.AreEqual("Save3", screen.NameText, "a new entry opens with the default again");
            for (int i = 0; i < "Save3".Length; i++) screen.Backspace();
            int advance = screen.MeasureName("A");
            Assert.Greater(advance, 0, "small.fnt has 'A'");
            int expected = Math.Min(SaveGameScreen.EntryMaxChars,
                                    SaveGameScreen.EntryMaxWidth / advance + 1);
            for (int i = 0; i < 40; i++) screen.Type('A');
            Assert.AreEqual(expected, screen.NameText.Length,
                            "typing stops when the current width exceeds 100 px (or at 31 chars)");
            if (screen.MeasureName(screen.NameText) > SaveGameScreen.EntryMaxWidth)
            {
                int length = screen.NameText.Length;
                screen.Backspace();
                Assert.AreEqual(length, screen.NameText.Length,
                                "the width check also skips backspace once the name exceeds 100 px");
            }

            // A clean save: the name and payload go into the slot file and the screen closes.
            screen.Tick(0f, false, true);
            screen.Tick(0f, true, false);
            for (int i = 0; i < "Save3".Length; i++) screen.Backspace();
            foreach (char c in "Alpha") screen.Type(c);
            screen.Tick(0f, true, false);
            Assert.AreEqual(1, savedCount);
            Assert.IsTrue(screen.LastSaveOk);
            Assert.IsFalse(screen.IsOpen);
            Assert.IsFalse(caret.enabled);

            var file = SaveGameFile.Load(_path);
            Assert.IsTrue(file.Valid);
            Assert.AreEqual("Alpha", file.Slots[2].Name);
            Assert.IsTrue(file.TryReadPayload(2, out var saved));
            Assert.AreEqual(3, saved.Round);
            Assert.AreEqual(10, saved.Count);
            Assert.AreEqual(7, saved.Records[0].VehicleType);
            Assert.AreEqual(900, saved.Records[0].Cash);
            Assert.AreEqual(990, saved.Records[9].Cash);
            Assert.AreEqual(31, saved.Records[9].ControlDamage);

            // Save's main loop does not test Escape (only zone 7 cancels).
            Assert.IsTrue(screen.ShowSave(series));
            Assert.IsTrue(screen.HasSaveFile);
            screen.Point(260f, 90f);
            Assert.AreEqual("Alpha", slotName.text, "the file's real slot name is reloaded");
            screen.Tick(0f, false, true);
            Assert.IsTrue(screen.IsOpen);
            Assert.AreEqual(SaveGameScreen.Phase.Idle, screen.CurrentPhase);
            Assert.AreEqual(0, cancelled);
            screen.Point(160f, 100f);                   // zone 7
            Assert.AreEqual(7, screen.HoveredZone);
            screen.Tick(0f, true, false);
            Assert.AreEqual(1, cancelled);
            Assert.IsFalse(screen.IsOpen);
        }

        static IEnumerator WaitUntil(System.Func<bool> condition, string what, float seconds = 4f)
        {
            float deadline = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (condition()) yield break;
                yield return null;
            }
            Assert.Fail("timed out waiting for " + what);
        }

        [UnityTest]
        public IEnumerator TheGamepadHighlightsSelectsSlotsAndSavesTheDefaultName()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();
            yield return LoadMenus();

            var root = Root("Saved Game");
            Assert.IsNotNull(root, "the Saved Game canvas is a root of 11_Menus");
            var screen = root.GetComponent<SaveGameScreen>();
            Assert.IsNotNull(screen);
            var controller = UnityEngine.Object.FindFirstObjectByType<MenuController>();
            if (controller != null) controller.enabled = false;
            Assert.IsTrue(screen.Ready || screen.SetUp(), screen.Problem);
            Assert.IsTrue(screen.PollInput, "the authored screen polls its own input");

            foreach (var device in InputSystem.devices)
                if ((device is Mouse || device is Gamepad) && device.enabled)
                {
                    InputSystem.DisableDevice(device);
                    _disabled.Add(device);
                }
            _gamepad = InputSystem.AddDevice<Gamepad>();
            yield return null;
            var screenRect = (RectTransform)root.Find("Screen");
            var prompt1 = root.Find("Screen/Prompt Line 1");
            var cancel = root.Find("Screen/Cancel");

            // The no-file load screen has only Cancel, which the connected gamepad pre-selects.
            Assert.IsTrue(screen.ShowLoad());
            yield return WaitUntil(() => screen.HoveredZone == SaveGameScreen.CancelZone,
                                   "the empty load screen to pre-select Cancel");
            Assert.IsTrue(screen.Highlight.Visible);
            var emptyCancel = screen.Highlight.Image.rectTransform;
            Assert.AreEqual(-SaveGameScreen.CancelTop, emptyCancel.anchoredPosition.y);
            Assert.Greater(emptyCancel.sizeDelta.x, 0f);
            bool cancelled = false;
            screen.Cancelled += () => cancelled = true;
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.East));
            yield return WaitUntil(() => cancelled, "East (the Escape key) to cancel the empty load screen");
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            yield return null;
            Assert.IsFalse(screen.IsOpen);
            cancelled = false;

            // The Save screen pre-selects slot 1; the box sits over the slot picture, under the text.
            Assert.IsTrue(screen.ShowSave(SeriesForSave()));
            yield return WaitUntil(() => screen.HoveredZone == 1, "the gamepad to pre-select slot 1");

            var box = screen.Highlight;
            Assert.IsNotNull(box);
            Assert.IsTrue(box.Visible);
            Assert.AreSame(screenRect, box.Image.transform.parent, "the box is on the 320x200 screen");
            Assert.Less(box.Image.transform.GetSiblingIndex(), prompt1.GetSiblingIndex(),
                        "the box draws above the slot pictures and below the text");
            Assert.AreEqual(GamepadUi.HighlightColour, (Color32)box.Image.color);
            Assert.AreEqual(new Vector2(SaveGameScreen.SlotRects[0][0], -SaveGameScreen.SlotRects[0][1]),
                            box.Image.rectTransform.anchoredPosition);
            Assert.AreEqual(new Vector2(SaveGameScreen.SlotRects[0][2], SaveGameScreen.SlotRects[0][3]),
                            box.Image.rectTransform.sizeDelta);

            // Down/Up walk the slots; Up from slot 1 wraps round to Cancel, whose box is centred
            // behind the Cancel line.
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.DpadDown));
            yield return WaitUntil(() => screen.HoveredZone == 2, "down to slot 2");
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            yield return null;
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.DpadUp));
            yield return WaitUntil(() => screen.HoveredZone == 1, "up back to slot 1");
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            yield return null;
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.DpadUp));
            yield return WaitUntil(() => screen.HoveredZone == SaveGameScreen.CancelZone,
                                   "the gamepad highlight on Cancel");
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            yield return null;
            Assert.IsTrue(screen.Highlight.Visible);
            var cancelBox = screen.Highlight.Image.rectTransform;
            Assert.AreEqual(-SaveGameScreen.CancelTop, cancelBox.anchoredPosition.y);
            Assert.Greater(cancelBox.sizeDelta.x, 0f);
            Assert.Less(cancelBox.sizeDelta.x, SaveGameScreen.PictureWidth, "the box is the text's own width");
            Assert.Greater(cancelBox.anchoredPosition.x, 0f, "centred across the screen");
            Assert.Less(screen.Highlight.Image.transform.GetSiblingIndex(), cancel.GetSiblingIndex(),
                        "the Cancel label draws over its box");

            // Escape (key 1) is only tested by the load loop, not the save loop, so East leaves
            // Save alone; the Cancel zone is closed with a select button instead.
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.East));
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            yield return null;
            Assert.IsFalse(cancelled, "Escape is not tested by the save loop, so East leaves Save alone");
            Assert.IsTrue(screen.IsOpen);

            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.South));
            yield return WaitUntil(() => cancelled, "a select button on Cancel closes the Save screen");
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            yield return null;
            Assert.IsFalse(screen.IsOpen);

            // The Save screen: its pre-selected slot 1 + a select button opens the name entry,
            // which comes up with the default name: "Save" + the slot number...
            Assert.IsTrue(screen.ShowSave(SeriesForSave()));
            yield return WaitUntil(() => screen.HoveredZone == 1, "the gamepad to pre-select slot 1 again");
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.South));
            yield return WaitUntil(() => screen.CurrentPhase == SaveGameScreen.Phase.NameEntry,
                                   "the slot's face button to open the name entry");
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            yield return null;
            Assert.IsFalse(screen.Highlight.Visible, "name entry has no gamepad box");
            Assert.AreEqual("Save1", screen.NameText, "the entry is pre-filled with Save + the slot number");
            Assert.AreEqual(5, screen.Cursor, "the caret sits after the default name");

            // ...the number is the slot's own: slot 3 opens "Save3"...
            screen.Close();
            Assert.IsTrue(screen.ShowSave(SeriesForSave()));
            yield return WaitUntil(() => screen.HoveredZone == 1, "the gamepad to pre-select slot 1");
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.DpadDown));
            yield return WaitUntil(() => screen.HoveredZone == 2, "down to slot 2");
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            yield return null;
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.DpadDown));
            yield return WaitUntil(() => screen.HoveredZone == 3, "down to slot 3");
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            yield return null;
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.South));
            yield return WaitUntil(() => screen.CurrentPhase == SaveGameScreen.Phase.NameEntry,
                                   "slot 3's face button to open the name entry");
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            yield return null;
            Assert.AreEqual("Save3", screen.NameText, "the entry is pre-filled with Save3");

            // East cancels the name entry (the Escape key) and leaves the screen open on slot 3.
            bool saved = false;
            screen.Saved += () => saved = true;
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.East));
            yield return WaitUntil(() => screen.CurrentPhase == SaveGameScreen.Phase.Idle,
                                   "East to cancel the name entry");
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            yield return null;
            Assert.IsFalse(saved, "East cancels the name entry instead of saving");
            Assert.IsTrue(screen.IsOpen);
            Assert.AreEqual(3, screen.HoveredZone, "the slot stays hovered");

            // South reopens the entry and South in it confirms the default name: no typing needed.
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.South));
            yield return WaitUntil(() => screen.CurrentPhase == SaveGameScreen.Phase.NameEntry,
                                   "the slot's face button to reopen the name entry");
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            yield return null;
            Assert.AreEqual("Save3", screen.NameText);
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.South));
            yield return WaitUntil(() => saved, "South in the name entry to confirm the save");
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            yield return null;
            Assert.IsFalse(screen.IsOpen, "the screen closes on the save");
            Assert.IsTrue(screen.LastSaveOk);
            var file = SaveGameFile.Load();
            Assert.IsTrue(file.Valid);
            Assert.AreEqual("Save3", file.Slots[2].Name, "the default name is what was saved");
            Assert.IsTrue(file.TryReadPayload(2, out _), "slot 3 holds the series payload");
        }
    }
}
