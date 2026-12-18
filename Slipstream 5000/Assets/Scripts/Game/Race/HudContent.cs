// The race screen's own assets, fetched from the content store at run time: the .SPR families and the
// palette whose indices the HUD's text colours are (docs/race-screen.md section 5).
//
// The game loads them once per screen (FUN_00043B4A patches the name templates and calls the archive
// loader); the port asks for them by id and caches the result.  Nothing here decides layout.
using System;
using System.Collections.Generic;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    public static class HudContent
    {
        static readonly Dictionary<string, Sprite> Sprites = new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, PaletteFile> Palettes = new Dictionary<string, PaletteFile>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Loads a .SPR by id ("pos3.spr", "con0_tn1.spr"), or null when the store cannot supply it.</summary>
        /// <param name="id">Archive id.</param>
        /// <param name="paletteId">Palette for a sprite that carries none; the race screen uses the track's.</param>
        public static Sprite Sprite(string id, string paletteId = null)
        {
            if (string.IsNullOrEmpty(id)) return null;
            string key = paletteId == null ? id : id + "|" + paletteId;
            Sprite cached;
            if (Sprites.TryGetValue(key, out cached)) return cached;
            if (!ContentRuntime.Ready) return null;

            ContentId contentId;
            if (!ContentId.TryParse(id, out contentId)) return null;
            byte[] bytes;
            ContentProblem problem;
            if (!ContentRuntime.Store.TryRead(contentId, out bytes, out problem)) return null;

            var parsed = SpriteFile.Parse(bytes, contentId.FileName);
            if (!parsed.Ok) return null;

            PaletteFile palette = null;
            if (parsed.Value.Palette == null)
            {
                palette = Palette(string.IsNullOrEmpty(paletteId) ? SpritePaletteTable.SourceFor(contentId) : paletteId);
                if (palette == null) palette = Palette(SpritePaletteTable.DefaultPalette);
            }
            var texture = SpriteTexture.Build(parsed.Value, palette, contentId.FileName);
            var sprite = SpriteTexture.ToSprite(texture, contentId.FileName);
            Sprites[key] = sprite;
            return sprite;
        }

        public static PaletteFile Palette(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            PaletteFile cached;
            if (Palettes.TryGetValue(id, out cached)) return cached;
            if (!ContentRuntime.Ready) return null;

            ContentId contentId;
            if (!ContentId.TryParse(id, out contentId)) return null;
            byte[] bytes;
            ContentProblem problem;
            if (!ContentRuntime.Store.TryRead(contentId, out bytes, out problem)) return null;

            PaletteFile parsed;
            if (string.Equals(contentId.Extension, ".SPR", StringComparison.OrdinalIgnoreCase))
            {
                // the front-end groups name a screen picture, not a .PAL (SpritePaletteTable:
                // BESTF* -> BESTBACK, DRIVER0A -> DRIVER0): its palette is the sprite's trailing
                // block (docs/formats/spr.md).  Parsing the sprite's header as a .PAL header used
                // to fail and drop the caller onto the default track palette.
                var sprite = SpriteFile.Parse(bytes, contentId.FileName);
                parsed = sprite.Ok ? sprite.Value.Palette : null;
                if (parsed == null) return null;
            }
            else
            {
                // a .PAL from the track family is the 248-entry data palette (PaletteFile.ParseTrackPalette);
                // the menu palettes are the plain form.  Try the plain form first, then the track form.
                var palette = PaletteFile.Parse(bytes, contentId.FileName);
                if (!palette.Ok) palette = PaletteFile.ParseTrackPalette(bytes, contentId.FileName);
                if (!palette.Ok) return null;
                parsed = palette.Value;
            }
            Palettes[id] = parsed;
            return parsed;
        }

        /// <summary>
        /// One palette entry as a colour.  The HUD asks for indices, not RGB (0xFE for the clock and the
        /// lap number, 0xFC for the speed, 0x39 for a bar), because the original picks the ink that way
        /// (FUN_0002A62A, FUN_00032B94); the fallback is what the port shows when the palette is missing.
        /// Indices 248..255 are the system tail the game sets after loading a track palette
        /// (PaletteFile.SystemTail), which is where 0xFC and 0xFE live, and the six-bit DAC values are
        /// scaled to eight-bit channels the way a texture's are.
        /// </summary>
        public static Color32 Colour(PaletteFile palette, int index, Color32 fallback)
        {
            if (palette == null || index < 0) return fallback;
            byte r, g, b;
            if (!palette.TryComponent(index, out r, out g, out b)) return fallback;
            return new Color32(PaletteFile.ToEightBit(r), PaletteFile.ToEightBit(g),
                               PaletteFile.ToEightBit(b), 255);
        }

        public static void Clear()
        {
            foreach (var sprite in Sprites.Values)
            {
                if (sprite == null) continue;
                var texture = sprite.texture;
                UnityEngine.Object.Destroy(texture);
                UnityEngine.Object.Destroy(sprite);
            }
            Sprites.Clear();
            Palettes.Clear();
        }
    }
}
