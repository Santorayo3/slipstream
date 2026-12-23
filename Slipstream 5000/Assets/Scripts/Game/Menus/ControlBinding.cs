// The two player control records at 0x492BA and 0x492CA and the scan-code/key-name table
// at 0x201BF (docs/formats/configuration.md, "Controls").  Each record is eight words:
//
//   +0  scheme   0 = Keyboard, 1 = Joystick 1, 2 = Joystick 2, 3 = Mouse
//   +2  left / axis 1 negative        +4  right / axis 1 positive
//   +6  up   / axis 2 negative        +8  down  / axis 2 positive
//   +A  button 0 = throttle / accel   +C  button 1 = fire
//   +E  button 2 = select weapon
//
// The code values are the original's own key/button table: PC scan codes for the keys, and
// 0x80..0x85 for the mouse buttons and the two joysticks' first two buttons.
using System;
using UnityEngine;

namespace Slipstream.Game
{
    [Serializable]
    public sealed class ControlBinding
    {
        public const int SchemeKeyboard = 0;
        public const int SchemeJoystick1 = 1;
        public const int SchemeJoystick2 = 2;
        public const int SchemeMouse = 3;

        // key/button codes from the original's table at 0x201BF
        public const int CodeLmb = 0x80;
        public const int CodeRmb = 0x81;
        public const int CodeJ1B1 = 0x82;
        public const int CodeJ1B2 = 0x83;
        public const int CodeJ2B1 = 0x84;
        public const int CodeJ2B2 = 0x85;

        // Port extension for the four modern gamepad shoulder/trigger controls on each of the
        // two joystick ports.  The original table ended at 0x85; these codes are recognised by
        // the rebind dialog and the sampler but are never written into the original image.
        public const int CodeJ1LeftShoulder = 0x86;
        public const int CodeJ1RightShoulder = 0x87;
        public const int CodeJ1LeftTrigger = 0x88;
        public const int CodeJ1RightTrigger = 0x89;
        public const int CodeJ2LeftShoulder = 0x8A;
        public const int CodeJ2RightShoulder = 0x8B;
        public const int CodeJ2LeftTrigger = 0x8C;
        public const int CodeJ2RightTrigger = 0x8D;
        public const int CodeJ1B3 = 0x8E;
        public const int CodeJ1B4 = 0x8F;
        public const int CodeJ2B3 = 0x90;
        public const int CodeJ2B4 = 0x91;

        public const int CodeJ1Lb = CodeJ1LeftShoulder;
        public const int CodeJ1Rb = CodeJ1RightShoulder;
        public const int CodeJ1Lt = CodeJ1LeftTrigger;
        public const int CodeJ1Rt = CodeJ1RightTrigger;
        public const int CodeJ2Lb = CodeJ2LeftShoulder;
        public const int CodeJ2Rb = CodeJ2RightShoulder;
        public const int CodeJ2Lt = CodeJ2LeftTrigger;
        public const int CodeJ2Rt = CodeJ2RightTrigger;
        public const int LastPseudoCode = CodeJ2B4;

        public const int CodeLeftArrow = 0x4B;
        public const int CodeRightArrow = 0x4D;
        public const int CodeUpArrow = 0x48;
        public const int CodeDownArrow = 0x50;
        public const int CodeCtrl = 0x1D;
        public const int CodeAlt = 0x38;
        public const int CodeSpace = 0x39;
        public const int CodeTab = 0x0F;
        public const int CodeEnter = 0x1C;
        public const int CodeBackspace = 0x0E;

        // The two records as the shipped image holds them (0x492BA / 0x492CA).
        public const int ImagePlayer1Scheme = SchemeJoystick1;
        public const int ImagePlayer1Left = CodeLeftArrow;
        public const int ImagePlayer1Right = CodeRightArrow;
        public const int ImagePlayer1Up = CodeUpArrow;
        public const int ImagePlayer1Down = CodeDownArrow;
        public const int ImagePlayer1Accel = CodeJ1B1;
        public const int ImagePlayer1Fire = CodeJ1B2;
        public const int ImagePlayer1Select = 0x1F; // S

        // The port's default Player 1 buttons (ConfigurationSettings.Defaults): a modern gamepad's
        // Accelerate on the right trigger, Shoot on the south face button, Select on the east
        // button - the image record's J1B1/J1B2/S were a mid-90s stick's first two buttons and a
        // keyboard key.
        public const int DefaultPlayer1Accel = CodeJ1RightTrigger;
        public const int DefaultPlayer1Fire = CodeJ1B1;
        public const int DefaultPlayer1Select = CodeJ1B2;

        public const int ImagePlayer2Scheme = SchemeKeyboard;
        public const int ImagePlayer2Left = 0x18;  // O
        public const int ImagePlayer2Right = 0x19; // P
        public const int ImagePlayer2Up = 0x10;    // Q
        public const int ImagePlayer2Down = 0x1E;  // A
        public const int ImagePlayer2Accel = 0x32; // M
        public const int ImagePlayer2Fire = 0x2D;  // X
        public const int ImagePlayer2Select = 0x2C; // Z

        // The record offsets of the seven rebindable entries, in the order the Player Controls
        // hit table lists them (rows 3..9; the table at 0x49094 is {6,2,4,8,0xE,0xC,0xA}).
        public static readonly int[] RebindOffsets = { 6, 2, 4, 8, 0xE, 0xC, 0xA };

        public int scheme;
        public int left;
        public int right;
        public int up;
        public int down;
        public int accel;
        public int fire;
        public int select;

        /// <summary>
        /// Player 1's default record: Joystick 1, arrows, right trigger / south / east (the port's
        /// default gamepad buttons, <see cref="DefaultPlayer1Accel"/> and the two beside it; the
        /// image's own record is the <see cref="ImagePlayer1Accel"/> triple J1B1/J1B2/S).
        /// </summary>
        public static ControlBinding Player1Default() => new ControlBinding
        {
            scheme = ImagePlayer1Scheme,
            left = ImagePlayer1Left,
            right = ImagePlayer1Right,
            up = ImagePlayer1Up,
            down = ImagePlayer1Down,
            accel = DefaultPlayer1Accel,
            fire = DefaultPlayer1Fire,
            select = DefaultPlayer1Select,
        };

        /// <summary>Player 2's record as the image holds it (Keyboard, O/P/Q/A, M/X/Z).</summary>
        public static ControlBinding Player2Default() => new ControlBinding
        {
            scheme = ImagePlayer2Scheme,
            left = ImagePlayer2Left,
            right = ImagePlayer2Right,
            up = ImagePlayer2Up,
            down = ImagePlayer2Down,
            accel = ImagePlayer2Accel,
            fire = ImagePlayer2Fire,
            select = ImagePlayer2Select,
        };

        /// <summary>Player 1 on a machine with no joystick (the keyboard branch of FUN_0004989C).</summary>
        public static ControlBinding Player1KeyboardDefault() => new ControlBinding
        {
            scheme = SchemeKeyboard,
            left = CodeLeftArrow,
            right = CodeRightArrow,
            up = CodeUpArrow,
            down = CodeDownArrow,
            accel = CodeSpace,
            fire = CodeAlt,
            select = CodeCtrl,
        };

        public ControlBinding Clone() => new ControlBinding
        {
            scheme = scheme,
            left = left,
            right = right,
            up = up,
            down = down,
            accel = accel,
            fire = fire,
            select = select,
        };

        /// <summary>
        /// The scheme word the guest machine's record takes for a host binding: the three
        /// non-keyboard schemes are the original ones (the guest's FUN_00059904 reads the
        /// gameport for Joystick 1/2 and its own mouse motion counters for Mouse).
        /// </summary>
        public static int MachineScheme(int scheme)
        {
            if (scheme == SchemeJoystick1) return SchemeJoystick1;
            if (scheme == SchemeJoystick2) return SchemeJoystick2;
            if (scheme == SchemeMouse) return SchemeMouse;
            return SchemeKeyboard;
        }

        /// <summary>
        /// The record the guest reads at 0x492BA (player 1) or 0x492CA (player 2) for a host
        /// binding: its scheme through <see cref="MachineScheme"/>, the seven key words
        /// otherwise (arrows and Space/Alt/Ctrl for player 1, O/P/Q/A and M/X/Z for player 2) -
        /// the plugin delivers every player's buttons and direction keys as those scan codes
        /// (plugin32.c, <c>g_player1_keys</c>/<c>g_player2_keys</c>).  A Mouse record keeps the
        /// keyboard words too: its scheme answers its buttons from them, and its two axes come
        /// from [0x1FBC8]/[0x1FBCA] instead of the direction words.
        /// </summary>
        public static ControlBinding MachineRecord(ControlBinding binding, int player)
        {
            var record = player == 2 ? Player2Default() : Player1KeyboardDefault();
            record.scheme = MachineScheme(binding != null ? binding.scheme : SchemeKeyboard);
            return record;
        }

        /// <summary>The record's 16 bytes: eight little-endian words, scheme first.</summary>
        public byte[] ToRecordBytes()
        {
            ushort[] words =
            {
                (ushort)scheme, (ushort)left, (ushort)right, (ushort)up,
                (ushort)down, (ushort)accel, (ushort)fire, (ushort)select,
            };
            var bytes = new byte[16];
            for (int i = 0; i < 8; i++)
            {
                bytes[i * 2] = (byte)(words[i] & 0xFF);
                bytes[i * 2 + 1] = (byte)(words[i] >> 8);
            }
            return bytes;
        }

        /// <summary>One of the record's seven binding words by its byte offset.</summary>
        public int Get(int offset)
        {
            switch (offset)
            {
                case 2: return left;
                case 4: return right;
                case 6: return up;
                case 8: return down;
                case 0xA: return accel;
                case 0xC: return fire;
                case 0xE: return select;
                default: return -1;
            }
        }

        public void Set(int offset, int code)
        {
            switch (offset)
            {
                case 2: left = code; break;
                case 4: right = code; break;
                case 6: up = code; break;
                case 8: down = code; break;
                case 0xA: accel = code; break;
                case 0xC: fire = code; break;
                case 0xE: select = code; break;
            }
        }

        /// <summary>
        /// The startup check at FUN_0004989C: a record that names an unavailable device falls back
        /// to the keyboard, and the joystick record's buttons become Space/Alt/Ctrl when that
        /// fallback happens (the image's P1 +A is 0x82; the port's default +A is the right trigger,
        /// so both are recognised).
        /// </summary>
        public void ApplyDeviceFallback(bool joystick1Present, bool joystick2Present, bool mousePresent)
        {
            if (scheme == SchemeJoystick1 && !joystick1Present)
            {
                scheme = SchemeKeyboard;
                if (accel == CodeJ1B1 || accel == DefaultPlayer1Accel)
                {
                    accel = CodeSpace;
                    fire = CodeAlt;
                    select = CodeCtrl;
                }
            }
            else if (scheme == SchemeJoystick2 && !joystick2Present)
            {
                scheme = SchemeKeyboard;
                if (accel == CodeJ2B1)
                {
                    accel = CodeSpace;
                    fire = CodeAlt;
                    select = CodeCtrl;
                }
            }
            else if (scheme == SchemeMouse && !mousePresent)
            {
                scheme = SchemeKeyboard;
            }
        }

        public ControlBinding WithDeviceFallback(bool joystick1Present, bool joystick2Present, bool mousePresent)
        {
            var copy = Clone();
            copy.ApplyDeviceFallback(joystick1Present, joystick2Present, mousePresent);
            return copy;
        }

        /// <summary>The scheme cycle at FUN_00049D12: 0..3 with a mouse, otherwise 0..2.</summary>
        public static int NextScheme(int scheme, bool mousePresent = true)
        {
            int limit = mousePresent ? 4 : 3;
            int next = scheme + 1;
            return next >= limit ? 0 : next;
        }

        public static void AddUsedCodes(ControlBinding binding, bool[] used)
        {
            if (binding == null || used == null) return;
            if (binding.scheme == SchemeKeyboard)
            {
                Mark(used, binding.left);
                Mark(used, binding.right);
                Mark(used, binding.up);
                Mark(used, binding.down);
                Mark(used, binding.accel);
                Mark(used, binding.fire);
                Mark(used, binding.select);
            }
            else
            {
                Mark(used, binding.accel);
                Mark(used, binding.fire);
                Mark(used, binding.select);
            }
        }

        static void Mark(bool[] used, int code)
        {
            if (code >= 0 && code < used.Length) used[code] = true;
        }

        static bool AnyMarked(ControlBinding binding, bool[] used)
        {
            if (binding == null || used == null) return false;
            if (binding.scheme == SchemeKeyboard)
            {
                return Contains(used, binding.left) || Contains(used, binding.right) ||
                       Contains(used, binding.up) || Contains(used, binding.down) ||
                       Contains(used, binding.accel) || Contains(used, binding.fire) ||
                       Contains(used, binding.select);
            }
            return Contains(used, binding.accel) || Contains(used, binding.fire) ||
                   Contains(used, binding.select);
        }

        static bool Contains(bool[] used, int code) =>
            code >= 0 && code < used.Length && used[code];

        /// <summary>
        /// FUN_00049B3A: a conflict exists when both players name the same non-keyboard scheme
        /// (the same joystick/mouse), or when any code one player uses is also used by the other.
        /// A keyboard player's record contributes all seven codes; a joystick/mouse player's
        /// record contributes its three button codes.
        /// </summary>
        public static bool HasConflict(ControlBinding first, ControlBinding second)
        {
            if (first == null || second == null) return false;
            if (first.scheme != SchemeKeyboard && second.scheme != SchemeKeyboard &&
                first.scheme == second.scheme)
                return true;

            var used = new bool[256];
            AddUsedCodes(first, used);
            return AnyMarked(second, used);
        }

        public void Clamp()
        {
            if (scheme < SchemeKeyboard || scheme > SchemeMouse) scheme = SchemeKeyboard;
            if (!ControlCodes.IsKnown(left)) left = CodeLeftArrow;
            if (!ControlCodes.IsKnown(right)) right = CodeRightArrow;
            if (!ControlCodes.IsKnown(up)) up = CodeUpArrow;
            if (!ControlCodes.IsKnown(down)) down = CodeDownArrow;
            if (!ControlCodes.IsKnown(accel)) accel = CodeSpace;
            if (!ControlCodes.IsKnown(fire)) fire = CodeAlt;
            if (!ControlCodes.IsKnown(select)) select = CodeCtrl;
        }
    }

    [Serializable]
    public sealed class JoystickCalibration
    {
        public bool calibrated;
        public float axis1Min = -1f;
        public float axis1Max = 1f;
        public float axis2Min = -1f;
        public float axis2Max = 1f;

        public void Reset()
        {
            calibrated = false;
            axis1Min = -1f;
            axis1Max = 1f;
            axis2Min = -1f;
            axis2Max = 1f;
        }

        public void Set(float minX, float maxX, float minY, float maxY)
        {
            axis1Min = Mathf.Clamp(minX, -1f, 1f);
            axis1Max = Mathf.Clamp(maxX, -1f, 1f);
            axis2Min = Mathf.Clamp(minY, -1f, 1f);
            axis2Max = Mathf.Clamp(maxY, -1f, 1f);
            calibrated = true;
        }

        public void Clamp()
        {
            if (axis1Min > axis1Max)
            {
                float t = axis1Min;
                axis1Min = axis1Max;
                axis1Max = t;
            }
            if (axis2Min > axis2Max)
            {
                float t = axis2Min;
                axis2Min = axis2Max;
                axis2Max = t;
            }
            axis1Min = Mathf.Clamp(axis1Min, -1f, 1f);
            axis1Max = Mathf.Clamp(axis1Max, -1f, 1f);
            axis2Min = Mathf.Clamp(axis2Min, -1f, 1f);
            axis2Max = Mathf.Clamp(axis2Max, -1f, 1f);
        }

        public bool TryNormalize(float rawX, float rawY, out float x, out float y)
        {
            if (!calibrated || axis1Max - axis1Min < 0.001f || axis2Max - axis2Min < 0.001f)
            {
                x = Mathf.Clamp(rawX, -1f, 1f);
                y = Mathf.Clamp(rawY, -1f, 1f);
                return false;
            }

            float midX = (axis1Max + axis1Min) * 0.5f;
            float midY = (axis2Max + axis2Min) * 0.5f;
            float halfX = (axis1Max - axis1Min) * 0.5f;
            float halfY = (axis2Max - axis2Min) * 0.5f;
            x = Mathf.Clamp((rawX - midX) / halfX, -1f, 1f);
            y = Mathf.Clamp((rawY - midY) / halfY, -1f, 1f);
            return true;
        }
    }

    /// <summary>The original's key/button code table at 0x201BF and its display names.</summary>
    public static class ControlCodes
    {
        public sealed class KeyEntry
        {
            public readonly int Code;
            public readonly UnityEngine.InputSystem.Key Key;
            public readonly string Name;

            public KeyEntry(int code, UnityEngine.InputSystem.Key key, string name)
            {
                Code = code;
                Key = key;
                Name = name;
            }
        }

        static readonly KeyEntry[] Entries =
        {
            new KeyEntry(0x1E, UnityEngine.InputSystem.Key.A, "A"),
            new KeyEntry(0x30, UnityEngine.InputSystem.Key.B, "B"),
            new KeyEntry(0x2E, UnityEngine.InputSystem.Key.C, "C"),
            new KeyEntry(0x20, UnityEngine.InputSystem.Key.D, "D"),
            new KeyEntry(0x12, UnityEngine.InputSystem.Key.E, "E"),
            new KeyEntry(0x21, UnityEngine.InputSystem.Key.F, "F"),
            new KeyEntry(0x22, UnityEngine.InputSystem.Key.G, "G"),
            new KeyEntry(0x23, UnityEngine.InputSystem.Key.H, "H"),
            new KeyEntry(0x17, UnityEngine.InputSystem.Key.I, "I"),
            new KeyEntry(0x24, UnityEngine.InputSystem.Key.J, "J"),
            new KeyEntry(0x25, UnityEngine.InputSystem.Key.K, "K"),
            new KeyEntry(0x26, UnityEngine.InputSystem.Key.L, "L"),
            new KeyEntry(0x32, UnityEngine.InputSystem.Key.M, "M"),
            new KeyEntry(0x31, UnityEngine.InputSystem.Key.N, "N"),
            new KeyEntry(0x18, UnityEngine.InputSystem.Key.O, "O"),
            new KeyEntry(0x19, UnityEngine.InputSystem.Key.P, "P"),
            new KeyEntry(0x10, UnityEngine.InputSystem.Key.Q, "Q"),
            new KeyEntry(0x13, UnityEngine.InputSystem.Key.R, "R"),
            new KeyEntry(0x1F, UnityEngine.InputSystem.Key.S, "S"),
            new KeyEntry(0x14, UnityEngine.InputSystem.Key.T, "T"),
            new KeyEntry(0x16, UnityEngine.InputSystem.Key.U, "U"),
            new KeyEntry(0x2F, UnityEngine.InputSystem.Key.V, "V"),
            new KeyEntry(0x11, UnityEngine.InputSystem.Key.W, "W"),
            new KeyEntry(0x2D, UnityEngine.InputSystem.Key.X, "X"),
            new KeyEntry(0x15, UnityEngine.InputSystem.Key.Y, "Y"),
            new KeyEntry(0x2C, UnityEngine.InputSystem.Key.Z, "Z"),
            new KeyEntry(0x02, UnityEngine.InputSystem.Key.Digit1, "1"),
            new KeyEntry(0x03, UnityEngine.InputSystem.Key.Digit2, "2"),
            new KeyEntry(0x04, UnityEngine.InputSystem.Key.Digit3, "3"),
            new KeyEntry(0x05, UnityEngine.InputSystem.Key.Digit4, "4"),
            new KeyEntry(0x06, UnityEngine.InputSystem.Key.Digit5, "5"),
            new KeyEntry(0x07, UnityEngine.InputSystem.Key.Digit6, "6"),
            new KeyEntry(0x08, UnityEngine.InputSystem.Key.Digit7, "7"),
            new KeyEntry(0x09, UnityEngine.InputSystem.Key.Digit8, "8"),
            new KeyEntry(0x0A, UnityEngine.InputSystem.Key.Digit9, "9"),
            new KeyEntry(0x0B, UnityEngine.InputSystem.Key.Digit0, "0"),
            new KeyEntry(0x1D, UnityEngine.InputSystem.Key.LeftCtrl, "Ctrl"),
            new KeyEntry(0x38, UnityEngine.InputSystem.Key.LeftAlt, "Alt"),
            new KeyEntry(0x39, UnityEngine.InputSystem.Key.Space, "Spc"),
            new KeyEntry(0x0F, UnityEngine.InputSystem.Key.Tab, "Tab"),
            new KeyEntry(0x1C, UnityEngine.InputSystem.Key.Enter, "Ent"),
            new KeyEntry(0x0E, UnityEngine.InputSystem.Key.Backspace, "Bsp"),
            new KeyEntry(0x48, UnityEngine.InputSystem.Key.UpArrow, "\u2191"),
            new KeyEntry(0x50, UnityEngine.InputSystem.Key.DownArrow, "\u2193"),
            new KeyEntry(0x4B, UnityEngine.InputSystem.Key.LeftArrow, "\u2190"),
            new KeyEntry(0x4D, UnityEngine.InputSystem.Key.RightArrow, "\u2192"),
        };

        static readonly string[] PseudoNames =
        {
            "LMB", "RMB",
            "J1B1", "J1B2", "J2B1", "J2B2",
            "J1LB", "J1RB", "J1LT", "J1RT",
            "J2LB", "J2RB", "J2LT", "J2RT",
            "J1B3", "J1B4", "J2B3", "J2B4",
        };

        public static int KeyEntryCount => Entries.Length;

        public static KeyEntry KeyEntryAt(int index) =>
            index >= 0 && index < Entries.Length ? Entries[index] : null;

        public static string Name(int code)
        {
            if (code >= ControlBinding.CodeLmb && code <= ControlBinding.LastPseudoCode)
                return PseudoNames[code - ControlBinding.CodeLmb];
            for (int i = 0; i < Entries.Length; i++)
                if (Entries[i].Code == code) return Entries[i].Name;
            return null;
        }

        public static bool IsKnown(int code) => Name(code) != null;

        /// <summary>
        /// Decodes a joystick/gamepad pseudo code into the original two ports (0/1) and the
        /// control slot: 0 face/button 1, 1 face/button 2, 2 left shoulder, 3 right shoulder,
        /// 4 left trigger, 5 right trigger, 6 face/button 3, 7 face/button 4.
        /// </summary>
        public static bool TryDecodeJoystickCode(int code, out int port, out int control)
        {
            port = 0;
            control = 0;
            switch (code)
            {
                case ControlBinding.CodeJ1B1: port = 0; control = 0; return true;
                case ControlBinding.CodeJ1B2: port = 0; control = 1; return true;
                case ControlBinding.CodeJ1LeftShoulder: port = 0; control = 2; return true;
                case ControlBinding.CodeJ1RightShoulder: port = 0; control = 3; return true;
                case ControlBinding.CodeJ1LeftTrigger: port = 0; control = 4; return true;
                case ControlBinding.CodeJ1RightTrigger: port = 0; control = 5; return true;
                case ControlBinding.CodeJ1B3: port = 0; control = 6; return true;
                case ControlBinding.CodeJ1B4: port = 0; control = 7; return true;
                case ControlBinding.CodeJ2B1: port = 1; control = 0; return true;
                case ControlBinding.CodeJ2B2: port = 1; control = 1; return true;
                case ControlBinding.CodeJ2LeftShoulder: port = 1; control = 2; return true;
                case ControlBinding.CodeJ2RightShoulder: port = 1; control = 3; return true;
                case ControlBinding.CodeJ2LeftTrigger: port = 1; control = 4; return true;
                case ControlBinding.CodeJ2RightTrigger: port = 1; control = 5; return true;
                case ControlBinding.CodeJ2B3: port = 1; control = 6; return true;
                case ControlBinding.CodeJ2B4: port = 1; control = 7; return true;
                default: return false;
            }
        }

        public static int CodeForJoystickControl(int port, int control)
        {
            if (port == 0)
            {
                switch (control)
                {
                    case 0: return ControlBinding.CodeJ1B1;
                    case 1: return ControlBinding.CodeJ1B2;
                    case 2: return ControlBinding.CodeJ1LeftShoulder;
                    case 3: return ControlBinding.CodeJ1RightShoulder;
                    case 4: return ControlBinding.CodeJ1LeftTrigger;
                    case 5: return ControlBinding.CodeJ1RightTrigger;
                    case 6: return ControlBinding.CodeJ1B3;
                    case 7: return ControlBinding.CodeJ1B4;
                }
            }
            else if (port == 1)
            {
                switch (control)
                {
                    case 0: return ControlBinding.CodeJ2B1;
                    case 1: return ControlBinding.CodeJ2B2;
                    case 2: return ControlBinding.CodeJ2LeftShoulder;
                    case 3: return ControlBinding.CodeJ2RightShoulder;
                    case 4: return ControlBinding.CodeJ2LeftTrigger;
                    case 5: return ControlBinding.CodeJ2RightTrigger;
                    case 6: return ControlBinding.CodeJ2B3;
                    case 7: return ControlBinding.CodeJ2B4;
                }
            }
            return -1;
        }

        public static bool TryKey(int code, out UnityEngine.InputSystem.Key key)
        {
            for (int i = 0; i < Entries.Length; i++)
            {
                if (Entries[i].Code == code)
                {
                    key = Entries[i].Key;
                    return true;
                }
            }
            key = default;
            return false;
        }

        public static int FromKey(UnityEngine.InputSystem.Key key)
        {
            for (int i = 0; i < Entries.Length; i++)
                if (Entries[i].Key == key) return Entries[i].Code;
            if (key == UnityEngine.InputSystem.Key.RightCtrl) return ControlBinding.CodeCtrl;
            if (key == UnityEngine.InputSystem.Key.RightAlt) return ControlBinding.CodeAlt;
            if (key == UnityEngine.InputSystem.Key.NumpadEnter) return ControlBinding.CodeEnter;
            return -1;
        }
    }
}
