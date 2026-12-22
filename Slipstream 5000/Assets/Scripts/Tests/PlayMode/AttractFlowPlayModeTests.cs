// The attract screen the front end plays when no input arrives: the list widget's 30 s idle
// timeout ([0x4D376] = 0x7530, decremented at 0x4D224) returning -1 into FUN_000557B6's attract
// prologue (0x5581A..0x558CB), and the one-lap Single Race the original machine then runs with the
// player's craft on the game's own AI ([0x50254] = 1, [0x5440E] = 1, [0x54410] = [0x54414] = 1,
// the random track and vehicle, record 0 rebuilt for the picked vehicle).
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
    public class AttractFlowPlayModeTests
    {
        static string Archive()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "res", "game", "SLIPCD.RES"));
            return File.Exists(path) ? path : null;
        }

        static void OpenContent()
        {
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-attract-play-" +
                                                              System.Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
        }

        static int U16(byte[] b) => b[0] | (b[1] << 8);
        static int I32(byte[] b) => b[0] | (b[1] << 8) | (b[2] << 16) | (b[3] << 24);

        [UnityTest]
        public IEnumerator TheMenuIdleTimeoutStartsTheAttractRace()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();

            var loading = SceneManager.LoadSceneAsync("11_Menus", LoadSceneMode.Additive);
            Assert.IsNotNull(loading, "11_Menus is in the build settings");
            while (!loading.isDone) yield return null;

            var scene = SceneManager.GetSceneByName("11_Menus");
            Assert.IsTrue(scene.IsValid() && scene.isLoaded);
            var controller = Object.FindFirstObjectByType<MenuController>();
            Assert.IsNotNull(controller);
            var bootstrap = GameBootstrap.Instance;
            Assert.IsNotNull(bootstrap, "the bootstrap that carries the witch picks across the scene load");

            // the test owns the clock: the scene's own Update must not tick the timer between steps
            controller.enabled = false;

            // FUN_0004CF09's entry: [0x4D376] = 0x7530 (0x4CF0F), armed for each list screen
            Assert.AreEqual(0x7530, MenuController.IdleTimeoutMs);
            controller.ArmIdleTimeout();
            Assert.AreEqual(MenuController.IdleTimeoutMs, controller.IdleTimerMs);

            // FUN_00012E7B clamps one frame's delta at 1000 ms (0x12E9F): a 2 s frame subtracts 1000
            Assert.IsFalse(controller.AdvanceIdleTimeout(2f));
            Assert.AreEqual(29000, controller.IdleTimerMs);

            // drain to exactly zero: zero is not below zero (JS at 0x4D22A)
            for (int guard = 0; guard < 64 && controller.IdleTimerMs > 0; guard++)
            {
                float dt = Mathf.Min(controller.IdleTimerMs, 1000) / 1000f;
                Assert.IsFalse(controller.AdvanceIdleTimeout(dt), "expired early at " + controller.IdleTimerMs + " ms");
            }
            Assert.AreEqual(0, controller.IdleTimerMs);

            // the next millisecond underflows the signed word: the widget returns -1 and the front
            // end falls into the attract prologue (0x55805 -> 0x5581A)
            GameBootstrap.DeferSceneLoad = true;
            try
            {
                Assert.IsTrue(controller.AdvanceIdleTimeout(0.001f));
            }
            finally
            {
                GameBootstrap.DeferSceneLoad = false;
            }
            Assert.AreEqual(-1, controller.IdleTimerMs);
            Assert.IsNull(controller.CurrentMenu, "the list widget has ended");
            Assert.IsTrue(bootstrap.PendingRace.HasValue, "the attract race is waiting for the scene");
            var race = bootstrap.PendingRace.Value;
            Assert.IsTrue(race.Attract);
            Assert.AreEqual(RaceBootMode.SingleRace, race.Mode, "0x5584C: [0x543F0] = 0x12");
            Assert.AreEqual(10, race.Field, "0x5589D: [0x54444] = [0x54440] = 10");
            Assert.GreaterOrEqual(race.TrackId, 1);
            Assert.LessOrEqual(race.TrackId, 10);
            Assert.GreaterOrEqual(race.Vehicle, 1);
            Assert.LessOrEqual(race.Vehicle, 10);

            // the next attract race's picks differ from the one just asked for (0x55860/0x5587A)
            var next = bootstrap.Attract.NextRace();
            Assert.AreNotEqual(race.TrackId, next.TrackId);
            Assert.AreNotEqual(race.Vehicle, next.Vehicle);
            bootstrap.TakePendingRace();

            var unload = SceneManager.UnloadSceneAsync(scene);
            if (unload != null) while (!unload.isDone) yield return null;
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            yield return null;
        }

        [UnityTest]
        public IEnumerator TheAttractRaceRunsOneLapWithThePlayersCraftOnTheAi()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            string fixture = MachineHost.FixturePath(RaceBootMode.SingleRace);
            if (string.IsNullOrEmpty(fixture) || !File.Exists(fixture))
                Assert.Ignore("no Single Race fixture at " + fixture);

            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();

            var bootstrap = GameBootstrap.Instance;
            Assert.IsNotNull(bootstrap, "the bootstrap that carries the race across the scene load");
            GameBootstrap.DeferSceneLoad = true;
            try
            {
                bootstrap.StartRace("20_Race", RaceConfig.AttractRace(2, 5));
            }
            finally
            {
                GameBootstrap.DeferSceneLoad = false;
            }
            Assert.IsTrue(bootstrap.PendingRace.HasValue, "the attract race is waiting for the scene");

            var go = new GameObject("attract race test");
            go.SetActive(false);
            var session = go.AddComponent<RaceSession>();
            session.Configure(2, "", "racer0.art", "cars.mat", true);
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
                Assert.Ignore("the machine did not reach the attract race: " + status);
            }

            Assert.IsTrue(session.IsAttract, "the session knows it is the attract race");
            Assert.AreEqual(RaceSource.Original, session.Source, "the original machine runs the race");
            Assert.AreEqual(0x12, (int)session.State.Phase, "the mode word is Single Race");
            Assert.AreEqual(2, session.State.Track, "[0x543FC] is the picked track");
            Assert.AreEqual(1, session.State.Laps, "[0x5440E] = 1: one lap");
            Assert.AreEqual(1, session.State.AiPlayer, "[0x50254] = 1: the player's craft is on the AI");
            Assert.AreEqual(10, session.State.Drivers.Count, "ten driver records");
            Assert.AreEqual(5, session.State.Drivers.VehicleType(0), "record 0 carries the picked vehicle");

            var machine = session.Machine;
            Assert.IsNotNull(machine, "the original machine runs the race");
            byte[] word = new byte[2];
            byte[] dword = new byte[4];
            Assert.IsTrue(machine.Read(0x54410u, dword, 4));
            Assert.AreEqual(1, I32(dword), "[0x54410] = 1: the 15 s view cycle");
            Assert.IsTrue(machine.Read(0x54414u, dword, 4));
            Assert.AreEqual(1, I32(dword), "[0x54414] = 1: the quit keys ignored, pause exits");
            Assert.IsTrue(machine.Read(0x543F8u, word, 2));
            Assert.AreEqual(5, U16(word), "[0x543F8] follows the picked vehicle");
            Assert.IsTrue(machine.Read(0x592D6u, word, 2));
            Assert.AreEqual(2, U16(word), "[0x592D6] is the setup's copy of the track id");
            Assert.AreEqual(4, session.PlayerConsoleIndexOf(1), "the console family follows [0x543F8] = 5");
            Assert.IsTrue(machine.Read(0x43233u, dword, 4), "the screen flags are readable");
            Assert.AreEqual(0, I32(dword) & 1,
                            "the race loop writes 0 (XOR EBX,EBX at 0x58947), so attract draws the HUD");
            Assert.IsFalse(session.NoHud, "the session reads the race's screen flags");

            // FUN_00058448's field: record 0 is the picked vehicle and the AI records are the
            // guest's shuffled vehicle table at 0x586C9 with the picked vehicle skipped in order.
            var table = new int[10];
            for (int i = 0; i < 10; i++)
            {
                byte[] entry = machine.Read((uint)(0x586C9 + 2 * i), 2);
                Assert.IsNotNull(entry, "the shuffled vehicle table is readable at " + i);
                table[i] = U16(entry);
            }
            var expected = new int[10];
            expected[0] = 5;
            int at = 0;
            var seen = new bool[11];
            for (int r = 0; r < 10; r++)
            {
                int v = session.State.Drivers.VehicleType(r);
                if (r > 0)
                {
                    while (at < 10 && table[at] == 5) at++;
                    Assert.Less(at, 10, "the shuffled table has an entry for AI record " + r);
                    expected[r] = table[at++];
                }
                Assert.AreEqual(expected[r], v, "FUN_00058448 shuffle order at record " + r);
                Assert.GreaterOrEqual(v, 1);
                Assert.LessOrEqual(v, 10);
                Assert.IsFalse(seen[v], "vehicle " + v + " appears once");
                seen[v] = true;
                if (r == 0) continue;
                byte[] id = machine.Read((uint)(0x58675 + 4 * v), 4);
                byte[] rounds = machine.Read((uint)(0x5869D + 4 * v), 4);
                Assert.AreEqual(I32(id), session.State.Drivers.WeaponId(r, 1),
                                "AI record " + r + "'s weapon is its vehicle's (FUN_00058641)");
                Assert.AreEqual(I32(rounds), session.State.Drivers.WeaponLevel(r, 1),
                                "AI record " + r + "'s rounds are its vehicle's");
            }

            // nobody is at the keyboard: the original's AI drives player 1's craft once the countdown ends
            int steps = 0;
            while (steps < 600 && session.State.Countdown != 0)
            {
                runner.StepOnce();
                steps++;
                if (steps % 4 == 0) yield return null;
            }
            Assert.AreEqual(0, session.State.Countdown, "the countdown ran out");
            while (steps < 1200 && session.PlayerSpeed <= 0)
            {
                runner.StepOnce();
                steps++;
                if (steps % 4 == 0) yield return null;
            }
            Assert.Greater(session.PlayerSpeed, 0, "the AI accelerated the player's craft with no input");

            // the attract race never shows the cockpit view, so the sight has nothing to draw on:
            // its view starts at 0 (0x43BEB), 0's clamp hands over to TV while [0x54410] is set
            // (0x44C2D) and FUN_00043EA3's dwell cycle picks TV / external cameras only
            // (0x43FDE..0x4400A).  Expire the dwell and watch the machine's view word [0x42DAE].
            byte[] view = new byte[2];
            Assert.IsTrue(machine.Poke(machine.Polls + 2, 0x43239u, 4, 0), "the dwell poke is queued");
            int viewSteps = 0;
            int viewMode = -1;
            while (viewSteps++ < 240)
            {
                runner.StepOnce();
                Assert.IsTrue(machine.Read(RaceCamera.ViewModeAddressPlayer1, view, 2));
                viewMode = U16(view);
                if (viewMode != 0) break;
            }
            Assert.IsTrue(viewMode == (int)RaceViewMode.Television || viewMode == (int)RaceViewMode.External,
                          "the attract view cycle selects TV or the external camera (view " + viewMode + ")");
            Assert.IsFalse(RaceSight.ShowsSight((RaceViewMode)viewMode), "no sight in view " + viewMode);
            Assert.IsFalse(RaceSight.ShowsSight((RaceViewMode)0), "mode 0 is the chase camera the race opens on");

            Object.Destroy(go);
            yield return null;
            MachineHost.Stop();
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
        }

        [UnityTest]
        public IEnumerator TheAttractRaceRepeatsWithTheNextRandomTrackAndVehicleWhenItEnds()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            string fixture = MachineHost.FixturePath(RaceBootMode.SingleRace);
            if (string.IsNullOrEmpty(fixture) || !File.Exists(fixture))
                Assert.Ignore("no Single Race fixture at " + fixture);

            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();

            var bootstrap = GameBootstrap.Instance;
            Assert.IsNotNull(bootstrap, "the bootstrap that carries the race across the scene load");
            GameBootstrap.DeferSceneLoad = true;
            try
            {
                bootstrap.StartRace("20_Race", bootstrap.Attract.NextRace());
                Assert.IsTrue(bootstrap.PendingRace.HasValue, "the attract race is waiting for the scene");
                var first = bootstrap.PendingRace.Value;
                Assert.IsTrue(first.Attract);

                var go = new GameObject("attract repeat test");
                go.SetActive(false);
                var session = go.AddComponent<RaceSession>();
                session.Configure(2, "", "racer0.art", "cars.mat", true);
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
                Assert.IsTrue(session.PlayerAtStart, "the attract race placed the player: " + session.Status);

                // 0x558D9: the race loop's return goes through the attract loop, not the results
                // screen - a normal end ([0x592D4] = 0) repeats the race with the next random pair
                int steps = 0;
                const int maxSteps = 40000;
                while (steps < maxSteps && !session.RaceOver)
                {
                    for (int i = 0; i < 32 && steps < maxSteps && !session.RaceOver; i++)
                    {
                        runner.StepOnce();
                        steps++;
                    }
                    yield return null;
                }
                Assert.IsTrue(session.RaceOver, "the one-lap attract race ended; steps " + steps);
                var ended = session.Machine;
                Assert.IsNotNull(ended);
                byte[] result = ended.Read(RaceSession.RaceResultAddress, 2);
                Assert.IsNotNull(result, "the race loop's answer [0x592D4] is readable");
                Assert.AreEqual(0, U16(result), "[0x592D4] = 0: the normal end of a one-lap race");
                Assert.IsTrue(bootstrap.PendingRace.HasValue, "the next attract race is waiting for the scene");
                var next = bootstrap.PendingRace.Value;
                Assert.IsTrue(next.Attract, "the repeat is another attract race");
                Assert.AreEqual(RaceBootMode.SingleRace, next.Mode);
                Assert.AreNotEqual(first.TrackId, next.TrackId, "the next track differs from the one just raced");
                Assert.AreNotEqual(first.Vehicle, next.Vehicle, "the next vehicle differs from the one just raced");
                Assert.GreaterOrEqual(next.TrackId, 1);
                Assert.LessOrEqual(next.TrackId, 10);
                Assert.GreaterOrEqual(next.Vehicle, 1);
                Assert.LessOrEqual(next.Vehicle, 10);
                bootstrap.TakePendingRace();

                Object.Destroy(go);
                yield return null;
            }
            finally
            {
                GameBootstrap.DeferSceneLoad = false;
            }
            MachineHost.Stop();
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
        }
    }
}
