// A .FNT as Unity sees it (docs/formats/fnt.md, docs/asset-pipeline.md): one atlas texture plus the
// numbers a layout needs.  It is the font's counterpart of the baked Mesh: the Editor authors scenes
// against the baked asset, the build strip nulls that reference, and the player rebuilds the same object
// from the user's .FNT through <see cref="FromFont"/> - one code path, so the two cannot drift.
//
// The atlas is 16 cells wide, filled in character-code order, every cell exactly the file's cell size.
// The .FNT stores one palette index per pixel; the atlas keeps "ink" as coverage (white, alpha 255 where
// the index is non-zero) and the graphic tints it.  That is tier B's choice (docs/unity-plan.md): the
// shaded fonts' several indices collapse to one coverage here.
//
// Rows run top-down in the file and bottom-up in a Unity texture, so the atlas is filled y-first and the
// UVs are computed the same way - see <see cref="Uv"/>.
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    [CreateAssetMenu(menuName = "Slipstream/Baked font", fileName = "font")]
    public sealed class BakedFont : ScriptableObject
    {
        /// <summary>Cells per atlas row.  Fixed so a glyph's UV is arithmetic, not a table.</summary>
        public const int Columns = 16;

        [Tooltip("The glyph atlas; on a baked asset this is a sub-asset, so one reference strips it.")]
        public Texture2D atlas;

        public int cellWidth;
        public int cellHeight;
        public int rows;
        public int firstChar;
        public int glyphCount;

        [Tooltip("Pen advance per glyph, in source pixels, straight from the .FNT table.")]
        public ushort[] advances;

        public int Width => Columns * cellWidth;
        public int Height => rows * cellHeight;
        public int LastChar => firstChar + glyphCount - 1;

        public bool Contains(int character) => character >= firstChar && character < firstChar + glyphCount;

        /// <summary>How far the pen moves after <paramref name="character"/>, in source pixels.</summary>
        public int Advance(int character) => advances[character - firstChar];

        /// <summary>The atlas rectangle of one character, normalized with y up.</summary>
        public Rect Uv(int character)
        {
            if (!Contains(character))
                throw new System.ArgumentOutOfRangeException(nameof(character), character,
                    "the font covers " + firstChar + ".." + LastChar);

            int index = character - firstChar;
            int column = index % Columns;
            int row = index / Columns;
            float w = (float)cellWidth / Width;
            float h = (float)cellHeight / Height;
            // row 0 is the top row of the atlas, i.e. the *last* row in Unity's bottom-up coordinates
            return new Rect(column * w, 1f - (row + 1) * h, w, h);
        }

        /// <summary>Builds the atlas and the metrics - the same call the bake makes and the player makes.</summary>
        public static BakedFont FromFont(FontFile font, string name = "font")
        {
            if (font == null) return null;

            int rows = (font.Count + Columns - 1) / Columns;
            int width = Columns * font.Width;
            int height = rows * font.Height;

            var clear = new Color32(255, 255, 255, 0);
            var pixels = new Color32[width * height];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = clear;

            var advances = new ushort[font.Count];
            for (int index = 0; index < font.Count; index++)
            {
                int character = font.FirstChar + index;
                advances[index] = (ushort)font.Advance(character);

                int left = (index % Columns) * font.Width;
                int top = (index / Columns) * font.Height;
                byte[] glyph = font.Glyph((char)character);
                for (int y = 0; y < font.Height; y++)
                {
                    int target = (height - 1 - (top + y)) * width + left;
                    int source = y * font.Width;
                    for (int x = 0; x < font.Width; x++)
                        if (glyph[source + x] != 0)
                            pixels[target + x] = new Color32(255, 255, 255, 255);
                }
            }

            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = string.IsNullOrEmpty(name) ? "font atlas" : name + " atlas",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, false);

            var baked = CreateInstance<BakedFont>();
            baked.name = string.IsNullOrEmpty(name) ? "font" : name;
            baked.atlas = texture;
            baked.cellWidth = font.Width;
            baked.cellHeight = font.Height;
            baked.rows = rows;
            baked.firstChar = font.FirstChar;
            baked.glyphCount = font.Count;
            baked.advances = advances;
            return baked;
        }

        /// <summary>Decodes an entry and builds its atlas; a named problem instead of a silent empty font.</summary>
        public static BakedFont FromBytes(byte[] bytes, string label, out ContentProblem problem)
        {
            var parsed = FontFile.Parse(bytes, label);
            if (!parsed.Ok)
            {
                problem = parsed.Problem;
                return null;
            }
            problem = null;
            return FromFont(parsed.Value, label);
        }
    }
}
