// The mode-4 chase view in a running race (docs/race-screen.md sections 3 and 4): the camera follows
// the machine's damped chase basis and clearance query, and the damage/speed jitter timer shifts the
// projection centre in the original viewport's units.
using System.Collections;
using NUnit.Framework;
using Slipstream.Content;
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

        static int ReadInt32(OriginalMachine machine, int address)
        {
            byte[] word = new byte[4];
            Assert.IsTrue(machine.Read((uint)address, word, 4), "read " + address.ToString("x"));
            return word[0] | (word[1] << 8) | (word[2] << 16) | (word[3] << 24);
        }

        [UnityTest]
        public IEnumerator TheExternalCameraKeysMoveTheMachinesCamera()
        {
            // FUN_00044FB4 tests the guest's key table with FUN_00020514 (bit 1, the held bit), so
            // the port's held keys go through the machine's own keyboard path (OriginalMachine.HoldKey
            // -> slip_hold_key) and the machine does the zoom, the clearance clamp and the basis
            // turn itself.  Numpad + / - move the distance [0x4517D], Insert turns the basis [0x4516B].
            var go = new GameObject("race camera external keys test");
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

            var cameraGo = new GameObject("external keys test camera");
            cameraGo.AddComponent<Camera>();
            var chase = cameraGo.AddComponent<RaceCamera>();
            chase.Session = session;
            chase.Player = 1;
            cameraGo.SetActive(true);

            runner.enabled = false;
            for (int i = 0; i < 240; i++) runner.StepOnce();
            session.Machine.TapKey(0x3F);          // F5: External Camera (player 1 column)
            for (int i = 0; i < 120 && chase.MachineViewIndex != (int)RaceViewMode.External; i++)
            {
                runner.StepOnce();
                yield return null;
            }
            Assert.AreEqual((int)RaceViewMode.External, chase.MachineViewIndex,
                            "F5 selected the machine's External Camera row");
            for (int i = 0; i < 6; i++)
            {
                runner.StepOnce();
                yield return new WaitForEndOfFrame();
            }

            var keyboard = InputSystem.AddDevice<Keyboard>();
            yield return null;
            int distance0 = ReadInt32(session.Machine, RaceCamera.ExternalDistanceAddress);

            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.NumpadPlus));
            yield return null;
            for (int i = 0; i < 60; i++)
            {
                runner.StepOnce();
                yield return new WaitForEndOfFrame();
            }
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            int distance1 = ReadInt32(session.Machine, RaceCamera.ExternalDistanceAddress);
            Assert.Less(distance1, distance0, "holding numpad + moved the external camera closer");

            for (int i = 0; i < 12; i++)
            {
                runner.StepOnce();
                yield return new WaitForEndOfFrame();
            }
            Assert.AreEqual(distance1, ReadInt32(session.Machine, RaceCamera.ExternalDistanceAddress),
                            "releasing the key stops the zoom");

            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.NumpadMinus));
            yield return null;
            for (int i = 0; i < 60; i++)
            {
                runner.StepOnce();
                yield return new WaitForEndOfFrame();
            }
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            int distance2 = ReadInt32(session.Machine, RaceCamera.ExternalDistanceAddress);
            Assert.Greater(distance2, distance1, "holding numpad - moved the external camera further away");

            byte[] basis0 = new byte[18];
            Assert.IsTrue(session.Machine.Read((uint)RaceCamera.ExternalBasisAddress, basis0, 18));
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Insert));
            yield return null;
            for (int i = 0; i < 60; i++)
            {
                runner.StepOnce();
                yield return new WaitForEndOfFrame();
            }
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            byte[] basis1 = new byte[18];
            Assert.IsTrue(session.Machine.Read((uint)RaceCamera.ExternalBasisAddress, basis1, 18));
            CollectionAssert.AreNotEqual(basis0, basis1, "holding Insert turned the external camera's basis");

            InputSystem.RemoveDevice(keyboard);
            Object.Destroy(cameraGo);
            Object.Destroy(go);
        }

        [UnityTest]
        public IEnumerator TheTvCameraUsesTheStationTheMachineChose()
        {
            // FUN_00045196 picks the station with its cell test (FUN_00036669), its line-of-sight
            // callback (0x140B2), the previous-station fallback and the [0x430EC]/[0x430F0]/[0x45340]
            // hysteresis, and leaves it in [0x430F4]; the port's TV camera sits at that station.
            var go = new GameObject("race camera tv station test");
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

            var cameraGo = new GameObject("tv station test camera");
            cameraGo.AddComponent<Camera>();
            var chase = cameraGo.AddComponent<RaceCamera>();
            chase.Session = session;
            chase.Player = 1;
            cameraGo.SetActive(true);

            runner.enabled = false;
            for (int i = 0; i < 240; i++) runner.StepOnce();
            session.Machine.TapKey(0x3E);          // F4: TV Camera (player 1 column)
            for (int i = 0; i < 120 && chase.MachineViewIndex != (int)RaceViewMode.Television; i++)
            {
                runner.StepOnce();
                yield return null;
            }
            Assert.AreEqual((int)RaceViewMode.Television, chase.MachineViewIndex,
                            "F4 selected the machine's TV Camera row");
            for (int i = 0; i < 6; i++)
            {
                runner.StepOnce();
                yield return new WaitForEndOfFrame();
            }

            int pointer = ReadInt32(session.Machine, RaceCamera.TvStationAddress);
            int stationIndex = RaceCamera.StationIndexFromPointer(pointer);
            Assert.GreaterOrEqual(stationIndex, 0, "FUN_00045196 left a station pointer in [0x430F4]");
            Assert.AreEqual(stationIndex, chase.TvStationIndex, "the camera used the machine's station");
            CameraStation station = session.Cameras.Stations[stationIndex];
            Vector3 expected = new Vector3(station.X, station.Y, station.Z);
            Assert.AreEqual(expected.x, cameraGo.transform.position.x, 1e-3f);
            Assert.AreEqual(expected.y, cameraGo.transform.position.y, 1e-3f);
            Assert.AreEqual(expected.z, cameraGo.transform.position.z, 1e-3f);

            Assert.AreEqual(-1, RaceCamera.StationIndexFromPointer(-1), "the -1 before the first TV frame is no station");
            Assert.AreEqual(0, RaceCamera.StationIndexFromPointer(RaceCamera.StationArrayAddress));
            Assert.AreEqual(CameraFile.StationCount - 1,
                            RaceCamera.StationIndexFromPointer(
                                RaceCamera.StationArrayAddress + (CameraFile.StationCount - 1) * CameraFile.StationBytes));
            Assert.AreEqual(-1, RaceCamera.StationIndexFromPointer(
                                RaceCamera.StationArrayAddress + CameraFile.Bytes), "past the 60 records");
            Assert.AreEqual(-1, RaceCamera.StationIndexFromPointer(
                                RaceCamera.StationArrayAddress + 1), "not on a record boundary");

            Object.Destroy(cameraGo);
            Object.Destroy(go);
        }
    }
}