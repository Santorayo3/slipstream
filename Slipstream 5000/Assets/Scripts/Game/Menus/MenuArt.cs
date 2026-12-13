// The front-end menu's button bitmaps, built the way the original builds them.
//
// The widget at 0x4CF09 loads MAINBT_<n>.SPR and MAINBTH<n>.SPR for every row (0x4D040-0x4D098),
// reads the row's rectangle out of the sprite's own header (FUN_0005b87f: +0x04/+0x06 to
// +0x00/+0x02), and then stamps the row's label *into both bitmaps* with MENUFONT
// (FUN_0005b9a4 -> FUN_0002c7b7 sets the destination to the button's data, FUN_0002a631 sets a
// 120-pixel box, FUN_00029df4 draws the string at y=2).  Measured in guest RAM at the main menu: the
// 120x15 bitmap of "One Player" holds the text at x=15..104, y=2..13, and 15 = (120 - MENUFONT's
// 90-pixel measure) / 2.  So the label is part of the picture, and the dissolve
// (MenuDissolve.shader) therefore acts on text and button together, as the original's does.
//
// The rows themselves are data: the .ST0 tag names the label, MAINBT_<n>.SPR names the rectangle.
using System;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    /// <summary>One menu row as the original draws it: its rectangle and its two bitmaps.</summary>
    public struct MenuButtonArt
    {
        public Sprite Normal;
        public Sprite Highlight;
        public int X;
        public int Y;
        public int Width;
        public int Height;

        public bool IsValid => Normal != null && Highlight != null && Width > 0 && Height > 0;
    }

    public static class MenuArt
    {
        /// <summary>The font the labels are drawn with, and whose palette they resolve through.</summary>
        public const string FontId = "menufont.fnt";

        /// <summary>The table that names all four menus (OPT1..OPT5, OP11..OP13, OP21..OP22, LNK1..LNK4).</summary>
        public const string StringTableId = "mainmenu.st0";

        static Texture2D _pattern;
        static int _patternWidth, _patternHeight;

        /// <summary>The label for one tag, or false with the reason.</summary>
        public static bool TryReadLabel(string tag, out string text, out ContentProblem problem)
        {
            text = null;
            if (!TryRead(StringTableId, out byte[] bytes, out problem)) return false;

            var parsed = StringTableFile.Parse(bytes, StringTableId);
            if (!parsed.Ok)
            {
                problem = parsed.Problem;
                return false;
            }

            text = parsed.Value.Get(tag);
            if (text == null)
            {
                problem = new ContentProblem(ContentError.MissingEntry,
                    "the string table has no tag \"" + tag + "\"", StringTableId);
                return false;
            }

            problem = null;
            return true;
        }

        /// <summary>
        /// Row <paramref name="number"/> (1-based, the archive's own MAINBT_1..MAINBT_6) with
        /// <paramref name="label"/> stamped into both bitmaps.
        /// </summary>
        public static bool TryBuild(int number, string label, out MenuButtonArt art, out ContentProblem problem)
        {
            art = default;

            string normalId = "mainbt_" + number + ".spr";
            string highlightId = "mainbth" + number + ".spr";
            if (!TryRead(normalId, out byte[] normalBytes, out problem)) return false;
            if (!TryRead(highlightId, out byte[] highlightBytes, out problem)) return false;

            var normal = SpriteFile.Parse(normalBytes, normalId);
            if (!normal.Ok)
            {
                problem = normal.Problem;
                return false;
            }

            var highlight = SpriteFile.Parse(highlightBytes, highlightId);
            if (!highlight.Ok)
            {
                problem = highlight.Problem;
                return false;
            }

            if (!TryReadPalette(out PaletteFile palette, out problem)) return false;
            if (!TryReadFont(out FontFile font, out problem)) return false;

            var normalTexture = Compose(normal.Value, palette, font, label);
            var highlightTexture = Compose(highlight.Value, palette, font, label);
            if (normalTexture == null || highlightTexture == null)
            {
                problem = new ContentProblem(ContentError.BadHeader, "the button bitmap has no size", normalId);
                return false;
            }

            art = new MenuButtonArt
            {
                Normal = SpriteTexture.ToSprite(normalTexture, normalId),
                Highlight = SpriteTexture.ToSprite(highlightTexture, highlightId),
                X = normal.Value.DefaultX,
                Y = normal.Value.DefaultY,
                Width = normal.Value.Width,
                Height = normal.Value.Height,
            };
            problem = null;
            return true;
        }

        /// <summary>
        /// The 16-bit dissolve sequence of FUN_0003259e as a texture: texel (x, y) holds the value the
        /// per-pixel LFSR has when it draws that pixel of a <paramref name="width"/> x
        /// <paramref name="height"/> bitmap.  The seed is reset for every blit, so one texture serves
        /// every button.
        /// </summary>
        public static Texture2D Pattern(int width, int height)
        {
            if (_pattern != null && _patternWidth == width && _patternHeight == height) return _pattern;

            var values = new float[width * height];
            ushort v = 0x5A4A;
            for (int y = 0; y < height; y++)
            {
                // texture rows run bottom-up, the original's sequence top-down
                int row = (height - 1 - y) * width;
                for (int x = 0; x < width; x++)
                {
                    ushort next = (ushort)(v + 1);
                    bool low = (next & 1) != 0;
                    v = (ushort)(next >> 1);
                    if (low) v ^= 0xB400;
                    values[row + x] = v;
                }
            }

            if (_pattern != null) UnityEngine.Object.Destroy(_pattern);
            _pattern = new Texture2D(width, height, TextureFormat.RFloat, false)
            {
                name = "menu dissolve pattern",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            _pattern.SetPixelData(values, 0);
            _pattern.Apply(false, false);
            _patternWidth = width;
            _patternHeight = height;
            return _pattern;
        }

        /// <summary>Texture space runs bottom-up and the file top-down, so the rows are flipped.</summary>
        static Texture2D Compose(SpriteFile button, PaletteFile palette, FontFile font, string label)
        {
            int width = button.Width;
            int height = button.Height;
            if (width <= 0 || height <= 0) return null;

            byte[] rgb = button.ToRgb(palette);
            byte[] ink = PaletteToRgb(palette);
            var colour = new Color32[width * height];
            for (int y = 0; y < height; y++)
            {
                int sourceRow = y * width;
                int targetRow = (height - 1 - y) * width;
                for (int x = 0; x < width; x++)
                {
                    int at = (sourceRow + x) * 3;
                    bool clear = button.TransparentIndex >= 0 &&
                                 button.Indices[sourceRow + x] == button.TransparentIndex;
                    colour[targetRow + x] = new Color32(rgb[at], rgb[at + 1], rgb[at + 2],
                                                        clear ? (byte)0 : (byte)255);
                }
            }

            if (ink != null && font != null && !string.IsNullOrEmpty(label))
                BitmapText.StampPalette(colour, width, height, font, ink, label, 2, 0, width - 1);

            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = "menu button",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            texture.SetPixels32(colour);
            texture.Apply(false, false);
            return texture;
        }

        /// <summary>
        /// FUN_0005b9a4's placement: the text box is the bitmap's own width, the text is centred
        /// ((width - measure) / 2) and the pen sits at y = 2.  A glyph byte of 0 is transparent and
        /// every other byte is a palette index (docs/formats/fnt.md).  The placement itself lives in
        /// <see cref="BitmapText"/>, which the vehicle screen's labels use as well.
        /// </summary>
        static void Stamp(Color32[] target, int width, int height, FontFile font, byte[] ink, string label) =>
            BitmapText.StampPalette(target, width, height, font, ink, label, 2, 0, width - 1);

        /// <summary>
        /// The DAC image a screen ends up with when this palette is the picture's own block: the block
        /// at its own entries, the 64-step grey ramp below it (a block need not start at 0 - a driver
        /// picture's starts at 64), and the eight system colours at 248..255, as eight-bit channels.
        /// </summary>
        public static byte[] PaletteOverRamp(PaletteFile block)
        {
            byte[] dac = block != null ? block.ToDacImageOverRamp() : null;
            if (dac == null)
            {
                dac = new byte[PaletteFile.MaximumEntries * 3];
                for (int i = 0; i < PaletteFile.BaseRampEntries; i++)
                    dac[i * 3] = dac[i * 3 + 1] = dac[i * 3 + 2] = (byte)i;
                Array.Copy(PaletteFile.SystemTail, 0, dac, PaletteFile.TrackPaletteEntries * 3,
                           PaletteFile.SystemTail.Length);
            }

            var rgb = new byte[PaletteFile.MaximumEntries * 3];
            for (int i = 0; i < rgb.Length; i++) rgb[i] = PaletteFile.ToEightBit(dac[i]);
            return rgb;
        }

        /// <summary>
        /// The palette as eight-bit RGB, converted exactly the way SpriteFile.ToRgb converts it - the
        /// stamped glyph and the button pixel under it are the same index and must be the same colour.
        /// </summary>
        public static byte[] PaletteToRgb(PaletteFile palette)
        {
            if (palette == null) return null;

            var rgb = new byte[256 * 3];
            for (int index = 0; index < 256; index++)
            {
                if (!palette.TryComponent(index, out byte r, out byte g, out byte b)) continue;
                rgb[index * 3] = (byte)(r * 255 / 63);
                rgb[index * 3 + 1] = (byte)(g * 255 / 63);
                rgb[index * 3 + 2] = (byte)(b * 255 / 63);
            }
            return rgb;
        }

        static bool TryReadPalette(out PaletteFile palette, out ContentProblem problem)
        {
            palette = null;
            string screen = FontPaletteTable.ScreenFor(FontId);
            if (string.IsNullOrEmpty(screen))
            {
                problem = new ContentProblem(ContentError.MissingEntry, "no palette is named for " + FontId);
                return false;
            }

            if (!TryRead(screen, out byte[] bytes, out problem)) return false;

            var parsed = SpriteFile.Parse(bytes, screen);
            if (!parsed.Ok)
            {
                problem = parsed.Problem;
                return false;
            }

            palette = parsed.Value.Palette;
            if (palette == null)
            {
                problem = new ContentProblem(ContentError.MissingEntry, screen + " carries no embedded palette", screen);
                return false;
            }
            return true;
        }

        static bool TryReadFont(out FontFile font, out ContentProblem problem)
        {
            font = null;
            if (!TryRead(FontId, out byte[] bytes, out problem)) return false;

            var parsed = FontFile.Parse(bytes, FontId);
            if (!parsed.Ok)
            {
                problem = parsed.Problem;
                return false;
            }
            font = parsed.Value;
            return true;
        }

        /// <summary>Read one entry of the content source by its archive id, e.g. "ch_team.spr".</summary>
        public static bool TryRead(string id, out byte[] bytes, out ContentProblem problem)
        {
            bytes = null;
            if (!ContentRuntime.Ready && !ContentPreview.EnsureStarted(null))
            {
                problem = new ContentProblem(ContentError.NotFound, "no content source is open");
                return false;
            }

            if (!ContentId.TryParse(id, out ContentId contentId))
            {
                problem = new ContentProblem(ContentError.SourceUnsupported, "\"" + id + "\" is not a content id");
                return false;
            }

            return ContentRuntime.Store.TryRead(contentId, out bytes, out problem);
        }
    }
}
