using Slipstream.Sim;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Slipstream.Game
{
    /// <summary>One tick's input, in the game's own units (see GameplayConstants).</summary>
    public readonly struct InputSample
    {
        public InputSample(int yaw, int pitch, int roll, int buttons, int mouseX, int mouseY)
        {
            Yaw = yaw;
            Pitch = pitch;
            Roll = roll;
            Buttons = buttons;
            MouseX = mouseX;
            MouseY = mouseY;
        }

        public int Yaw { get; }        // ±AxisFullScale
        public int Pitch { get; }
        public int Roll { get; }
        public int Buttons { get; }    // ButtonThrottle | ButtonFire | ButtonSelectWeapon | ButtonPause
        public int MouseX { get; }
        public int MouseY { get; }

        public bool IsDown(int mask) => (Buttons & mask) != 0;

        public override string ToString() =>
            "yaw=" + Yaw + " pitch=" + Pitch + " roll=" + Roll + " buttons=" + Buttons;
    }

    /// <summary>
    /// Input mapping - Tier B (docs/unity-plan.md, D4).  The *sampling rule* is Tier A: the
    /// simulation reads one sample per step, taken before the step runs, and never reads the
    /// device more often than that.  Which key maps to which axis is free to be whatever the
    /// player likes; this default follows the original's keyboard layout.
    ///
    /// The action map is built in code rather than in an .inputactions asset: it has no GUIDs
    /// to churn and the mapping is reviewable as C#.  Rebinding can still be layered on top.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class InputRouter : MonoBehaviour
    {
        InputActionMap _map;
        InputAction _yaw;
        InputAction _pitch;
        InputAction _roll;
        InputAction _throttle;
        InputAction _fire;
        InputAction _cycleWeapon;
        InputAction _pause;
        InputAction _point;
        InputAction _mouseDelta;

        public InputSample Current { get; private set; }

        void OnEnable()
        {
            EnsureActions();
            _map.Enable();
        }

        void OnDisable() => _map?.Disable();

        void EnsureActions()
        {
            if (_map != null) return;

            _map = new InputActionMap("Slipstream");
            _yaw = AddAxis(_map, "Yaw", "<Keyboard>/d", "<Keyboard>/a", "<Gamepad>/leftStick/x");
            _pitch = AddAxis(_map, "Pitch", "<Keyboard>/w", "<Keyboard>/s", "<Gamepad>/leftStick/y");
            _roll = AddAxis(_map, "Roll", "<Keyboard>/e", "<Keyboard>/q", "<Gamepad>/rightStick/x");
            _throttle = AddButton(_map, "Throttle", "<Keyboard>/space", "<Gamepad>/rightTrigger");
            _fire = AddButton(_map, "Fire", "<Keyboard>/leftAlt", "<Gamepad>/buttonSouth");
            _cycleWeapon = AddButton(_map, "CycleWeapon", "<Keyboard>/leftCtrl", "<Gamepad>/buttonWest");
            _pause = AddButton(_map, "Pause", "<Keyboard>/escape", "<Gamepad>/start");
            _point = AddButton(_map, "Point", "<Mouse>/leftButton");
            _mouseDelta = _map.AddAction("MouseDelta", InputActionType.Value, "<Mouse>/delta");
        }

        static InputAction AddAxis(InputActionMap map, string name, string positive, string negative, string stick)
        {
            InputAction action = map.AddAction(name, InputActionType.Value);
            action.AddCompositeBinding("1DAxis")
                  .With("Positive", positive)
                  .With("Negative", negative);
            if (!string.IsNullOrEmpty(stick)) action.AddBinding(stick);
            return action;
        }

        static InputAction AddButton(InputActionMap map, string name, string key, string pad = "")
        {
            InputAction action = map.AddAction(name, InputActionType.Button, key);
            if (!string.IsNullOrEmpty(pad)) action.AddBinding(pad);
            return action;
        }

        /// <summary>Take the one sample a step is allowed to see.</summary>
        public InputSample Sample()
        {
            EnsureActions();

            Vector2 mouse = _mouseDelta.ReadValue<Vector2>();
            Current = new InputSample(
                Axis(_yaw),
                Axis(_pitch),
                Axis(_roll),
                (_throttle.ReadValue<float>() > 0.5f ? GameplayConstants.ButtonThrottle : 0) |
                (_fire.ReadValue<float>() > 0.5f ? GameplayConstants.ButtonFire : 0) |
                (_cycleWeapon.ReadValue<float>() > 0.5f ? GameplayConstants.ButtonSelectWeapon : 0) |
                (_pause.ReadValue<float>() > 0.5f ? GameplayConstants.ButtonPause : 0),
                Mathf.RoundToInt(mouse.x),
                Mathf.RoundToInt(mouse.y));
            return Current;
        }

        static int Axis(InputAction action)
        {
            float v = action.ReadValue<float>();
            if (v > 1f) v = 1f;
            if (v < -1f) v = -1f;
            return Mathf.RoundToInt(v * GameplayConstants.AxisFullScale);
        }
    }
}
