// Unit tests for the frozen gameplay tables (docs/formats/constants.md).
//
//   dotnet run --project tools\gameplaytests [-- --root <repo root>]
//
// The tests are the proof behind the doc:
//   * the documented generator reproduces the user's MATHS.BIN entry by entry, and the
//     rebuilt file is byte-identical to the shipped one;
//   * the trig wrappers agree with the mathematical definition to within the table's
//     quantisation, and the quadrant/sign rules are pinned by exact vectors;
//   * the integer square roots are exact floor(sqrt) at the k^2 boundaries and against
//     BigInteger for random values;
//   * every scalar in GameplayConstants appears in constants.md with the same value
//     (and the doc has no stale rows), which is the "read back by a test" criterion;
//   * the per-vehicle/per-track table reader checks the documented layout of the image.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Reflection;
using System.Text.RegularExpressions;
using Slipstream.Sim;

namespace GameplayTests
{
    static class Program
    {
        static int _passed, _failed, _skipped;
        static string _root;

        static int Main(string[] args)
        {
            _root = RootFromArgs(args);
            Console.WriteLine("gameplaytests: root " + _root);

            Run("maths/generator-matches-file", GeneratorMatchesShippedFile);
            Run("maths/file-roundtrip", FileRoundTrip);
            Run("maths/header-and-rejects", HeaderAndRejects);
            Run("maths/table-samples", TableSamples);
            Run("maths/table-monotonic", TableMonotonic);
            Run("trig/sin-cos-definition", SinCosDefinition);
            Run("trig/sin-cos-exact", SinCosExact);
            Run("trig/tan", TanValues);
            Run("trig/asin", AsinValues);
            Run("trig/asin-branch", AsinBranchContinuity);
            Run("trig/asin2", Asin2Signs);
            Run("trig/atan2-quadrants", Atan2Quadrants);
            Run("trig/atan2-definition", Atan2Definition);
            Run("sqrt/boundaries", SqrtBoundaries);
            Run("sqrt/random", SqrtRandom);
            Run("constants/doc-readback", DocReadBack);
            Run("tables/image-layout", ImageLayout);

            Console.WriteLine();
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "gameplaytests: {0} passed, {1} failed, {2} skipped", _passed, _failed, _skipped));
            return _failed == 0 ? 0 : 1;
        }

        // ---------------------------------------------------------------- harness

        static void Run(string name, Action test)
        {
            try
            {
                test();
                _passed++;
                Console.WriteLine("PASS " + name);
            }
            catch (SkipException e)
            {
                _skipped++;
                Console.WriteLine("SKIP " + name + " - " + e.Message);
            }
            catch (Exception e)
            {
                _failed++;
                Console.WriteLine("FAIL " + name + " - " + e.Message);
            }
        }

        sealed class SkipException : Exception { public SkipException(string m) : base(m) { } }

        static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception(message);
        }

        static string RootFromArgs(string[] args)
        {
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "--root") return Path.GetFullPath(args[i + 1]);
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "docs", "formats", "constants.md"))) return dir.FullName;
                dir = dir.Parent;
            }
            return Directory.GetCurrentDirectory();
        }

        // The oracle: the shipped MATHS.BIN. Tests that need it skip in a clean checkout.
        static GameplayTables Tables()
        {
            return GameplayTables.FromFile(MathsPath());
        }

        // Behaviour tests (table properties, the trig wrappers) need *a* table set, not the
        // original bytes: maths/generator-matches-file is what ties Generate() to the oracle.
        static GameplayTables BehaviourTables()
        {
            var path = MathsPathOrNull();
            return File.Exists(path) ? GameplayTables.FromFile(path) : GameplayTables.Generate();
        }

        static string MathsPathOrNull()
        {
            var path = Environment.GetEnvironmentVariable("SLIP_MATHS_BIN");
            return string.IsNullOrEmpty(path) ? Path.Combine(_root, "build32", "maths.bin") : path;
        }

        static string MathsPath()
        {
            var path = MathsPathOrNull();
            if (!File.Exists(path))
                throw new SkipException("no MATHS.BIN at " + path + " (extract it: tools\\formats\\res-read.ps1 -Res res\\game\\SLIPCD.RES -Extract MATHS -Out build32\\maths.bin)");
            return path;
        }

        // ---------------------------------------------------------------- MATHS.BIN

        static void GeneratorMatchesShippedFile()
        {
            var shipped = Tables();
            var generated = GameplayTables.Generate();
            int first = GameplayTables.FirstDifference(shipped, generated);
            if (first >= 0)
            {
                int which = first < GameplayTables.SinEntries ? 0
                          : first < GameplayTables.SinEntries + GameplayTables.AsinEntries ? 1 : 2;
                int index = first - (which == 0 ? 0 : which == 1 ? GameplayTables.SinEntries
                                                               : GameplayTables.SinEntries + GameplayTables.AsinEntries);
                string[] names = { "T1", "T2", "T3" };
                ushort a = which == 0 ? shipped.Sin[index] : which == 1 ? shipped.Asin[index] : shipped.Atan[index];
                ushort b = which == 0 ? generated.Sin[index] : which == 1 ? generated.Asin[index] : generated.Atan[index];
                throw new Exception(string.Format("{0}[{1}]: file {2}, generated {3}", names[which], index, a, b));
            }
        }

        static void FileRoundTrip()
        {
            var shipped = File.ReadAllBytes(MathsPath());
            var rebuilt = GameplayTables.Generate().ToMathsBin();
            Check(shipped.Length == rebuilt.Length,
                  "length " + shipped.Length + " vs rebuilt " + rebuilt.Length);
            for (int i = 0; i < shipped.Length; i++)
                if (shipped[i] != rebuilt[i])
                    throw new Exception(string.Format("byte 0x{0:x}: file {1:x2}, rebuilt {2:x2}", i, shipped[i], rebuilt[i]));
        }

        static void HeaderAndRejects()
        {
            // The parser is the subject here, so the file it is fed can be the generated one.
            var bytes = GameplayTables.Generate().ToMathsBin();
            Check(bytes.Length == GameplayTables.FileBytes, "file is " + bytes.Length + " bytes");
            Check(U16(bytes, 0) == GameplayTables.SinOffset, "T1 header word " + U16(bytes, 0).ToString("x"));
            Check(U16(bytes, 2) == GameplayTables.AsinOffset, "T2 header word " + U16(bytes, 2).ToString("x"));
            Check(U16(bytes, 4) == GameplayTables.AtanOffset, "T3 header word " + U16(bytes, 4).ToString("x"));

            var bad = (byte[])bytes.Clone();
            bad[0] = 0x04;                                  // T1 at 0x0004: inside the header
            bad[1] = 0x00;
            try { GameplayTables.FromMathsBin(bad); throw new Exception("a T1 inside the header was accepted"); }
            catch (InvalidDataException) { }

            bad = (byte[])bytes.Clone();
            bad[0] = 0x07;                                  // odd table offset
            bad[1] = 0x00;
            try { GameplayTables.FromMathsBin(bad); throw new Exception("an odd T1 offset was accepted"); }
            catch (InvalidDataException) { }

            var shortFile = new byte[100];
            try { GameplayTables.FromMathsBin(shortFile); throw new Exception("a 100-byte file was accepted"); }
            catch (InvalidDataException) { }

            try { GameplayTables.FromMathsBin(null); throw new Exception("null was accepted"); }
            catch (ArgumentNullException) { }
        }

        static ushort U16(byte[] b, int o) { return (ushort)(b[o] | (b[o + 1] << 8)); }

        static void TableSamples()
        {
            var t = BehaviourTables();
            // degrees -> T1 index: i = angle / 90 * 8192
            Check(t.Sin[0] == 0, "sin(0) " + t.Sin[0]);
            Check(t.Sin[2048] == 6269, "sin(22.5) " + t.Sin[2048]);
            Check(t.Sin[4096] == 11585, "sin(45) " + t.Sin[4096]);
            Check(t.Sin[8192] == 16384, "sin(90) " + t.Sin[8192]);
            // T2 index: i = value * 8192
            Check(t.Asin[0] == 0, "asin(0) " + t.Asin[0]);
            Check(t.Asin[2048] == 2635, "asin(0.25) " + t.Asin[2048]);
            Check(t.Asin[4096] == 5461, "asin(0.5) " + t.Asin[4096]);
            Check(t.Asin[8192] == 16384, "asin(1) " + t.Asin[8192]);
            // T3 index: i = value * 4096
            Check(t.Atan[0] == 0, "atan(0) " + t.Atan[0]);
            Check(t.Atan[1024] == 2555, "atan(0.25) " + t.Atan[1024]);
            Check(t.Atan[2048] == 4836, "atan(0.5) " + t.Atan[2048]);
            Check(t.Atan[3072] == 6711, "atan(0.75) " + t.Atan[3072]);
            Check(t.Atan[4096] == 8192, "atan(1) " + t.Atan[4096]);
        }

        static void TableMonotonic()
        {
            var t = BehaviourTables();
            for (int i = 1; i < t.Sin.Length; i++)
                Check(t.Sin[i] >= t.Sin[i - 1], "sin drops at " + i);
            for (int i = 1; i < t.Asin.Length; i++)
                Check(t.Asin[i] >= t.Asin[i - 1], "asin drops at " + i);
            for (int i = 1; i < t.Atan.Length; i++)
                Check(t.Atan[i] >= t.Atan[i - 1], "atan drops at " + i);
        }

        // ---------------------------------------------------------------- wrappers

        static void SinCosDefinition()
        {
            var m = new IntegerMath(BehaviourTables());
            for (int a = -32768; a <= 32767; a += 7)
            {
                double rad = 2.0 * Math.PI * a / 65536.0;
                double sin = 16384.0 * Math.Sin(rad);
                double cos = 16384.0 * Math.Cos(rad);
                Check(Math.Abs(m.Sin((short)a) - sin) <= 3.0, "sin(" + a + "): " + m.Sin((short)a) + " vs " + sin);
                Check(Math.Abs(m.Cos((short)a) - cos) <= 3.0, "cos(" + a + "): " + m.Cos((short)a) + " vs " + cos);
            }
        }

        static void SinCosExact()
        {
            var m = new IntegerMath(BehaviourTables());
            Check(m.Sin(0) == 0, "sin(0)");
            Check(m.Sin((short)0x2000) == 11585, "sin(45)");
            Check(m.Sin((short)0x4000) == 16384, "sin(90)");
            Check(m.Sin(unchecked((short)0x8000)) == 0, "sin(180)");
            Check(m.Sin(unchecked((short)0xC000)) == -16384, "sin(270)");
            Check(m.Sin(-0x2000) == -11585, "sin(-45)");
            Check(m.Cos(0) == 16384, "cos(0)");
            Check(m.Cos((short)0x4000) == 0, "cos(90)");
            Check(m.Cos(unchecked((short)0x8000)) == -16384, "cos(180)");
            Check(m.Cos(-0x2000) == 11585, "cos(-45)");
        }

        static void TanValues()
        {
            var m = new IntegerMath(BehaviourTables());
            Check(m.Tan(0) == 0, "tan(0)");
            Check(m.Tan((short)0x2000) == 0x4000, "tan(45)");
            // (sin(22.5) << 14) / cos(22.5), both straight from T1
            int sin = m.SinTable(0x1000), cos = m.SinTable(0x3000);
            Check(m.Tan((short)0x1000) == (short)((sin << 14) / cos), "tan(22.5) = " + m.Tan(0x1000));
        }

        static void AsinValues()
        {
            var m = new IntegerMath(BehaviourTables());
            Check(m.Asin(0) == 0, "asin(0)");
            Check(m.Asin(8192) == 5461, "asin(0.5) " + m.Asin(8192));
            Check(m.Asin(16384) == 16384, "asin(1) " + m.Asin(16384));
            Check(m.Asin(-16384) == -16384, "asin(-1) " + m.Asin(-16384));
            Check(m.Asin(-8192) == -m.Asin(8192), "asin is odd at 0.5");
            for (int v = -16000; v <= 16000; v += 61)
            {
                double expected = 65536.0 * Math.Asin(v / 16384.0) / (2.0 * Math.PI);
                Check(Math.Abs(m.Asin((short)v) - expected) <= 3.0,
                      "asin(" + v + "): " + m.Asin((short)v) + " vs " + expected);
            }
        }

        static void AsinBranchContinuity()
        {
            var m = new IntegerMath(BehaviourTables());
            // The direct table stops above 0x2d42; the sqrt ladder takes over.  Its sqrt is an
            // integer floor, so the branch can step by up to ~1.4 output units plus the table's
            // own floor - a jump of 3 or 4 is the quantisation, a jump of tens would be a bug.
            for (int v = 0x2D30; v <= 0x2D60; v++)
            {
                int d = m.Asin((short)v) - m.Asin((short)(v - 1));
                Check(d >= 0 && d <= 4, "asin jump at " + v + ": " + d);
            }
        }

        static void Asin2Signs()
        {
            var m = new IntegerMath(BehaviourTables());
            // With |a| at or below the direct limit, asin2 is the table value of a.
            Check(m.Asin2(0x1000, 0x1000) == m.AsinTable(0x1000), "asin2 small a, b>0");
            // b < 0 folds the result into the other half-turn.
            Check(m.Asin2(0x1000, -0x1000) == (short)(-m.AsinTable(0x1000) + 0x8000), "asin2 small a, b<0");
            // a < 0 mirrors the result.
            Check(m.Asin2(-0x1000, 0x1000) == -m.AsinTable(0x1000), "asin2 negative a");
            // Above the limit the b table is complemented rather than a's.
            short big = m.Asin2(0x3000, 0x1000);
            Check(big == (short)(0x4000 - m.AsinTable(0x1000)), "asin2 large a: " + big);
            Check(m.Asin2(0x3000, -0x1000) ==
                  (short)(-(short)(0x4000 - m.AsinTable(0x1000)) + 0x8000), "asin2 large a, b<0");
        }

        static void Atan2Quadrants()
        {
            var m = new IntegerMath(BehaviourTables());
            Check(m.Atan2(0, 16384) == 0, "atan2(0, 1)");
            Check(m.Atan2(16384, 16384) == -0x2000, "atan2(1, 1) = -45deg");
            Check(m.Atan2(-16384, 16384) == 0x2000, "atan2(-1, 1) = +45deg");
            Check(m.Atan2(16384, 0) == -0x4000, "atan2(1, 0) = -90deg");
            Check(m.Atan2(-16384, 0) == 0x4000, "atan2(-1, 0) = +90deg");
            Check(m.Atan2(0, -16384) == unchecked((short)0x8000), "atan2(0, -1) = 180deg");
            Check(m.Atan2(16384, -16384) == unchecked((short)(0x8000 + 0x2000)), "atan2(1, -1) = -135deg");
            Check(m.Atan2(-16384, -16384) == unchecked((short)(0x8000 - 0x2000)), "atan2(-1, -1) = +135deg");
        }

        static void Atan2Definition()
        {
            var m = new IntegerMath(BehaviourTables());
            for (int b = -16000; b <= 16000; b += 449)
            {
                for (int a = -16000; a <= 16000; a += 557)
                {
                    if (a == 0 && b == 0) continue;
                    double expected = 65536.0 * Math.Atan2(-a, b) / (2.0 * Math.PI);
                    int d = m.Atan2((short)a, (short)b) - (int)Math.Round(expected);
                    d = ((d + 32768) & 0xFFFF) - 32768;
                    Check(Math.Abs(d) <= 4, "atan2(" + a + "," + b + "): " + m.Atan2((short)a, (short)b) + " vs " + expected);
                }
            }
        }

        // ---------------------------------------------------------------- square roots

        static void SqrtBoundaries()
        {
            for (long k = 1; k <= 65535; k += 251)
            {
                uint sq = (uint)(k * k);
                Check(IntegerMath.Sqrt32(sq) == (uint)k, "sqrt32(" + sq + ")");
                if (sq > 0) Check(IntegerMath.Sqrt32(sq - 1) == (uint)(k - 1), "sqrt32(" + (sq - 1) + ")");
                Check(IntegerMath.Sqrt32(sq + 1) == (uint)k, "sqrt32(" + (sq + 1) + ")");
                Check(IntegerMath.Sqrt32(sq + (uint)k) == (uint)k, "sqrt32(" + (sq + k) + ")");
            }
            Check(IntegerMath.Sqrt32(0) == 0, "sqrt32(0)");
            Check(IntegerMath.Sqrt32(uint.MaxValue) == 65535, "sqrt32(max)");
        }

        static void SqrtRandom()
        {
            var rng = new Random(5000);
            for (int i = 0; i < 20000; i++)
            {
                uint v = (uint)(rng.NextDouble() * 4294967295.0);
                Check(IntegerMath.Sqrt32(v) == (uint)BigSqrt(v), "sqrt32(" + v + ")");
                ulong w = ((ulong)(uint)rng.Next() << 32) | (uint)rng.Next();
                Check(IntegerMath.Sqrt64(w) == (uint)BigSqrt(w), "sqrt64(" + w + ")");
            }
            // The 64-bit boundaries where a double-only implementation drifts.
            for (ulong k = 0xFFFFFFF0UL; k <= 0xFFFFFFFFUL; k++)
            {
                ulong sq = k * k;
                Check(IntegerMath.Sqrt64(sq) == (uint)k, "sqrt64(k^2) k=" + k);
                Check(IntegerMath.Sqrt64(sq - 1) == (uint)(k - 1), "sqrt64(k^2-1) k=" + k);
                Check(IntegerMath.Sqrt64(sq + 1) == (uint)k, "sqrt64(k^2+1) k=" + k);
            }
            Check(IntegerMath.Sqrt64(ulong.MaxValue) == 4294967295u, "sqrt64(max)");
        }

        static BigInteger BigSqrt(ulong v) { return BigSqrt(new BigInteger(v)); }
        static BigInteger BigSqrt(uint v) { return BigSqrt(new BigInteger(v)); }

        static BigInteger BigSqrt(BigInteger n)
        {
            if (n <= 0) return 0;
            BigInteger x = BigInteger.One << (int)((n.GetBitLength() + 1) / 2);
            while (true)
            {
                BigInteger y = (x + n / x) >> 1;
                if (y >= x) return x;
                x = y;
            }
        }

        // ---------------------------------------------------------------- constants.md

        static void DocReadBack()
        {
            var doc = Path.Combine(_root, "docs", "formats", "constants.md");
            if (!File.Exists(doc)) throw new Exception("missing " + doc);

            // The constants block is the machine-readable half of the doc: one "| Name | value |"
            // row per public const in GameplayConstants / GameplayTables.
            var documented = new Dictionary<string, string>(StringComparer.Ordinal);
            var row = new Regex(@"^\|\s*([A-Za-z][A-Za-z0-9]*)\s*\|\s*([^|]+?)\s*\|");
            bool inside = false;
            int lines = 0;
            foreach (var line in File.ReadAllLines(doc))
            {
                if (line.Contains("constants:begin")) { inside = true; continue; }
                if (line.Contains("constants:end")) { inside = false; continue; }
                if (!inside) continue;
                lines++;
                var m = row.Match(line);
                if (!m.Success) continue;
                string name = m.Groups[1].Value, value = m.Groups[2].Value.Trim();
                if (!IsNumber(value)) continue;                       // header / separator rows
                if (documented.ContainsKey(name)) throw new Exception("constants.md lists " + name + " twice");
                documented[name] = value;
            }
            Check(inside == false, "constants:begin without constants:end");
            Check(lines > 0, "constants.md has no constants:begin/end block");
            Check(documented.Count > 20, "constants.md has only " + documented.Count + " constant rows");

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (Type type in new[] { typeof(GameplayConstants), typeof(GameplayTables) })
            {
                foreach (var f in type.GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    if (!f.IsLiteral) continue;                              // const only
                    if (f.FieldType != typeof(int) && f.FieldType != typeof(uint) && f.FieldType != typeof(ushort)) continue;
                    string value = Convert.ToString(f.GetRawConstantValue(), CultureInfo.InvariantCulture);
                    long expected = ToLong(value);
                    if (!documented.ContainsKey(f.Name))
                        throw new Exception("constants.md has no row for " + f.Name + " (= " + value + ")");
                    long docValue = ToLong(documented[f.Name]);
                    Check(docValue == expected, "constants.md says " + f.Name + " = " + documented[f.Name] +
                                                ", code says " + value);
                    seen.Add(f.Name);
                }
            }
            foreach (var kv in documented)
                if (!seen.Contains(kv.Key))
                    throw new Exception("constants.md documents " + kv.Key + ", which the code does not define");
        }

        static bool IsNumber(string s)
        {
            s = s.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
            else if (s.StartsWith("-0x", StringComparison.OrdinalIgnoreCase)) s = s.Substring(3);
            else if (s.StartsWith("-", StringComparison.Ordinal)) s = s.Substring(1);
            if (s.Length == 0) return false;
            foreach (char c in s)
                if (!Uri.IsHexDigit(c)) return false;
            return true;
        }

        static long ToLong(string s)
        {
            s = s.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return Convert.ToInt64(s.Substring(2), 16);
            if (s.StartsWith("-0x", StringComparison.OrdinalIgnoreCase)) return -Convert.ToInt64(s.Substring(3), 16);
            return long.Parse(s, CultureInfo.InvariantCulture);
        }

        // ---------------------------------------------------------------- the image

        static void ImageLayout()
        {
            var image = Path.Combine(_root, "re", "import", "slipstrm.img");
            if (!File.Exists(image))
                throw new SkipException("no flat image at " + image + " (tools\\ghidra\\le-image.ps1 builds it)");

            var data = GameplayData.FromImage(File.ReadAllBytes(image));
            Check(data.Vehicle.Length == GameplayConstants.VehicleCount, "vehicle count");
            foreach (var v in data.Vehicle)
                Check(v.Length == GameplayConstants.VehicleFields, "vehicle field count");
            Check(data.Track.Length == GameplayConstants.TrackClassCount, "track class count");
            foreach (var c in data.Track)
            {
                Check(c.Length == GameplayConstants.TrackCount, "track count");
                foreach (var t in c) Check(t.Length == GameplayConstants.TrackFields, "track field count");
            }
            Check(data.TrackPowerOffset.Length == GameplayConstants.TrackCount, "track power offsets");
            Check(data.RankPowerBonus.Length == GameplayConstants.RankPowerBonusCount, "rank bonus count");
            // Rank 0 is "no bonus"; from rank 1 on the table falls with the rank.
            Check(data.RankPowerBonus[0] == 0, "rank 0 bonus is " + data.RankPowerBonus[0]);
            for (int i = 2; i < data.RankPowerBonus.Length; i++)
                Check(data.RankPowerBonus[i] <= data.RankPowerBonus[i - 1],
                      "rank power bonus is not non-increasing at " + i);

            // The Choose Track rows must be a permutation of 1..10: one row per track.
            Check(data.TrackMenuOrder.Length == GameplayConstants.TrackMenuRows, "track menu row count");
            var seen = new bool[GameplayConstants.TrackCount + 1];
            foreach (int id in data.TrackMenuOrder)
            {
                Check(id >= 1 && id <= GameplayConstants.TrackCount, "track menu id " + id + " out of range");
                Check(!seen[id], "track menu lists track " + id + " twice");
                seen[id] = true;
            }
            for (int t = 1; t <= GameplayConstants.TrackCount; t++)
                Check(seen[t], "track menu never lists track " + t);
        }
    }
}
