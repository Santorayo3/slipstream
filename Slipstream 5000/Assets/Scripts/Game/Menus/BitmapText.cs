// Stamping a `.FNT` string into a bitmap, the way the original does it (docs/formats/fnt.md).
//
// FUN_0005b9a4 is the front end's label routine: the text box is the bitmap's own width, the string is
// centred in it ((width - measure) / 2) and the pen starts at an explicit row - y = 2 for the menu
// buttons, y = 1 for the vehicle screen's Accept / Cancel / View pictures, y1 + 1 for the same labels
// stamped into the driver portrait.  Two blitters are involved:
//
//   FUN_00032a14  copies the glyph byte, so the letter is a run of palette indices (the menu buttons)
//   FUN_00032b94  writes one colour instead, "which is how the same glyph is drawn white on one screen
//                 and green on another" - the vehicle screen sets 0xFF for the button labels
//                 (0x45df8: AX = 0xFF, DX = 1) and 0x90 for the title (0x470ab)
//
// Both are here, so there is one definition of "centred in a box, pen at y".
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    public static class BitmapText
    {
        /// <summary>
        /// The plain blitter: a glyph byte of 0 is transparent, any other byte is the palette index it
        /// is stored as.  <paramref name="left"/> and <paramref name="right"/> are an inclusive box.
        /// </summary>
        public static void StampPalette(Color32[] target, int width, int height, FontFile font,
                                        byte[] paletteRgb, string text, int top, int left, int right)
        {
            if (target == null || font == null || paletteRgb == null || string.IsNullOrEmpty(text)) return;

            Stamp(target, width, height, font, text, top, left, right, (index, row, x) =>
            {
                int at = index * 3;
                target[row + x] = new Color32(paletteRgb[at], paletteRgb[at + 1], paletteRgb[at + 2], 255);
                return true;
            });
        }

        /// <summary>The variant blitter: every non-zero glyph byte becomes <paramref name="ink"/>.</summary>
        public static void StampSolid(Color32[] target, int width, int height, FontFile font,
                                      Color32 ink, string text, int top, int left, int right)
        {
            if (target == null || font == null || string.IsNullOrEmpty(text)) return;

            Stamp(target, width, height, font, text, top, left, right, (index, row, x) =>
            {
                target[row + x] = ink;
                return true;
            });
        }

        /// <summary>
        /// The plain blitter, right-aligned: the line ends at <paramref name="right"/>, which is how the
        /// garage draws a pod's rounds in the corner of its box (the panel sets the text context's mode
        /// to 3 there where every other line uses 2).
        /// </summary>
        public static void StampPaletteRight(Color32[] target, int width, int height, FontFile font,
                                             byte[] paletteRgb, string text, int top, int right)
        {
            if (target == null || font == null || paletteRgb == null || string.IsNullOrEmpty(text)) return;

            int left = right - font.Measure(text) + 1;
            Stamp(target, width, height, font, text, top, left, right, (index, row, x) =>
            {
                int at = index * 3;
                target[row + x] = new Color32(paletteRgb[at], paletteRgb[at + 1], paletteRgb[at + 2], 255);
                return true;
            }, true);
        }

        /// <summary>
        /// The plain blitter, left-aligned: the pen starts at <paramref name="left"/> and the string runs
        /// right.  The garage's grid names start at their cell's own left edge.
        /// </summary>
        public static void StampPaletteAt(Color32[] target, int width, int height, FontFile font,
                                          byte[] paletteRgb, string text, int top, int left)
        {
            if (target == null || font == null || paletteRgb == null || string.IsNullOrEmpty(text)) return;

            Stamp(target, width, height, font, text, top, left, left + font.Measure(text) - 1, (index, row, x) =>
            {
                int at = index * 3;
                target[row + x] = new Color32(paletteRgb[at], paletteRgb[at + 1], paletteRgb[at + 2], 255);
                return true;
            });
        }

        delegate bool Plot(byte index, int row, int x);

        static void Stamp(Color32[] target, int width, int height, FontFile font, string text,
                          int top, int left, int right, Plot plot, bool leftAligned = false)
        {
            if (right < left) right = width - 1;
            int pen = leftAligned ? left : left + (right - left + 1 - font.Measure(text)) / 2;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                for (int gy = 0; gy < font.Height; gy++)
                {
                    int y = top + gy;
                    if (y < 0 || y >= height) continue;

                    // texture rows run bottom-up, the original's top-down
                    int row = (height - 1 - y) * width;
                    for (int gx = 0; gx < font.Width; gx++)
                    {
                        byte index = font.PixelAt(c, gx, gy);
                        if (index == 0) continue;
                        int x = pen + gx;
                        if (x < 0 || x >= width) continue;
                        plot(index, row, x);
                    }
                }
                pen += font.Advance(c);
            }
        }
    }
}
