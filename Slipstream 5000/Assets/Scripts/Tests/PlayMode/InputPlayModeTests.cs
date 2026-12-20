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
    }
}
