// The Configuration scene in a real play loop: the authored 12_Configuration scene loads
// additively, draws its UGUI layers from the user's archive, and drives the General panel's five
// settings and the language/string tables (docs/formats/configuration.md).
using System.Collections;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Game;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace Slipstream.PlayMode.Tests
{
    public class ConfigurationPlayModeTests
    {
        string _savePath;
        Mouse _addedMouse;
        Gamepad _addedGamepad;
        readonly System.Collections.Generic.List<InputDevice> _disabled = new System.Collections.Generic.List<InputDevice>();

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_addedGamepad != null && _addedGamepad.added)
                InputSystem.RemoveDevice(_addedGamepad);
            _addedGamepad = null;
            if (_addedMouse != null && _addedMouse.added)
                InputSystem.RemoveDevice(_addedMouse);
            _addedMouse = null;
            foreach (var device in _disabled)
                if (device != null && device.added) InputSystem.EnableDevice(device);
            _disabled.Clear();
            yield return null;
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

        static byte[] ColourBytes(Color colour) =>
            new[] { (byte)Mathf.RoundToInt(colour.r * 255f), (byte)Mathf.RoundToInt(colour.g * 255f),
                    (byte)Mathf.RoundToInt(colour.b * 255f), (byte)Mathf.RoundToInt(colour.a * 255f) };

        static string VisibleLines(string markup)
        {
            var text = new System.Text.StringBuilder();
            for (int i = 0; i < markup.Length; i++)
            {
                if (markup[i] == '<' && string.CompareOrdinal(markup, i, "<space=", 0, 7) == 0)
                {
                    int close = markup.IndexOf('>', i);
                    if (close > i) { i = close; text.Append(' '); continue; }
                }
                text.Append(markup[i]);
            }
            return text.ToString();
        }

        static string Archive()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "res", "game", "SLIPCD.RES"));
            return File.Exists(path) ? path : null;
        }

        static void OpenContent()
        {
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-config-play-" +
                                                              System.Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
        }

        [UnityTest]
        public IEnumerator TheAuthoredSceneOpensThePanelsAndSavesTheGeneralSettings()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            OpenContent();
            if (Mouse.current == null)
            {
                _addedMouse = InputSystem.AddDevice<Mouse>();
                yield return null;
            }

            Assert.IsFalse(ConfigurationScene.IsLoaded);
            ConfigurationScreen screen = null;
            var load = ConfigurationScene.Load(false, loaded => screen = loaded);
            while (load.MoveNext()) yield return load.Current;
            yield return null;

            Assert.IsTrue(ConfigurationScene.IsLoaded);
            Assert.IsNotNull(screen, "the scene has a ConfigurationScreen");
            Assert.IsTrue(screen.Ready, screen.Problem);
            Assert.IsFalse(screen.FromRace);
            screen.PollInput = false;

            string savePath = Path.Combine(Path.GetTempPath(), "slipstream-config-play-" +
                                                           System.Guid.NewGuid().ToString("N").Substring(0, 8) + ".json");
            _savePath = savePath;
            {
                var settings = ConfigurationSettings.Defaults();
                settings.controls1 = ControlBinding.Player1KeyboardDefault();
                screen.UseSettings(settings, savePath);

                // --- the root panel, with the CONFIG.ST0 labels
                Assert.AreEqual(ConfigurationScreen.Panel.Root, screen.CurrentPanel);
                Assert.IsTrue(screen.RootPanelShowing);
                Assert.IsFalse(screen.GeneralPanelShowing);
                Assert.IsFalse(screen.DifficultyBlockShowing);
                Assert.AreEqual("Configuration", screen.RootLabelText(0));
                Assert.AreEqual("General", screen.RootLabelText(1));
                Assert.AreEqual("Controls", screen.RootLabelText(2));
                Assert.AreEqual("Detail", screen.RootLabelText(3));
                Assert.AreEqual("Continue", screen.RootLabelText(4));
                Assert.AreEqual("Difficulty", screen.RootLabelText(5));
                Assert.AreEqual("Sound", screen.RootLabelText(6));

                // --- General (root hit row 2)
                screen.Point(60f, 50f);
                Assert.AreEqual(2, screen.HoveredRow, "the pointer is over General");
                screen.ConfirmHovered();
                Assert.AreEqual(ConfigurationScreen.Panel.General, screen.CurrentPanel);
                Assert.IsFalse(screen.RootPanelShowing);
                Assert.IsTrue(screen.GeneralPanelShowing);

                // GENERAL.ST0's rows and the image's defaults: Off, On, English, On, km/h
                Assert.AreEqual("Rear Monitor:", screen.GeneralLabelText(0));
                Assert.AreEqual("Weapons Monitor:", screen.GeneralLabelText(1));
                Assert.AreEqual("Language:", screen.GeneralLabelText(2));
                Assert.AreEqual("Track map:", screen.GeneralLabelText(3));
                Assert.AreEqual("Speed Display:", screen.GeneralLabelText(4));
                Assert.AreEqual("Ok", screen.GeneralLabelText(5));
                Assert.AreEqual("General", screen.GeneralLabelText(6));
                Assert.AreEqual("Off", screen.GeneralValueText(0));
                Assert.AreEqual("On", screen.GeneralValueText(1));
                Assert.AreEqual("English", screen.GeneralValueText(2));
                Assert.AreEqual("On", screen.GeneralValueText(3));
                Assert.AreEqual("km/h", screen.GeneralValueText(4));

                // --- Rear Monitor toggles Off -> On and saves
                screen.Point(100f, 50f);
                Assert.AreEqual(1, screen.HoveredRow);
                screen.ConfirmHovered();
                Assert.IsTrue(settings.rearMonitor);
                Assert.AreEqual("On", screen.GeneralValueText(0));
                Assert.IsTrue(File.Exists(savePath), "each change is saved to the portable file");
                StringAssert.Contains("\"rearMonitor\": true", File.ReadAllText(savePath));

                // --- Language cycles English -> Francais -> Deutsch -> English and reloads the tables
                screen.Point(100f, 90f);
                Assert.AreEqual(3, screen.HoveredRow);
                screen.ConfirmHovered();
                Assert.AreEqual(1, settings.language);
                Assert.AreEqual("Francais", screen.GeneralValueText(2));
                Assert.AreEqual("Moniteur arrière:", screen.GeneralLabelText(0));
                Assert.AreEqual("Général", screen.GeneralLabelText(6));
                Assert.AreEqual("Générale", screen.RootLabelText(1), "CONFIG.ST1 is loaded too");

                screen.ConfirmHovered();
                Assert.AreEqual(2, settings.language);
                Assert.AreEqual("Deutsch", screen.GeneralValueText(2));
                Assert.AreEqual("Waffenmonitor:", screen.GeneralLabelText(1));

                screen.ConfirmHovered();
                Assert.AreEqual(0, settings.language);
                Assert.AreEqual("English", screen.GeneralValueText(2));

                // --- Speed Display toggles km/h -> mph
                screen.Point(100f, 130f);
                Assert.AreEqual(5, screen.HoveredRow);
                screen.ConfirmHovered();
                Assert.AreEqual(0, settings.speedDisplay);
                Assert.AreEqual("mph", screen.GeneralValueText(4));
                StringAssert.Contains("\"speedDisplay\": 0", File.ReadAllText(savePath));

                // --- Ok returns to the root
                screen.Point(150f, 178f);
                Assert.AreEqual(6, screen.HoveredRow);
                screen.ConfirmHovered();
                Assert.AreEqual(ConfigurationScreen.Panel.Root, screen.CurrentPanel);
                Assert.IsTrue(screen.RootPanelShowing);
                Assert.IsFalse(screen.GeneralPanelShowing);

                // --- Detail (root hit row 4) carries the Resolution, Reflections and Aspect Ratio rows
                screen.Point(60f, 70f);
                Assert.AreEqual(4, screen.HoveredRow, "the pointer is over Detail");
                screen.ConfirmHovered();
                Assert.AreEqual(ConfigurationScreen.Panel.Detail, screen.CurrentPanel);
                Assert.IsTrue(screen.DetailPanelShowing);
                Assert.IsFalse(screen.RootPanelShowing);
                Assert.IsFalse(screen.GeneralPanelShowing);
                Assert.AreEqual("Resolution:", screen.DetailLabelText(0));
                Assert.AreEqual("Reflections:", screen.DetailLabelText(1));
                Assert.AreEqual("Aspect Ratio:", screen.DetailLabelText(2));
                Assert.AreEqual("Ok", screen.DetailLabelText(3));
                Assert.AreEqual("Detail", screen.DetailLabelText(4));
                Assert.AreEqual("High", screen.DetailValueText(0));
                Assert.AreEqual("On", screen.DetailValueText(1));
                Assert.AreEqual("Wide", screen.DetailValueText(2));

                // --- clicking the Resolution row cycles High -> Medium -> Low -> High and saves
                screen.Point(100f, 50f);
                Assert.AreEqual(1, screen.HoveredRow);
                screen.ConfirmHovered();
                Assert.AreEqual(1, settings.resolution);
                Assert.AreEqual("Medium", screen.DetailValueText(0));
                StringAssert.Contains("\"resolution\": 1", File.ReadAllText(savePath));

                screen.ConfirmHovered();
                Assert.AreEqual(2, settings.resolution);
                Assert.AreEqual("Low", screen.DetailValueText(0));
                StringAssert.Contains("\"resolution\": 2", File.ReadAllText(savePath));

                screen.ConfirmHovered();
                Assert.AreEqual(0, settings.resolution);
                Assert.AreEqual("High", screen.DetailValueText(0));
                StringAssert.Contains("\"resolution\": 0", File.ReadAllText(savePath));

                // --- clicking the Reflections row toggles On -> Off -> On and saves
                screen.Point(100f, 70f);
                Assert.AreEqual(2, screen.HoveredRow);
                screen.ConfirmHovered();
                Assert.IsFalse(settings.reflections);
                Assert.AreEqual("Off", screen.DetailValueText(1));
                StringAssert.Contains("\"reflections\": false", File.ReadAllText(savePath));
                screen.ConfirmHovered();
                Assert.IsTrue(settings.reflections);
                Assert.AreEqual("On", screen.DetailValueText(1));
                StringAssert.Contains("\"reflections\": true", File.ReadAllText(savePath));

                // --- clicking the Aspect Ratio row toggles Wide -> 4:3 -> Wide and saves
                screen.Point(100f, 90f);
                Assert.AreEqual(3, screen.HoveredRow);
                screen.ConfirmHovered();
                Assert.AreEqual(1, settings.aspectRatio);
                Assert.AreEqual("4:3", screen.DetailValueText(2));
                StringAssert.Contains("\"aspectRatio\": 1", File.ReadAllText(savePath));
                screen.ConfirmHovered();
                Assert.AreEqual(0, settings.aspectRatio);
                Assert.AreEqual("Wide", screen.DetailValueText(2));
                StringAssert.Contains("\"aspectRatio\": 0", File.ReadAllText(savePath));

                // --- the three rows and their values follow the language
                settings.language = 1;
                screen.UseSettings(settings, savePath);
                Assert.AreEqual("Résolution:", screen.DetailLabelText(0));
                Assert.AreEqual("Réflexions:", screen.DetailLabelText(1));
                Assert.AreEqual("Format d'image:", screen.DetailLabelText(2));
                Assert.AreEqual("Haute", screen.DetailValueText(0));
                Assert.AreEqual("On", screen.DetailValueText(1));
                Assert.AreEqual("Large", screen.DetailValueText(2));
                settings.language = 2;
                screen.UseSettings(settings, savePath);
                Assert.AreEqual("Auflösung:", screen.DetailLabelText(0));
                Assert.AreEqual("Reflexionen:", screen.DetailLabelText(1));
                Assert.AreEqual("Seitenverhältnis:", screen.DetailLabelText(2));
                Assert.AreEqual("Hoch", screen.DetailValueText(0));
                Assert.AreEqual("Ein", screen.DetailValueText(1));
                Assert.AreEqual("Breit", screen.DetailValueText(2));
                settings.language = 0;
                screen.UseSettings(settings, savePath);
                Assert.AreEqual("Resolution:", screen.DetailLabelText(0));
                Assert.AreEqual("Reflections:", screen.DetailLabelText(1));
                Assert.AreEqual("Aspect Ratio:", screen.DetailLabelText(2));
                Assert.AreEqual("Wide", screen.DetailValueText(2));

                // --- Ok returns to the root; Escape also leaves the Detail panel for the root
                screen.Point(150f, 178f);
                Assert.AreEqual(4, screen.HoveredRow, "the pointer is over Ok");
                screen.ConfirmHovered();
                Assert.AreEqual(ConfigurationScreen.Panel.Root, screen.CurrentPanel);
                Assert.IsFalse(screen.DetailPanelShowing);

                screen.Point(60f, 70f);
                screen.ConfirmHovered();
                Assert.AreEqual(ConfigurationScreen.Panel.Detail, screen.CurrentPanel);
                screen.Cancel();
                Assert.AreEqual(ConfigurationScreen.Panel.Root, screen.CurrentPanel);

                // --- Difficulty (root hit row 6): Level and Damage, then Ok returns to the root
                screen.Point(200f, 74f);
                Assert.AreEqual(6, screen.HoveredRow, "the pointer is over Difficulty");
                screen.ConfirmHovered();
                Assert.AreEqual(ConfigurationScreen.Panel.Difficulty, screen.CurrentPanel);
                Assert.IsTrue(screen.DifficultyPanelShowing);
                Assert.IsFalse(screen.RootPanelShowing);
                Assert.AreEqual("Level:", screen.DifficultyLabelText(0));
                Assert.AreEqual("Damage:", screen.DifficultyLabelText(1));
                Assert.AreEqual("Ok", screen.DifficultyLabelText(2));
                Assert.AreEqual("Difficulty", screen.DifficultyLabelText(3));
                Assert.AreEqual("Normal", screen.DifficultyValueText(0));
                Assert.AreEqual("On", screen.DifficultyValueText(1));

                // clicking the Level row cycles Normal -> Hard -> Easy -> Normal and saves
                screen.Point(100f, 50f);
                Assert.AreEqual(1, screen.HoveredRow);
                screen.ConfirmHovered();
                Assert.AreEqual(2, settings.difficulty);
                Assert.AreEqual("Hard", screen.DifficultyValueText(0));
                StringAssert.Contains("\"difficulty\": 2", File.ReadAllText(savePath));
                screen.ConfirmHovered();
                Assert.AreEqual(0, settings.difficulty);
                Assert.AreEqual("Easy", screen.DifficultyValueText(0));
                StringAssert.Contains("\"difficulty\": 0", File.ReadAllText(savePath));
                screen.ConfirmHovered();
                Assert.AreEqual(1, settings.difficulty);
                Assert.AreEqual("Normal", screen.DifficultyValueText(0));

                // clicking the Damage row toggles On -> Off and saves
                screen.Point(100f, 70f);
                Assert.AreEqual(2, screen.HoveredRow);
                screen.ConfirmHovered();
                Assert.IsFalse(settings.damage);
                Assert.AreEqual("Off", screen.DifficultyValueText(1));
                StringAssert.Contains("\"damage\": false", File.ReadAllText(savePath));
                screen.ConfirmHovered();
                Assert.IsTrue(settings.damage);
                Assert.AreEqual("On", screen.DifficultyValueText(1));

                // Ok returns to the root; Escape from the panel does too
                screen.Point(150f, 178f);
                Assert.AreEqual(3, screen.HoveredRow);
                screen.ConfirmHovered();
                Assert.AreEqual(ConfigurationScreen.Panel.Root, screen.CurrentPanel);
                Assert.IsFalse(screen.DifficultyPanelShowing);
                Assert.IsTrue(screen.RootPanelShowing);

                screen.Point(200f, 74f);
                screen.ConfirmHovered();
                Assert.AreEqual(ConfigurationScreen.Panel.Difficulty, screen.CurrentPanel);
                screen.Cancel();
                Assert.AreEqual(ConfigurationScreen.Panel.Root, screen.CurrentPanel);

                // --- Sound (root hit row 7): Sound Effects, Engine Sounds, Speech, Music, then Ok
                screen.Point(91f, 96f);
                Assert.AreEqual(7, screen.HoveredRow, "the pointer is over Sound");
                screen.ConfirmHovered();
                Assert.AreEqual(ConfigurationScreen.Panel.Sound, screen.CurrentPanel);
                Assert.IsTrue(screen.SoundPanelShowing);
                Assert.IsFalse(screen.RootPanelShowing);
                Assert.AreEqual("Sound Effects:", screen.SoundLabelText(0));
                Assert.AreEqual("Engine Sounds:", screen.SoundLabelText(1));
                Assert.AreEqual("Speech:", screen.SoundLabelText(2));
                Assert.AreEqual("Music:", screen.SoundLabelText(3));
                Assert.AreEqual("Ok", screen.SoundLabelText(4));
                Assert.AreEqual("Sound", screen.SoundLabelText(5));
                Assert.AreEqual("On", screen.SoundValueText(0));
                Assert.AreEqual("Quiet", screen.SoundValueText(1));
                Assert.AreEqual("On", screen.SoundValueText(2));
                Assert.AreEqual("Quiet", screen.SoundValueText(3));

                // Sound Effects toggles On -> Off -> On and saves
                screen.Point(100f, 50f);
                Assert.AreEqual(1, screen.HoveredRow);
                screen.ConfirmHovered();
                Assert.IsFalse(settings.soundEffects);
                Assert.AreEqual("Off", screen.SoundValueText(0));
                StringAssert.Contains("\"soundEffects\": false", File.ReadAllText(savePath));
                screen.ConfirmHovered();
                Assert.IsTrue(settings.soundEffects);
                Assert.AreEqual("On", screen.SoundValueText(0));

                // Engine Sounds cycles Quiet -> Normal -> Off -> Quiet and saves
                screen.Point(100f, 70f);
                Assert.AreEqual(2, screen.HoveredRow);
                screen.ConfirmHovered();
                Assert.AreEqual(2, settings.engineSounds);
                Assert.AreEqual("Normal", screen.SoundValueText(1));
                StringAssert.Contains("\"engineSounds\": 2", File.ReadAllText(savePath));
                screen.ConfirmHovered();
                Assert.AreEqual(0, settings.engineSounds);
                Assert.AreEqual("Off", screen.SoundValueText(1));
                screen.ConfirmHovered();
                Assert.AreEqual(1, settings.engineSounds);
                Assert.AreEqual("Quiet", screen.SoundValueText(1));

                // Speech toggles On -> Off -> On and saves
                screen.Point(100f, 90f);
                Assert.AreEqual(3, screen.HoveredRow);
                screen.ConfirmHovered();
                Assert.IsFalse(settings.speech);
                Assert.AreEqual("Off", screen.SoundValueText(2));
                StringAssert.Contains("\"speech\": false", File.ReadAllText(savePath));
                screen.ConfirmHovered();
                Assert.IsTrue(settings.speech);
                Assert.AreEqual("On", screen.SoundValueText(2));

                // Music cycles Quiet -> Normal -> Off -> Quiet and saves
                screen.Point(100f, 110f);
                Assert.AreEqual(4, screen.HoveredRow);
                screen.ConfirmHovered();
                Assert.AreEqual(2, settings.music);
                Assert.AreEqual("Normal", screen.SoundValueText(3));
                StringAssert.Contains("\"music\": 2", File.ReadAllText(savePath));
                screen.ConfirmHovered();
                Assert.AreEqual(0, settings.music);
                Assert.AreEqual("Off", screen.SoundValueText(3));
                screen.ConfirmHovered();
                Assert.AreEqual(1, settings.music);
                Assert.AreEqual("Quiet", screen.SoundValueText(3));

                // Ok returns to the root; Escape from the panel does too
                screen.Point(150f, 178f);
                Assert.AreEqual(5, screen.HoveredRow);
                screen.ConfirmHovered();
                Assert.AreEqual(ConfigurationScreen.Panel.Root, screen.CurrentPanel);
                Assert.IsFalse(screen.SoundPanelShowing);
                Assert.IsTrue(screen.RootPanelShowing);

                screen.Point(91f, 96f);
                screen.ConfirmHovered();
                Assert.AreEqual(ConfigurationScreen.Panel.Sound, screen.CurrentPanel);
                screen.Cancel();
                Assert.AreEqual(ConfigurationScreen.Panel.Root, screen.CurrentPanel);

                // --- Controls (root hit row 3): its rows, reverse accelerator, player bindings,
                //     calibration message and conflict warning
                screen.Point(200f, 50f);
                Assert.AreEqual(3, screen.HoveredRow, "the pointer is over Controls");
                screen.ConfirmHovered();
                Assert.AreEqual(ConfigurationScreen.Panel.Controls, screen.CurrentPanel);
                Assert.IsTrue(screen.ControlsPanelShowing);
                Assert.IsFalse(screen.RootPanelShowing);
                Assert.AreEqual("Player 1 Controls", screen.ControlsLabelText(0));
                Assert.AreEqual("Player 2 Controls", screen.ControlsLabelText(1));
                Assert.AreEqual("Reverse Accelerator:", screen.ControlsLabelText(2));
                Assert.AreEqual("Ok", screen.ControlsLabelText(3));
                Assert.AreEqual("Controls", screen.ControlsLabelText(4));
                Assert.AreEqual("Off", screen.ControlsValueText(2));

                // Reverse Accelerator toggles Off -> On and saves
                screen.Point(100f, 96f);
                Assert.AreEqual(3, screen.HoveredRow);
                screen.ConfirmHovered();
                Assert.IsTrue(settings.reverseAccelerator);
                Assert.AreEqual("On", screen.ControlsValueText(2));
                StringAssert.Contains("\"reverseAccelerator\": true", File.ReadAllText(savePath));

                // Player 1 Controls dialog: image default falls back to Keyboard with no joystick
                screen.Point(100f, 50f);
                Assert.AreEqual(1, screen.HoveredRow);
                screen.ConfirmHovered();
                Assert.AreEqual(ConfigurationScreen.Panel.PlayerControls, screen.CurrentPanel);
                Assert.IsTrue(screen.PlayerControlsPanelShowing);
                Assert.IsFalse(screen.ControlsPanelShowing);
                Assert.AreEqual("Movement Control:", screen.PlayerControlLabelText(0));
                Assert.AreEqual("Keyboard", screen.PlayerControlLabelText(1));
                Assert.AreEqual("Up: \u2191", screen.PlayerControlLabelText(2));
                Assert.AreEqual("Left: \u2190", screen.PlayerControlLabelText(3));
                Assert.AreEqual("Right: \u2192", screen.PlayerControlLabelText(4));
                Assert.AreEqual("Down: \u2193", screen.PlayerControlLabelText(5));
                Assert.AreEqual("Select: Ctrl", screen.PlayerControlLabelText(6));
                Assert.AreEqual("Fire: Alt", screen.PlayerControlLabelText(7));
                Assert.AreEqual("Accel: Spc", screen.PlayerControlLabelText(8));
                Assert.AreEqual("Ok", screen.PlayerControlLabelText(9));

                // The Player Controls dialog is SMALL.FNT solid ink 0x18, not CNFFONT, and its
                // hit boxes are the 8-pixel-tall SMALL.FNT cells.
                var movementLabel = screen.PlayerControlLabel(0);
                Assert.IsNotNull(movementLabel);
                Assert.AreEqual("small.fnt", movementLabel.GetComponent<TmpFontHydrator>().FontId);
                Assert.IsTrue(movementLabel.GetComponent<TmpFontHydrator>().SolidInk);
                Assert.IsTrue(movementLabel.GetComponent<TmpFontHydrator>().ForceRuntimePath);
                Assert.AreEqual(8f, movementLabel.fontSize);
                CollectionAssert.AreEqual(new byte[] { 121, 121, 121, 255 },
                                          ColourBytes(movementLabel.color));
                Assert.AreEqual(new Vector2(55f, -69f), movementLabel.rectTransform.anchoredPosition);
                Assert.AreEqual(new Vector2(133f, 8f), movementLabel.rectTransform.sizeDelta);
                Assert.IsFalse(screen.PlayerControlsBlockShowing, "Keyboard does not draw CONBLOCK");
                Assert.IsFalse(screen.PlayerControlHighlightShowing(0));

                // clicking the Movement Control row cycles Keyboard -> Joystick 1 -> Joystick 2
                // -> Mouse -> Keyboard and saves each choice; non-keyboard schemes draw CONBLOCK
                screen.Point(100f, 72f);
                Assert.AreEqual(1, screen.HoveredRow);
                Assert.IsTrue(screen.PlayerControlHighlightShowing(0),
                              "the hovered Player Controls row gets FUN_0002cc14's 0x37 fill");
                Assert.IsNotNull(screen.PlayerControlHighlight(0));
                Assert.AreEqual(new Vector2(55f, -69f),
                                screen.PlayerControlHighlight(0).rectTransform.anchoredPosition);
                Assert.AreEqual(new Vector2(133f, 9f),
                                screen.PlayerControlHighlight(0).rectTransform.sizeDelta);
                CollectionAssert.AreEqual(new byte[] { 101, 0, 0, 255 },
                                          ColourBytes(screen.PlayerControlHighlight(0).color));
                screen.ConfirmHovered();
                Assert.AreEqual(1, settings.controls1.scheme);
                Assert.AreEqual("Joystick 1", screen.PlayerControlLabelText(1));
                Assert.IsTrue(screen.PlayerControlsBlockShowing);
                Assert.AreSame(screen.Art.ControlsBlock, screen.PlayerControlsBlockImage.sprite);
                Assert.AreEqual(new Vector2(54f, -86f),
                                screen.PlayerControlsBlockImage.rectTransform.anchoredPosition);
                Assert.AreEqual(new Vector2(133f, 35f),
                                screen.PlayerControlsBlockImage.rectTransform.sizeDelta);
                screen.ConfirmHovered();
                Assert.AreEqual(2, settings.controls1.scheme);
                Assert.AreEqual("Joystick 2", screen.PlayerControlLabelText(1));
                screen.ConfirmHovered();
                Assert.AreEqual(3, settings.controls1.scheme);
                Assert.AreEqual("Mouse", screen.PlayerControlLabelText(1));
                screen.ConfirmHovered();
                Assert.AreEqual(0, settings.controls1.scheme);
                Assert.AreEqual("Keyboard", screen.PlayerControlLabelText(1));
                Assert.IsFalse(screen.PlayerControlsBlockShowing);

                // a binding row starts capture; F (scan code 0x21) is accepted and saved
                screen.Point(100f, 90f);
                Assert.AreEqual(3, screen.HoveredRow);
                screen.ConfirmHovered();
                Assert.IsTrue(screen.CapturingControl);
                Assert.AreEqual(6, screen.CaptureOffset, "Up is record offset +6");
                Assert.IsTrue(screen.AssignCapturedControl(0x21));
                Assert.IsFalse(screen.CapturingControl);
                Assert.AreEqual(0x21, settings.controls1.up);
                Assert.AreEqual("Up: F", screen.PlayerControlLabelText(2));
                StringAssert.Contains("\"up\": 33", File.ReadAllText(savePath));

                // Escape cancels a capture without leaving the dialog
                screen.Point(100f, 90f);
                screen.ConfirmHovered();
                Assert.IsTrue(screen.CapturingControl);
                screen.Cancel();
                Assert.IsFalse(screen.CapturingControl);
                Assert.AreEqual(ConfigurationScreen.Panel.PlayerControls, screen.CurrentPanel);

                // Ok returns to the Controls panel; Escape does too
                screen.Point(150f, 135f);
                Assert.AreEqual(10, screen.HoveredRow);
                screen.ConfirmHovered();
                Assert.AreEqual(ConfigurationScreen.Panel.Controls, screen.CurrentPanel);
                Assert.IsTrue(screen.ControlsPanelShowing);

                // leaving Controls with both players on Joystick 1 raises the conflict warning
                settings.controls1.scheme = 1;
                settings.controls2.scheme = 1;
                screen.Point(150f, 178f);
                Assert.AreEqual(4, screen.HoveredRow);
                screen.ConfirmHovered();
                Assert.AreEqual(ConfigurationScreen.Panel.ControlConflict, screen.CurrentPanel);
                Assert.IsTrue(screen.ControlConflictPanelShowing);
                Assert.IsFalse(screen.ControlsPanelShowing);
                Assert.AreEqual("Controls Conflict", screen.ConflictTitleText);
                Assert.AreEqual("Warning: Player 1 and Player 2 are sharing some controls. Split screen mode will not operate correctly.",
                                screen.ConflictMessageText);
                Assert.AreEqual("Ok", screen.ConflictOkText(0));
                var conflictTitle = screen.ConflictTitleLabel;
                Assert.AreEqual(13f, conflictTitle.fontSize);
                Assert.AreEqual(new Vector2(39f, -63f), conflictTitle.rectTransform.anchoredPosition);
                Assert.AreEqual(new Vector2(233f, 13f), conflictTitle.rectTransform.sizeDelta);
                var conflictMessage = screen.ConflictMessageLabel;
                Assert.AreEqual(8f, conflictMessage.fontSize);
                Assert.AreEqual(12.5f, conflictMessage.lineSpacing);
                Assert.AreEqual(TextAlignmentOptions.TopLeft, conflictMessage.alignment);
                Assert.IsTrue(conflictMessage.richText);
                Assert.AreEqual("small.fnt", conflictMessage.GetComponent<TmpFontHydrator>().FontId);
                Assert.AreEqual(new Vector2(54f, -88f), conflictMessage.rectTransform.anchoredPosition);
                Assert.AreEqual("Warning: Player 1 and Player 2 are\nsharing some controls. Split screen\nmode will not operate correctly.",
                                VisibleLines(conflictMessage.text));
                Assert.AreEqual("conflict 1 body", screen.ConflictRow(0).body.sprite.name);
                screen.Point(150f, 135f);
                Assert.AreEqual(1, screen.HoveredRow);
                Assert.AreEqual("conflict 1 hover", screen.ConflictRow(0).body.sprite.name);
                screen.ConfirmHovered();
                Assert.AreEqual(ConfigurationScreen.Panel.Root, screen.CurrentPanel);
                Assert.IsTrue(screen.RootPanelShowing);
                Assert.IsFalse(screen.ControlConflictPanelShowing);

                // --- from the race: Difficulty is locked and CNFBLOCK covers it
                screen.SetFromRace(true);
                Assert.IsTrue(screen.DifficultyBlockShowing);
                screen.Point(200f, 74f);
                Assert.AreEqual(6, screen.HoveredRow);
                screen.ConfirmHovered();
                Assert.AreEqual(ConfigurationScreen.Panel.Root, screen.CurrentPanel, "Difficulty is locked");
                screen.SetFromRace(false);
                Assert.IsFalse(screen.DifficultyBlockShowing);

                // --- Continue / Escape closes the root screen once
                int closed = 0;
                screen.CloseRequested += () => closed++;
                screen.Cancel();
                Assert.AreEqual(1, closed);
                screen.Cancel();
                Assert.AreEqual(1, closed, "the close is raised once");
            }
            if (File.Exists(savePath)) File.Delete(savePath);
        }

        [UnityTest]
        public IEnumerator TheGamepadNavigatesThePanelsAndConfirmsTheHighlightedRow()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            OpenContent();
            if (Mouse.current == null)
            {
                _addedMouse = InputSystem.AddDevice<Mouse>();
                yield return null;
            }
            foreach (var device in InputSystem.devices)
                if (device is Gamepad && device.enabled)
                {
                    InputSystem.DisableDevice(device);
                    _disabled.Add(device);
                }
            _addedGamepad = InputSystem.AddDevice<Gamepad>();
            yield return null;

            ConfigurationScreen screen = null;
            var load = ConfigurationScene.Load(false, loaded => screen = loaded);
            while (load.MoveNext()) yield return load.Current;
            yield return null;
            Assert.IsNotNull(screen, "the scene has a ConfigurationScreen");
            Assert.IsTrue(screen.Ready, screen.Problem);
            Assert.IsTrue(screen.PollInput, "the authored screen polls its own input");

            string savePath = Path.Combine(Path.GetTempPath(), "slipstream-config-gamepad-" +
                                                           System.Guid.NewGuid().ToString("N").Substring(0, 8) + ".json");
            _savePath = savePath;
            var settings = ConfigurationSettings.Defaults();
            screen.UseSettings(settings, savePath);

            // With the gamepad connected the root panel pre-selects its first option: General (row 2).
            yield return WaitUntil(() => screen.HoveredRow == 2, "the gamepad to pre-select General");

            Assert.AreEqual(ConfigurationScreen.Panel.Root, screen.CurrentPanel);
            var box = screen.Highlight;
            Assert.IsNotNull(box);
            Assert.IsTrue(box.Visible, "the box marks the pre-selected option");
            Assert.AreEqual(GamepadUi.HighlightColour, (Color32)box.Image.color);
            var generalRow = screen.transform.Find("Screen/Root/General");
            Assert.AreSame(generalRow, box.Image.transform.parent,
                           "the box is a child of the row, over its graphic and under the panel's labels");
            Assert.AreEqual(new Vector2(0f, 0f), box.Image.rectTransform.anchoredPosition);
            Assert.AreEqual(new Vector2(133f, 19f), box.Image.rectTransform.sizeDelta, "the General row's box");

            // Any face button confirms the highlighted row: North opens General, which pre-selects
            // Rear Monitor (its first row).
            InputSystem.QueueStateEvent(_addedGamepad, new GamepadState().WithButton(GamepadButton.North));
            yield return WaitUntil(() => screen.CurrentPanel == ConfigurationScreen.Panel.General,
                                   "the face button opens General");
            InputSystem.QueueStateEvent(_addedGamepad, new GamepadState());
            yield return WaitUntil(() => screen.HoveredRow == 1,
                                   "the General panel to pre-select Rear Monitor");
            Assert.IsTrue(screen.Highlight.Visible, "the box marks the pre-selected row");
            var row = screen.transform.Find("Screen/General/Row 1 Rear Monitor");
            Assert.AreSame(row, screen.Highlight.Image.transform.parent);
            Assert.AreEqual(new Vector2(257f, 17f), screen.Highlight.Image.rectTransform.sizeDelta,
                            "the General panel's setting row spans 25..281");

            // Down moves to Weapons Monitor (row 2) and Up comes back to Rear Monitor.
            InputSystem.QueueStateEvent(_addedGamepad, new GamepadState().WithButton(GamepadButton.DpadDown));
            yield return WaitUntil(() => screen.HoveredRow == 2, "down to Weapons Monitor");
            InputSystem.QueueStateEvent(_addedGamepad, new GamepadState());
            yield return null;
            InputSystem.QueueStateEvent(_addedGamepad, new GamepadState().WithButton(GamepadButton.DpadUp));
            yield return WaitUntil(() => screen.HoveredRow == 1, "up to Rear Monitor");
            InputSystem.QueueStateEvent(_addedGamepad, new GamepadState());
            yield return null;

            Assert.IsFalse(settings.rearMonitor);
            InputSystem.QueueStateEvent(_addedGamepad, new GamepadState().WithButton(GamepadButton.South));
            yield return WaitUntil(() => settings.rearMonitor, "the face button toggles Rear Monitor");
            InputSystem.QueueStateEvent(_addedGamepad, new GamepadState());
            yield return null;
            Assert.IsTrue(screen.Highlight.Visible, "the box stays on the row after the toggle");

            // East is the Escape key: it leaves General for the root panel, which pre-selects General again.
            InputSystem.QueueStateEvent(_addedGamepad, new GamepadState().WithButton(GamepadButton.East));
            yield return WaitUntil(() => screen.CurrentPanel == ConfigurationScreen.Panel.Root,
                                   "East to leave the General panel for the root");
            InputSystem.QueueStateEvent(_addedGamepad, new GamepadState());
            yield return null;
            yield return WaitUntil(() => screen.HoveredRow == 2, "the root panel to pre-select General again");

            if (ConfigurationScene.IsLoaded)
            {
                var unload = ConfigurationScene.Unload();
                while (unload.MoveNext()) yield return unload.Current;
            }
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
        }

        [UnityTearDown]
        public IEnumerator UnloadAndCleanUp()
        {
            if (ConfigurationScene.IsLoaded)
            {
                var unload = ConfigurationScene.Unload();
                while (unload.MoveNext()) yield return unload.Current;
            }
            if (!string.IsNullOrEmpty(_savePath) && File.Exists(_savePath)) File.Delete(_savePath);
            _savePath = null;
        }
    }
}
