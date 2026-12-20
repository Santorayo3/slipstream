// The mode-4 chase view in a running race (docs/race-screen.md sections 3 and 4): the camera follows
// the machine's damped chase basis and clearance query, and the damage/speed jitter timer shifts the
// projection centre in the original viewport's units.
using System.Collections;
using NUnit.Framework;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace Slipstream.PlayMode.Tests
{
    public class RaceCameraPlayModeTests
    {
        [UnityTest]
        public IEnumerator ChaseViewAndViewportJitterFollowTheMachine()
        {
            var go = new GameObject("race camera playmode test");
            go.SetActive(false);
            var session = go.AddComponent<RaceSession>();
            session.Configure(RaceSession.DefaultTrackId, "", "racer0.art", "cars.mat", true);
            session.ConfigureSource(RaceBootMode.SingleRace, true);
            go.SetActive(true);

            var runner = session.Runner;
            Assert.IsNotNull(runner, "the session found a runner");

            float until = Time.realtimeSinceStartup + 60f;
            while (session.Source != RaceSource.Original && Time.realtimeSinceStartup < until)
            {
                runner.StepOnce();
                yield return null;
            }
            if (session.Source != RaceSource.Original)
            {
                Object.Destroy(go);
                Assert.Ignore("no original machine here: " + session.Status);
            }

            var cameraGo = new GameObject("chase test camera");
            var camera = cameraGo.AddComponent<Camera>();
            camera.fieldOfView = 68f;
            var chase = cameraGo.AddComponent<RaceCamera>();
            chase.Session = session;
            chase.Player = 1;
            cameraGo.SetActive(true);

            for (int i = 0; i < 240; i++) runner.StepOnce();
            session.Machine.TapKey(0x3C);          // F2: Chase Camera (player 1 column)
            for (int i = 0; i < 80 && chase.MachineViewIndex != (int)RaceViewMode.Chase; i++)
            {
                runner.StepOnce();
                yield return null;
            }
            Assert.AreEqual((int)RaceViewMode.Chase, chase.MachineViewIndex,
                            "F2 selected the machine's Chase Camera row");

            for (int i = 0; i < 6; i++)
            {
                runner.StepOnce();
                yield return null;
            }
            Vector3 position = cameraGo.transform.position;
            Assert.IsFalse(float.IsNaN(position.x) || float.IsInfinity(position.x), "chase position is finite");
            Assert.IsFalse(float.IsNaN(cameraGo.transform.rotation.x), "chase rotation is finite");

            bool shifted = false;
            for (int i = 0; i < 24 && !shifted; i++)
            {
                session.Machine.WriteWord((uint)RaceCamera.ViewportJitterAddressPlayer1,
                                          (ushort)RaceCamera.ViewportJitterMilliseconds);
                runner.StepOnce();
                yield return null;
                if (chase.ViewportJitterPixels == Vector2Int.zero) continue;
                yield return null;                  // OnPreCull applies the projection matrix
                Matrix4x4 p = camera.projectionMatrix;
                float expectedM02 = -2f * chase.ViewportJitterPixels.x / 312f;
                float expectedM12 = 2f * chase.ViewportJitterPixels.y / 159f;
                Assert.AreEqual(expectedM02, p.m02, 1e-4f);
                Assert.AreEqual(expectedM12, p.m12, 1e-4f);
                shifted = true;
            }
            Assert.IsTrue(shifted, "a non-zero jitter timer moved the viewport centre");

            Object.Destroy(cameraGo);
            Object.Destroy(go);
        }

        [UnityTest]
        public IEnumerator TheChaseBasisBlendsWithThePresentedFrameBracket()
        {
            var go = new GameObject("race camera chase blend test");
            go.SetActive(false);
            var session = go.AddComponent<RaceSession>();
            session.Configure(RaceSession.DefaultTrackId, "", "racer0.art", "cars.mat", true);
            session.ConfigureSource(RaceBootMode.SingleRace, true);
            go.SetActive(true);

            var runner = session.Runner;
            float until = Time.realtimeSinceStartup + 60f;
            while (session.Source != RaceSource.Original && Time.realtimeSinceStartup < until)
            {
                runner.StepOnce();
                yield return null;
            }
            if (session.Source != RaceSource.Original)
            {
                Object.Destroy(go);
                Assert.Ignore("no original machine here: " + session.Status);
            }

            var cameraGo = new GameObject("chase blend test camera");
            var camera = cameraGo.AddComponent<Camera>();
            camera.fieldOfView = 68f;
            var chase = cameraGo.AddComponent<RaceCamera>();
            chase.Session = session;
            chase.Player = 1;
            cameraGo.SetActive(true);

            runner.enabled = false;
            for (int i = 0; i < 300; i++) runner.StepOnce();
            session.Machine.TapKey(0x3C);          // F2: Chase Camera (player 1 column)
            for (int i = 0; i < 120 && chase.MachineViewIndex != (int)RaceViewMode.Chase; i++)
            {
                runner.StepOnce();
                yield return null;
            }
            Assert.AreEqual((int)RaceViewMode.Chase, chase.MachineViewIndex,
                            "F2 selected the machine's Chase Camera row");

            var keyboard = InputSystem.AddDevice<Keyboard>();
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Space));
            yield return null;
            yield return null;
            for (int i = 0; i < 600 && session.PlayerSpeedOf(1) < 200; i++)
            {
                runner.StepOnce();
                yield return new WaitForEndOfFrame();
            }

            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Space, Key.RightArrow));
            yield return null;
            Quaternion previous = cameraGo.transform.rotation;
            float maximumDelta = 0f;
            float totalDelta = 0f;
            for (int i = 0; i < 180; i++)
            {
                runner.StepOnce();
                yield return new WaitForEndOfFrame();
                Quaternion now = cameraGo.transform.rotation;
                float delta = Quaternion.Angle(previous, now);
                maximumDelta = Mathf.Max(maximumDelta, delta);
                totalDelta += delta;
                previous = now;
            }

            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            InputSystem.RemoveDevice(keyboard);
            Object.Destroy(cameraGo);
            Object.Destroy(go);

            Assert.Greater(totalDelta, 5f, "the chase camera turned with the steering craft");
            Assert.Less(maximumDelta, 2.5f,
                "the damped basis moves with the presented frame bracket instead of jumping a whole step");
        }
    }
}