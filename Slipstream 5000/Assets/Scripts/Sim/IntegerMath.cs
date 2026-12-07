// The integer trig wrappers and the square-root helpers (docs/formats/constants.md).
//
// Every wrapper is a transcription of the shipped bytes, not of a rounded cosine: the table
// lookup index rules, the 16-bit negate/quadrant arithmetic and the 32/16 division widths
// are the original's, because the simulation compares state, not pictures.
//
//   FUN_00024226  T1 lookup, index (AX & 0xFFFE) >> 1
//   FUN_0002423E  T2 lookup, index (AX & 0xFFFE) >> 1
//   FUN_0002420C  T3 lookup, index ((AX >> 1) & 0xFFFE) >> 1
//   FUN_00023270  sin(angle)          angle in 1/65536 turn, result 16384 = 1.0
//   FUN_0002329D  cos(angle)
//   FUN_00023231  tan(angle), 0..0x2000
//   FUN_000232CE  asin(value)         value 16384 = 1.0, result 1/65536 turn
//   FUN_00023365  asin2(a, b)         the two-argument form FUN_000231F4 uses
//   FUN_0002317D  atan2(a, b)         result 1/65536 turn
//   FUN_000233BD  floor(sqrt(uint32))
//   FUN_00023452  floor(sqrt(uint64))
//
// The square roots: the shipped code has an x87 path (FILD/FSQRT/FRNDINT/FISTP with the
// control word 0xF7F, i.e. round-toward-zero) and an integer fallback, selected by the
// FPU-present flag [0x21190].  Both return floor for the non-negative inputs the game uses.
// The machine model's BIOS equipment word has no maths coprocessor, so the corpus runs the
// integer fallback; this port implements the same floor, which the two paths prove equal.
//
// This file is deliberately Unity-free (see GameplayTables.cs).
using System;

namespace Slipstream.Sim
{
    /// <summary>The game's integer trig and square-root routines over a MATHS.BIN table set.</summary>
    public sealed class IntegerMath
    {
        public const ushort QuarterTurn = (ushort)GameplayConstants.QuarterTurn;   // 90 degrees
        public const ushort HalfTurn = (ushort)GameplayConstants.HalfTurn;         // 180 degrees
        public const ushort EighthTurn = (ushort)GameplayConstants.EighthTurn;     // 45 degrees
        public const int SinOne = GameplayConstants.SinOne;            // sin(90) and the asin/atan 90-degree output
        public const int AsinDirectLimit = GameplayConstants.AsinDirectLimit; // largest |v| served from T2 without the sqrt ladder
        public const uint AsinUnitSquared = GameplayConstants.AsinUnitSquared; // 16384^2, 1.0 in the asin ladder

        readonly GameplayTables _t;

        public IntegerMath(GameplayTables tables)
        {
            if (tables == null) throw new ArgumentNullException(nameof(tables));
            _t = tables;
        }

        public GameplayTables Tables { get { return _t; } }

        /// <summary>FUN_00024226. AX is an angle in 1/65536 turn, 0..0x4000.</summary>
        public ushort SinTable(ushort ax) { return _t.Sin[(ax & 0xFFFE) >> 1]; }

        /// <summary>FUN_0002423E. AX is a 0..0x4000 value (16384 = 1.0).</summary>
        public ushort AsinTable(ushort ax) { return _t.Asin[(ax & 0xFFFE) >> 1]; }

        /// <summary>FUN_0002420C. AX is a 0..0x4000 ratio (16384 = 1.0).</summary>
        public ushort AtanTable(ushort ax) { return _t.Atan[((ax >> 1) & 0xFFFE) >> 1]; }

        /// <summary>FUN_00023270: sin of an angle in 1/65536 turn, 16384 = 1.0.</summary>
        public short Sin(short angle) { return Sine(angle); }

        /// <summary>FUN_0002329D: cos of an angle in 1/65536 turn, 16384 = 1.0.</summary>
        public short Cos(short angle) { return Sine(unchecked((short)((ushort)angle + QuarterTurn))); }

        short Sine(short angle)
        {
            bool negate = angle < 0;
            ushort a = negate ? (ushort)(-(int)angle) : (ushort)angle;
            if (a >= QuarterTurn) a = (ushort)(HalfTurn - a);
            int r = SinTable(a);
            return (short)(negate ? -r : r);
        }

        /// <summary>
        /// FUN_00023231: tan(angle), angle 0..0x2000 (0..45 degrees).  Returns 16384 = 1.0.
        /// </summary>
        public short Tan(short angle)
        {
            ushort a = (ushort)angle;
            if (a == EighthTurn) return (short)QuarterTurn;

            int sin = SinTable(a);
            ushort cosAngle = unchecked((ushort)(0x4000 - a));   // NEG/ADD AX pair
            int cos = SinTable(cosAngle);
            if (cos == 0) throw new DivideByZeroException("tan: cos is zero at angle 0x" + a.ToString("x4"));
            return (short)((sin << 14) / cos);
        }

        /// <summary>FUN_000232CE: asin of a value, 16384 = 1.0; result in 1/65536 turn.</summary>
        public short Asin(short value)
        {
            bool negate = value < 0;
            int s = negate ? -value : value;
            if (s > QuarterTurn)
                throw new ArgumentOutOfRangeException(nameof(value), "asin is defined on |value| <= 16384");

            int r;
            if (s > AsinDirectLimit)
            {
                uint sq = (uint)(s * s);
                uint d = AsinUnitSquared - sq;
                r = QuarterTurn - AsinTable((ushort)Sqrt32(d));
            }
            else
            {
                r = AsinTable((ushort)s);
            }
            return (short)(negate ? -r : r);
        }

        /// <summary>
        /// FUN_00023365: the two-argument asin FUN_000231F4 uses.  When |a| is small it is
        /// asin(a); above the direct limit it becomes 16384 - asin(b), then b's sign folds
        /// the result into the other half-turn and a's sign mirrors it.
        /// </summary>
        public short Asin2(short a, short b)
        {
            int s = a < 0 ? -a : a;
            if (s > QuarterTurn) throw new ArgumentOutOfRangeException(nameof(a), "asin2 is defined on |a| <= 16384");

            int r;
            if (s > AsinDirectLimit)
            {
                int t = b < 0 ? -b : b;
                if (t > QuarterTurn)
                    throw new ArgumentOutOfRangeException(nameof(b), "asin2 is defined on |b| <= 16384");
                r = -AsinTable((ushort)t);
                r = (short)(r + QuarterTurn);
            }
            else
            {
                r = AsinTable((ushort)s);
            }
            if (b < 0)
            {
                r = -r;
                r += HalfTurn;
            }
            if (a < 0) r = -r;
            return (short)r;
        }

        /// <summary>FUN_0002317D: atan2(a, b) in 1/65536 turn, with the original's quadrant rules.</summary>
        public short Atan2(short a, short b)
        {
            int r;
            int bb = b;
            if (bb == 0)
            {
                r = QuarterTurn;
            }
            else
            {
                int ay = bb < 0 ? -bb : bb;
                int ax = a < 0 ? -a : a;
                if (ax == ay)
                {
                    r = EighthTurn;
                }
                else if (ax < ay)
                {
                    uint ratio = ((uint)ax << 14) / (uint)ay;
                    r = AtanTable((ushort)ratio);
                }
                else
                {
                    uint ratio = ((uint)ay << 14) / (uint)ax;
                    r = QuarterTurn - AtanTable((ushort)ratio);
                }
            }
            if (a >= 0) r = -r;
            if (b < 0) r = HalfTurn - r;
            return (short)r;
        }

        /// <summary>FUN_000233BD: floor(sqrt(v)); the translation's integer and x87 paths agree.</summary>
        public static uint Sqrt32(uint v)
        {
            ulong r = (ulong)Math.Sqrt(v);
            if (r > 0xFFFFUL) r = 0xFFFFUL;
            while (r > 0 && r * r > v) r--;
            while (r < 0xFFFFUL && (r + 1) * (r + 1) <= v) r++;
            return (uint)r;
        }

        /// <summary>
        /// FUN_00023452: floor(sqrt(v)) for a 64-bit value.  The integer fallback computes
        /// exactly this; the x87 path splits v>>1 and FSCALEs by 2, which for the odd values
        /// above 2^63 can be one low - a branch the machine model never takes ([0x21190] = 0).
        /// </summary>
        public static uint Sqrt64(ulong v)
        {
            ulong r = (ulong)Math.Sqrt(v);
            if (r > 0xFFFFFFFFUL) r = 0xFFFFFFFFUL;   // Math.Sqrt(ulong.MaxValue) rounds up to 2^32
            while (r > 0 && r * r > v) r--;
            while (r < 0xFFFFFFFFUL && (r + 1) * (r + 1) <= v) r++;
            return (uint)r;
        }
    }
}
