// The authored 11_Menus scene in a live loop: every front-end screen is scene content, and the
// configuration's Language setting changes the labels of every implemented screen through
// ConfigurationSettings.Changed (docs/formats/st.md, docs/formats/configuration.md).
using System.Collections;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Game;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Slipstream.PlayMode.Tests
{
    public class MenusLocalisationPlayModeTests
    {
        static string Archive()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "res", "game", "SLIPCD.RES"));
            return File.Exists(path) ? path : null;
        }

        static void OpenContent()
        {
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-menus-play-" +
                                                              System.Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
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

        static GameObject FindRoot(Scene scene, string name)
        {
            foreach (var root in scene.GetRootGameObjects())
                if (root.name == name) return root;
            return null;
        }

        [UnityTest]
        public IEnumerator TheAuthoredScreensFollowTheLanguageSetting()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            var settings = ConfigurationSettings.Defaults();
            ConfigurationSettings.Use(settings);
            OpenContent();

            var loading = SceneManager.LoadSceneAsync("11_Menus", LoadSceneMode.Additive);
            Assert.IsNotNull(loading, "11_Menus is in the build settings");
            while (!loading.isDone) yield return null;
            yield return null;

            var scene = SceneManager.GetSceneByName("11_Menus");
            Assert.IsTrue(scene.IsValid() && scene.isLoaded);

            var controller = Object.FindFirstObjectByType<MenuController>();
            if (controller != null) controller.enabled = false;

            var startMenu = FindRoot(scene, "Start Menu")?.GetComponent<MenuScreen>();
            var raceType = FindRoot(scene, "Race Type")?.GetComponent<MenuScreen>();
            var vehicle = FindInScene<VehicleScreen>(scene);
            var track = FindInScene<TrackSelectScreen>(scene);
            var loadout = FindInScene<VehicleLoadoutScreen>(scene);

            Assert.IsNotNull(startMenu, "Start Menu is in the scene");
            Assert.IsNotNull(raceType, "Race Type is in the scene");
            Assert.IsNotNull(vehicle, "Vehicle Select is in the scene");
            Assert.IsNotNull(track, "Track Select is in the scene");
            Assert.IsNotNull(loadout, "Vehicle Loadout is in the scene");
            Assert.IsTrue(vehicle.Ready, "the authored Vehicle Select screen set up");
            Assert.IsTrue(track.Ready, "the authored Track Select screen set up");
            Assert.IsTrue(loadout.Ready, "the authored Vehicle Loadout screen set up");

            // English: the scene's default labels and the archive's .ST0 tables
            Assert.AreEqual("One Player", startMenu.RowLabelText(0));
            Assert.AreEqual(6, startMenu.RowCount, "the main menu includes the port's Quit Game row");
            Assert.AreEqual("Quit Game", startMenu.RowLabelText(5));
            Assert.AreEqual(5, startMenu.IndexAt(60f, 128f), "the sixth button is at MAINBT_6's own rectangle");
            Assert.AreEqual("Practice", raceType.RowLabelText(0));
            Assert.AreEqual("SELECT YOUR VEHICLE", vehicle.TitleText);
            Assert.AreEqual("Choose Track", track.TitleText);
            Assert.AreEqual("Weapons", loadout.DisplayedRowLabel(0));
            Assert.AreEqual("Start Race", loadout.DisplayedRowLabel(3));

            // the General panel's Language row cycles to French and saves; every subscribed screen
            // re-reads its .ST1 table
            settings.language = 1;
            ConfigurationSettings.NotifyChanged();
            yield return null;

            Assert.AreEqual("Un Joueur", startMenu.RowLabelText(0));
            Assert.AreEqual("Quitter le jeu", startMenu.RowLabelText(5));
            Assert.AreEqual("Entraînement", raceType.RowLabelText(0));
            Assert.AreEqual("SELECTIONNER UN VEHICULE", vehicle.TitleText);
            Assert.AreEqual("Choisir le circuit", track.TitleText);

            // the garage is hidden outside its stage, so it refreshes when it is shown
            loadout.SetVisible(true);
            yield return null;
            Assert.AreEqual("Armes", loadout.DisplayedRowLabel(0));
            Assert.AreEqual("Turbo", loadout.DisplayedRowLabel(1));
            Assert.AreEqual("Systèmes", loadout.DisplayedRowLabel(2));
            Assert.AreEqual("Commencer", loadout.DisplayedRowLabel(3));

            // the vehicle panel's slot labels come from CH_TEAM.ST1 as well
            vehicle.SetVisible(true);
            vehicle.Reset();
            vehicle.Point(145, 136);
            vehicle.Tick(0f, true, false);
            for (int i = 0; i < 40 && vehicle.Phase != VehicleScreen.Stage.Panel; i++)
                vehicle.Tick(0.02f, false, false);
            Assert.AreEqual(VehicleScreen.Stage.Panel, vehicle.Phase, "the panel opened");
            Assert.AreEqual("Accept", vehicle.PanelLabelText(0));
            Assert.AreEqual("Cancel", vehicle.PanelLabelText(1));
            Assert.AreEqual("Vue", vehicle.PanelLabelText(2));

            // German track introduction: the localised caption draws with Speech on, and the
            // language-independent lip-sync stream is spawned over the German voice
            var intro = FindInScene<TrackIntroScreen>(scene);
            Assert.IsNotNull(intro, "the track introduction is in the scene");
            Assert.IsTrue(intro.Ready, intro.Problem);
            settings.language = 2;
            settings.speech = true;
            ConfigurationSettings.NotifyChanged();
            yield return null;
            Assert.AreEqual("Spiel beenden", startMenu.RowLabelText(5));
            Assert.IsTrue(intro.Open(6, false, out var introProblem), introProblem?.ToString());
            intro.SetVisible(true);
            for (int i = 0; i < 20 && intro.CaptionTag == null; i++) intro.Tick(0.1f, false);
            Assert.IsNotNull(intro.CaptionTag, "the German introduction reaches its first caption");
            Assert.IsFalse(string.IsNullOrEmpty(intro.CaptionText), "the German caption text is present");
            Assert.Greater(intro.CaptionLineCount, 0, "the German caption is drawn with Speech on");
            Assert.IsTrue(Localisation.TryReadTable("COLINT", 2, out var introTable, out _));
            Assert.IsTrue(introTable.TryGet(intro.CaptionTag, out string expectedCaption));
            Assert.AreEqual(expectedCaption, intro.CaptionText);
            Assert.GreaterOrEqual(intro.Face.ActiveSlots, 2,
                                  "the lip-sync slot runs beside the idle blink in German");
            intro.SetVisible(false);

            var unload = SceneManager.UnloadSceneAsync(scene);
            if (unload != null) while (!unload.isDone) yield return null;
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            yield return null;
        }

        [UnityTest]
        public IEnumerator TheQuitGameRowIsTheSixthMainMenuEntryAndRaisesQuitGame()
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

            float deadline = Time.realtimeSinceStartup + 8f;
            while ((controller.Transitioning || controller.CurrentMenu == null ||
                    controller.CurrentMenu.name != "Start Menu") && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.IsFalse(controller.Transitioning, "the start menu finished its dissolve");
            Assert.AreEqual("Start Menu", controller.CurrentMenu.name);

            var startMenu = controller.CurrentMenu;
            Assert.AreEqual(6, startMenu.RowCount);
            Assert.AreEqual("Quit Game", startMenu.RowLabelText(5));
            Assert.AreEqual(5, startMenu.IndexAt(60f, 128f), "the sixth row is MAINBT_6's rectangle");

            int quitRequested = 0;
            controller.QuitGameRequested += () => quitRequested++;
            GameBootstrap.DeferSceneLoad = true;
            try
            {
                controller.ConfirmRow(5);
            }
            finally
            {
                GameBootstrap.DeferSceneLoad = false;
            }
            Assert.AreEqual(1, quitRequested, "confirming Quit Game raises the quit dispatch");
            Assert.AreSame(startMenu, controller.CurrentMenu, "Quit Game does not open another screen");

            var unload = SceneManager.UnloadSceneAsync(scene);
            if (unload != null) while (!unload.isDone) yield return null;
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            yield return null;
        }
    }
}
