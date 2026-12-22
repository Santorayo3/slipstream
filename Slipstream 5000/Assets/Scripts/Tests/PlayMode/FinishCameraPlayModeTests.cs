// The finished-position camera (FUN_00044CCC, view mode 2) on the original machine and the
// scene-authored HUD line, in the authored 20_Race scene.  The machine decides when the view
// changes: FUN_000441E2 writes [0x42DAE] = 2 when the player's record finishes (0x5A69A); the
// port reads that word once per original frame.  The finish rule needs one start/finish slot
// crossing with the lap counter at the lap limit, so the test drives the player's craft with the
// original's own AI ([0x50254]) and sets the record's lap counter (+0x20) to the race's limit;
// the crossing then runs the original's 0x5A676 finish block itself.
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
    public class RaceSceneFinishCameraPlayModeTests
    {
        static string Archive()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "res", "game", "SLIPCD.RES"));
            return File.Exists(path) ? path : null;
        }

        static void OpenContent()
        {
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-finish-camera-" +
                                                              System.Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
        }

        static void PublishSingleRace()
        {
            var bootstrap = GameBootstrap.Instance;
            Assert.IsNotNull(bootstrap, "the bootstrap that carries the race across the scene load");
            GameBootstrap.DeferSceneLoad = true;
            try
            {
                bootstrap.StartRace("20_Race", RaceConfig.Track(RaceBootMode.SingleRace, RaceSession.DefaultTrackId));
            }
            finally
            {
                GameBootstrap.DeferSceneLoad = false;
            }
            Assert.IsTrue(bootstrap.PendingRace.HasValue, "the race is waiting for the scene");
        }

        static int U16(byte[] b) => b[0] | (b[1] << 8);

        [UnityTest]
        public IEnumerator TheFinishedPositionCameraAndLineFollowTheMachinesViewIndex()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            string fixture = MachineHost.FixturePath(RaceBootMode.SingleRace);
            if (string.IsNullOrEmpty(fixture) || !File.Exists(fixture))
                Assert.Ignore("no Single Race fixture at " + fixture);

            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();
            PublishSingleRace();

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
            Assert.IsFalse(session.IsSplitScreen);

            var runner = session.Runner;
            Assert.IsNotNull(runner);
            float until = Time.realtimeSinceStartup + 300f;
            while (!session.PlayerAtStart && Time.realtimeSinceStartup < until)
            {
                runner.StepOnce();
                yield return null;
            }
            if (!session.PlayerAtStart) Assert.Fail("the race did not place the player: " + session.Status);
            yield return null;

            RaceCamera camera = null;
            RaceHud hud = null;
            foreach (var rc in Object.FindObjectsByType<RaceCamera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (rc.Player == 1) camera = rc;
            foreach (var h in Object.FindObjectsByType<RaceHud>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (h.Player == 1) hud = h;
            Assert.IsNotNull(camera, "player 1's camera is in the scene");
            Assert.IsNotNull(hud, "player 1's HUD is in the scene");
            Assert.IsNotNull(hud.FinishedPosition, "the scene authors the finished-position line");
            Assert.IsNotNull(session.Cameras, "the track's .CAM stations are loaded");

            var machine = session.Machine;
            Assert.IsNotNull(machine, "the original machine runs the race");
            int record = session.PlayerRecordOf(1);
            Assert.GreaterOrEqual(record, 0);

            // the no-text-HUD flag [0x43233] bit 0: hides the text HUD and gauges, keeps the console
            Assert.IsTrue(machine.Poke(machine.Polls, RaceSession.ScreenFlagsAddress, 4, 1));
            for (int wait = 0; wait < 20 && !session.NoHud; wait++)
            {
                runner.StepOnce();
                yield return null;
                yield return new WaitForEndOfFrame();
            }
            Assert.IsTrue(session.NoHud, "the session reads the flag");
            Assert.IsFalse(hud.Clock.gameObject.activeSelf, "the no-HUD flag hides the clock");
            Assert.IsFalse(hud.BarEngine.gameObject.activeSelf, "the no-HUD flag hides the damage bars");
            Assert.IsFalse(hud.WeaponName.gameObject.activeSelf, "the no-HUD flag hides the weapon display");
            Assert.IsTrue(hud.ConsoleTop.gameObject.activeSelf, "the no-HUD flag keeps the console art");
            Assert.IsTrue(machine.Poke(machine.Polls, RaceSession.ScreenFlagsAddress, 4, 0));
            for (int wait = 0; wait < 20 && session.NoHud; wait++)
            {
                runner.StepOnce();
                yield return null;
                yield return new WaitForEndOfFrame();
            }
            Assert.IsFalse(session.NoHud, "clearing the flag restores the HUD");
            Assert.IsTrue(hud.Clock.gameObject.activeSelf, "the clock is shown again");
            Assert.IsTrue(hud.BarEngine.gameObject.activeSelf, "the bars are shown again");
            Assert.IsTrue(hud.WeaponName.gameObject.activeSelf, "the weapon display is shown again");

            // the original's AI drives the player's craft, and the lap counter (+0x20) starts at the
            // race's own lap limit so the next start/finish crossing completes the last lap
            Assert.IsTrue(machine.Poke(machine.Polls, MachineHost.AiPlayerAddress, 2, 1));
            int lapCounter = record * 0x4E + 0x20;
            Assert.IsTrue(machine.Poke(machine.Polls, (uint)(0x54446 + lapCounter), 2, 6),
                          "the lap-counter poke is queued");

            byte[] viewWord = new byte[2];
            int steps = 0;
            const int maxSteps = 6000;
            while (steps < maxSteps && !session.RaceOver)
            {
                runner.StepOnce();
                steps++;
                if (steps % 4 == 0) yield return null;
                if (machine.Read(RaceCamera.ViewModeAddressPlayer1, viewWord, 2) &&
                    U16(viewWord) == RaceCamera.FinishedViewIndex)
                    break;
            }
            Assert.AreEqual(RaceCamera.FinishedViewIndex,
                            machine.Read(RaceCamera.ViewModeAddressPlayer1, viewWord, 2) ? U16(viewWord) : -1,
                            "the original's finish handover wrote [0x42DAE] = 2");
            Assert.IsFalse(session.RaceOver, "the 5 s run-out has not elapsed yet");

            // one full Update so RaceHud and RaceCamera see the view index read, then read both at
            // the end of that frame (after the session and camera LateUpdates)
            yield return null;
            yield return new WaitForEndOfFrame();

            Assert.AreEqual(RaceViewMode.FinishedPosition, camera.Mode,
                            "the finished-position camera wins while the machine's index is 2");
            Assert.IsTrue(camera.IsTranscribed, "mode 2 is transcribed");
            Assert.IsTrue(session.OwnCraftShown, "the player's own craft is drawn for the station view");

            // the camera sits at the .CAM station nearest to the craft's 16.16 position and aims at it
            Vector3 craft = session.PlayerWorld(1);
            int rawX = Mathf.RoundToInt(craft.x * 65536f);
            int rawY = Mathf.RoundToInt(craft.y * 65536f);
            int rawZ = Mathf.RoundToInt(craft.z * 65536f);
            CameraStation station = session.Cameras.Nearest(rawX, rawY, rawZ);
            Vector3 stationWorld = new Vector3(station.X, station.Y, station.Z);
            Assert.Less((camera.transform.position - stationWorld).magnitude, 0.01f,
                        "the camera is at station #" + station.Index);
            Vector3 toCraft = craft - camera.transform.position;
            Assert.Less(Vector3.Angle(camera.transform.forward, toCraft), 2f,
                        "the camera aims at the craft");
            Assert.Less(Mathf.Abs(camera.transform.right.y), 0.01f,
                        "column 0 is horizontal (the station does not roll)");

            // the line: "Finished Position N" with N = the record's rank (& 0x7FFF)
            int rank = session.State.Drivers.Rank(record) & 0x7fff;
            Assert.GreaterOrEqual(rank, 1);
            Assert.IsTrue(hud.FinishedPosition.gameObject.activeSelf, "the finished-position line is shown");
            Assert.AreEqual("Finished Position " + rank, hud.FinishedPosition.text);

            // FUN_00044CCC does not call FUN_000453B8: the HUD text is hidden, the console stays
            Assert.IsFalse(hud.Clock.gameObject.activeSelf, "the clock is hidden");
            Assert.IsFalse(hud.BestLap.gameObject.activeSelf, "the lap-time line is hidden");
            Assert.IsFalse(hud.Lap.gameObject.activeSelf, "the lap number is hidden");
            Assert.IsFalse(hud.Speed.gameObject.activeSelf, "the speed is hidden");
            Assert.IsFalse(hud.Rank.gameObject.activeSelf, "the rank sprite is hidden");
            Assert.IsFalse(hud.Countdown.gameObject.activeSelf, "the countdown is hidden");
            Assert.IsNotNull(hud.ConsoleTop);
            Assert.IsTrue(hud.ConsoleTop.gameObject.activeSelf, "the console compositor's art stays");

            // the original's 5 000 ms run-out ends the race and the port shows the results screen
            while (!session.RaceOver && steps < maxSteps)
            {
                runner.StepOnce();
                steps++;
                if (steps % 4 == 0) yield return null;
            }
            Assert.IsTrue(session.RaceOver, "the race loop returned after the run-out");
            yield return null;
            Assert.IsNotNull(session.Results, "the scene's results screen");
            Assert.IsTrue(session.Results.IsOpen, "the results screen is shown after the run-out");
            // the results screen starts the win/lose music on the persistent bootstrap; stop it so
            // the next test's frame timing is its own
            if (GameBootstrap.Instance != null && GameBootstrap.Instance.Music != null)
                GameBootstrap.Instance.Music.Stop();

            var unload = SceneManager.UnloadSceneAsync(scene);
            if (unload != null) while (!unload.isDone) yield return null;
            yield return null;
            MachineHost.Stop();
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
        }
    }
}
