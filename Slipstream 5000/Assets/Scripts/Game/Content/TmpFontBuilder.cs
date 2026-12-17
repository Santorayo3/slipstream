// A .FNT as a TextMeshPro *bitmap* font asset (docs/formats/fnt.md, docs/asset-pipeline.md).
//
// TMP has a bitmap path that fits the original data exactly: AtlasPopulationMode.Static +
// GlyphRenderMode.RASTER means "the atlas already holds the glyphs, the font file is not needed", and
// the asset then carries only the glyph table (rect + metrics + advance) - which is what makes the
// split in the pipeline possible: the asset ships, its atlas texture does not, and the player rebuilds
// the atlas from the user's .FNT on first run (docs/asset-pipeline.md section 6).
//
// Our atlas layout is a deterministic grid - GlyphAtlasColumns cells per row, glyph i at
// (i % Columns, i / Columns), every cell exactly the file's cell size - so a glyph rect shipped in the
// asset still lands on the right pixels after the texture was rebuilt.  One byte per pixel, in
// TextureFormat.Alpha8: coverage, tinted by the text colour (TMP's bitmap shader multiplies it).
//
// TMP keeps m_GlyphTable / m_CharacterTable / the atlas size fields `internal`, so filling them needs
// reflection; that is the only unsupported step, it lives here alone, and TmpFontTests proves it on the
// real archive.  Everything else - atlasTextures, faceInfo, material, ReadFontAssetDefinition - is
// public API.
using System;
using System.Collections.Generic;
using System.Reflection;
using Slipstream.Content;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore;
using UnityEngine.TextCore.LowLevel;

namespace Slipstream.Game
{
    public static class TmpFontBuilder
    {
        /// <summary>Cells per atlas row.  Fixed, because a shipped glyph rect must survive a rebuild.</summary>
        public const int GlyphAtlasColumns = 16;

        /// <summary>
        /// Transparent border around every cell, in texels.  Not cosmetic: TMP's bitmap shader declares no
        /// `_Padding` property, so `ShaderUtilities.GetPadding` returns <c>1</c> and TMP draws (and samples)
        /// each glyph rect one pixel wider on every side.  Without the border that extra pixel is the next
        /// cell's first column - neighbouring glyphs bleed into each other.
        /// </summary>
        public const int AtlasPadding = 1;

        /// <summary>
        /// The shader every built font uses: TMP's bitmap path with <c>tex.rgb * vertexColour</c> in the
        /// fragment.  It lives in a Resources folder because in a player no asset references it - a
        /// font rebuilt at runtime finds it with Shader.Find - and TMP's own <c>TextMeshPro/Mobile/Bitmap</c>
        /// is stripped from the build for exactly that reason (nothing in the packed scenes references
        /// it), which left the ink-only fonts (<c>solidInk</c>: the vehicle screen's Accept / Cancel /
        /// View labels) with no material, so TMP fell back to its default font.  A white mask atlas
        /// through this shader is the stock shader's <c>tint * alpha</c> again, so one shader serves both.
        /// </summary>
        public const string BitmapShader = "Slipstream/TMP Bitmap Palette";

        public static int CellWidth(FontFile font) => font.Width + 2 * AtlasPadding;

        public static int CellHeight(FontFile font) => font.Height + 2 * AtlasPadding;

        public static int Rows(FontFile font) => (font.Count + GlyphAtlasColumns - 1) / GlyphAtlasColumns;

        public static int AtlasWidth(FontFile font) => GlyphAtlasColumns * CellWidth(font);

        public static int AtlasHeight(FontFile font) => Rows(font) * CellHeight(font);

        /// <summary>The atlas rect of one character, in TMP's texture space (origin bottom-left).</summary>
        public static GlyphRect AtlasRect(FontFile font, int character)
        {
            int index = character - font.FirstChar;
            int column = index % GlyphAtlasColumns;
            int row = index / GlyphAtlasColumns;
            int x = column * CellWidth(font) + AtlasPadding;
            int y = AtlasHeight(font) - (row + 1) * CellHeight(font) + AtlasPadding;
            return new GlyphRect(x, y, font.Width, font.Height);
        }

        /// <summary>
        /// The glyph atlas: one RGBA32 texel per glyph pixel, inside a transparent
        /// <see cref="AtlasPadding"/> border per cell.  A `.FNT` byte is a *palette index* - the blitter
        /// at 0x32A92 copies it straight into the framebuffer - so the original letters are white with a
        /// grey anti-aliasing ramp and a coloured drop shadow painted into the cell.  Resolving the
        /// indices through the palette the screen uses keeps all of that; without a palette the indices
        /// collapse to white ink, which is what a mask-only pipeline shows.
        /// </summary>
        public static Texture2D BuildAtlas(FontFile font, PaletteFile palette, string name = null)
        {
            if (font == null) return null;

            byte[] colours = palette != null ? palette.ToEightBitImage() : null;
            int width = AtlasWidth(font);
            int height = AtlasHeight(font);
            var pixels = new Color32[width * height];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(0, 0, 0, 0);

            for (int index = 0; index < font.Count; index++)
            {
                GlyphRect cell = AtlasRect(font, font.FirstChar + index);
                byte[] glyph = font.Glyph((char)(font.FirstChar + index));
                for (int y = 0; y < font.Height; y++)
                {
                    // the file's row 0 is the top row; the texture's row 0 is the bottom row
                    int target = (cell.y + (font.Height - 1 - y)) * width + cell.x;
                    int source = y * font.Width;
                    for (int x = 0; x < font.Width; x++)
                    {
                        byte ink = glyph[source + x];
                        if (ink == 0) continue;
                        if (colours == null)
                        {
                            pixels[target + x] = new Color32(255, 255, 255, 255);
                            continue;
                        }
                        int at = ink * 3;
                        pixels[target + x] = new Color32(colours[at], colours[at + 1], colours[at + 2], 255);
                    }
                }
            }

            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = string.IsNullOrEmpty(name) ? "font atlas" : name,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return texture;
        }

        /// <summary>
        /// A Static, bitmap TMP font asset for <paramref name="font"/>.  The atlas texture is **not**
        /// assigned: the caller hands it over with <see cref="AssignAtlas"/> once the pixels exist (the
        /// bake uses the baked atlas, the player rebuilds it from the .FNT).
        /// <paramref name="coloured"/> picks what the atlas holds: a font baked through a palette keeps
        /// the glyph colours in the atlas RGB, ink-only is a white mask the label's tint colours.  Both
        /// use <see cref="BitmapShader"/>.
        /// </summary>
        public static TMP_FontAsset Build(FontFile font, string name = null, bool coloured = true)
        {
            if (font == null) return null;

            var asset = ScriptableObject.CreateInstance<TMP_FontAsset>();
            asset.name = string.IsNullOrEmpty(name) ? "font" : name + " TMP";

            var glyphs = new List<Glyph>(font.Count);
            var characters = new List<TMP_Character>(font.Count);
            for (int index = 0; index < font.Count; index++)
            {
                int character = font.FirstChar + index;
                var metrics = new GlyphMetrics(font.Width, font.Height, 0f, font.Height, font.Advance(character));
                var glyph = new Glyph((uint)character, metrics, AtlasRect(font, character), 1f, 0);
                glyphs.Add(glyph);
                // the .FNT's codes are CP437 bytes and the strings are decoded to Unicode
                // (StringTableFile -> Cp437), so TMP has to look the glyph up under the decoded
                // character - otherwise 'é' (0x82) would ask for U+00E9 and miss the font
                characters.Add(new TMP_Character(Cp437.Decode((byte)character), asset, glyph));
            }

            int width = AtlasWidth(font);
            int height = AtlasHeight(font);
            // without the version the font asset takes TMP's legacy upgrade path, which needs fontInfo
            SetInternal(asset, "m_Version", "1.1.0");
            SetInternal(asset, "m_GlyphTable", glyphs);
            SetInternal(asset, "m_CharacterTable", characters);
            SetInternal(asset, "m_AtlasWidth", width);
            SetInternal(asset, "m_AtlasHeight", height);
            SetInternal(asset, "m_AtlasPadding", AtlasPadding);
            SetInternal(asset, "m_AtlasRenderMode", GlyphRenderMode.RASTER);

            asset.atlasPopulationMode = AtlasPopulationMode.Static;
            asset.isMultiAtlasTexturesEnabled = false;
            asset.atlasTextures = new Texture2D[1];

            var shader = Shader.Find(BitmapShader);
            if (shader == null)
            {
                Debug.LogError("TmpFontBuilder: the \"" + BitmapShader + "\" shader is missing - no font " +
                               "asset is built for " + (string.IsNullOrEmpty(name) ? "the font" : name) +
                               ", so its text falls back to TMP's default font");
                return null;
            }

            var material = new Material(shader) { name = asset.name + " Material" };
            material.SetFloat("_TextureWidth", width);
            material.SetFloat("_TextureHeight", height);
            asset.material = material;

            asset.faceInfo = new FaceInfo
            {
                familyName = string.IsNullOrEmpty(name) ? "Slipstream" : name,
                styleName = "Regular",
                pointSize = font.Height,
                scale = 1,
                lineHeight = font.Height,
                ascentLine = font.Height,
                descentLine = 0,
                baseline = 0,
                underlineOffset = -1,
                underlineThickness = 1,
                strikethroughOffset = font.Height * 0.25f,
                strikethroughThickness = 1,
                tabWidth = font.Width * 4,
            };

            asset.ReadFontAssetDefinition();
            return asset;
        }

        /// <summary>
        /// The asset the bake writes, and the one a scene puts on a `TMP_Text` like any other font: the
        /// metrics of <see cref="Build"/> plus the atlas of <see cref="BuildAtlas"/>.  Nothing about it is
        /// special inside the Editor - it previews, lays out and re-colours like a normal TMP font asset.
        /// The build strip removes it whole (it lives under the baked root) and the player rebuilds both
        /// halves from the user's `.FNT` through the same two calls.
        /// </summary>
        public static TMP_FontAsset BuildComplete(FontFile font, PaletteFile palette, string name, out Texture2D atlas)
        {
            atlas = null;
            if (font == null) return null;

            var asset = Build(font, name, palette != null);
            if (asset == null) return null;

            atlas = BuildAtlas(font, palette, asset.name + " Atlas");
            AssignAtlas(asset, atlas);
            return asset;
        }

        /// <summary>
        /// Hands the atlas to the font asset and the asset's material - the runtime half of the pipeline,
        /// and the only part a player runs (the metrics it uses were baked or built here).
        /// </summary>
        public static void AssignAtlas(TMP_FontAsset asset, Texture2D atlas)
        {
            if (asset == null || atlas == null) return;

            asset.atlasTextures = new[] { atlas };
            var material = asset.material;
            if (material != null)
            {
                material.SetTexture(ShaderUtilities.ID_MainTex, atlas);
                material.SetFloat("_TextureWidth", atlas.width);
                material.SetFloat("_TextureHeight", atlas.height);
            }
        }

        /// <summary>
        /// The decoded font or a named problem.  Separate from <see cref="Build"/> so the callers report
        /// the entry that failed instead of an empty font.
        /// </summary>
        public static TMP_FontAsset FromBytes(byte[] bytes, string label, out ContentProblem problem)
        {
            var parsed = FontFile.Parse(bytes, label);
            if (!parsed.Ok)
            {
                problem = parsed.Problem;
                return null;
            }
            problem = null;
            return Build(parsed.Value, label);
        }

        static void SetInternal(object target, string field, object value)
        {
            var info = typeof(TMP_FontAsset).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic);
            if (info == null)
                throw new MissingFieldException(typeof(TMP_FontAsset).FullName, field);
            info.SetValue(target, value);
        }
    }
}
