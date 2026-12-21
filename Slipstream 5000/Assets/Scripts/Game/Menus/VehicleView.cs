// The View panel that the vehicle screen's third slot opens (FUN_00046a94, entered from 0x46108).
//
// The panel becomes a picture of the craft with the driver's own name printed in it, the description
// is stamped under it in the shaded 6x9 font, a 3D model of the ship turns in the window above it and
// the driver's voice line plays once.  Fonts, indices and rules below are the original's:
//
//   viewcar<n>.spr   the picture, 265x178 at (27,10), own palette from entry 64        0x46b6b
//   viewdesc.fnt     the description's font, 6x9, ink indices 3..43 (the grey ramp)   0x46af2
//   viewcar.st0      the text, tag "CAR<n>" where n = zone - 1                         0x46b1b
//   racer<n>.art     the model, drawn into the window (31,14)-(287,183)               0x46be9
//   sound bank 2     the voice line, record zone - 1                                  0x46be4
//
// The picture is 265x178 at (27,10) - the same rectangle the DRIVER portrait has - and it *already
// contains the driver's name*: the only string the screen draws is the description, so the name in the
// panel's header is part of the artwork.
//
// The description is laid out by the front end's own text engine, and three of its rules are what the
// port has to reproduce (every one of them is a measured value, see docs/formats/vehicle-select.md):
//
//   * the text box is (left, right) = (0x21, 0x11d) = (33, 285) at 0x46d02, justify 2 at 0x46cf8;
//     FUN_0002a297 breaks a line when the pen plus the next glyph's advance reaches the right edge
//     (the first glyph that would cross starts the next line, at the previous space);
//   * FUN_0002a439 with justify 2 centres each line in the box: CX = left + (right - left + 1 - width)/2
//     (0x2a4be); the line pitch is the font's cell height + 1 (FUN_0002a66a's height + 1, 0x2a685);
//   * FUN_00029ea8 (x = 0x82, y = 0xb3 at 0x46d2b) does *not* take a pen position: its two arguments
//     are the top and the bottom of a band and the block is centred in it,
//     DX = top + (bottom - top + 1 - lines * pitch) / 2 (0x29ec9..0x29ee4).
//
// Measured on the original with craft 7 ("Cobra") up: the three lines' ink starts at x = 66, 37 and 86
// and at y = 141, 151 and 161, i.e. the block starts at row 140 in the band 130..179.
using System.Collections.Generic;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    /// <summary>The numbers the view takes from the per-craft table at 0x457f6.</summary>
    public struct VehicleViewModel
    {
        /// <summary>The model's distance from the camera, in the mesh's own units (0x457f6).</summary>
        public int Distance;

        /// <summary>
        /// The camera's tilt (record + 4), an angle in the 3D library's units where 0x10000 is a full
        /// turn - -0x1000 is -22.5 degrees, and craft 7's -0x300 is -16.875.  Measured against the
        /// matrix FUN_00046e7e builds at 0x46faa: cos 0x3d3e, sin 0x1294 = 16.88 degrees for craft 7.
        /// </summary>
        public int Pitch;

        /// <summary>Rows added to the projection centre's y (record + 6, 0x46c60).</summary>
        public int RowOffset;

        /// <summary>The assembly the view draws: racer&lt;n&gt;.art of the craft's own model (0x46be9).</summary>
        public string Assembly;

        /// <summary>
        /// The material library the model's parts name into: VIEW&lt;n&gt;.MAT, the "VIEW?.MAT" at 0x46f33
        /// loaded at 0x46b87 - one per craft, not the CARS.MAT a race uses.
        /// </summary>
        public string Materials;

        /// <summary>The voice line, the &lt;n&gt;th record of sound bank 2 (0x52470, played at 0x46c95).</summary>
        public string Voice;
    }

    /// <summary>The View panel's pictures and where its description landed.</summary>
    public sealed class VehicleViewArt
    {
        public int Zone;

        /// <summary>viewcar&lt;n&gt;.spr - the panel's picture, the driver's name already in it.</summary>
        public Sprite Picture;
        public int X, Y, Width, Height;

        /// <summary>The description's lines' glyph height: VIEWDESC.FNT's cell, one row each.</summary>
        public int LineHeight;

        /// <summary>The wrapped lines and where each one starts (for the tests and the layout).</summary>
        public string[] Lines;
        public int[] LineX;
        public int[] LineY;

        public VehicleViewModel Model;
    }

    /// <summary>The View panel's rules: the text engine, the per-craft model numbers and the projection.</summary>
    public static class VehicleView
    {
        /// <summary>The picture's id: the name at 0x46f3d, digit = zone + 0x2f at 0x46a9c.</summary>
        public static string PictureId(int zone) => "viewcar" + Digit(zone) + ".spr";

        /// <summary>The description's font (0x46fbe, loaded at 0x46af2).</summary>
        public const string FontId = "viewdesc.fnt";

        /// <summary>The archive the picture, the font and the text come from (0x46f94, opened at 0x46ae1).</summary>
        public const string TableStem = "viewcar";

        /// <summary>The English table; the current language's table is <see cref="Localisation.TableId"/>.</summary>
        public const string StringTableId = TableStem + ".st0";

        /// <summary>The description's tag: "CAR" with the digit written over the terminator (0x46ab0).</summary>
        public static string DescriptionTag(int zone) => "CAR" + Digit(zone);

        /// <summary>The model's id: the name at 0x46f4a, the same digit (0x46a9c).</summary>
        public static string AssemblyId(int zone) => "racer" + Digit(zone) + ".art";

        /// <summary>The model's material library: "VIEW?.MAT" at 0x46f33, digit written at 0x46aa6.</summary>
        public static string MaterialId(int zone) => "view" + Digit(zone) + ".mat";

        static char Digit(int zone) => (char)('0' + zone - 1);

        /// <summary>The text box (0x2a631's CX and DX at 0x46d02), inclusive, justify 2.</summary>
        public const int TextLeft = 0x21;
        public const int TextRight = 0x11D;

        /// <summary>0x29ea8's two arguments: the band the block is centred in.</summary>
        public const int TextBandTop = 0x82;
        public const int TextBandBottom = 0xB3;

        /// <summary>The largest line count across every description in all three tables (measured).</summary>
        public const int MaxLines = 5;

        /// <summary>The 3D window (0x18b71's arguments at 0x46c42..0x46c56) and its projection centre.</summary>
        public const int ViewLeft = 0x1F;        public const int ViewTop = 0x0E;
        public const int ViewRight = 0x11F;
        public const int ViewBottom = 0xB7;
        public const int CentreX = 0x9F;
        public const int CentreY = 0x62;

        /// <summary>[0x18108] with the screen up: (0x10000 * 0x100) >> 16, one world unit in pixels.</summary>
        public const int FocalPixels = 0x100;

        /// <summary>
        /// 0x46eb9 turns the model about +Y by <c>(0x4000 * delta) >> 14</c> per frame, where delta is
        /// the 3D library's frame delta [0x12D70] (<see cref="ModelDelta"/>): 0x4000 of the angle
        /// unit's 0x10000 per turn per 1000 ms, i.e. one turn in 4 seconds (and the 90-degree step a
        /// 1000 ms frame is <see cref="TurnStep"/> of 0x4000).
        /// </summary>
        public const float TurnSeconds = 4f;

        // ---- the fan and jet-pod animation (FUN_00046DD1) ----

        /// <summary>The ping-pong angle's top ([0x46F9E] runs 0..0x4000, a quarter turn).</summary>
        public const int PodAngleMax = 0x4000;

        /// <summary>The angle unit's full turn: every angle in the 3D library is 0x10000 per turn.</summary>
        public const int AngleTurn = 0x10000;

        /// <summary>
        /// FUN_00012F2C's [0x12D70] as the original computes it: the millisecond delta is halved
        /// twice (16-bit shifts) and then divided by 1000 as a 16.16 number,
        /// <c>((delta >> 2) &lt;&lt; 16) / 1000</c> - 16.384 per millisecond, 0x4000 for a 1000 ms
        /// frame.  FUN_00046EB9 (the hull's turn), FUN_00046E7E (the camera's tilt smoothing) and
        /// FUN_00046DD1 (the fans and the pods) all step by it.  The integer form truncates the
        /// delta to 4 ms steps, which the original's fixed 70 Hz frame hides (14 ms is always 3
        /// steps) but a variable frame rate does not: below 4 ms the step is 0 and every crossing
        /// of a 4 ms boundary doubles it.  The port therefore steps by the continuous rate
        /// <see cref="UnitsPerMillisecond"/> instead - the same motion, smooth at any frame rate.
        /// </summary>
        public static int ModelDelta(int deltaMs) => ((deltaMs >> 2) << 16) / 1000;

        /// <summary>
        /// The library's frame delta as a rate: 0x4000 of the angle unit per 1000 ms, i.e. 16.384
        /// units a millisecond.  0x46EB9 turns the hull by it (one turn of 0x10000 in 4 s, 90
        /// degrees a second), 0x46DD1 uses twice it for the fans' step (0x8000 a second, a turn in
        /// 2 s) and half of that - the delta itself - for the ping-pong's half step
        /// [0x46FA4] (0 to 0x4000 in 1 s, and back in the next).
        /// </summary>
        public const float UnitsPerMillisecond = 0x4000 / 1000f;

        /// <summary>The frame delta ([0x12D70]) for a frame of <paramref name="deltaSeconds"/>.</summary>
        public static float FrameDelta(float deltaSeconds) => deltaSeconds * 1000f * UnitsPerMillisecond;

        /// <summary>0x46EB9's step: <c>(0x4000 * delta) >> 14</c>, the delta itself in these units.</summary>
        public static float TurnStep(float delta) => 16384f / 16384f * delta;

        /// <summary>The hull's yaw after one tick, wrapped into the 16-bit angle unit.</summary>
        public static float TurnAngle(float angle, float step) => WrapAngle(angle + step);

        /// <summary>0x46DD1's [0x46FA2]: <c>(0x7FFF * delta) >> 14</c> (twice the delta), the fans' step.</summary>
        public static float PodStep(float delta) => 0x7FFF / 16384f * delta;

        /// <summary>0x46DD1's [0x46FA4]: the ping-pong's half step, the fans' step halved.</summary>
        public static float PodHalfStep(float step) => step * 0.5f;

        /// <summary>
        /// 0x46DD1's ping-pong at [0x46F9E] with its direction [0x46FA0] (0 rising, 1 falling): rise
        /// to 0x4000, then fall back to 0, clamping and turning over at both ends
        /// (0x46E01..0x46E36).
        /// </summary>
        public static void StepPods(ref float angle, ref int direction, float halfStep)
        {
            if (direction == 0)
            {
                float next = angle + halfStep;
                if (next >= PodAngleMax) { angle = PodAngleMax; direction = 1; }
                else angle = next;
            }
            else
            {
                float next = angle - halfStep;
                if (next <= 0f) { angle = 0f; direction = 0; }
                else angle = next;
            }
        }

        /// <summary>An angle wrapped into one turn (0..0x10000).</summary>
        public static float WrapAngle(float angle)
        {
            angle %= AngleTurn;
            if (angle < 0f) angle += AngleTurn;
            return angle;
        }

        /// <summary>
        /// The node rotation FUN_00046DD1 winds onto a node's angle word (+0x10A): the axis is the
        /// node's class word (+0x0C, copied to the record's +0xE0, dispatched through the table at
        /// 0x11CC6) - 4 turns about X (FUN_00022B40), 8 about Z (FUN_00022D61), 12 about Y
        /// (FUN_00022C11) and 0 does nothing.  The signs match the rest of the view: the port's
        /// camera looks along +Z at a model at +distance where the original's looks along -Z at one
        /// at -distance, so the engine's angle is the port's negated about Y (the hull's own turn
        /// and <see cref="TiltDegrees"/>) and about Z, and unchanged about X (mirroring Z conjugates
        /// the X rotation into its negative).
        /// </summary>
        public static Quaternion NodeRotation(int kind, float angle)
        {
            float degrees = AngleDegrees(angle);
            switch (kind)
            {
                case 4: return Quaternion.Euler(degrees, 0f, 0f);
                case 8: return Quaternion.Euler(0f, 0f, -degrees);
                case 12: return Quaternion.Euler(0f, -degrees, 0f);
                default: return Quaternion.identity;
            }
        }

        /// <summary>An angle in the 3D library's units (0x10000 per turn) as degrees.</summary>
        public static float AngleDegrees(float angle) => angle * 360f / AngleTurn;

        /// <summary>The angle word a rotation is taken from (node +0x10A is a 16-bit word).</summary>
        public static int AngleWord(float angle) => Mathf.RoundToInt(WrapAngle(angle)) & 0xFFFF;

        public static int ViewWidth => ViewRight - ViewLeft + 1;
        public static int ViewHeight => ViewBottom - ViewTop + 1;

        /// <summary>FUN_0002a66a: the line pitch is the font's cell height plus one (0x2a685).</summary>
        public static int LinePitch(FontFile font) => font.Height + 1;

        /// <summary>
        /// FUN_00029ea8: the block is centred in the band [top, bottom], <c>top + (bottom - top + 1 -
        /// lines * pitch) / 2</c> (0x29ec9..0x29ee4), with the original's "does not fit, start at the top"
        /// branch (0x29ed8's borrow).
        /// </summary>
        public static int BlockTop(FontFile font, int lines, int top, int bottom)
        {
            int span = bottom - top + 1 - lines * LinePitch(font);
            return span < 0 ? top : top + span / 2;
        }

        /// <summary>
        /// FUN_0002a439's justify-2 branch (0x2a4be): <c>left + (right - left + 1 - width) / 2</c>.
        /// The box is inclusive, which is why the divisor's +1 is there.
        /// </summary>
        public static int LineLeft(FontFile font, string line, int left, int right) =>
            left + (right - left + 1 - font.Measure(line)) / 2;

        /// <summary>
        /// FUN_0002a297's line breaking.  The routine appends one character at a time and breaks the line
        /// when the pen plus that character's advance reaches the box's right edge
        /// (<c>right &lt;= advance + pen + width</c>, 0x2a297); the break moves the last word to the next
        /// line.  A word therefore stays on its line only when the character *after* it still fits - which
        /// is what puts "intimidating" on the second line of craft 7's description (186 + the space + 60 +
        /// the next space = 254, past the box's 252) while the measured line itself is only 186 wide.
        /// </summary>
        public static string[] Wrap(FontFile font, string text, int left, int right)
        {
            if (font == null || string.IsNullOrEmpty(text)) return new string[0];

            var words = new List<string>();
            var ends = new List<int>();
            int at = 0;
            while (true)
            {
                int space = text.IndexOf(' ', at);
                if (space < 0) space = text.Length;
                words.Add(text.Substring(at, space - at));
                ends.Add(space);
                if (space >= text.Length) break;
                at = space + 1;
            }

            var lines = new List<string>();
            var line = new System.Text.StringBuilder(words[0]);

            for (int i = 1; i < words.Count; i++)
            {
                char next = ends[i] < text.Length ? text[ends[i]] : '\0';
                if (Fits(font, line, words[i], next, left, right))
                {
                    line.Append(' ').Append(words[i]);
                    continue;
                }

                lines.Add(line.ToString());
                line.Length = 0;
                line.Append(words[i]);
            }

            lines.Add(line.ToString());
            return lines.ToArray();
        }

        static bool Fits(FontFile font, System.Text.StringBuilder line, string word, char next,
                         int left, int right)
        {
            int width = 0;
            for (int i = 0; i < line.Length; i++) width += Advance(font, line[i]);
            width += Advance(font, ' ') + font.Measure(word);
            if (next != '\0') width += Advance(font, next);
            return width < right - left;
        }

        static int Advance(FontFile font, char c) => font.Contains(c) ? font.Advance(c) : 0;

        /// <summary>
        /// The whole layout: the lines, each one's left and the block's first row.  The original lays
        /// the text out twice - once with the drawing off to count the lines (FUN_0002a183) and once to
        /// draw it - and both passes go through the same three rules above.
        /// </summary>
        public static string[] Layout(FontFile font, string text, out int[] lefts, out int[] tops)
        {
            string[] lines = Wrap(font, text, TextLeft, TextRight);
            int pitch = LinePitch(font);
            int top = BlockTop(font, lines.Length, TextBandTop, TextBandBottom);

            lefts = new int[lines.Length];
            tops = new int[lines.Length];
            for (int i = 0; i < lines.Length; i++)
            {
                lefts[i] = LineLeft(font, lines[i], TextLeft, TextRight);
                tops[i] = top + i * pitch;
            }
            return lines;
        }

        // ---- the per-craft numbers (0x457f6, ten 8-byte records) and the voices (bank 2, 0x52470) ----

        /// <summary>
        /// 0x457f6 + 8 * (zone - 1): <c>{ i32 distance; i16 pitch; i16 rowOffset }</c>, read at 0x46ac5
        /// (the pointer), 0x46eaa (the pitch) and 0x46c60 (the row offset).
        /// </summary>
        static readonly int[] Distances =
        {
            14640, 14152, 15128, 13664, 15616, 13176, 17080, 15616, 17568, 12200,
        };

        static readonly int[] Pitches = { -0x1000, -0x1000, -0x1000, -0x1000, -0x1000, -0x1000, -0xC00, -0x1000, -0x1000, -0x1000 };

        static readonly int[] RowOffsets = { -17, -17, -17, -17, -17, -17, -18, -20, -17, -17 };

        /// <summary>
        /// Sound bank 2 (the bank FUN_00052f10 loads at 0x46be4); FUN_000530b8 plays record zone - 1, and
        /// the table at 0x46f54 is the identity 0..9.
        /// </summary>
        static readonly string[] Voices =
        {
            "ef01.smp", "em23.smp", "ef05.smp", "em27.smp", "ef04.smp",
            "em24.smp", "ef02.smp", "em26.smp", "ef03.smp", "em25.smp",
        };

        /// <summary>
        /// The vehicle panel's own sample table at 0x45842 (1-based by zone; entry 0 is a sentinel):
        /// FUN_000458C8 loads [0x45842 + 4*zone] and 0x460B3 plays it when the craft silhouette is clicked.
        /// </summary>
        static readonly string[] PanelSamples =
        {
            "em47.smp", "em50.smp", "em49.smp", "ef45.smp", "em51.smp",
            "em52.smp", "em48.smp", "ef43.smp", "ef44.smp", "em53.smp",
        };

        public static int Count => Distances.Length;

        /// <summary>The panel's per-craft sample id for <paramref name="zone"/> (1..10), or null.</summary>
        public static string PanelSample(int zone)
        {
            if (zone < 1 || zone > PanelSamples.Length) return null;
            return PanelSamples[zone - 1];
        }

        /// <summary>Everything the view needs about craft <paramref name="zone"/> (1..10).</summary>
        public static VehicleViewModel Model(int zone)
        {
            int index = Mathf.Clamp(zone, 1, Count) - 1;
            return new VehicleViewModel
            {
                Distance = Distances[index],
                Pitch = Pitches[index],
                RowOffset = RowOffsets[index],
                Assembly = AssemblyId(index + 1),
                Materials = MaterialId(index + 1),
                Voice = Voices[index],
            };
        }

        /// <summary>
        /// The camera's downward tilt in degrees.  The table's pitch is negative (-0x1000 on nine of the
        /// ten crafts) in an angle unit where 0x10000 is a full turn, and FUN_000233ad turns it into
        /// radians as value * pi/2 / 0x4000, so -0x1000 is 22.5 degrees of look-down and craft 7's -0xC00
        /// is 16.875 - the angle of the matrix FUN_00046e7e leaves at 0x46faa (cos 0x3d3e, sin 0x1294).
        /// </summary>
        public static float TiltDegrees(int pitch) => -pitch * 360f / 65536f;

        /// <summary>
        /// <c>screen = centre + v * focal / depth</c>, the projection hook 0x1cb9b adds the viewport
        /// centre and divides by the depth.  Returned in pixels for a point at <paramref name="right"/>
        /// and <paramref name="up"/> in front of the camera, <paramref name="depth"/> away.
        /// </summary>
        public static Vector2 Project(int right, int up, int depth, int imageWidth, int imageHeight,
                                      int centreX, int centreY)
        {
            if (depth == 0) depth = 1;
            return new Vector2(centreX + right * (float)FocalPixels / depth,
                               centreY - up * (float)FocalPixels / depth);
        }
    }
}
