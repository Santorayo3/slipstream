// The Championship branch of the front end in the authored 11_Menus scene: OPT1 -> OP11 row 2
// (mode 0x13) opens the vehicle showroom, Accept takes round 1 ([0x543FE] = 1), whose track is
// byte[0x54e0f + 1] = 6 (Arizona), and 0x573b7 opens the track introduction - the globe with the
// reporter, the caption script and the voice.  The introduction hands over to the track preview
// (FUN_00057a79), which hands back to the commentator with the *IN1 report script (0x573b7 with
// EBX = 1) and then into the garage (0x4baee).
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

            // record 3 of the panel's hit list is the craft's own area - the table at 0x469BE,
            // which is the panel's rectangle for the selected craft, not its showroom one
            var record = VehicleArt.PanelCraftRects[vehicle.SelectedZone - 1];
            vehicle.Point(record.x + record.width / 2, record.y + record.height / 2);
            Assert.IsTrue(vehicle.PointerOnCraft, "the craft's own area is under the pointer");
            Assert.AreEqual(0, vehicle.HoverSlot, "the craft's own area answers Accept");
            vehicle.Tick(0f, true, false);
        }

        [UnityTest]
        public IEnumerator ChampionshipRunsIntroductionPreviewReportAndGarage()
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
            Assert.IsNotNull(controller.CurrentLoadout, "the garage is in the scene");
            Assert.IsFalse(controller.CurrentLoadout.GetComponent<Canvas>().enabled,
                           "the authored garage canvas starts disabled");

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

            // 0x55cb9: the track preview opens on the same track
            yield return WaitUntil(() => controller.CurrentStage == MenuController.Stage.Preview &&
                                        controller.CurrentPreview != null && controller.CurrentPreview.Visible &&
                                        controller.CurrentPreview.Ready,
                                   "the track preview", 20f);
            var preview = controller.CurrentPreview;
            Assert.IsFalse(intro.Visible, "the introduction is hidden under the preview");
            Assert.AreEqual(6, preview.TrackId);
            Assert.AreEqual("COLPREV", preview.Script.Screen);
            Assert.IsNotNull(preview.View);
            Assert.IsTrue(preview.View.Ready, preview.View.Problem);
            Assert.IsNotNull(preview.View.Texture);
            Assert.AreEqual(Mathf.Max(1, QualitySettings.antiAliasing), preview.View.Texture.antiAliasing,
                            "the preview's off-screen 3D target takes the Quality setting's MSAA");
            Assert.IsNotNull(preview.View.Cameras);
            Assert.AreEqual(preview.View.Texture, controller.CurrentPreview.View.Texture);

            // the preview's 3D view fills the canvas in Wide and its target follows the display
            var previewCanvas = preview.transform as RectTransform;
            Assert.IsNotNull(previewCanvas);
            Assert.AreEqual(previewCanvas.rect.width, preview.ScreenRect.rect.width, 0.01f,
                            "Wide fills the canvas width, with no side bars");
            Assert.AreEqual(previewCanvas.rect.height,
                            preview.ScreenRect.rect.height * preview.ScreenRect.localScale.y, 0.01f);
            Assert.AreEqual(TrackPreviewView.RenderTargetSize(ConfigurationSettings.AspectWide,
                                                              Screen.width, Screen.height),
                            new Vector2Int(preview.View.Texture.width, preview.View.Texture.height));
            Assert.IsNotNull(preview.View.Reflection, "the preview carries the race's water reflection");
            yield return WaitUntil(() => preview.View.Reflection != null &&
                                        preview.View.Reflection.ReflectionActive &&
                                        preview.View.Reflection.RenderCount > 0,
                                   "the preview water reflection pass", 5f);

            // and follows a live Aspect Ratio change to 4:3 and back to Wide
            var fourThree = ConfigurationSettings.Defaults();
            fourThree.aspectRatio = ConfigurationSettings.AspectFourThree;
            ConfigurationSettings.Use(fourThree);
            ConfigurationSettings.NotifyChanged();
            Assert.AreEqual(TrackPreview.ScreenWidth, preview.ScreenRect.rect.width, 0.01f,
                            "4:3 returns to the centred 320-column frame");
            Assert.AreEqual(TrackPreview.ScreenHeight, preview.ScreenRect.rect.height, 0.01f);
            Assert.AreEqual(TrackPreviewView.RenderTargetSize(ConfigurationSettings.AspectFourThree,
                                                              Screen.width, Screen.height),
                            new Vector2Int(preview.View.Texture.width, preview.View.Texture.height));
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            ConfigurationSettings.NotifyChanged();
            Assert.AreEqual(previewCanvas.rect.width, preview.ScreenRect.rect.width, 0.01f);
            Assert.AreEqual(TrackPreviewView.RenderTargetSize(ConfigurationSettings.AspectWide,
                                                              Screen.width, Screen.height),
                            new Vector2Int(preview.View.Texture.width, preview.View.Texture.height));

            // the preview's first caption arrives after its 1.9 s wait (COLORADO.ANN); the wait
            // begins once the preview machine is up (the intro usually finishes booting it)
            yield return WaitUntil(() => preview.CaptionTag != null, "the preview's first caption", 25f);
            Assert.AreEqual("EZ03", preview.CaptionTag);
            Assert.IsFalse(string.IsNullOrEmpty(preview.CaptionText));
            Assert.Greater(preview.CaptionLineCount, 0);
            Assert.LessOrEqual(preview.CaptionLineCount, TrackPreview.CaptionMaxLines);
            Assert.IsNotNull(preview.View.Camera);
            Assert.AreNotEqual(Vector3.zero, preview.View.CraftPosition,
                               "the preview's craft starts at the track's first slot");
            Assert.IsTrue(preview.MapVisible, "the track map is on by default (0x492fe = 1)");
            Assert.IsNotNull(preview.MapTexture);

            // 0x4426A armed the console frame with the caption (two frames of the black border)
            Assert.Greater(preview.ConsoleFrames, 0, "the caption reset arms the console frame");
            preview.Tick(0f, 0);
            preview.Tick(0f, 0);
            preview.Tick(0f, 0);
            Assert.AreEqual(0, preview.ConsoleFrames, "and it is spent after two frames");
            Assert.IsFalse(preview.ConsoleFrameVisible, "the border is gone again");

            // Escape (0x01), Enter (0x1c) or the mouse button (0x80) leaves the preview
            preview.Tick(0f, true);
            Assert.AreEqual(TrackPreviewScreen.Result.Skipped, preview.Outcome);

            // 0x55cd6: back to the commentator with the IN1 report script
            yield return WaitUntil(() => controller.CurrentStage == MenuController.Stage.Intro &&
                                        controller.CurrentIntro != null && controller.CurrentIntro.Visible &&
                                        controller.CurrentIntro.Report,
                                   "the track report", 12f);
            Assert.IsFalse(preview.Visible, "the preview is hidden under the report");
            Assert.AreEqual("COLIN1", intro.Script.Screen);
            Assert.AreEqual(6, intro.TrackId);
            Assert.IsTrue(intro.FSet, "COLIN1.ANN's header +0x08 is 1: the F face set");
            Assert.AreEqual(intro.Art.Backdrop, intro.BackdropSprite);

            intro.Tick(0f, true);
            Assert.AreEqual(TrackIntroScreen.Result.Skipped, intro.Outcome);

            // 0x55cde..0x55cea: player 1's garage follows the report
            yield return WaitUntil(() => controller.CurrentStage == MenuController.Stage.Loadout &&
                                        controller.CurrentLoadout != null && controller.CurrentLoadout.Visible,
                                   "the garage after the report", 8f);
            Assert.IsFalse(intro.Visible);
            Assert.IsFalse(preview.Visible);
            Assert.AreEqual(6, controller.SelectedTrack);
            Assert.AreEqual(RaceBootMode.Championship, controller.SelectedMode);

            var garage = controller.CurrentLoadout;
            Assert.IsTrue(garage.GetComponent<Canvas>().enabled,
                          "the garage canvas is enabled when the garage opens");
            var bootstrap = GameBootstrap.Instance;
            Assert.IsNotNull(bootstrap);
            Assert.IsNotNull(bootstrap.Championship, "the showroom craft started the series");
            Assert.AreEqual(1, bootstrap.Championship.Round);
            Assert.AreEqual(controller.SelectedVehicle, bootstrap.Championship.PlayerVehicle);
            Assert.AreEqual(VehicleLoadoutScreen.StartCash, bootstrap.Championship.Loadout.Cash);
            Assert.AreEqual(VehicleLoadoutScreen.StartCash, garage.Cash,
                            "the garage is seeded from the series' carried cash");

            GameBootstrap.DeferSceneLoad = true;
            try
            {
                garage.Point(63f, 181f);
                Assert.AreEqual(VehicleLoadoutScreen.StartRow, garage.HoveredRow);
                garage.Tick(0f, true, false);
            }
            finally
            {
                GameBootstrap.DeferSceneLoad = false;
            }
            Assert.IsTrue(bootstrap.PendingRace.HasValue, "Start Race publishes the Championship round");
            var race = bootstrap.PendingRace.Value;
            Assert.AreEqual(RaceBootMode.Championship, race.Mode);
            Assert.AreEqual(6, race.TrackId);
            Assert.IsTrue(race.Loadout.Supplied, "the garage's loadout goes to the race");
            Assert.AreEqual(VehicleLoadoutScreen.StartCash, race.Loadout.Cash);
            Assert.AreEqual(VehicleLoadoutScreen.StartCash, bootstrap.Championship.Loadout.Cash);
            bootstrap.TakePendingRace();
            bootstrap.ClearChampionship();

            var unload = SceneManager.UnloadSceneAsync(scene);
            if (unload != null) while (!unload.isDone) yield return null;
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            yield return null;
        }

        [UnityTest]
        public IEnumerator PreviewMachineDrivesTheCraftFromTheCapturedPreviewState()
        {
            string fixture = MachineHost.PreviewFixturePath();
            if (string.IsNullOrEmpty(fixture) || !File.Exists(fixture))
                Assert.Ignore("no preview fixture at " + fixture);
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();

            string source = Path.GetDirectoryName(Archive());
            string exe = Path.Combine(source, "SLIPSTRM.EXE");
            Assert.IsTrue(MachineHost.StartPreview(exe, source, 6), MachineHost.PreviewError);
            float deadline = Time.realtimeSinceStartup + 30f;
            while (!MachineHost.PreviewReady && MachineHost.PreviewBooting && Time.realtimeSinceStartup < deadline)
                yield return null;
            if (!MachineHost.PreviewReady)
            {
                string why = MachineHost.PreviewError;
                MachineHost.StopPreview();
                Assert.Fail("the preview machine did not reach the preview: " + why);
            }

            var go = new GameObject("preview view test");
            TrackPreviewView view = go.AddComponent<TrackPreviewView>();
            try
            {
                Assert.IsTrue(view.SetUp(6, out ContentProblem problem), problem?.ToString());
                var panelData = Shader.GetGlobalTexture("_SlipPanelData") as Texture2D;
                Assert.IsNotNull(panelData, "the preview publishes a panel visibility table");
                Assert.Less(panelData.GetPixel(0, 0).b, 0f,
                            "preview panels must not enable the refuel shade override (b = -1)");
                Assert.IsTrue(view.HasShadow, "the preview craft carries the race's vehicle shadow");
                Assert.IsNotEmpty(view.ShadowMesh, "the shadow mesh comes from the model's bank 2");
                view.AttachMachine(MachineHost.CurrentPreview);
                Assert.IsTrue(view.HasMachine);
                Vector3 start = view.CraftPosition;
                for (int i = 0; i < 220; i++) view.Advance(0.05f);   // 11 s: past the 6.8 s gate
                Assert.AreNotEqual(start, view.CraftPosition, "the original AI flies the craft along the track");
                Assert.Greater(view.ProgressRaw, 0f, "FUN_0003BD0D progress comes from the follower's cell");
                Assert.AreNotEqual(Quaternion.identity, view.CraftRotation,
                                   "the attitude matrix gives the craft its heading");

                // the preview's TV camera (FUN_00044654 -> 0x45196) leaves its chosen station in
                // [0x430F4]; the view sits at that station, with the machine's hysteresis included
                byte[] pointer = new byte[4];
                Assert.IsTrue(MachineHost.CurrentPreview.Read((uint)RaceCamera.TvStationAddress, pointer, 4));
                int stationPointer = pointer[0] | (pointer[1] << 8) | (pointer[2] << 16) | (pointer[3] << 24);
                int stationIndex = RaceCamera.StationIndexFromPointer(stationPointer);
                Assert.IsTrue(view.StationFromMachine,
                              "the preview camera is at the station the preview machine's TV camera chose");
                Assert.AreEqual(stationIndex, view.StationIndex);
                CameraStation station = view.Cameras.Stations[stationIndex];
                Assert.AreEqual(station.X, view.Camera.transform.position.x, 1e-3f);
                Assert.AreEqual(station.Y, view.Camera.transform.position.y, 1e-3f);
                Assert.AreEqual(station.Z, view.Camera.transform.position.z, 1e-3f);
            }
            finally
            {
                view.Teardown();
                MachineHost.StopPreview();
                Object.DestroyImmediate(go);
                ContentRuntime.Shutdown();
                ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            }
            yield return null;
        }
    }
}
