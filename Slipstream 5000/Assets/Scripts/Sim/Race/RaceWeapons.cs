// The cockpit's weapon display data: the weapon-name table FUN_0005C00F reads and the fixed
// strings FUN_0005C12D / FUN_0005BE65 print (docs/race-screen.md section 7).
//
// The names are *content*, not code: they live in the user's own image, so they are read from it at
// run time (RaceSession.ImageText) exactly as the original reads them.  This class only knows where
// they are and how to decode a record.
using System.Text;

namespace Slipstream.Sim
{
    public static class RaceWeapons
    {
        /// <summary>
        /// 0x5D612: the weapon table.  FUN_0005C00F multiplies the weapon index by 0x38 and adds this
        /// address, then copies the NUL-terminated name at the record's start (0x284A5).  Twelve
        /// records carry names - Blaster .. Mini Mines - and the bytes after record 11 are code/data,
        /// not a name.
        /// </summary>
        public const uint NameTable = 0x5D612;

        /// <summary>0x38: the stride FUN_0005C00F multiplies the index by.</summary>
        public const int RecordBytes = 0x38;

        /// <summary>How many records hold a name (measured; record 12 is not printable).</summary>
        public const int NameCount = 12;

        /// <summary>0x5BF29: the fixed "Turbo" FUN_0005BE65 prints for weapon type 3.</summary>
        public const uint TurboName = 0x5BF29;

        /// <summary>0x5C221 and 0x5C229: the state line FUN_0005C12D prints under an upgraded weapon.</summary>
        public const uint LoadingName = 0x5C221;
        public const uint ReadyName = 0x5C229;

        /// <summary>0x4000: the charge word at full - a full bar, and "READY" rather than "LOADING".</summary>
        public const int FullCharge = 0x4000;

        /// <summary>
        /// 0x2C: the record's sight half-angle in the game's 16-bit angle units (0x10000 = a turn).
        /// The ten weapons that have a sight carry 0x145 = 325 = 1.79 degrees; **Smoker and Mini Mines
        /// carry 0**, which is why `FUN_0005C234` returns before drawing anything for them.  The
        /// vehicle update doubles it when `word[vehicle + 0x46]` has bit 1 (`0x5105D`), and the aim
        /// scan `FUN_000140BF` tests candidates against its sine and cosine (measured in a race:
        /// `0x3FC` and `0x3FE0` at `0x1436E`/`0x14370`, a 3.57 degree half-angle).
        /// </summary>
        public const int SightAngleField = 0x2C;

        /// <summary>True when <paramref name="index"/> names a weapon the table knows.</summary>
        public static bool HasName(int index) => index >= 0 && index < NameCount;

        /// <summary>The image address of one name record.</summary>
        public static uint NameAddress(int index) => (uint)(NameTable + index * RecordBytes);

        /// <summary>The image address of a record's sight half-angle.</summary>
        public static uint SightAngleAddress(int index) => NameAddress(index) + SightAngleField;

        /// <summary>A weapon whose record carries a sight angle draws the cockpit's sight.</summary>
        public static bool HasSight(int angle) => angle != 0;

        /// <summary>
        /// The NUL-terminated text at the start of a record block, or null when the block holds none
        /// (no machine, an unreadable record, or a non-printable one).  The original copies the bytes
        /// verbatim and prints them with SMALLEST.FNT, whose range is 32..122.
        /// </summary>
        public static string Text(byte[] block)
        {
            if (block == null) return null;
            var text = new StringBuilder(block.Length);
            foreach (byte b in block)
            {
                if (b == 0) break;
                if (b < 32 || b >= 127) return null;
                text.Append((char)b);
            }
            return text.Length == 0 ? null : text.ToString();
        }
    }
}
