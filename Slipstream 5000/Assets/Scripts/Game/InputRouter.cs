using System;
using System.IO;
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace Slipstream.Game
{
    /// <summary>
    /// FUN_00059A05: the keyboard's sticky axis ramp.  Each call moves the axis one step of
    /// <c>delta_scale &lt;&lt; 2</c> (clamped at 0x4000) toward the held direction's extreme
    /// ±0x4000, or back to 0 when neither direction is held (docs/formats/constants.md).
    /// </summary>
    public static class InputAxisRamp
    {
        public const int FullScale = GameplayConstants.AxisFullScale;

        /// <summary>
        /// <c>min([0x12D70] &lt;&lt; 2, 0x4000)</c>: the step FUN_00059A05 takes per frame.
        /// </summary>
        public static int Step(uint deltaScale)
        {
            uint step = unchecked(deltaScale << GameplayConstants.AxisRampShift);
            return step > (uint)FullScale ? FullScale : (int)step;
        }

        /// <summary>
        /// One axis's ramp from FUN_00059A05.  <paramref name="negative"/> and
        /// <paramref name="positive"/> are the two direction bits of that axis (bits 0/1 for
        /// axis 1, 4/8 for axis 2 in the original's mask).  The original applies the negative
        /// block first and the positive block second, and decays to zero when neither bit is set.
        /// </summary>
        public static void Apply(ref int axis, int step, bool negative, bool positive)
        {
            int value = (short)axis;
            if (negative)
            {
                if (value >= 0) value = 0;
                value -= step;
                if (value < -FullScale) value = -FullScale;
            }
            if (positive)
            {
                if (value < 0) value = 0;
                value += step;
                if (value > FullScale) value = FullScale;
            }
            if (!negative && !positive)
            {
                if (value < 0)
                {
                    value += step;
                    if (value >= 0) value = 0;
                }
                else
                {
                    value -= step;
                    if (value < 0) value = 0;
                }
            }
            axis = (short)value;
        }
    }

    /// <summary>One tick's input, in the game's own units (see GameplayConstants).</summary>
    public readonly struct InputSample
    {
        public const int DirectionDeadzone = 0x400;

        public InputSample(int yaw, int pitch, int roll, int buttons, int mouseX, int mouseY)
            : this(yaw, pitch, roll, buttons, mouseX, mouseY,
                   yaw < -DirectionDeadzone, yaw > DirectionDeadzone,
                   pitch > DirectionDeadzone, pitch < -DirectionDeadzone)
        {
        }

        public InputSample(int yaw, int pitch, int roll, int buttons, int mouseX, int mouseY,
                           bool left, bool right, bool up, bool down)
        {
            Yaw = yaw;
            Pitch = pitch;
            Roll = roll;
            Buttons = buttons;
            MouseX = mouseX;
            MouseY = mouseY;
            Left = left;
            Right = right;
            Up = up;
            Down = down;
        }

        public int Yaw { get; }        // ±AxisFullScale, the live/sticky axis [0x54420]
        public int Pitch { get; }      // ±AxisFullScale, the live/sticky axis [0x54422]
        public int Roll { get; }
        public int Buttons { get; }    // ButtonThrottle | ButtonFire | ButtonSelectWeapon | ButtonPause
        public int MouseX { get; }
        public int MouseY { get; }
        // The direction keys/axes before the keyboard ramp: what the machine's key table sees.
        public bool Left { get; }
        public bool Right { get; }
        public bool Up { get; }
        public bool Down { get; }

        public bool IsDown(int mask) => (Buttons & mask) != 0;

        public override string ToString() =>
            "yaw=" + Yaw + " pitch=" + Pitch + " roll=" + Roll + " buttons=" + Buttons;
    }

    /// <summary>
    /// FUN_00059904's mouse-scheme branch (0x5999C..0x599E3): the motion counters FUN_000200B0
    /// drains from [0x1FBC8]/[0x1FBCA] move the two axes by <c>dx &lt;&lt; 5</c> and
    /// <c>dy &lt;&lt; 6</c>, clamped to ±0x4000 as signed 16-bit values.  Unlike the keyboard
    /// scheme (FUN_00059A05) there is no ramp or return to centre: the deflection holds until
    /// the mouse moves back.  The original adds into 16-bit registers, so the sum wraps mod
    /// 65536 before the clamp.
    /// </summary>
    public static class OriginalMouseAxis
    {
        public const int YawShift = 5;
        public const int PitchShift = 6;
        public const int FullScale = InputAxisRamp.FullScale;

        public static int Yaw(int axis, int dx) => Step(axis, dx, YawShift);
        public static int Pitch(int axis, int dy) => Step(axis, dy, PitchShift);

        public static int Step(int axis, int counts, int shift)
        {
            int moved = unchecked((short)(axis + (counts << shift)));
            if (moved > FullScale) return FullScale;
            if (moved < -FullScale) return -FullScale;
            return moved;
        }
    }

    /// <summary>
    /// Input mapping - Tier B (docs/unity-plan.md, D3).  The *sampling rule* is Tier A: the
    /// simulation reads one sample per step, taken before the step runs, and never reads the
    /// device more often than that.  **Which control maps to which action lives in the asset**
    /// (<c>Assets/Resources/InputSystem_Actions.inputactions</c>, action map "Race"), so a binding
    /// can be changed in the Inspector or overridden at run time without touching code:
    ///
    /// <code>
    /// Throttle     Space (+ gamepad south)          - the original's button bit 0
    /// Fire         Left Alt (+ west)                - bit 1
    /// SelectWeapon Left Ctrl (+ north)              - bit 2
    /// Yaw          Right/Left arrows (+ left stick) - the sticky stick at 0x54420
    /// Pitch        Up/Down arrows (+ left stick)    - the sticky stick at 0x54422
    /// Roll         E/Q (+ right stick)              - the port's own vehicle model; the original
    ///                                                 has no roll key, the craft banks with the turn
    /// Pause        Escape (+ start)
    /// Point, Click                 - the mouse, for the menus
    /// MouseDelta                   - &lt;Mouse&gt;/delta, consumed once per Mouse-scheme sample
    ///                                                 while the vehicle is in player control
    /// CockpitView, CycleView                        - the race screen's view keys (0x43EA3): the
    ///                                                 table's F1..F5 (player 1) and F6..F10 (player 2),
    ///                                                 delivered to the machine as key taps
    /// P2Throttle, P2Fire, P2SelectWeapon, P2Yaw, P2Pitch
    ///                                              - player 2's keys: M, X, Z, P/O and Q/A, the
    ///                                                 second binding record at 0x492CA
    /// </code>
    ///
    /// <see cref="Rebind"/> starts an interactive rebind and saves the overrides, so a future options
    /// screen only has to call it; the overrides persist as the asset's own json until the original's
    /// profile key table is transcribed (docs/unity-plan.md section 6).
    /// </summary>
    [DefaultExecutionOrder(-200)]                 // accumulates the mouse delta before the runner's -100 step
    [DisallowMultipleComponent]
    public sealed class InputRouter : MonoBehaviour
    {
        /// <summary>The asset under <c>Assets/Resources</c>, by name.</summary>
        public const string AssetResourcePath = "InputSystem_Actions";

        /// <summary>The action map the race screen reads.</summary>
        public const string MapName = "Race";

        /// <summary>
        /// Port preference for the Mouse scheme: negates the Y counts so pushing the mouse
        /// forward pitches the nose up (the original adds dy &lt;&lt; 6 with positive dy down).
        /// The axis scale itself is the original's, unchanged.
        /// </summary>
        public const bool InvertMouseY = true;

        public const string ActionThrottle = "Throttle";
        public const string ActionFire = "Fire";
        public const string ActionSelectWeapon = "SelectWeapon";
        public const string ActionYaw = "Yaw";
        public const string ActionPitch = "Pitch";
        public const string ActionRoll = "Roll";
        public const string ActionPause = "Pause";
        public const string ActionPoint = "Point";
        public const string ActionClick = "Click";
        public const string ActionMouseDelta = "MouseDelta";
        // the race screen's view keys: the view table's own columns (0x42CAB, docs/race-screen.md
        // section 3) - player 1's F1..F5 (scan codes 0x3B..0x3F) and player 2's F6..F10 (0x40..0x44).
        // Each is delivered to the machine as a key tap, so the original's own selector
        // (FUN_00043EA3) decides the mode, the 4 <-> 8 toggle and the name timer.
        public const string ActionViewCockpit = "ViewCockpit";
        public const string ActionViewChase = "ViewChase";
        public const string ActionViewRear = "ViewRear";
        public const string ActionViewTV = "ViewTV";
        public const string ActionViewExternal = "ViewExternal";
        public const string ActionP2ViewCockpit = "P2ViewCockpit";
        public const string ActionP2ViewChase = "P2ViewChase";
        public const string ActionP2ViewRear = "P2ViewRear";
        public const string ActionP2ViewTV = "P2ViewTV";
        public const string ActionP2ViewExternal = "P2ViewExternal";
        // the external camera's movement keys (FUN_00044FB4, docs/race-screen.md section 3):
        // numpad +/- (0x4E/0x4A), Insert/Delete (0x52/0x53), Page Up/Down (0x49/0x51) and left
        // Shift (0x2A, the fine step: it selects the 0x400 angle step instead of 0x4000).  They
        // are read with the held bit, so RaceSession delivers them as held keys rather than taps.
        public const string ActionFreeZoomIn = "FreeZoomIn";
        public const string ActionFreeZoomOut = "FreeZoomOut";
        public const string ActionFreeRotateLeft = "FreeRotateLeft";
        public const string ActionFreeRotateRight = "FreeRotateRight";
        public const string ActionFreePitchUp = "FreePitchUp";
        public const string ActionFreePitchDown = "FreePitchDown";
        public const string ActionFreeFast = "FreeFast";

        // player 2's keys - the second binding record 0x492CA (tools/README.md "The controls":
        // 0x18 O left, 0x19 P right, 0x10 Q up, 0x1E A down, 0x32 M, 0x2D X, 0x2C Z)
        public const string ActionP2Throttle = "P2Throttle";
        public const string ActionP2Fire = "P2Fire";
        public const string ActionP2SelectWeapon = "P2SelectWeapon";
        public const string ActionP2Yaw = "P2Yaw";
        public const string ActionP2Pitch = "P2Pitch";

        /// <summary>Every action this component reads; the asset has to carry all of them.</summary>
        public static readonly string[] ActionNames =
        {
            ActionThrottle, ActionFire, ActionSelectWeapon, ActionYaw, ActionPitch, ActionRoll,
            ActionPause, ActionPoint, ActionClick, ActionMouseDelta,
            ActionViewCockpit, ActionViewChase, ActionViewRear, ActionViewTV, ActionViewExternal,
            ActionP2ViewCockpit, ActionP2ViewChase, ActionP2ViewRear, ActionP2ViewTV, ActionP2ViewExternal,
            ActionFreeZoomIn, ActionFreeZoomOut, ActionFreeRotateLeft, ActionFreeRotateRight,
            ActionFreePitchUp, ActionFreePitchDown, ActionFreeFast,
            ActionP2Throttle, ActionP2Fire, ActionP2SelectWeapon, ActionP2Yaw, ActionP2Pitch,
        };

        /// <summary>The port supports the original's two joystick ports (devices 1 and 2).</summary>
        public const int MaxJoysticks = 2;

        const string OverridesKey = "slipstream.input.overrides";

        InputActionAsset _asset;
        InputActionMap _map;
        InputActionRebindingExtensions.RebindingOperation _rebind;
        bool _warned;
        readonly int[] _mouseYaw = new int[2];
        readonly int[] _mousePitch = new int[2];
        readonly int[] _axisYaw = new int[2];
        readonly int[] _axisPitch = new int[2];
        Vector2 _mouseMotion;
        Vector2 _mouseRemainder;

        /// <summary>The frame's <c>[0x12D70]</c> used by the sticky axes; defaults to one retrace.</summary>
        public uint DeltaScale { get; set; } = SimulationClock.DeltaScaleOf(SimulationClock.MinDelta);

        /// <summary>
        /// True while the vehicle is actually in the player's control: a live race past the start
        /// countdown, not paused or in a menu, and not the attract/AI demo or a replay.
        /// <see cref="Race/RaceSession"/> keeps this in step; while false the mouse belongs to the
        /// pointer or the countdown is gating the drive, so no motion is accumulated or sampled.
        /// </summary>
        public bool MouseControlActive { get; set; } = true;

        /// <summary>
        /// Accumulates the mouse's motion counts between samples, the way the original's
        /// driver callbacks (FUN_00020068) add INT 33h 0Bh's counters into [0x1FBC8]/[0x1FBCA]
        /// and FUN_000200B0 drains them once per race frame.  Runs before SimulationRunner
        /// (DefaultExecutionOrder -200), so a step sees its own frame's motion; a render frame
        /// that runs no step keeps the counts for the step that does.  Motion is taken only while
        /// <see cref="MouseControlActive"/> holds.
        /// </summary>
        void Update()
        {
            if (!MouseControlActive) return;
            var mouse = Mouse.current;
            if (mouse == null) return;
            Vector2 delta = mouse.delta.ReadValue();
            if (delta.x != 0f || delta.y != 0f) _mouseMotion += delta;
        }

        /// <summary>Drops unconsumed mouse motion (the original's FUN_000200B0 on pause/resume).</summary>
        public void ClearMouseMotion()
        {
            _mouseMotion = Vector2.zero;
            _mouseRemainder = Vector2.zero;
        }

        /// <summary>Zeros the Mouse scheme's held deflection and any unconsumed motion.</summary>
        public void ResetMouseAxes()
        {
            for (int i = 0; i < 2; i++)
            {
                _mouseYaw[i] = 0;
                _mousePitch[i] = 0;
            }
            _mouseMotion = Vector2.zero;
            _mouseRemainder = Vector2.zero;
        }

        Vector2 ConsumeMouseMotion()
        {
            Vector2 motion = _mouseMotion;
            _mouseMotion = Vector2.zero;
            return motion;
        }

        /// <summary>True when a player's effective record is the original's Mouse scheme (3).</summary>
        public bool MouseSchemeInUse(bool splitScreen = false)
        {
            var settings = ConfigurationSettings.EnsureLoaded();
            var first = ResolveControl(settings.controls1);
            if (first != null && first.scheme == ControlBinding.SchemeMouse) return true;
            if (!splitScreen) return false;
            var second = ResolveControl(settings.controls2);
            return second != null && second.scheme == ControlBinding.SchemeMouse;
        }

        /// <summary>Zeros the sticky axes (FUN_00059A05's state block 0x54438 / 0x5443C) and the mouse deflection.</summary>
        public void ResetAxes()
        {
            for (int i = 0; i < 2; i++)
            {
                _axisYaw[i] = 0;
                _axisPitch[i] = 0;
            }
            ResetMouseAxes();
        }

        public InputSample Current { get; private set; }

        /// <summary>Player 2's sample of the same step (the split-screen race).</summary>
        public InputSample Second { get; private set; }

        /// <summary>The loaded asset (null only while the resource is missing), for a rebinding UI.</summary>
        public InputActionAsset Asset => _asset;

        /// <summary>The map the race reads, or null.</summary>
        public InputActionMap Map => _map;

        void OnEnable()
        {
            EnsureActions();
            _map?.Enable();
        }

        void OnDisable()
        {
            _rebind?.Dispose();
            _rebind = null;
            _map?.Disable();
        }

        void EnsureActions()
        {
            if (_map != null) return;
            _asset = Resources.Load<InputActionAsset>(AssetResourcePath);
            if (_asset == null)
            {
                Warn("missing Assets/Resources/" + AssetResourcePath + ".inputactions - no input sampled");
                return;
            }

            LoadOverrides();
            _map = _asset.FindActionMap(MapName, false);
            if (_map == null) Warn("the input asset has no \"" + MapName + "\" action map");
        }

        void Warn(string message)
        {
            if (_warned) return;
            _warned = true;
            Debug.LogError("Slipstream: " + message);
        }

        /// <summary>One action of the race map, or null when the asset does not carry it.</summary>
        public InputAction Find(string actionName) => _map != null ? _map.FindAction(actionName, false) : null;

        /// <summary>True on the frame the action went down (a view key, a menu key).</summary>
        public bool Pressed(string actionName)
        {
            InputAction action = Find(actionName);
            return action != null && action.WasPressedThisFrame();
        }

        /// <summary>True while the action is held.</summary>
        public bool Held(string actionName)
        {
            InputAction action = Find(actionName);
            return action != null && action.IsPressed();
        }

        /// <summary>
        /// Start an interactive rebind of one binding and keep the result.  The asset's json overrides
        /// are saved on completion, so the choice survives a restart - the hook a future options
        /// screen calls (<c>Rebind(ActionYaw, 1)</c> rebinds the positive part of the axis).
        /// </summary>
        public InputActionRebindingExtensions.RebindingOperation Rebind(string actionName, int bindingIndex)
        {
            InputAction action = Find(actionName);
            if (action == null || bindingIndex < 0 || bindingIndex >= action.bindings.Count) return null;

            _rebind?.Dispose();
            action.Disable();
            _rebind = action.PerformInteractiveRebinding(bindingIndex)
                            .WithControlsExcluding("<Mouse>/position")
                            .WithControlsExcluding("<Mouse>/delta")
                            .OnComplete(operation =>
                            {
                                operation.Dispose();
                                _rebind = null;
                                action.Enable();
                                SaveOverrides();
                            })
                            .OnCancel(operation =>
                            {
                                operation.Dispose();
                                _rebind = null;
                                action.Enable();
                            })
                            .Start();
            return _rebind;
        }

        /// <summary>The asset's binding overrides as json (empty when nothing was rebound).</summary>
        public string BindingOverrides => _asset != null ? _asset.SaveBindingOverridesAsJson() : "";

        /// <summary>Store the current overrides, so a rebind survives a restart.</summary>
        public void SaveOverrides()
        {
            if (_asset == null) return;
            string json = _asset.SaveBindingOverridesAsJson();
            string path = DataPaths.InputOverridesPath;
            if (!string.IsNullOrEmpty(path))
            {
                try
                {
                    string folder = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
                    File.WriteAllText(path, json);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException ||
                                          e is ArgumentException || e is NotSupportedException)
                {
                    Debug.LogWarning("InputRouter: could not save the overrides: " + e.Message);
                }
                return;
            }
            PlayerPrefs.SetString(OverridesKey, json);
            PlayerPrefs.Save();
        }

        /// <summary>Drop every override and forget the saved copy (a "reset controls" button).</summary>
        public void ResetOverrides()
        {
            _asset?.RemoveAllBindingOverrides();
            string path = DataPaths.InputOverridesPath;
            if (!string.IsNullOrEmpty(path))
            {
                try { if (File.Exists(path)) File.Delete(path); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    Debug.LogWarning("InputRouter: could not reset the overrides: " + e.Message);
                }
                return;
            }
            PlayerPrefs.DeleteKey(OverridesKey);
            PlayerPrefs.Save();
        }

        void LoadOverrides()
        {
            string path = DataPaths.InputOverridesPath;
            string json;
            if (!string.IsNullOrEmpty(path))
            {
                try { json = File.Exists(path) ? File.ReadAllText(path) : ""; }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    Debug.LogWarning("InputRouter: could not read the overrides: " + e.Message);
                    json = "";
                }
            }
            else
            {
                json = PlayerPrefs.GetString(OverridesKey, "");
            }
            if (!string.IsNullOrEmpty(json)) _asset.LoadBindingOverridesFromJson(json);
        }

        /// <summary>The number of joystick/gamepad devices available to the two joystick ports (capped at 2).</summary>
        public static int JoystickCount
        {
            get
            {
                int count = 0;
                var devices = InputSystem.devices;
                for (int i = 0; i < devices.Count && count < MaxJoysticks; i++)
                {
                    var device = devices[i];
                    if (device == null || !device.added || !device.enabled) continue;
                    if (device is Gamepad || device is Joystick) count++;
                }
                return count;
            }
        }

        /// <summary>The device on original joystick port 0/1: first and second Gamepad/Joystick.</summary>
        public static InputDevice JoystickDevice(int index)
        {
            if (index < 0 || index >= MaxJoysticks) return null;
            int seen = 0;
            var devices = InputSystem.devices;
            for (int i = 0; i < devices.Count; i++)
            {
                var device = devices[i];
                if (device == null || !device.added || !device.enabled) continue;
                if (!(device is Gamepad) && !(device is Joystick)) continue;
                if (seen == index) return device;
                seen++;
                if (seen >= MaxJoysticks) break;
            }
            return null;
        }

        public static bool JoystickPresent(int index) => JoystickDevice(index) != null;

        /// <summary>
        /// True while a gamepad/joystick control is held.  <paramref name="control"/> is the
        /// decoded slot from <see cref="ControlCodes.TryDecodeJoystickCode"/>: 0/1 face buttons
        /// 1/2, 2/3 left/right shoulder, 4/5 left/right trigger, 6/7 face buttons 3/4.
        /// </summary>
        public static bool JoystickButtonPressed(int index, int control)
        {
            var device = JoystickDevice(index);
            if (device is Gamepad gamepad)
            {
                switch (control)
                {
                    case 0: return gamepad.buttonSouth != null && gamepad.buttonSouth.isPressed;
                    case 1: return gamepad.buttonEast != null && gamepad.buttonEast.isPressed;
                    case 2: return gamepad.leftShoulder != null && gamepad.leftShoulder.isPressed;
                    case 3: return gamepad.rightShoulder != null && gamepad.rightShoulder.isPressed;
                    case 4: return gamepad.leftTrigger != null && gamepad.leftTrigger.isPressed;
                    case 5: return gamepad.rightTrigger != null && gamepad.rightTrigger.isPressed;
                    case 6: return gamepad.buttonWest != null && gamepad.buttonWest.isPressed;
                    case 7: return gamepad.buttonNorth != null && gamepad.buttonNorth.isPressed;
                    default: return false;
                }
            }
            if (device is Joystick joystick)
            {
                if (control == 0 || control == 4)
                    return joystick.trigger != null && joystick.trigger.isPressed;
                if (control == 1 || control == 5)
                {
                    var b2 = device.TryGetChildControl<ButtonControl>(control == 1 ? "button2" : "rightTrigger");
                    if (b2 != null && b2.isPressed) return true;
                    return joystick.trigger != null && joystick.trigger.isPressed;
                }
                if (control == 2) return ChildPressed(device, "leftShoulder", "button3");
                if (control == 3) return ChildPressed(device, "rightShoulder", "button4");
                if (control == 6) return ChildPressed(device, "button3");
                if (control == 7) return ChildPressed(device, "button4");
            }
            return false;
        }

        static bool ChildPressed(InputDevice device, params string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                var control = device.TryGetChildControl<ButtonControl>(names[i]);
                if (control != null && control.isPressed) return true;
            }
            return false;
        }

        /// <summary>Reads one joystick port's raw stick vector, false when no device answers.</summary>
        public static bool TryReadJoystickRaw(int index, out float x, out float y)
        {
            x = 0f;
            y = 0f;
            var device = JoystickDevice(index);
            if (device is Gamepad gamepad)
            {
                if (gamepad.leftStick == null) return false;
                Vector2 value = gamepad.leftStick.ReadValue();
                x = value.x;
                y = value.y;
                return true;
            }
            if (device is Joystick joystick)
            {
                if (joystick.stick == null) return false;
                Vector2 value = joystick.stick.ReadValue();
                x = value.x;
                y = value.y;
                return true;
            }
            return false;
        }

        /// <summary>Applies FUN_0004989C's unavailable-device fallback to a copy of a binding record.</summary>
        public static ControlBinding ResolveControl(ControlBinding binding)
        {
            if (binding == null) return null;
            return binding.WithDeviceFallback(JoystickPresent(0), JoystickPresent(1), Mouse.current != null);
        }

        /// <summary>The effective control record for player 1 or 2 under the current devices.</summary>
        public static ControlBinding EffectiveControls(int player)
        {
            var settings = ConfigurationSettings.EnsureLoaded();
            return ResolveControl(player == 2 ? settings.controls2 : settings.controls1);
        }

        /// <summary>
        /// One key/button code the player pressed this frame (for the Player Controls rebind
        /// dialog), or -1.  Uses the original table at 0x201BF and adds mouse/joystick pseudo codes.
        /// </summary>
        public static int CaptureControlCode()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null)
            {
                for (int i = 0; i < ControlCodes.KeyEntryCount; i++)
                {
                    var entry = ControlCodes.KeyEntryAt(i);
                    var control = keyboard[entry.Key];
                    if (control != null && control.wasPressedThisFrame) return entry.Code;
                }
                if (keyboard.rightCtrlKey != null && keyboard.rightCtrlKey.wasPressedThisFrame)
                    return ControlBinding.CodeCtrl;
                if (keyboard.rightAltKey != null && keyboard.rightAltKey.wasPressedThisFrame)
                    return ControlBinding.CodeAlt;
                if (keyboard.numpadEnterKey != null && keyboard.numpadEnterKey.wasPressedThisFrame)
                    return ControlBinding.CodeEnter;
            }

            var mouse = Mouse.current;
            if (mouse != null)
            {
                if (mouse.leftButton.wasPressedThisFrame) return ControlBinding.CodeLmb;
                if (mouse.rightButton.wasPressedThisFrame) return ControlBinding.CodeRmb;
            }

            for (int i = 0; i < MaxJoysticks; i++)
            {
                var device = JoystickDevice(i);
                if (device is Gamepad gamepad)
                {
                    if (gamepad.buttonSouth != null && gamepad.buttonSouth.wasPressedThisFrame)
                        return ControlCodes.CodeForJoystickControl(i, 0);
                    if (gamepad.buttonEast != null && gamepad.buttonEast.wasPressedThisFrame)
                        return ControlCodes.CodeForJoystickControl(i, 1);
                    if (gamepad.buttonWest != null && gamepad.buttonWest.wasPressedThisFrame)
                        return ControlCodes.CodeForJoystickControl(i, 6);
                    if (gamepad.buttonNorth != null && gamepad.buttonNorth.wasPressedThisFrame)
                        return ControlCodes.CodeForJoystickControl(i, 7);
                    if (gamepad.leftShoulder != null && gamepad.leftShoulder.wasPressedThisFrame)
                        return ControlCodes.CodeForJoystickControl(i, 2);
                    if (gamepad.rightShoulder != null && gamepad.rightShoulder.wasPressedThisFrame)
                        return ControlCodes.CodeForJoystickControl(i, 3);
                    if (gamepad.leftTrigger != null && gamepad.leftTrigger.wasPressedThisFrame)
                        return ControlCodes.CodeForJoystickControl(i, 4);
                    if (gamepad.rightTrigger != null && gamepad.rightTrigger.wasPressedThisFrame)
                        return ControlCodes.CodeForJoystickControl(i, 5);
                }
                else if (device is Joystick joystick && joystick.trigger != null &&
                         joystick.trigger.wasPressedThisFrame)
                {
                    return ControlCodes.CodeForJoystickControl(i, 0);
                }
            }
            return -1;
        }

        /// <summary>Take the one sample a step is allowed to see (uses the last delta scale).</summary>
        public InputSample Sample() => Sample(DeltaScale);

        /// <summary>One tick with the frame's own <c>[0x12D70]</c> (FUN_00012F15).</summary>
        public InputSample Sample(uint deltaScale)
        {
            DeltaScale = deltaScale;
            EnsureActions();
            var settings = ConfigurationSettings.EnsureLoaded();
            Current = SampleBinding(settings.controls1, 0, true, Axis(Find(ActionRoll)), settings, deltaScale);
            return Current;
        }

        public InputSample Sample(in SimFrame frame) => Sample(frame.DeltaScale);

        InputSample SampleBinding(ControlBinding configured, int player, bool includePause, int roll,
                                  ConfigurationSettings settings, uint deltaScale)
        {
            var joystick1 = JoystickPresent(0);
            var joystick2 = JoystickPresent(1);
            bool mousePresent = Mouse.current != null;
            var binding = configured != null
                ? configured.WithDeviceFallback(joystick1, joystick2, mousePresent)
                : ControlBinding.Player1KeyboardDefault();

            int yaw = 0;
            int pitch = 0;
            int mouseX = 0, mouseY = 0;
            bool keyLeft = false, keyRight = false, keyUp = false, keyDown = false;
            switch (binding.scheme)
            {
                case ControlBinding.SchemeKeyboard:
                {
                    keyLeft = HeldCode(binding.left);
                    keyRight = HeldCode(binding.right);
                    keyUp = HeldCode(binding.up);
                    keyDown = HeldCode(binding.down);
                    int step = InputAxisRamp.Step(deltaScale);
                    InputAxisRamp.Apply(ref _axisYaw[player], step, keyLeft, keyRight);
                    InputAxisRamp.Apply(ref _axisPitch[player], step, keyUp, keyDown);
                    yaw = _axisYaw[player];
                    pitch = _axisPitch[player];
                    break;
                }
                case ControlBinding.SchemeJoystick1:
                case ControlBinding.SchemeJoystick2:
                {
                    int port = binding.scheme - ControlBinding.SchemeJoystick1;
                    if (TryReadJoystickRaw(port, out float rawX, out float rawY))
                    {
                        var calibration = port == 0 ? settings.joystick1 : settings.joystick2;
                        float x = rawX;
                        float y = rawY;
                        if (calibration != null) calibration.TryNormalize(rawX, rawY, out x, out y);
                        yaw = Mathf.RoundToInt(Mathf.Clamp(x, -1f, 1f) * GameplayConstants.AxisFullScale);
                        pitch = Mathf.RoundToInt(Mathf.Clamp(y, -1f, 1f) * GameplayConstants.AxisFullScale);
                        keyLeft = yaw < -InputSample.DirectionDeadzone;
                        keyRight = yaw > InputSample.DirectionDeadzone;
                        keyUp = pitch > InputSample.DirectionDeadzone;
                        keyDown = pitch < -InputSample.DirectionDeadzone;
                    }
                    break;
                }
                case ControlBinding.SchemeMouse:
                {
                    // Only the player's own driving takes the Mouse scheme: during the countdown,
                    // the pause popup, the Configuration overlay and the results the pointer
                    // drives the UI (the original's countdown gate 0x51169 zeroes the axes and
                    // the pause freezes the race loop).
                    if (!MouseControlActive)
                    {
                        ClearMouseMotion();
                        yaw = 0;
                        pitch = 0;
                        mouseX = 0;
                        mouseY = 0;
                        break;
                    }
                    // FUN_00059904 scheme 3 (0x5999C): drain the motion counters once, move each
                    // axis by its shifted count and clamp to ±0x4000; no ramp, no centring.
                    // The original counts are used at their own scale; InvertMouseY is the
                    // port's one preference.  The fractional count carries to the next sample.
                    Vector2 motion = ConsumeMouseMotion();
                    if (InvertMouseY) motion.y = -motion.y;
                    motion += _mouseRemainder;
                    mouseX = Mathf.RoundToInt(motion.x);
                    mouseY = Mathf.RoundToInt(motion.y);
                    _mouseRemainder = motion - new Vector2(mouseX, mouseY);
                    _mouseYaw[player] = OriginalMouseAxis.Yaw(_mouseYaw[player], mouseX);
                    _mousePitch[player] = OriginalMouseAxis.Pitch(_mousePitch[player], mouseY);
                    yaw = _mouseYaw[player];
                    pitch = _mousePitch[player];
                    keyLeft = yaw < -InputSample.DirectionDeadzone;
                    keyRight = yaw > InputSample.DirectionDeadzone;
                    keyUp = pitch < -InputSample.DirectionDeadzone;
                    keyDown = pitch > InputSample.DirectionDeadzone;
                    break;
                }
            }

            int buttons = 0;
            if (HeldCode(binding.accel)) buttons |= GameplayConstants.ButtonThrottle;
            if (HeldCode(binding.fire)) buttons |= GameplayConstants.ButtonFire;
            if (HeldCode(binding.select)) buttons |= GameplayConstants.ButtonSelectWeapon;
            if (settings.reverseAccelerator) buttons ^= GameplayConstants.ButtonThrottle;
            if (includePause && PauseHeld()) buttons |= GameplayConstants.ButtonPause;

            return new InputSample(yaw, pitch, roll, buttons, mouseX, mouseY,
                                   keyLeft, keyRight, keyUp, keyDown);
        }

        static bool HeldCode(int code)
        {
            if (ControlCodes.TryDecodeJoystickCode(code, out int joystickPort, out int joystickControl))
                return JoystickButtonPressed(joystickPort, joystickControl);

            var mouse = Mouse.current;
            if (code == ControlBinding.CodeLmb) return mouse != null && mouse.leftButton.isPressed;
            if (code == ControlBinding.CodeRmb) return mouse != null && mouse.rightButton.isPressed;

            var keyboard = Keyboard.current;
            if (keyboard == null || !ControlCodes.TryKey(code, out Key key)) return false;
            var control = keyboard[key];
            if (control != null && control.isPressed) return true;
            if (code == ControlBinding.CodeCtrl && keyboard.rightCtrlKey != null &&
                keyboard.rightCtrlKey.isPressed) return true;
            if (code == ControlBinding.CodeAlt && keyboard.rightAltKey != null &&
                keyboard.rightAltKey.isPressed) return true;
            if (code == ControlBinding.CodeEnter && keyboard.numpadEnterKey != null &&
                keyboard.numpadEnterKey.isPressed) return true;
            return false;
        }

        bool PauseHeld()
        {
            if (Held(ActionPause)) return true;
            var keyboard = Keyboard.current;
            return keyboard != null && keyboard.escapeKey.isPressed;
        }

        static int Axis(InputAction action)
        {
            if (action == null) return 0;
            float v = action.ReadValue<float>();
            if (v > 1f) v = 1f;
            if (v < -1f) v = -1f;
            return Mathf.RoundToInt(v * GameplayConstants.AxisFullScale);
        }

        /// <summary>
        /// Player 2's sample of the same step: the second binding record at 0x492CA through the
        /// second stick pair (0x5442C yaw, 0x5442E pitch, 0x54430 buttons - FUN_00059869), with
        /// no pause: the pause key is player 1's.
        /// </summary>
        public InputSample SampleSecond() => SampleSecond(DeltaScale);

        public InputSample SampleSecond(uint deltaScale)
        {
            DeltaScale = deltaScale;
            EnsureActions();
            var settings = ConfigurationSettings.EnsureLoaded();
            Second = SampleBinding(settings.controls2, 1, false, 0, settings, deltaScale);
            return Second;
        }

        public InputSample SampleSecond(in SimFrame frame) => SampleSecond(frame.DeltaScale);

        /// <summary>What the player has bound to an action, for a settings list ("Space", "Left Alt").</summary>
        public string Describe(string actionName, int bindingIndex = 0)
        {
            InputAction action = Find(actionName);
            if (action == null || bindingIndex < 0 || bindingIndex >= action.bindings.Count) return "";
            return action.GetBindingDisplayString(bindingIndex);
        }
    }
}
