// The Configuration scene in a real play loop: the authored 12_Configuration scene loads
// additively, draws its UGUI layers from the user's archive, and drives the General panel's five
// settings and the language/string tables (docs/formats/configuration.md).
using System.Collections;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Game;
using UnityEngine;
using UnityEngine.TestTools;

namespace Slipstream.PlayMode.Tests
{
    public class ConfigurationPlayModeTests
    {
        string _savePath;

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

                // --- Detail (root hit row 4) carries the single Resolution option
                screen.Point(60f, 70f);
                Assert.AreEqual(4, screen.HoveredRow, "the pointer is over Detail");
                screen.ConfirmHovered();
                Assert.AreEqual(ConfigurationScreen.Panel.Detail, screen.CurrentPanel);
                Assert.IsTrue(screen.DetailPanelShowing);
                Assert.IsFalse(screen.RootPanelShowing);
                Assert.IsFalse(screen.GeneralPanelShowing);
                Assert.AreEqual("Resolution:", screen.DetailLabelText(0));
                Assert.AreEqual("Ok", screen.DetailLabelText(1));
                Assert.AreEqual("Detail", screen.DetailLabelText(2));
                Assert.AreEqual("High", screen.DetailValueText(0));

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

                // --- Ok returns to the root; Escape also leaves the Detail panel for the root
                screen.Point(150f, 178f);
                Assert.AreEqual(2, screen.HoveredRow, "the pointer is over Ok");
                screen.ConfirmHovered();
                Assert.AreEqual(ConfigurationScreen.Panel.Root, screen.CurrentPanel);
                Assert.IsFalse(screen.DetailPanelShowing);

                screen.Point(60f, 70f);
                screen.ConfirmHovered();
                Assert.AreEqual(ConfigurationScreen.Panel.Detail, screen.CurrentPanel);
                screen.Cancel();
                Assert.AreEqual(ConfigurationScreen.Panel.Root, screen.CurrentPanel);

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
