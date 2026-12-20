// Gamepad control of the front end (docs/unity-plan.md section 6).  The screens already read
// Mouse.current and Keyboard.current directly; this reads the connected gamepad the same way: the
// d-pad or the left stick moves the highlighted option, South/West/North select it and East is the
// menus' Escape (back).  Only added, enabled Gamepad devices are read, so a stale disabled one
// cannot shadow the working pad.  Text entry (the Saved Game and Best Drivers name entries) has
// the gamepad's own controls on those screens: Best Drivers cycles the character at the caret
// through empty and A..Z with up/down and moves the caret with left/right.
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace Slipstream.Game
{
    public static class GamepadUi
    {
        /// <summary>
        /// #fea700 at half alpha: the box drawn behind the highlighted option's text, above its
        /// button graphic (<see cref="UiHighlightBox"/>).
        /// </summary>
        public static readonly Color32 HighlightColour = new Color32(0xFE, 0xA7, 0x00, 0x80);

        /// <summary>How far the left stick has to lean before it counts as a direction.</summary>
        public const float StickThreshold = 0.5f;

        /// <summary>How long a held direction waits before repeating, and the repeat period.</summary>
        public const float RepeatDelay = 0.4f;
        public const float RepeatInterval = 0.12f;

        static Vector2Int _heldDirection;
        static float _nextRepeat;

        /// <summary>
        /// True while a gamepad is connected: an added, enabled <see cref="Gamepad"/> device.  The
        /// screens use this to pre-select their first option so the highlight is visible before any
        /// button is pressed.
        /// </summary>
        public static bool Connected => Active() != null;

        /// <summary>
        /// True on the frame a face button that confirms went down: South, West or North.  East is
        /// the menus' Escape (back), <see cref="BackButtonPressed"/>.
        /// </summary>
        public static bool ConfirmButtonPressed()
        {
            var gamepads = Gamepad.all;
            for (int i = 0; i < gamepads.Count; i++)
            {
                var gamepad = gamepads[i];
                if (!Usable(gamepad)) continue;
                if (Pressed(gamepad.buttonSouth) || Pressed(gamepad.buttonWest) ||
                    Pressed(gamepad.buttonNorth)) return true;
            }
            return false;
        }

        /// <summary>
        /// True on the frame East went down: in the menus it does what Escape does (back out of
        /// the screen, or the screen's own key-1 action: Cancel, Skip, Save Game, Continue).
        /// </summary>
        public static bool BackButtonPressed()
        {
            var gamepads = Gamepad.all;
            for (int i = 0; i < gamepads.Count; i++)
            {
                var gamepad = gamepads[i];
                if (!Usable(gamepad)) continue;
                if (Pressed(gamepad.buttonEast)) return true;
            }
            return false;
        }

        static bool Pressed(ButtonControl button) => button != null && button.wasPressedThisFrame;

        /// <summary>
        /// The gamepad the front end reads: <see cref="Gamepad.current"/> when it is usable, else the
        /// first added, enabled one (a stale disabled device must not shadow the working pad).
        /// </summary>
        static Gamepad Active()
        {
            var current = Gamepad.current;
            if (Usable(current)) return current;
            var gamepads = Gamepad.all;
            for (int i = 0; i < gamepads.Count; i++)
                if (Usable(gamepads[i])) return gamepads[i];
            return null;
        }

        static bool Usable(Gamepad gamepad) => gamepad != null && gamepad.added && gamepad.enabled;

        /// <summary>
        /// One navigation step from the d-pad or the left stick: x -1/1 left/right, y -1/1 up/down
        /// (down is +1, the direction the menu lists run in), or zero.  A press is one step; a held
        /// direction repeats after <see cref="RepeatDelay"/> every <see cref="RepeatInterval"/>.
        /// </summary>
        public static Vector2Int Navigate()
        {
            var gamepad = Active();
            if (gamepad == null)
            {
                _heldDirection = default;
                return default;
            }

            Vector2Int pressed = default;
            Vector2Int held = default;
            var dpad = gamepad.dpad;
            if (dpad != null)
            {
                if (dpad.up.wasPressedThisFrame) pressed = new Vector2Int(0, -1);
                else if (dpad.down.wasPressedThisFrame) pressed = new Vector2Int(0, 1);
                else if (dpad.left.wasPressedThisFrame) pressed = new Vector2Int(-1, 0);
                else if (dpad.right.wasPressedThisFrame) pressed = new Vector2Int(1, 0);

                if (dpad.up.isPressed) held = new Vector2Int(0, -1);
                else if (dpad.down.isPressed) held = new Vector2Int(0, 1);
                else if (dpad.left.isPressed) held = new Vector2Int(-1, 0);
                else if (dpad.right.isPressed) held = new Vector2Int(1, 0);
            }

            if (held == default && gamepad.leftStick != null)
            {
                Vector2 stick = gamepad.leftStick.ReadValue();
                float x = Mathf.Abs(stick.x), y = Mathf.Abs(stick.y);
                if (x >= StickThreshold || y >= StickThreshold)
                    held = x >= y ? new Vector2Int(stick.x > 0f ? 1 : -1, 0)
                                  : new Vector2Int(0, stick.y > 0f ? -1 : 1);
            }

            float now = Time.unscaledTime;
            if (pressed != default)
            {
                _heldDirection = held;
                _nextRepeat = now + RepeatDelay;
                return pressed;
            }

            if (held == default)
            {
                _heldDirection = default;
                return default;
            }

            if (held != _heldDirection)
            {
                _heldDirection = held;
                _nextRepeat = now + RepeatDelay;
                return held;
            }

            if (now < _nextRepeat) return default;
            _nextRepeat = now + RepeatInterval;
            return held;
        }
    }
}
