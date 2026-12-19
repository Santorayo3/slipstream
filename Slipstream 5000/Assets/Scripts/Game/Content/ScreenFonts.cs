// Screens whose own body needs a font asset for more than one label: built once per font/tuple
// from the user's archive, the same two calls TmpFontHydrator makes (TmpFontBuilder.BuildComplete),
// so the Editor's baked asset and the player's rebuild cannot drift.
//
// The results screen draws its rows in RESULTSA (AI drivers) or RESULTSB (human players), its
// title/buttons in RESULTSA, and the championship standings use the same rule with C/D; the
// best-drivers screen draws its text in BESTDRV over its own palette, so those fonts belong to
// the screen rather than to one label.
using System.Collections.Generic;
using Slipstream.Content;
using TMPro;
using UnityEngine;

namespace Slipstream.Game
{
    public static class ScreenFonts
    {
        static readonly Dictionary<string, TMP_FontAsset> Cache = new Dictionary<string, TMP_FontAsset>();
        static readonly Dictionary<string, Texture2D> Atlases = new Dictionary<string, Texture2D>();

        public static string Key(string fontId, string paletteScreen) =>
            (fontId ?? "") + "|" + (paletteScreen ?? "");

        /// <summary>
        /// The font asset for <paramref name="fontId"/>, its glyph indices resolved through the
        /// palette of <paramref name="paletteScreen"/> (a .SPR that carries one, or a .PAL).  Null
        /// when the archive cannot supply the font - the caller's labels then keep their own.
        /// </summary>
        public static TMP_FontAsset Build(string fontId, string paletteScreen)
        {
            string key = Key(fontId, paletteScreen);
            if (Cache.TryGetValue(key, out var cached)) return cached;

            TMP_FontAsset font = null;
            if (!ContentRuntime.Ready && !ContentPreview.EnsureStarted(null)) return null;

            ContentId id;
            if (!ContentId.TryParse(fontId, out id))
            {
                Debug.LogWarning("ScreenFonts: '" + fontId + "' is not a content id");
                return null;
            }

            byte[] bytes;
            ContentProblem problem;
            if (!ContentRuntime.Store.TryRead(id, out bytes, out problem))
            {
                Debug.LogWarning("ScreenFonts: " + problem + " on " + id.FileName);
                return null;
            }

            var parsed = FontFile.Parse(bytes, id.FileName);
            if (!parsed.Ok)
            {
                Debug.LogWarning("ScreenFonts: " + parsed.Problem + " on " + id.FileName);
                return null;
            }

            PaletteFile palette = ReadPalette(paletteScreen);
            font = TmpFontBuilder.BuildComplete(parsed.Value, palette, id.FileName, out var atlas);
            if (font == null)
            {
                Debug.LogWarning("ScreenFonts: could not build a font asset for " + id.FileName);
                return null;
            }

            Cache[key] = font;
            Atlases[key] = atlas;
            return font;
        }

        static PaletteFile ReadPalette(string screen)
        {
            if (string.IsNullOrEmpty(screen)) return null;
            ContentId id;
            if (!ContentId.TryParse(screen, out id)) return null;
            if (!ContentRuntime.Ready) return null;

            byte[] bytes;
            ContentProblem problem;
            if (!ContentRuntime.Store.TryRead(id, out bytes, out problem))
            {
                Debug.LogWarning("ScreenFonts: " + problem + " on " + id.FileName);
                return null;
            }

            if (string.Equals(id.Extension, ".SPR", System.StringComparison.OrdinalIgnoreCase))
            {
                var sprite = SpriteFile.Parse(bytes, id.FileName);
                if (!sprite.Ok || sprite.Value.Palette == null)
                {
                    Debug.LogWarning("ScreenFonts: " + id.FileName + " carries no embedded palette");
                    return null;
                }
                return sprite.Value.Palette;
            }

            var parsed = PaletteFile.ParseTrackPalette(bytes, id.FileName);
            if (!parsed.Ok) parsed = PaletteFile.Parse(bytes, id.FileName);
            return parsed.Ok ? parsed.Value : null;
        }

        /// <summary>Drops the cached fonts (a source change in the Editor; the tests).</summary>
        public static void Clear()
        {
            foreach (var font in Cache.Values)
                if (font != null) Object.Destroy(font);
            foreach (var atlas in Atlases.Values)
                if (atlas != null) Object.Destroy(atlas);
            Cache.Clear();
            Atlases.Clear();
        }
    }
}
