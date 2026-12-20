// The Software Refinery studio-logo screen (FUN_00056766, docs/formats/mainmenu.md).
//
// The executable itself shows this after the static GREMLOGO.SPR screen (FUN_000565FE):
// SOFTLOGO.SPR is the backdrop, GLOBE.SHP with SPDTEST.MAT is drawn in front of it, SHADE1.FNT
// prints one credit entry at a time for 2000 ms, and REFINERY.SMP plays once.  The words below
// are the two 17-entry tables at 0x56B06 (normal) and 0x56DB8 (the PAT PHELAN easter egg), with
// the screen's own constants measured from the same routine.
using System;
using Slipstream.Sim;
using UnityEngine;

namespace Slipstream.Game
{
    /// <summary>The constants, text tables and small state machines of FUN_000565FE/0x56766.</summary>
    public static class RefineryScreen
    {
        public const string GremlinSpriteId = "gremlogo.spr";
        public const string BackdropId = "softlogo.spr";
        public const string MeshId = "globe.shp";
        public const string MaterialId = "spdtest.mat";
        public const string CreditFontId = "shade1.fnt";
        public const string VersionFontId = "small.fnt";

        /// <summary>The hidden V-key line at 0x56716, printed at row 0xBE in SMALL.FNT.</summary>
        public const string VersionText = "Version ID: 24/04/95@14:36:40/CD";

        /// <summary>The key sequence at 0x5673A (scan codes 0x19,0x1E,0x14,0x19,0x23,0x12,0x26,0x1E,0x31).</summary>
        public const string PatPhelan = "PATPHELAN";

        public const int ScreenWidth = 320;
        public const int ScreenHeight = 200;

        /// <summary>Credit pen row (EDX=0xB4 at 0x569FF).</summary>
        public const int CreditRow = 0xB4;

        /// <summary>The version line's pen row (EDX=0xBE at 0x56691).</summary>
        public const int VersionRow = 0xBE;

        /// <summary>[0x56AE4]: each credit entry stays for 2000 ms (0x7D0 at 0x5691B).</summary>
        public const int CreditPageMs = 0x7D0;

        /// <summary>The 3D window's centre (EBP=0x104, EDI=0x28 at 0x568D1).</summary>
        public const int GlobeCentreX = 0x104;
        public const int GlobeCentreY = 0x28;

        /// <summary>The 3D library's focal length ([0x18108] = 0x100).</summary>
        public const int GlobeFocalPixels = 0x100;

        /// <summary>0x29BA8(0xC8, 0x4074, 0x15E, 0) on [0x56AF0], clamped to 0x898 at 0x569D5.</summary>
        public const int GlobeTweenStart = 0xC8;
        public const int GlobeTweenTarget = 0x4074;
        public const int GlobeTweenFrames = 0x15E;
        public const int GlobeMinDepth = 0x898;
        public const float TickHz = 70f;

        /// <summary>FUN_0002D91A's scroll rows: ([0x2C420] * height) >> 14.</summary>
        public static int TextureScrollRows(int textureAngle, int height) =>
            height > 0 ? (textureAngle * height) >> 14 : 0;

        /// <summary>The credits at 0x56B06 (English, [0x5400C] = 0).</summary>
        public static readonly string[] EnglishCredits =
        {
            "Copyright (C) 1995, Gremlin Interactive Ltd\rCopyright (C) 1995, The Software Refinery Ltd",
            "Game Design\rThe Software Refinery Ltd & Gremlin Interactive Ltd",
            "Game Programmers\rCiaran Gultnieks   Ian Martin",
            "Game Artist\rMark Griffiths",
            "Track Design\rThe Software Refinery Ltd",
            "Sound Technology\rSound Operating System by Human Machine Interface",
            "Lipsynch\rWai-Ming Yuen",
            "Music\rNeil Biggin   Chris Adams",
            "Sound Effects\rPatrick Phelan",
            "Speech Production\rRob Rackstraw, Melissa Sindex, The Voice Box, ...",
            "Speech Production\rNeil Biggin, Patrick Phelan",
            "Intro\rSydney Franklin",
            "Scripts\rPaul Green",
            "Producer\rTony Casson",
            "Creative Manager\rPatrick Phelan",
            "Software Manager\rTim Heaton",
            "Product Director\rJames North-Hearn",
        };

        /// <summary>The alternate credits at 0x56DB8, selected when [0x5400C] is nonzero.</summary>
        public static readonly string[] AlternateCredits =
        {
            "Copyright (C) 1995, Gremlin Interactive Ltd\rCopyright (C) 1995, The Software Refinery Ltd",
            "Game Design\rPatrick Phelan",
            "Game Programmers\rPatrick Phelan and Pat Phelan",
            "Game Artist\rPatrick Phelan",
            "Track Design\rP. Phelan",
            "Sound Technology\rPatrick Phelan Technologies Inc",
            "Lipsynch\rPatrick Phelan",
            "Music\rPatrick Phelan",
            "Sound Effects\rPatrick Phelan",
            "Speech Production\rPatrick Phelan",
            "Speech Production\rPatrick Phelan",
            "Intro\rPatrick Phelan",
            "Scripts\rPatrick Phelan",
            "Producer\rPatrick Phelan",
            "Creative Manager\rPatrick Phelan",
            "Software Manager\rPatrick Phelan",
            "Product Director\rPatrick Phelan",
        };

        public static string[] Credits(bool alternate) =>
            alternate ? AlternateCredits : EnglishCredits;

        /// <summary>The two lines of one credit entry, split at the CR the table stores.</summary>
        public static string[] SplitLines(string entry)
        {
            if (string.IsNullOrEmpty(entry)) return new string[0];
            return entry.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        }

        /// <summary>
        /// Advances the PAT PHELAN sequence one key.  Returns true on the key that completes it,
        /// which is when the original toggles [0x5400C] (0x566C5).
        /// </summary>
        public static bool AdvancePatPhelan(ref int index, char key)
        {
            if (index < 0 || index >= PatPhelan.Length) index = 0;
            char upper = char.ToUpperInvariant(key);
            if (upper == PatPhelan[index])
            {
                index++;
                if (index == PatPhelan.Length)
                {
                    index = 0;
                    return true;
                }
                return false;
            }

            index = 0;
            return false;
        }

        /// <summary>The fixed 70 Hz linear tween 0x29BA8 drives on [0x56AF0].</summary>
        public sealed class Tween
        {
            float _ticks;

            public float Ticks => _ticks;

            /// <summary>The unclamped value written to [0x56AF0].</summary>
            public float Value => Mathf.Lerp(GlobeTweenStart, GlobeTweenTarget,
                                            Mathf.Clamp01(_ticks / GlobeTweenFrames));

            /// <summary>The value the draw uses (0x569D5 clamps it to 0x898).</summary>
            public float Depth => Mathf.Max(Value, GlobeMinDepth);

            public void Advance(float deltaSeconds)
            {
                if (deltaSeconds <= 0f) return;
                _ticks = Mathf.Min(GlobeTweenFrames, _ticks + deltaSeconds * TickHz);
            }

            /// <summary>One original retrace-paced frame: the tween is updated once per frame.</summary>
            public void AdvanceTick() => _ticks = Mathf.Min(GlobeTweenFrames, _ticks + 1f);

            public void Reset() => _ticks = 0f;
        }

        /// <summary>
        /// Paces the refinery loop in original 70 Hz retrace frames, not in rendered frames.
        /// FUN_00012F2C builds the rotation scale from <c>(delta &gt;&gt; 2)</c>, so feeding it a
        /// sub-4 ms render delta would produce zero rotation (and a render frame is not an
        /// original frame anyway, docs/formats/clock.md).  Each step is one or more 14/15 ms
        /// retraces from <see cref="SimulationClock"/>.
        /// </summary>
        public sealed class RetraceClock
        {
            readonly SimulationClock _clock = new SimulationClock();
            double _pendingRetraces;

            public void AddTime(float deltaSeconds)
            {
                if (!(deltaSeconds > 0f)) return;
                _pendingRetraces += Math.Min(deltaSeconds, 1f) * SimulationClock.RetracesPerSecond;
            }

            public bool TryStep(out int deltaMs)
            {
                if (_pendingRetraces < 1.0 - 1e-9)
                {
                    deltaMs = 0;
                    return false;
                }
                _pendingRetraces -= 1.0;
                deltaMs = (int)_clock.Advance(1);
                return true;
            }

            public void Reset()
            {
                _clock.Reset();
                _pendingRetraces = 0.0;
            }
        }

        /// <summary>
        /// The 2000 ms credit-page timer (0x56AE4) and its pointer through the table (0x56AE0).
        /// The timer advances only when the subtraction goes below zero (0x5698C/0x56992), and
        /// the page after the last entry ends the screen (0x569AF).
        /// </summary>
        public sealed class CreditRun
        {
            readonly string[] _table;

            public CreditRun(bool alternate)
            {
                _table = Credits(alternate);
                Index = 0;
                RemainingMs = CreditPageMs;
            }

            public int Count => _table.Length;
            public int Index { get; private set; }
            public float RemainingMs { get; private set; }
            public bool Finished { get; private set; }

            public string Current => _table[Mathf.Clamp(Index, 0, _table.Length - 1)];

            public void Tick(float deltaMs)
            {
                if (Finished || deltaMs <= 0f) return;
                RemainingMs -= deltaMs;
                if (RemainingMs >= 0f) return;

                RemainingMs = CreditPageMs;
                if (Index >= _table.Length - 1)
                {
                    Finished = true;
                    return;
                }
                Index++;
            }

            public void Reset()
            {
                Index = 0;
                RemainingMs = CreditPageMs;
                Finished = false;
            }
        }

        /// <summary>
        /// The exact 2.14 rotation matrix at 0x56AF4 and the two incremental steps that drive it
        /// (0x56939-0x56951): FUN_00022EB1 and FUN_00022B40, then FUN_00023003.
        /// The 18-byte row-major matrix is the object's rotation; the renderer applies it to a row
        /// vector (out[j] = sum_i v[i] * M[i][j]), so <see cref="ToUnityMatrix"/> transposes it.
        /// [0x56AE8] is the separate texture-row angle FUN_0002D98A hands to FUN_0002D91A.
        /// </summary>
        public sealed class Rotation
        {
            static readonly IntegerMath Maths = new IntegerMath(GameplayTables.Generate());

            readonly short[] _m =
            {
                0x4000, 0, 0,
                0, 0x4000, 0,
                0, 0, 0x4000,
            };

            public int TextureAngle { get; private set; }
            public int LastFraction { get; private set; }
            public int LastAngleUnits { get; private set; }

            public float this[int row, int column] => _m[row * 3 + column] / 16384f;

            /// <summary>The stored signed 2.14 word, for tests and the renderer's exact parity checks.</summary>
            public short Fixed(int row, int column) => _m[row * 3 + column];

            public void Advance(int deltaMs)
            {
                deltaMs = Mathf.Clamp(deltaMs, 0, 1000);
                int fraction = ((deltaMs >> 2) * 65536) / 1000;
                int angleUnits = (0x4000 * fraction) >> 14;
                LastFraction = fraction;
                LastAngleUnits = angleUnits;

                short angle = unchecked((short)angleUnits);
                ApplyFUN22EB1(angle);
                ApplyFUN22B40(angle);
                Orthonormalise();

                TextureAngle = (TextureAngle + ((0x5000 * fraction) >> 14)) & 0x3FFF;
            }

            public void Reset()
            {
                _m[0] = 0x4000; _m[1] = 0; _m[2] = 0;
                _m[3] = 0; _m[4] = 0x4000; _m[5] = 0;
                _m[6] = 0; _m[7] = 0; _m[8] = 0x4000;
                TextureAngle = 0;
                LastFraction = 0;
                LastAngleUnits = 0;
            }

            static short Shift14(int value) => unchecked((short)(value >> 14));

            static short SmallSin(short angle) => unchecked((short)((angle * 0x6488) >> 14));

            void ApplyFUN22EB1(short angle)
            {
                if (angle == 0) return;
                if (angle <= 0x100 && angle >= unchecked((short)0xFF00))
                {
                    short sin = SmallSin(angle);
                    for (int row = 0; row < 3; row++)
                    {
                        int at = row * 3;
                        short c0 = _m[at], c2 = _m[at + 2];
                        _m[at] = unchecked((short)(c0 + Shift14(c2 * sin)));
                        _m[at + 2] = unchecked((short)(c2 - Shift14(c0 * sin)));
                    }
                    return;
                }

                short s = Maths.Sin(angle);
                short c = Maths.Cos(angle);
                for (int row = 0; row < 3; row++)
                {
                    int at = row * 3;
                    int c0 = _m[at], c2 = _m[at + 2];
                    _m[at] = Shift14(c0 * c + c2 * s);
                    _m[at + 2] = Shift14(c2 * c - c0 * s);
                }
            }

            void ApplyFUN22B40(short angle)
            {
                if (angle == 0) return;
                if (angle <= 0x100 && angle >= unchecked((short)0xFF00))
                {
                    short sin = SmallSin(angle);
                    for (int col = 0; col < 3; col++)
                    {
                        short r1 = _m[3 + col], r2 = _m[6 + col];
                        _m[6 + col] = unchecked((short)(r2 + Shift14(r1 * sin)));
                        _m[3 + col] = unchecked((short)(r1 - Shift14(r2 * sin)));
                    }
                    return;
                }

                short s = Maths.Sin(angle);
                short c = Maths.Cos(angle);
                for (int col = 0; col < 3; col++)
                {
                    int r1 = _m[3 + col], r2 = _m[6 + col];
                    _m[6 + col] = Shift14(r2 * c + r1 * s);
                    _m[3 + col] = Shift14(r1 * c - r2 * s);
                }
            }

            /// <summary>FUN_00023003: normalise C, orthogonalise A against C, then B = C x A.</summary>
            void Orthonormalise()
            {
                short c0 = _m[6], c1 = _m[7], c2 = _m[8];
                Normalise(ref c0, ref c1, ref c2);
                _m[6] = c0; _m[7] = c1; _m[8] = c2;

                short dot = Dot214(c0, c1, c2, _m[0], _m[1], _m[2]);
                if (dot != 0)
                {
                    _m[0] = unchecked((short)(_m[0] - Shift14(dot * c0)));
                    _m[1] = unchecked((short)(_m[1] - Shift14(dot * c1)));
                    _m[2] = unchecked((short)(_m[2] - Shift14(dot * c2)));
                }

                short a0 = _m[0], a1 = _m[1], a2 = _m[2];
                Normalise(ref a0, ref a1, ref a2);
                _m[0] = a0; _m[1] = a1; _m[2] = a2;

                int bx = c1 * a2 - c2 * a1;
                int by = c2 * a0 - c0 * a2;
                int bz = c0 * a1 - c1 * a0;
                short b0 = unchecked((short)(bx >> 14));
                short b1 = unchecked((short)(by >> 14));
                short b2 = unchecked((short)(bz >> 14));
                Normalise(ref b0, ref b1, ref b2);
                _m[3] = b0; _m[4] = b1; _m[5] = b2;
            }

            /// <summary>FUN_00022460: the 2.14 dot product's low word, including its final CF add.</summary>
            static short Dot214(short ax, short ay, short az, short bx, short by, short bz)
            {
                int raw = ax * bx + ay * by + az * bz;
                uint bits = unchecked((uint)raw);
                int shifted = (int)((bits >> 14) & 0xFFFF);
                int carry = (int)((bits >> 13) & 1);
                return unchecked((short)(shifted + carry));
            }

            /// <summary>FUN_00022734: normalise a 16-bit 2.14 vector to length 0x4000.</summary>
            static void Normalise(ref short x, ref short y, ref short z)
            {
                int sum = x * x + y * y + z * z;
                short length = unchecked((short)IntegerMath.Sqrt32(unchecked((uint)sum)));
                if (length == 0x4000 || length == 0) return;
                if (length < 0)
                {
                    x >>= 1; y >>= 1; z >>= 1;
                    length = unchecked((short)((ushort)length >> 1));
                }

                x = unchecked((short)(((int)x << 14) / length));
                y = unchecked((short)(((int)y << 14) / length));
                z = unchecked((short)(((int)z << 14) / length));
            }

            /// <summary>The rotation as a Unity column-vector matrix (the transpose of the stored one).</summary>
            public Matrix4x4 ToUnityMatrix()
            {
                var matrix = new Matrix4x4();
                for (int row = 0; row < 3; row++)
                for (int column = 0; column < 3; column++)
                    matrix[column, row] = _m[row * 3 + column] / 16384f;
                matrix[3, 3] = 1f;
                return matrix;
            }
        }
    }
}
