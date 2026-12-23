// The two control records drive the sampler: two gamepads/joysticks are separate ports,
// the keyboard record uses the original scan codes, and Reverse Accelerator inverts bit 0.
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace Slipstream.PlayMode.Tests
{
    public class InputPlayModeTests
    {
        readonly List<InputDevice> _disabled = new List<InputDevice>();
        readonly List<InputDevice> _added = new List<InputDevice>();
        GameObject _host;

        static bool IsJoystickDevice(InputDevice device) => device is Gamepad || device is Joystick;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            foreach (var device in InputSystem.devices)
            {
                if (!IsJoystickDevice(device) || !device.enabled) continue;
                InputSystem.DisableDevice(device);
                _disabled.Add(device);
            }
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_host != null) Object.Destroy(_host);
            foreach (var device in _added)
                if (device != null && device.added) InputSystem.RemoveDevice(device);
            _added.Clear();
            foreach (var device in _disabled)
                if (device != null && device.added) InputSystem.EnableDevice(device);
            _disabled.Clear();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            yield return null;
        }

        InputRouter MakeRouter(ConfigurationSettings settings)
        {
            ConfigurationSettings.Use(settings);
            _host = new GameObject("InputRouter test");
            return _host.AddComponent<InputRouter>();
        }

        [UnityTest]
        public IEnumerator TwoGamepadsDriveBothPlayersThroughTheirBindingRecords()
        {
            var settings = ConfigurationSettings.Defaults();
            settings.controls1.scheme = ControlBinding.SchemeJoystick1;
            settings.controls1.accel = ControlBinding.CodeJ1B1;
            settings.controls1.fire = ControlBinding.CodeJ1B2;
            settings.controls1.select = 0x1F;
            settings.controls2.scheme = ControlBinding.SchemeJoystick2;
            settings.controls2.accel = ControlBinding.CodeJ2B1;
            settings.controls2.fire = ControlBinding.CodeJ2B2;
            settings.controls2.select = 0x2C;

            var router = MakeRouter(settings);
            var gamepad1 = InputSystem.AddDevice<Gamepad>();
            var gamepad2 = InputSystem.AddDevice<Gamepad>();
            _added.Add(gamepad1);
            _added.Add(gamepad2);
            yield return null;

            Assert.AreEqual(2, InputRouter.JoystickCount, "the port exposes two gamepads/joysticks");
            Assert.AreSame(gamepad1, InputRouter.JoystickDevice(0));
            Assert.AreSame(gamepad2, InputRouter.JoystickDevice(1));

            InputSystem.QueueStateEvent(gamepad1,
                new GamepadState { leftStick = new Vector2(1f, 0f) }
                    .WithButton(GamepadButton.South));
            InputSystem.QueueStateEvent(gamepad2,
                new GamepadState { leftStick = new Vector2(-1f, 0f) }
                    .WithButton(GamepadButton.East));
            yield return null;

            var p1 = router.Sample();
            Assert.AreEqual(GameplayConstants.AxisFullScale, p1.Yaw, "joystick 1's X axis is yaw");
            Assert.AreEqual(0, p1.Pitch);
            Assert.IsTrue(p1.IsDown(GameplayConstants.ButtonThrottle), "J1B1 is the throttle");
            Assert.IsFalse(p1.IsDown(GameplayConstants.ButtonFire), "J1B2 is not pressed");
            Assert.IsFalse(p1.IsDown(GameplayConstants.ButtonPause), "only Escape/start pauses");

            var p2 = router.SampleSecond();
            Assert.AreEqual(-GameplayConstants.AxisFullScale, p2.Yaw, "joystick 2's X axis is player 2's yaw");
            Assert.AreEqual(0, p2.Pitch);
            Assert.IsFalse(p2.IsDown(GameplayConstants.ButtonThrottle), "J2B1 is not pressed");
            Assert.IsTrue(p2.IsDown(GameplayConstants.ButtonFire), "J2B2 is player 2's fire");
            Assert.IsFalse(p2.IsDown(GameplayConstants.ButtonPause), "player 2 has no pause bit");

            InputSystem.QueueStateEvent(gamepad2,
                new GamepadState { leftStick = new Vector2(0f, 1f) });
            yield return null;
            p2 = router.SampleSecond();
            Assert.AreEqual(0, p2.Yaw);
            Assert.AreEqual(GameplayConstants.AxisFullScale, p2.Pitch, "joystick 2's Y axis is player 2's pitch");

            // Reverse Accelerator (0x493E8) XORs bit 0 of each player's returned buttons.
            settings.reverseAccelerator = true;
            InputSystem.QueueStateEvent(gamepad1,
                new GamepadState { leftStick = Vector2.zero });
            InputSystem.QueueStateEvent(gamepad2,
                new GamepadState { leftStick = Vector2.zero });
            yield return null;
            p1 = router.Sample();
            p2 = router.SampleSecond();
            Assert.IsTrue(p1.IsDown(GameplayConstants.ButtonThrottle),
                          "with Reverse Accelerator on, bit 0 is set when the button is up");
            Assert.IsTrue(p2.IsDown(GameplayConstants.ButtonThrottle));
        }

        [UnityTest]
        public IEnumerator GamepadFaceButtonsB1ToB4AndShouldersAndTriggersCanBeBound()
        {
            var settings = ConfigurationSettings.Defaults();
            settings.controls1.scheme = ControlBinding.SchemeJoystick1;
            settings.controls1.accel = ControlBinding.CodeJ1B1;
            settings.controls1.fire = ControlBinding.CodeJ1B3;
            settings.controls1.select = ControlBinding.CodeJ1B4;
            settings.controls2.scheme = ControlBinding.SchemeJoystick2;
            settings.controls2.accel = ControlBinding.CodeJ2B1;
            settings.controls2.fire = ControlBinding.CodeJ2B2;
            settings.controls2.select = ControlBinding.CodeJ2B3;
            var router = MakeRouter(settings);

            var gamepad1 = InputSystem.AddDevice<Gamepad>();
            var gamepad2 = InputSystem.AddDevice<Gamepad>();
            _added.Add(gamepad1);
            _added.Add(gamepad2);
            yield return null;

            InputSystem.QueueStateEvent(gamepad1,
                new GamepadState()
                    .WithButton(GamepadButton.South)
                    .WithButton(GamepadButton.East)
                    .WithButton(GamepadButton.West)
                    .WithButton(GamepadButton.North));
            InputSystem.QueueStateEvent(gamepad2,
                new GamepadState()
                    .WithButton(GamepadButton.South)
                    .WithButton(GamepadButton.East)
                    .WithButton(GamepadButton.West)
                    .WithButton(GamepadButton.North));
            yield return null;

            Assert.IsTrue(InputRouter.JoystickButtonPressed(0, 0), "south = B1");
            Assert.IsTrue(InputRouter.JoystickButtonPressed(0, 1), "east = B2");
            Assert.IsTrue(InputRouter.JoystickButtonPressed(0, 6), "west = B3");
            Assert.IsTrue(InputRouter.JoystickButtonPressed(0, 7), "north = B4");
            Assert.IsTrue(InputRouter.JoystickButtonPressed(1, 6), "port 2 west = B3");
            Assert.IsTrue(InputRouter.JoystickButtonPressed(1, 7), "port 2 north = B4");
            var p1 = router.Sample();
            Assert.IsTrue(p1.IsDown(GameplayConstants.ButtonThrottle), "J1B1 -> throttle");
            Assert.IsTrue(p1.IsDown(GameplayConstants.ButtonFire), "J1B3 -> fire");
            Assert.IsTrue(p1.IsDown(GameplayConstants.ButtonSelectWeapon), "J1B4 -> select");
            var p2 = router.SampleSecond();
            Assert.IsTrue(p2.IsDown(GameplayConstants.ButtonThrottle), "J2B1 -> throttle");
            Assert.IsTrue(p2.IsDown(GameplayConstants.ButtonFire), "J2B2 -> fire");
            Assert.IsTrue(p2.IsDown(GameplayConstants.ButtonSelectWeapon), "J2B3 -> select");
        }

        [UnityTest]
        public IEnumerator GamepadShouldersAndTriggersCanBeBoundAsButtonCodes()
        {
            var settings = ConfigurationSettings.Defaults();
            settings.controls1.scheme = ControlBinding.SchemeJoystick1;
            settings.controls1.accel = ControlBinding.CodeJ1LeftTrigger;
            settings.controls1.fire = ControlBinding.CodeJ1RightShoulder;
            settings.controls1.select = ControlBinding.CodeJ1RightTrigger;
            settings.controls2.scheme = ControlBinding.SchemeJoystick2;
            settings.controls2.accel = ControlBinding.CodeJ2LeftShoulder;
            settings.controls2.fire = ControlBinding.CodeJ2LeftTrigger;
            settings.controls2.select = ControlBinding.CodeJ2RightTrigger;
            var router = MakeRouter(settings);

            var gamepad1 = InputSystem.AddDevice<Gamepad>();
            var gamepad2 = InputSystem.AddDevice<Gamepad>();
            _added.Add(gamepad1);
            _added.Add(gamepad2);
            yield return null;

            InputSystem.QueueStateEvent(gamepad1, new GamepadState { leftTrigger = 1f });
            InputSystem.QueueStateEvent(gamepad2,
                new GamepadState { leftTrigger = 1f, rightTrigger = 1f }
                    .WithButton(GamepadButton.LeftShoulder));
            yield return null;
            var p1 = router.Sample();
            Assert.IsTrue(p1.IsDown(GameplayConstants.ButtonThrottle), "J1LT -> throttle");
            Assert.IsFalse(p1.IsDown(GameplayConstants.ButtonFire), "right shoulder not held");
            Assert.IsFalse(p1.IsDown(GameplayConstants.ButtonSelectWeapon), "right trigger not held");

            var p2 = router.SampleSecond();
            Assert.IsTrue(p2.IsDown(GameplayConstants.ButtonThrottle), "J2LB -> throttle");
            Assert.IsTrue(p2.IsDown(GameplayConstants.ButtonFire), "J2LT -> fire");
            Assert.IsTrue(p2.IsDown(GameplayConstants.ButtonSelectWeapon), "J2RT -> select");

            InputSystem.QueueStateEvent(gamepad1,
                new GamepadState { rightTrigger = 1f }.WithButton(GamepadButton.RightShoulder));
            yield return null;
            p1 = router.Sample();
            Assert.IsFalse(p1.IsDown(GameplayConstants.ButtonThrottle), "left trigger released");
            Assert.IsTrue(p1.IsDown(GameplayConstants.ButtonFire), "J1RB -> fire");
            Assert.IsTrue(p1.IsDown(GameplayConstants.ButtonSelectWeapon), "J1RT -> select");
        }

        [UnityTest]
        public IEnumerator KeyboardBindingsUseTheOriginalScanCodesAndPlayerTwoRecord()
        {
            var settings = ConfigurationSettings.Defaults();
            settings.controls1 = ControlBinding.Player1KeyboardDefault();
            settings.controls1.accel = 0x21; // F rebound through the Player Controls dialog
            settings.controls1.fire = 0x1E;  // A
            settings.controls2 = ControlBinding.Player2Default();
            var router = MakeRouter(settings);

            var keyboard = Keyboard.current;
            bool added = keyboard == null;
            if (added)
            {
                keyboard = InputSystem.AddDevice<Keyboard>();
                _added.Add(keyboard);
            }
            yield return null;

            InputSystem.QueueStateEvent(keyboard,
                new KeyboardState(Key.F, Key.A, Key.LeftArrow));
            yield return null;
            uint deltaScale = SimulationClock.DeltaScaleOf(100);
            int step = InputAxisRamp.Step(deltaScale);
            var p1 = router.Sample(deltaScale);
            Assert.AreEqual(-step, p1.Yaw, "FUN_00059A05 ramps the keyboard axis from zero");
            Assert.AreEqual(0, p1.Pitch);
            Assert.IsTrue(p1.IsDown(GameplayConstants.ButtonThrottle));
            Assert.IsTrue(p1.IsDown(GameplayConstants.ButtonFire));
            Assert.IsFalse(p1.IsDown(GameplayConstants.ButtonSelectWeapon));
            Assert.IsFalse(router.SampleSecond().IsDown(GameplayConstants.ButtonThrottle));

            router.Sample(deltaScale);
            p1 = router.Sample(deltaScale);
            Assert.AreEqual(-GameplayConstants.AxisFullScale, p1.Yaw);

            InputSystem.QueueStateEvent(keyboard,
                new KeyboardState(Key.P, Key.Q, Key.M, Key.X, Key.Z));
            yield return null;
            var p2 = router.SampleSecond(deltaScale);
            Assert.AreEqual(step, p2.Yaw, "P is player 2's right and ramps from zero");
            Assert.AreEqual(-step, p2.Pitch, "Q is player 2's up (+0x54422 negative)");
            router.SampleSecond(deltaScale);
            p2 = router.SampleSecond(deltaScale);
            Assert.AreEqual(GameplayConstants.AxisFullScale, p2.Yaw, "P is player 2's right");
            Assert.AreEqual(-GameplayConstants.AxisFullScale, p2.Pitch, "Q is player 2's up");
            Assert.IsTrue(p2.IsDown(GameplayConstants.ButtonThrottle), "M");
            Assert.IsTrue(p2.IsDown(GameplayConstants.ButtonFire), "X");
            Assert.IsTrue(p2.IsDown(GameplayConstants.ButtonSelectWeapon), "Z");

            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
        }

        [UnityTest]
        public IEnumerator MouseSchemeUsesTheOriginalsCountsAndDrainsOncePerFrame()
        {
            // FUN_00059904 scheme 3 (0x5999C): the drained motion counts move yaw by dx << 5 and
            // pitch by dy << 6, clamped to ±0x4000, with no ramp and the deflection held.
            var settings = ConfigurationSettings.Defaults();
            settings.controls1 = ControlBinding.Player1KeyboardDefault();
            settings.controls1.scheme = ControlBinding.SchemeMouse;
            settings.controls1.accel = ControlBinding.CodeLmb;
            var router = MakeRouter(settings);

            var mouse = InputSystem.AddDevice<Mouse>();
            _added.Add(mouse);
            yield return null;

            uint deltaScale = SimulationClock.DeltaScaleOf(100);
            InputSystem.QueueStateEvent(mouse,
                new MouseState { delta = new Vector2(4f, 3f), position = new Vector2(160f, 100f) }
                    .WithButton(MouseButton.Left));
            yield return null;

            var first = router.Sample(deltaScale);
            // (4, 3) with Y inverted -> counts (4, -3): yaw 4 << 5 = 128, pitch -3 << 6 = -192
            // (negative is the up axis at [0x54422]); the original's count scale is unchanged.
            Assert.AreEqual(4 * 32, first.Yaw, "dx << 5");
            Assert.AreEqual(-3 * 64, first.Pitch, "dy inverted, then dy << 6");
            Assert.AreEqual(4, first.MouseX, "the counts are carried for the machine's scheme 3");
            Assert.AreEqual(-3, first.MouseY);
            Assert.IsTrue(first.IsDown(GameplayConstants.ButtonThrottle), "LMB is the bound throttle");

            var again = router.Sample(deltaScale);
            Assert.AreEqual(128, again.Yaw, "a second tick in the same frame gets no new motion");
            Assert.AreEqual(-192, again.Pitch);

            yield return null;                                   // no new motion: the deflection holds
            var held = router.Sample(deltaScale);
            Assert.AreEqual(128, held.Yaw);
            Assert.AreEqual(-192, held.Pitch);

            InputSystem.QueueStateEvent(mouse,
                new MouseState { delta = new Vector2(-4f, 0f), position = new Vector2(156f, 100f) });
            yield return null;
            var back = router.Sample(deltaScale);
            Assert.AreEqual(0, back.Yaw, "moving back subtracts the same counts");
            Assert.AreEqual(-192, back.Pitch, "no dy leaves pitch where it was");

            InputSystem.QueueStateEvent(mouse,
                new MouseState { delta = new Vector2(600f, -300f), position = new Vector2(156f, 100f) });
            yield return null;
            var clamped = router.Sample(deltaScale);
            Assert.AreEqual(GameplayConstants.AxisFullScale, clamped.Yaw);
            Assert.AreEqual(GameplayConstants.AxisFullScale, clamped.Pitch,
                            "dy -300 inverts to positive pitch");
        }

        [UnityTest]
        public IEnumerator PlayerTwosMouseSchemeIsConsumedByTheSecondSample()
        {
            var settings = ConfigurationSettings.Defaults();
            settings.controls1 = ControlBinding.Player1KeyboardDefault();
            settings.controls2 = ControlBinding.Player2Default();
            settings.controls2.scheme = ControlBinding.SchemeMouse;
            var router = MakeRouter(settings);

            var mouse = InputSystem.AddDevice<Mouse>();
            _added.Add(mouse);
            yield return null;

            InputSystem.QueueStateEvent(mouse,
                new MouseState { delta = new Vector2(2f, 0f), position = new Vector2(100f, 100f) });
            yield return null;

            var p1 = router.Sample();                             // keyboard: leaves the motion for P2
            Assert.AreEqual(0, p1.Yaw);
            var p2 = router.SampleSecond();
            Assert.AreEqual(2 * 32, p2.Yaw, "player 2's mouse scheme drains the counts");
        }

        [UnityTest]
        public IEnumerator TranscribedRaceIgnoresMouseOutsidePlayerControlAndResumesCentred()
        {
            // The Mouse scheme only takes motion while the vehicle is in the player's control:
            // the pause popup owns the pointer, and resuming centres the axis so the deflection
            // held before the pause (or the menu motion) cannot steer.
            var settings = ConfigurationSettings.Defaults();
            settings.controls1 = ControlBinding.Player1KeyboardDefault();
            settings.controls1.scheme = ControlBinding.SchemeMouse;
            settings.controls1.accel = ControlBinding.CodeLmb;
            ConfigurationSettings.Use(settings);

            foreach (var device in InputSystem.devices)
                if (device is Mouse && device.enabled)
                {
                    InputSystem.DisableDevice(device);
                    _disabled.Add(device);
                }
            var mouse = InputSystem.AddDevice<Mouse>();
            _added.Add(mouse);
            yield return null;

            var bootstrap = GameBootstrap.Instance;
            Assert.IsNotNull(bootstrap, "the bootstrap carries the input router and the machine");
            Assert.IsNotNull(bootstrap.Input);

            var go = new GameObject("mouse pause race");
            go.SetActive(false);
            var session = go.AddComponent<RaceSession>();
            session.Configure(RaceSession.DefaultTrackId, "", "racer0.art", "cars.mat", false);
            session.ConfigureSource(RaceBootMode.Practice, false);
            go.SetActive(true);
            var runner = session.Runner;
            Assert.IsNotNull(runner);
            runner.enabled = false;                           // the test drives StepOnce itself
            yield return null;

            Assert.AreEqual(RaceSource.Transcribed, session.Source, "an empty trace path spawns the Practice transcription");
            Assert.IsTrue(session.PlayerInControl, "Practice has no countdown, so the vehicle is in player control");
            Assert.IsTrue(bootstrap.Input.MouseControlActive);

            InputSystem.QueueStateEvent(mouse,
                new MouseState { delta = new Vector2(4f, 0f), position = new Vector2(160f, 100f) });
            yield return null;
            runner.StepOnce();
            Assert.AreEqual(4 * 32, session.State.AxisYaw, "the Mouse scheme steers while the vehicle is in player control");

            session.OpenPauseMenu();
            Assert.IsTrue(session.Paused);
            Assert.IsFalse(session.PlayerInControl);
            Assert.IsFalse(bootstrap.Input.MouseControlActive, "the pause popup's pointer owns the mouse");
            InputSystem.QueueStateEvent(mouse,
                new MouseState { delta = new Vector2(9f, 0f), position = new Vector2(169f, 100f) });
            yield return null;
            Assert.AreEqual(0, bootstrap.Input.Sample().Yaw, "no mouse input is taken while paused");

            session.ClosePauseMenu();
            runner.enabled = false;
            Assert.IsFalse(session.Paused);
            Assert.IsTrue(session.PlayerInControl);
            Assert.IsTrue(bootstrap.Input.MouseControlActive);
            runner.StepOnce();
            Assert.AreEqual(0, session.State.AxisYaw,
                            "resuming centres the mouse instead of keeping the pre-pause deflection or menu motion");

            InputSystem.QueueStateEvent(mouse,
                new MouseState { delta = new Vector2(2f, 0f), position = new Vector2(171f, 100f) });
            yield return null;
            runner.StepOnce();
            Assert.AreEqual(2 * 32, session.State.AxisYaw, "new motion after resume steers from the centred axis");

            Object.Destroy(go);
            yield return null;
        }

        [UnityTest]
        public IEnumerator TheMachineMouseSchemeDrainsTheMotionCountersIntoTheGuestAxes()
        {
            var settings = ConfigurationSettings.Defaults();
            settings.controls1 = ControlBinding.Player1KeyboardDefault();
            settings.controls1.scheme = ControlBinding.SchemeMouse;
            ConfigurationSettings.Use(settings);

            foreach (var device in InputSystem.devices)
                if (device is Mouse && device.enabled)
                {
                    InputSystem.DisableDevice(device);
                    _disabled.Add(device);
                }
            var mouse = InputSystem.AddDevice<Mouse>();
            _added.Add(mouse);
            yield return null;

            var bootstrap = GameBootstrap.Instance;
            Assert.IsNotNull(bootstrap, "the bootstrap carries the machine across the scene");
            Assert.IsNotNull(bootstrap.Input);

            var go = new GameObject("mouse machine race");
            go.SetActive(false);
            var session = go.AddComponent<RaceSession>();
            session.Configure(RaceSession.DefaultTrackId, "", "racer0.art", "cars.mat", false);
            session.ConfigureSource(RaceBootMode.SingleRace, true);
            go.SetActive(true);

            var runner = session.Runner;
            Assert.IsNotNull(runner);
            float until = Time.realtimeSinceStartup + 120f;
            while ((session.Source != RaceSource.Original || !session.PlayerAtStart) &&
                   Time.realtimeSinceStartup < until)
            {
                runner.StepOnce();
                yield return null;
            }
            if (session.Source != RaceSource.Original)
            {
                string status = session.Status;
                Object.Destroy(go);
                Assert.Ignore("no original machine here: " + status);
            }

            var machine = session.Machine;
            Assert.IsNotNull(machine);
            for (int i = 0; i < 20; i++)
            {
                runner.StepOnce();
                yield return null;
            }

            // The start countdown gates player control: mouse motion during it must not reach
            // the guest's counters or move the axes, and at zero the axes are re-centred so the
            // craft starts straight instead of carrying deflection from the countdown.
            Assert.AreNotEqual(0, session.State.Countdown, "the Single Race countdown is running at the start");
            Assert.IsFalse(session.PlayerInControl, "the vehicle is not in player control during the countdown");
            Assert.IsFalse(bootstrap.Input.MouseControlActive, "the Mouse scheme is off during the countdown");
            Assert.IsTrue(machine.Write(0x54438u, new byte[8], 8), "clear the axis state blocks");
            Assert.IsTrue(machine.Write(0x54420u, new byte[4], 4), "clear the live axes");
            Assert.IsTrue(machine.Write(RaceSession.MouseMotionAddress, new byte[4], 4),
                          "clear the motion counters");
            bootstrap.Input.ClearMouseMotion();
            InputSystem.QueueStateEvent(mouse,
                new MouseState { delta = new Vector2(9f, 7f), position = new Vector2(160f, 100f) });
            yield return null;
            runner.StepOnce();
            byte[] countdownCounters = machine.Read(RaceSession.MouseMotionAddress, 4);
            Assert.AreEqual(0, countdownCounters[0] | (countdownCounters[1] << 8) | (countdownCounters[2] << 16) |
                               (countdownCounters[3] << 24),
                            "mouse motion during the countdown is not fed to the guest counters");
            byte[] countdownLive = machine.Read(0x54420u, 4);
            Assert.AreEqual(0, countdownLive[0] | (countdownLive[1] << 8) | (countdownLive[2] << 16) |
                               (countdownLive[3] << 24),
                            "the guest axes stay centred during the countdown");

            int countdownSteps = 0;
            while (countdownSteps < 600 && session.State.Countdown != 0)
            {
                runner.StepOnce();
                countdownSteps++;
                if (countdownSteps % 4 == 0) yield return null;
            }
            Assert.AreEqual(0, session.State.Countdown, "the countdown ran out");
            Assert.IsTrue(session.PlayerInControl, "past the countdown the vehicle is in player control");
            Assert.IsTrue(bootstrap.Input.MouseControlActive, "the Mouse scheme is active past the countdown");
            byte[] startBlock = machine.Read(0x54438u, 4);
            Assert.AreEqual(0, startBlock[0] | (startBlock[1] << 8) | (startBlock[2] << 16) | (startBlock[3] << 24),
                            "the countdown left no deflection in the mouse axis block");
            byte[] startLive = machine.Read(0x54420u, 4);
            Assert.AreEqual(0, startLive[0] | (startLive[1] << 8) | (startLive[2] << 16) | (startLive[3] << 24),
                            "the race starts with the mouse axes centred");

            // The machine's guest record for player 1 is the Mouse scheme (3), so FUN_00059904
            // drains [0x1FBC8]/[0x1FBCA] at 0x5999C; clear the axes and the host's pending motion,
            // then queue four counts right and three down.
            byte[] scheme = machine.Read(MachineHost.Player1ControlRecord, 2);
            Assert.IsNotNull(scheme, "the guest's player-1 record is readable");
            Assert.AreEqual(ControlBinding.SchemeMouse, scheme[0] | (scheme[1] << 8),
                            "the guest's player-1 record carries scheme 3");
            Assert.IsTrue(machine.Write(0x54438u, new byte[8], 8), "clear the axis state blocks");
            Assert.IsTrue(machine.Write(0x54420u, new byte[4], 4), "clear the live axes");
            bootstrap.Input.ClearMouseMotion();
            InputSystem.QueueStateEvent(mouse,
                new MouseState { delta = new Vector2(4f, 3f), position = new Vector2(160f, 100f) });
            yield return null;

            // (4, 3) with Y inverted -> host counts (4, -3); the guest's own scheme 3 does
            // 4 << 5 = 128 and -3 << 6 = -192.
            short yaw = 0, pitch = 0;
            until = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < until)
            {
                runner.StepOnce();
                yield return null;
                byte[] axes = machine.Read(0x54420u, 4);
                if (axes == null) continue;
                yaw = (short)(axes[0] | (axes[1] << 8));
                pitch = (short)(axes[2] | (axes[3] << 8));
                if (yaw != 0 || pitch != 0) break;
            }
            Assert.AreEqual(4 * 32, yaw, "the guest's mouse scheme moves axis 1 by dx << 5");
            Assert.AreEqual(-3 * 64, pitch, "the guest's mouse scheme moves axis 2 by the inverted dy << 6");

            // Motion of the steps between two race frames must survive: add four frames of
            // (2, 0) before the guest drains -> 8 counts, so axis 1 reaches 8 * 32 = 256 instead
            // of only the last step's 2 * 32.
            Assert.IsTrue(machine.Write(0x54438u, new byte[8], 8), "clear the axis state blocks");
            Assert.IsTrue(machine.Write(0x54420u, new byte[4], 4), "clear the live axes");
            Assert.IsTrue(machine.Write(RaceSession.MouseMotionAddress, new byte[4], 4),
                          "clear the motion counters");
            bootstrap.Input.ClearMouseMotion();
            for (int i = 0; i < 4; i++)
            {
                InputSystem.QueueStateEvent(mouse,
                    new MouseState { delta = new Vector2(2f, 0f), position = new Vector2(160f, 100f) });
                yield return null;
                runner.StepOnce();
            }
            yaw = 0;
            until = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < until)
            {
                runner.StepOnce();
                yield return null;
                byte[] counters = machine.Read(RaceSession.MouseMotionAddress, 4);
                if (counters != null && counters[0] == 0 && counters[1] == 0 && counters[2] == 0 && counters[3] == 0)
                {
                    byte[] axes = machine.Read(0x54420u, 4);
                    if (axes != null) yaw = (short)(axes[0] | (axes[1] << 8));
                    break;
                }
            }
            Assert.AreEqual(8 * 32, yaw, "every step's counts accumulate in [0x1FBC8] until the race frame drains them");

            Object.Destroy(go);
            yield return null;
        }
    }
}
