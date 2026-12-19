// The front end's hidden cheat switch - the word "REFINERY" typed at a menu list.
//
// FUN_0004CF09's input loop reads one key scancode per frame with FUN_0002029B and compares it
// with the dword sequence at 0x4CD43 (pointer in [0x4CD67], reset to 0x4CD43 at 0x4CF25):
//
//   0x4CD43  0x13  R
//   0x4CD47  0x12  E
//   0x4CD4B  0x21  F
//   0x4CD4F  0x17  I
//   0x4CD53  0x31  N
//   0x4CD57  0x12  E
//   0x4CD5B  0x13  R
//   0x4CD5F  0x15  Y
//   0x4CD63  0x00  end
//
// A matching key advances the pointer; a mismatch resets it to 0x4CD43 (0x4D20E); the terminating
// match toggles bit 0 of the global switch [0x53FC8] (0x4D207, XOR dword [0x53FC8],1).
//
// The switch's effects in the original:
//   0x5B1A4  Choose Track confirm bypasses the [0x493E6] gate (locked rows still carry CHTRACKB)
//   0x4C041, 0x4C0A0  the pod choices skip the price check and cash deduction
//   0x4C17F  the turbo choice skips the price check and cash deduction
//   0x4C3B2  a system purchase skips the price check and cash deduction
//   0x4C603, 0x4C8C2  the weapon/turbo grids' confirm skips the price check
//   0x4D2DF..0x4D31E  FUN_0004D2C5 draws the confirmation line "Cheating will get you everywhere."
//            (string 0x4D463) in SMALL.FNT, ink 0xFF, mode 2 across x 0..0x13F, pen row 0xBE (190)
//
// The word is the software house's name ("The Software Refinery"); the message string is the
// image's own, at 0x4D463.
namespace Slipstream.Game
{
    public static class CheatState
    {
        /// <summary>The global flag's address in the original image.</summary>
        public const int FlagAddress = 0x53FC8;

        /// <summary>The confirmation line at 0x4D463 (drawn by FUN_0004D2C5 when the flag is set).</summary>
        public const string Message = "Cheating will get you everywhere.";

        /// <summary>The message's font, [0x54382] = SMALL.FNT (7x8).</summary>
        public const string MessageFontId = "small.fnt";

        /// <summary>The solid ink 0xFF at 0x4D2F4 (the tail's white).</summary>
        public const int MessageInkIndex = 0xFF;

        /// <summary>0x4D30A/0x4D30F: mode 2 centred across columns 0..0x13F.</summary>
        public const int MessageLeft = 0;
        public const int MessageRight = 0x13F;

        /// <summary>0x4D319: the pen row is EDX = 0xBE (190).</summary>
        public const int MessageRow = 0xBE;

        /// <summary>The scan-code sequence at 0x4CD43: R E F I N E R Y.</summary>
        public static readonly int[] Sequence =
        {
            0x13, 0x12, 0x21, 0x17, 0x31, 0x12, 0x13, 0x15,
        };

        static bool _enabled;
        static int _index;

        /// <summary>The original's [0x53FC8].  Not saved: the switch is in-memory for the session.</summary>
        public static bool Enabled => _enabled;

        /// <summary>How many scan codes of the sequence have matched so far ([0x4CD67]'s progress).</summary>
        public static int Progress => _index;

        /// <summary>Sets the switch directly (tests, probes).</summary>
        public static void Set(bool enabled)
        {
            _enabled = enabled;
            _index = 0;
        }

        public static void Reset() => Set(false);

        /// <summary>Resets the sequence pointer to 0x4CD43 (done whenever a list screen opens).</summary>
        public static void ResetInput()
        {
            _index = 0;
        }

        /// <summary>
        /// Feeds one key scancode to the 0x4CD43 matcher.  Returns true when the word completed and
        /// the switch toggled (0x4D207); a mismatched code resets the pointer and does not start a
        /// new match with the same key, exactly as 0x4D20E does.
        /// </summary>
        public static bool Feed(int scanCode)
        {
            if (scanCode == Sequence[_index])
            {
                _index++;
                if (_index < Sequence.Length) return false;
                _index = 0;
                _enabled = !_enabled;
                return true;
            }

            _index = 0;
            return false;
        }
    }
}
