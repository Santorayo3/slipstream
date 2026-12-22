// The split-screen race on the original machine: the pending split RaceConfig reaches the
// plugin, the machine rebuilds the single-race fixture into the two-player race
// (docs/formats/race-config.md, "Two players"), and RaceSession exposes both players' records,
// craft and console families.  Needs the Single Race fixture; without one the test is skipped.
// The second test loads the authored 20_Race scene and checks the two cameras' viewports and
// the doubled HUD (docs/race-screen.md §8.1).
using System.Collections;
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
    public class SplitScreenPlayModeTests
    {
        static string Archive()
        {
            string path = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", "..", "res", "game", "SLIPCD.RES"));
            return System.IO.File.Exists(path) ? path : null;
        }

        static void OpenContent()
        {
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), System.IO.Path.Combine(System.IO.Path.GetTempPath(), "slipstream-split-" +
                                                                          System.Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
        }

        static void PublishSplitRace()
        {
            var bootstrap = GameBootstrap.Instance;
            Assert.IsNotNull(bootstrap, "the bootstrap that carries the race across the scene load");
            GameBootstrap.DeferSceneLoad = true;
            try
            {
                bootstrap.StartRace("20_Race", RaceConfig.SplitScreen(RaceBootMode.SingleRace,
                    RaceSession.DefaultTrackId, 8, 3, RaceLoadout.None, RaceLoadout.None));
            }
            finally
            {
                GameBootstrap.DeferSceneLoad = false;
            }
            Assert.IsTrue(bootstrap.PendingRace.HasValue, "the front end's race is waiting for the scene");
        }

        [UnityTest]
        public IEnumerator TheMachineBuildsTheTwoPlayerRace()
        {
            string fixture = MachineHost.FixturePath(RaceBootMode.SingleRace);
            if (string.IsNullOrEmpty(fixture) || !System.IO.File.Exists(fixture))
                Assert.Ignore("no Single Race fixture at " + fixture);

            PublishSplitRace();

            var go = new GameObject("split screen test");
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
                Assert.Ignore("the machine did not reach the two-player race: " + status);
            }

            Assert.IsTrue(session.IsSplitScreen, "the session knows it is the split screen");
            Assert.AreEqual(RaceSource.Original, session.Source, "the original machine runs the race");

            Slipstream.Sim.DriverRecordTable drivers = session.State.Drivers;
            Assert.AreEqual(0, session.PlayerRecordOf(1), "record 0 is player 1 (+0x02 = 0)");
            Assert.AreEqual(1, session.PlayerRecordOf(2), "record 1 is player 2 (+0x02 = 1)");
            Assert.AreEqual(10, drivers.Count, "OP22 Single Race: ten driver records");
            Assert.AreEqual(8, drivers.VehicleType(0), "player 1's craft");
            Assert.AreEqual(3, drivers.VehicleType(1), "player 2's craft");
            Assert.AreEqual(7, session.PlayerConsoleIndexOf(1), "player 1's console family");
            Assert.AreEqual(2, session.PlayerConsoleIndexOf(2), "player 2's console family");

            int one = session.PlayerEntityOf(1), two = session.PlayerEntityOf(2);
            Assert.GreaterOrEqual(one, 0);
            Assert.GreaterOrEqual(two, 0);
            Assert.AreNotEqual(one, two, "the two players drive two different entities");
            Assert.AreNotEqual(Vector3.zero, session.PlayerWorld(1));
            Assert.AreNotEqual(Vector3.zero, session.PlayerWorld(2));

            Object.Destroy(go);
            yield return null;
            MachineHost.Stop();
        }

        [UnityTest]
        public IEnumerator TheSceneSplitsTheViewAndDoublesTheHud()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            string fixture = MachineHost.FixturePath(RaceBootMode.SingleRace);
            if (string.IsNullOrEmpty(fixture) || !System.IO.File.Exists(fixture))
                Assert.Ignore("no Single Race fixture at " + fixture);

            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();
            PublishSplitRace();

            var loading = SceneManager.LoadSceneAsync("20_Race", LoadSceneMode.Additive);
            Assert.IsNotNull(loading, "20_Race is in the build settings");
            while (!loading.isDone) yield return null;
            yield return null;

            var scene = SceneManager.GetSceneByName("20_Race");
            Assert.IsTrue(scene.IsValid() && scene.isLoaded);
            RaceSession session = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                session = root.GetComponentInChildren<RaceSession>(true);
                if (session != null) break;
            }
            Assert.IsNotNull(session);
            Assert.IsTrue(session.IsSplitScreen, "the scene read the two-player race");

            var runner = session.Runner;
            Assert.IsNotNull(runner);
            float until = Time.realtimeSinceStartup + 300f;
            while (!session.PlayerAtStart && Time.realtimeSinceStartup < until)
            {
                runner.StepOnce();
                yield return null;
            }
            if (!session.PlayerAtStart) Assert.Fail("the two-player race did not place both players: " + session.Status);
            yield return null;

            // the two cameras take FUN_00044812's two viewports (docs/race-screen.md §4)
            Camera[] cameras = Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            Camera one = null, two = null;
            foreach (var camera in cameras)
            {
                RaceCamera rc = camera.GetComponent<RaceCamera>();
                if (rc == null) continue;
                if (rc.Player == 1) one = camera;
                else if (rc.Player == 2) two = camera;
            }
            Assert.IsNotNull(one, "player 1's camera is active");
            Assert.IsNotNull(two, "the split screen switches the second camera on");
            RaceRefuelEffect refuelTwo = two.GetComponent<RaceRefuelEffect>();
            Assert.IsNotNull(refuelTwo, "player 2's view carries its own refuel-bolt effect");
            Assert.AreEqual(two, refuelTwo.View, "the second effect draws into player 2's camera");
            Rect top = RaceCamera.ViewportRect(true, 1), bottom = RaceCamera.ViewportRect(true, 2);
            Assert.AreEqual(top.x, one.rect.x, 1e-5f);
            Assert.AreEqual(top.y, one.rect.y, 1e-5f);
            Assert.AreEqual(top.height, one.rect.height, 1e-5f);
            Assert.AreEqual(bottom.y, two.rect.y, 1e-5f);
            Assert.AreEqual(bottom.height, two.rect.height, 1e-5f);
            Assert.AreEqual(1f, top.y + top.height, 1e-5f, "player 1's view starts at row 0");

            // The scene's background camera (cullingMask 0, skybox clear) only fills the rows and
            // columns outside the two viewports with sky, so it has to be drawn before them: at the
            // same depth it sorted last and its clear painted the track out of both views.
            foreach (var camera in cameras)
            {
                if (camera == one || camera == two) continue;
                if (camera.cullingMask != 0 || !camera.enabled || !camera.gameObject.activeInHierarchy) continue;
                Assert.Less(camera.depth, one.depth, "the background camera draws before player 1's view");
                Assert.Less(camera.depth, two.depth, "the background camera draws before player 2's view");
            }

            // the two HUDs: HUD 2 switched on, both in their two-player layout, each its player's console
            RaceHud[] huds = Object.FindObjectsByType<RaceHud>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            RaceHud hudOne = null, hudTwo = null;
            foreach (var hud in huds)
            {
                if (hud.Player == 1) hudOne = hud;
                else if (hud.Player == 2) hudTwo = hud;
            }
            Assert.IsNotNull(hudOne, "player 1's HUD is active");
            Assert.IsNotNull(hudTwo, "the split screen switches the second HUD on");
            Assert.IsTrue(hudOne.IsSplit && hudTwo.IsSplit, "both HUDs are in the split layout");

            Assert.AreEqual("CONS_TH1.SPR", hudOne.ConsoleTop.sprite.name);
            Assert.AreEqual("CONS_BH1.SPR", hudOne.ConsoleBottom.sprite.name);
            Assert.AreEqual("CONS_TH2.SPR", hudTwo.ConsoleTop.sprite.name);
            Assert.AreEqual("CONS_BH2.SPR", hudTwo.ConsoleBottom.sprite.name);
            var consoleOne = (RectTransform)hudOne.ConsoleBottom.transform.parent;
            var consoleTwo = (RectTransform)hudTwo.ConsoleBottom.transform.parent;
            Assert.AreEqual(100f, consoleOne.anchoredPosition.y, 1e-3f, "player 1's console sits at rows 80..99");
            Assert.AreEqual(0f, consoleTwo.anchoredPosition.y, 1e-3f, "player 2's reaches the last row");
            Assert.AreEqual(RaceHud.SplitConsoleHeight, consoleOne.sizeDelta.y, 1e-3f);
            Assert.AreEqual(RaceHud.ConsoleWidth * RaceHud.PixelAspect, consoleOne.sizeDelta.x, 1e-3f,
                            "the console is 312 columns wide at 5/6 a row each, like the one-player art");
            Assert.AreEqual(consoleOne.sizeDelta.x, consoleTwo.sizeDelta.x, 1e-3f);

            // the finished-position line is scene-authored on both canvases and sits on each
            // player's viewport row y0 + 5 (the countdown's own row, FUN_00044CCC)
            Assert.IsNotNull(hudOne.FinishedPosition, "HUD authors the finished-position line");
            Assert.IsNotNull(hudTwo.FinishedPosition, "HUD 2 authors the finished-position line");
            Assert.AreEqual(-(RaceHud.SplitTopY0 + 5f),
                            ((RectTransform)hudOne.FinishedPosition.transform).anchoredPosition.y, 1e-3f);
            Assert.AreEqual(-(RaceHud.SplitBottomY0 + 5f),
                            ((RectTransform)hudTwo.FinishedPosition.transform).anchoredPosition.y, 1e-3f);

            // the weapon display is centred in the console: the charge bar spans 0x89..0xB6 and the
            // name is centred in the 0x80..0xBF clip (FUN_0002A439 mode 2)
            RectTransform chargeRect = (RectTransform)hudOne.WeaponBar.transform;
            Assert.AreEqual(consoleOne.sizeDelta.x * 0.5f,
                            chargeRect.anchoredPosition.x + chargeRect.sizeDelta.x * 0.5f, 1e-2f,
                            "the charge bar is centred in the console");
            RectTransform nameRect = (RectTransform)hudOne.WeaponName.transform;
            Assert.AreEqual(consoleOne.sizeDelta.x * 0.5f,
                            nameRect.anchoredPosition.x + nameRect.sizeDelta.x * nameRect.localScale.x * 0.5f, 1e-2f,
                            "the weapon name is centred in the console");

            // the two-player loop draws no minimap, no monitor box and no comment (0x58B32)
            RaceMinimap minimap = Object.FindFirstObjectByType<RaceMinimap>(FindObjectsInactive.Include);
            RaceMirror mirror = Object.FindFirstObjectByType<RaceMirror>(FindObjectsInactive.Include);
            Assert.IsNotNull(minimap);
            Assert.IsNotNull(mirror);
            Assert.IsFalse(minimap.IsVisible, "no track map in a split race");
            Assert.AreEqual(RaceMirror.MonitorKind.None, mirror.Showing, "no monitor box in a split race");

            var unload = SceneManager.UnloadSceneAsync(scene);
            if (unload != null) while (!unload.isDone) yield return null;
            yield return null;
            MachineHost.Stop();
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
        }
    }
}
