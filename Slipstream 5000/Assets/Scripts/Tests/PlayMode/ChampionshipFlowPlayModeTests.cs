// The Championship branch of the front end in the authored 11_Menus scene: OPT1 -> OP11 row 2
// (mode 0x13) opens the vehicle showroom, Accept takes round 1 ([0x543FE] = 1), whose track is
// byte[0x54e0f + 1] = 6 (Arizona), and 0x573b7 opens the track introduction - the globe with the
// reporter, the caption script and the voice - instead of the Choose Track list.  The preview
// that follows the introduction is not built yet, so the screen returns to the start menu.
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
    public class ChampionshipFlowPlayModeTests
    {
        static string Archive()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "res", "game", "SLIPCD.RES"));
            return File.Exists(path) ? path : null;
        }

        static void OpenContent()
        {
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-championship-play-" +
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
            vehicle.Tick(0f, true, false);
            yield return WaitUntil(() => vehicle.Phase == VehicleScreen.Stage.Panel, "the vehicle panel", 4f);

            vehicle.Point(x, y);
            Assert.AreEqual(0, vehicle.HoverSlot, "the craft's own area answers Accept");
            vehicle.Tick(0f, true, false);
        }

        [UnityTest]
        public IEnumerator ChampionshipOpensTheRoundOneTrackIntroductionAndSkipsBackToTheStartMenu()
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

            controller.ConfirmRow(0);                                   // One Player -> Race Type
            yield return WaitMenu(controller, "Race Type");

            controller.ConfirmRow(2);                                   // row 2 is Championship
            yield return WaitUntil(() => controller.CurrentStage == MenuController.Stage.Vehicle &&
                                        controller.CurrentVehicle != null &&
                                        controller.CurrentVehicle.Visible && !controller.Transitioning,
                                   "the championship showroom");
            Assert.AreEqual(RaceBootMode.Championship, controller.SelectedMode);
            Assert.AreEqual(10, controller.SelectedField);
            Assert.AreEqual(0, controller.SelectedLink, "single player, so one showroom");

            var vehicle = controller.CurrentVehicle;
            yield return AcceptCraft(vehicle, 145f, 136f);

            yield return WaitUntil(() => controller.CurrentStage == MenuController.Stage.Intro &&
                                        controller.CurrentIntro != null && controller.CurrentIntro.Visible,
                                   "the track introduction");
            var intro = controller.CurrentIntro;
            Assert.IsTrue(intro.Ready, intro.Problem);
            Assert.AreEqual(6, controller.SelectedTrack, "round 1 is track 6 (Arizona)");
            Assert.AreEqual(6, intro.TrackId);
            Assert.AreEqual("Arizona", intro.TitleText);
            Assert.IsFalse(intro.Report, "the 0x573b7 call passes EBX = 0: the INT script");
            Assert.AreEqual("COLINT", intro.Script.Screen);
            Assert.IsTrue(intro.FSet, "COLINT.ANN's header +0x08 is 1: the F face set");
            Assert.AreEqual(intro.Art.Backdrop, intro.BackdropSprite,
                            "rebuilding the art for the F set must rebind the starfield to the new STARS sprite");
            Assert.AreEqual(intro.Art.Title, intro.TitleSprite,
                            "the title bar points at the rebuilt CH_TRACK sprite");
            Assert.IsFalse(vehicle.Visible, "the showroom is hidden under the introduction");
            Assert.IsFalse(controller.CurrentTrack != null && controller.CurrentTrack.Visible,
                           "the Choose Track list is not on the Championship path");

            // 500 ms into the timeline COL01's caption and voice start
            yield return WaitUntil(() => intro.CaptionTag != null, "the first caption", 4f);
            Assert.IsFalse(string.IsNullOrEmpty(intro.CaptionText));
            Assert.Greater(intro.CaptionLineCount, 0);
            Assert.LessOrEqual(intro.CaptionLineCount, TrackIntro.CaptionMaxLines);

            // Enter or the left mouse button skips the introduction at any frame (0x5787b)
            intro.Tick(0f, true);
            Assert.AreEqual(TrackIntroScreen.Result.Skipped, intro.Outcome);
            yield return WaitMenu(controller, "Start Menu");
            Assert.AreEqual(MenuController.Stage.Menu, controller.CurrentStage);
            Assert.IsFalse(intro.Visible);
            Assert.IsTrue(controller.CurrentMenu != null && controller.CurrentMenu.Visible);

            var unload = SceneManager.UnloadSceneAsync(scene);
            if (unload != null) while (!unload.isDone) yield return null;
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            yield return null;
        }
    }
}
