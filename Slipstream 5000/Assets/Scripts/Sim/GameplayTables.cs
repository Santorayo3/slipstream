// MATHS.BIN - the sin/asin/atan tables the integer trig wrappers index (docs/formats/constants.md).
//
// The file is required gameplay content: it ships in the CD archive (SLIPCD.RES, entry
// "MATHS    ", 40 972 bytes) and nowhere else.  It is *not* committed or embedded in a build:
// the content layer extracts it from the user's CD/ISO/GOG folder and hands the bytes here.
//
// Layout (all little-endian u16):
//   0x0000  u16  T1 offset (0x0006)
//   0x0002  u16  T2 offset (0x4008)
//   0x0004  u16  T3 offset (0x800A)
//   T1     8193 entries: sin over 0..90 degrees, 16384 = 1.0
//   T2     8193 entries: asin over 0..1, units of 1/65536 turn (16384 = 90 degrees)
//   T3     4097 entries: atan over 0..1, units of 1/65536 turn
//
// The loader FUN_000211CE reads the three offsets from the file's own words, so the reader
// uses them too instead of hard-coding the addresses - a release whose tables moved still
// works, and a file that is not MATHS.BIN fails the structural check.
//
// This file is deliberately Unity-free: the Unity project compiles it as an asset and
// tools/gameplaytests links the very same file to prove it against the user's MATHS.BIN.
using System;
using System.IO;

namespace Slipstream.Sim
{
    /// <summary>The three integer tables of MATHS.BIN, hydrated from the user's file.</summary>
    public sealed class GameplayTables
    {
        public const int HeaderBytes = 6;
        public const int SinEntries = 8193;
        public const int AsinEntries = 8193;
        public const int AtanEntries = 4097;
        public const int FileBytes = 40972;                  // 0xA00C
        public const int SinOffset = 0x0006;                 // the shipped file's own header words
        public const int AsinOffset = 0x4008;
        public const int AtanOffset = 0x800A;

        /// <summary>sin over 0..90 degrees in 8192 steps; 16384 = 1.0.</summary>
        public readonly ushort[] Sin = new ushort[SinEntries];
        /// <summary>asin over [0,1] in 8192 steps; output in 1/65536 turn.</summary>
        public readonly ushort[] Asin = new ushort[AsinEntries];
        /// <summary>atan over [0,1] in 4096 steps; output in 1/65536 turn.</summary>
        public readonly ushort[] Atan = new ushort[AtanEntries];

        GameplayTables() { }

        /// <summary>Reads MATHS.BIN. Throws when the bytes are not that file.</summary>
        public static GameplayTables FromMathsBin(byte[] bytes)
        {
            GameplayTables tables;
            string error;
            if (!TryFromMathsBin(bytes, out tables, out error)) throw new InvalidDataException(error);
            return tables;
        }

        /// <summary>
        /// Reads MATHS.BIN without throwing, for the content layer: the table layout is verified here
        /// and nowhere else, so a user-supplied file gets one named reason instead of an exception.
        /// </summary>
        public static bool TryFromMathsBin(byte[] bytes, out GameplayTables tables, out string error)
        {
            tables = null;
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            if (bytes.Length < HeaderBytes + 2)
            {
                error = "MATHS.BIN is too short: " + bytes.Length + " bytes";
                return false;
            }

            int t1 = U16(bytes, 0), t2 = U16(bytes, 2), t3 = U16(bytes, 4);
            if (!CheckTable("T1 (sin)", bytes.Length, t1, SinEntries, out error)) return false;
            if (!CheckTable("T2 (asin)", bytes.Length, t2, AsinEntries, out error)) return false;
            if (!CheckTable("T3 (atan)", bytes.Length, t3, AtanEntries, out error)) return false;

            var t = new GameplayTables();
            for (int i = 0; i < SinEntries; i++) t.Sin[i] = U16(bytes, t1 + 2 * i);
            for (int i = 0; i < AsinEntries; i++) t.Asin[i] = U16(bytes, t2 + 2 * i);
            for (int i = 0; i < AtanEntries; i++) t.Atan[i] = U16(bytes, t3 + 2 * i);
            tables = t;
            error = null;
            return true;
        }

        /// <summary>Reads MATHS.BIN from disk (the extracted archive entry).</summary>
        public static GameplayTables FromFile(string path)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            return FromMathsBin(File.ReadAllBytes(path));
        }

        /// <summary>
        /// The documented generator.  Every entry of the shipped file equals
        /// floor(scale * f(i/n)) for the f in the table below; the proof is
        /// tools/gameplaytests comparing this against the user's MATHS.BIN entry by entry.
        /// The endpoints are exact and are written as such (the float evaluation of
        /// asin(1) / atan(1) is one ulp either side of the integer).
        /// </summary>
        public static GameplayTables Generate()
        {
            var t = new GameplayTables();
            for (int i = 0; i <= 8192; i++)
                t.Sin[i] = (ushort)Math.Floor(16384.0 * Math.Sin(Math.PI / 2.0 * i / 8192.0));
            t.Sin[SinEntries - 1] = 16384;

            for (int i = 0; i <= 8192; i++)
                t.Asin[i] = (ushort)Math.Floor(65536.0 * Math.Asin(i / 8192.0) / (2.0 * Math.PI));
            t.Asin[AsinEntries - 1] = 16384;

            for (int i = 0; i <= 4096; i++)
                t.Atan[i] = (ushort)Math.Floor(65536.0 * Math.Atan(i / 4096.0) / (2.0 * Math.PI));
            t.Atan[AtanEntries - 1] = 8192;

            return t;
        }

        /// <summary>Writes the documented file (used by the test to prove the generator).</summary>
        public byte[] ToMathsBin()
        {
            var b = new byte[FileBytes];
            int t1 = SinOffset, t2 = AsinOffset, t3 = AtanOffset;
            Put16(b, 0, t1); Put16(b, 2, t2); Put16(b, 4, t3);
            for (int i = 0; i < SinEntries; i++) Put16(b, t1 + 2 * i, Sin[i]);
            for (int i = 0; i < AsinEntries; i++) Put16(b, t2 + 2 * i, Asin[i]);
            for (int i = 0; i < AtanEntries; i++) Put16(b, t3 + 2 * i, Atan[i]);
            return b;
        }

        /// <summary>Returns the first entry that differs, or -1 when the two agree exactly.</summary>
        public static int FirstDifference(GameplayTables a, GameplayTables b)
        {
            for (int i = 0; i < SinEntries; i++)
                if (a.Sin[i] != b.Sin[i]) return i;
            for (int i = 0; i < AsinEntries; i++)
                if (a.Asin[i] != b.Asin[i]) return SinEntries + i;
            for (int i = 0; i < AtanEntries; i++)
                if (a.Atan[i] != b.Atan[i]) return SinEntries + AsinEntries + i;
            return -1;
        }

        static bool CheckTable(string name, int fileLength, int offset, int entries, out string error)
        {
            if (offset < HeaderBytes || (offset & 1) != 0)
            {
                error = name + " offset 0x" + offset.ToString("x") + " is not a table offset";
                return false;
            }
            long end = (long)offset + 2L * entries;
            if (end > fileLength)
            {
                error = name + " at 0x" + offset.ToString("x") + " needs " + (2 * entries) +
                        " bytes, file has " + fileLength;
                return false;
            }
            error = null;
            return true;
        }

        static ushort U16(byte[] b, int o)
        {
            if (o < 0 || o + 2 > b.Length) throw new InvalidDataException("MATHS.BIN read past the end at 0x" + o.ToString("x"));
            return (ushort)(b[o] | (b[o + 1] << 8));
        }

        static void Put16(byte[] b, int o, int v)
        {
            b[o] = (byte)v;
            b[o + 1] = (byte)(v >> 8);
        }
    }
}
