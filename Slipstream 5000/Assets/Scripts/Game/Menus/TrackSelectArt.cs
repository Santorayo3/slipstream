// The Choose Track screen's 2D layers, built the way FUN_0005ad44 builds them.
//
// The screen's palette is STARS.SPR's own 248-entry block: the starfield picture carries it (+0xfa10
// in the file), 0x5b00b uploads it with FUN_00032c9f *before* the globe is drawn, and every later
// picture on the screen - the earth's material ramps 0x01..0x7f, the row bitmaps' golds, STARFONT's
// glyph indices - resolves through the same DAC.  Measured: the ten TRKBT sprites carry no palette of
// their own (offset 0) and the frame's DAC equals that block over the 64-step ramp plus the system
// tail, which is what PaletteOverRamp composes.
//
// Each row's name is stamped into the bitmap (FUN_0005b9a4 at 0x5aeef, ink 0xffff = "the glyph's own
// index", justify 3 = centred): measured on the first row, "Arizona" occupies x 36..95 of the 132-pixel
// bitmap at y 3..12, and 36 = (132 - STARFONT's 60-pixel measure) / 2.  The title is the same routine
// on CH_TRACK.SPR's 176 pixels: "Choose Track" measures 106, so its pen starts at (176 - 106) / 2 = 35.
using System.Collections.Generic;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    /// <summary>One row: its rectangle and the two bitmaps the original keeps for it.</summary>
    public struct TrackRowArt
    {
        public Sprite Normal;
        public Sprite Highlight;
        public int X;
        public int Y;
        public int Width;
        public int Height;

        public bool IsValid => Normal != null && Highlight != null && Width > 0 && Height > 0;
    }

    /// <summary>Everything the screen draws over the globe.</summary>
    public sealed class TrackSelectArt
    {
        public Sprite Backdrop;
        public Sprite Title;
        public TrackRowArt[] Rows;

        /// <summary>The DAC the whole screen resolves through: STARS.SPR's block over the ramp.</summary>
        public PaletteFile Palette;

        readonly List<Object> _owned = new List<Object>();

        public bool Built { get; private set; }

        /// <summary>The title's text (CHTRACK.ST0's TITL tag), or null when the table has no such tag.</summary>
        public string TitleText { get; private set; }

        public bool TryBuild(out ContentProblem problem)
        {
            Built = false;
            TitleText = null;

            if (!TryRead(TrackSelect.BackdropId, out byte[] backdropBytes, out problem)) return false;
            var backdrop = SpriteFile.Parse(backdropBytes, TrackSelect.BackdropId);
            if (!backdrop.Ok)
            {
                problem = backdrop.Problem;
                return false;
            }

            Palette = backdrop.Value.Palette;
            if (Palette == null)
            {
                problem = new ContentProblem(ContentError.MissingEntry,
                    TrackSelect.BackdropId + " carries no embedded palette", TrackSelect.BackdropId);
                return false;
            }

            if (!TryReadFont(out FontFile font, out problem)) return false;

            Backdrop = Own(SpriteTexture.ToSprite(ToTexture(backdrop.Value, Palette, font, null),
                                                  TrackSelect.BackdropId));
            if (Backdrop == null)
            {
                problem = new ContentProblem(ContentError.BadHeader, "the starfield has no size",
                                             TrackSelect.BackdropId);
                return false;
            }

            if (!TryRead(TrackSelect.TitleId, out byte[] titleBytes, out problem)) return false;
            var title = SpriteFile.Parse(titleBytes, TrackSelect.TitleId);
            if (!title.Ok)
            {
                problem = title.Problem;
                return false;
            }

            TitleText = ReadTitle(out _);
            Title = Own(SpriteTexture.ToSprite(ToTexture(title.Value, Palette, font, TitleText ?? string.Empty),
                                               TrackSelect.TitleId));

            Rows = new TrackRowArt[TrackSelect.RowCount];
            for (int row = 1; row <= TrackSelect.RowCount; row++)
            {
                string normalId = TrackSelect.RowId(row);
                string highlightId = TrackSelect.RowHighlightId(row);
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

                string label = TrackSelect.LabelOf(row) ?? string.Empty;
                var normalSprite = Own(SpriteTexture.ToSprite(ToTexture(normal.Value, Palette, font, label), normalId));
                var highlightSprite = Own(SpriteTexture.ToSprite(
                    ToTexture(highlight.Value, Palette, font, label), highlightId));
                if (normalSprite == null || highlightSprite == null)
                {
                    problem = new ContentProblem(ContentError.BadHeader, "row " + row + " has no size", normalId);
                    return false;
                }

                Rows[row - 1] = new TrackRowArt
                {
                    Normal = normalSprite,
                    Highlight = highlightSprite,
                    X = normal.Value.DefaultX,
                    Y = normal.Value.DefaultY,
                    Width = normal.Value.Width,
                    Height = normal.Value.Height,
                };
            }

            Built = true;
            problem = null;
            return true;
        }

        /// <summary>The title string: CHTRACK.ST0's TITL tag (0x5ae89), or null.</summary>
        public string ReadTitle(out ContentProblem problem)
        {
            if (!TryRead(TrackSelect.StringTableId, out byte[] bytes, out problem)) return null;

            var parsed = StringTableFile.Parse(bytes, TrackSelect.StringTableId);
            if (!parsed.Ok)
            {
                problem = parsed.Problem;
                return null;
            }

            string text = parsed.Value.Get(TrackSelect.TitleTag);
            if (text == null)
            {
                problem = new ContentProblem(ContentError.MissingEntry,
                    "the string table has no tag \"" + TrackSelect.TitleTag + "\"", TrackSelect.StringTableId);
                return null;
            }

            problem = null;
            return text;
        }

        public void Release()
        {
            for (int i = _owned.Count - 1; i >= 0; i--)
            {
                var owned = _owned[i];
                if (owned == null) continue;
                if (owned is Sprite sprite && sprite.texture != null) Discard(sprite.texture);
                Discard(owned);
            }
            _owned.Clear();

            Backdrop = null;
            Title = null;
            Rows = null;
            Palette = null;
            Built = false;
        }

        /// <summary>
        /// The picture as a texture: the sprite's indices through <paramref name="palette"/>, and - when
        /// <paramref name="label"/> is given - the label stamped centred in the bitmap at
        /// <see cref="TrackSelect.LabelTop"/> with the font's own indices (FUN_0005b9a4's ink 0xffff).
        /// </summary>
        static Texture2D ToTexture(SpriteFile sprite, PaletteFile palette, FontFile font, string label)
        {
            int width = sprite.Width;
            int height = sprite.Height;
            if (width <= 0 || height <= 0) return null;

            byte[] rgb = sprite.ToRgb(palette);
            if (rgb == null) return null;

            var colour = new Color32[width * height];
            for (int y = 0; y < height; y++)
            {
                // texture rows run bottom-up and the file top-down
                int sourceRow = y * width;
                int targetRow = (height - 1 - y) * width;
                for (int x = 0; x < width; x++)
                {
                    int at = (sourceRow + x) * 3;
                    bool clear = sprite.TransparentIndex >= 0 &&
                                 sprite.Indices[sourceRow + x] == sprite.TransparentIndex;
                    colour[targetRow + x] = new Color32(rgb[at], rgb[at + 1], rgb[at + 2],
                                                        clear ? (byte)0 : (byte)255);
                }
            }

            if (font != null && !string.IsNullOrEmpty(label))
                BitmapText.StampPalette(colour, width, height, font, PaletteToRgb(palette), label,
                                        TrackSelect.LabelTop, 0, width - 1);

            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = "track select",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            texture.SetPixels32(colour);
            texture.Apply(false, false);
            return texture;
        }

        /// <summary>The palette as eight-bit RGB, the way SpriteFile.ToRgb converts it.</summary>
        static byte[] PaletteToRgb(PaletteFile palette)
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

        static bool TryReadFont(out FontFile font, out ContentProblem problem)
        {
            font = null;
            if (!TryRead(TrackSelect.FontId, out byte[] bytes, out problem)) return false;

            var parsed = FontFile.Parse(bytes, TrackSelect.FontId);
            if (!parsed.Ok)
            {
                problem = parsed.Problem;
                return false;
            }
            font = parsed.Value;
            return true;
        }

        static bool TryRead(string id, out byte[] bytes, out ContentProblem problem) =>
            MenuArt.TryRead(id, out bytes, out problem);

        T Own<T>(T value) where T : Object
        {
            if (value != null) _owned.Add(value);
            return value;
        }

        static void Discard(Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) Object.Destroy(value);
            else Object.DestroyImmediate(value);
        }
    }
}
