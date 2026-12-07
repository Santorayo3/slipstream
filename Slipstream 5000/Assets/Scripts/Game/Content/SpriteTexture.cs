// A decoded .SPR as a Unity texture (docs/formats/spr.md, docs/asset-pipeline.md).
//
// The .SPR is 8-bit indices; the colour comes from the palette the sprite carries (58 of 886 files)
// or from a fallback track palette.  Two conventions matter and both are deliberate:
//   * rows run top-down in the file and bottom-up in a Unity texture, so y is flipped;
//   * Point filtering, no mipmaps, clamp - the game has no filtering and neither may the port.
//
// Transparency is *not* modelled: nothing in the traced blitter proves a transparent index, so every
// pixel is opaque.  When an index lies outside the palette it stays black, which is what the palette
// lookup does anyway.
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    public static class SpriteTexture
    {
        public static Texture2D Build(SpriteFile sprite, PaletteFile fallbackPalette, string textureName)
        {
            if (sprite == null) return null;

            byte[] rgb = sprite.ToRgb(fallbackPalette);
            var pixels = new Color32[sprite.Width * sprite.Height];
            for (int y = 0; y < sprite.Height; y++)
            {
                int sourceRow = y * sprite.Width;
                int targetRow = (sprite.Height - 1 - y) * sprite.Width;
                for (int x = 0; x < sprite.Width; x++)
                {
                    int at = (sourceRow + x) * 3;
                    pixels[targetRow + x] = new Color32(rgb[at], rgb[at + 1], rgb[at + 2], 255);
                }
            }

            var texture = new Texture2D(sprite.Width, sprite.Height, TextureFormat.RGBA32, false)
            {
                name = string.IsNullOrEmpty(textureName) ? "sprite" : textureName,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return texture;
        }

        /// <summary>A sprite for a SpriteRenderer (pivot centred, 100 pixels per unit like the original).</summary>
        public static Sprite ToSprite(Texture2D texture, string spriteName = null)
        {
            if (texture == null) return null;
            var sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height),
                                       new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            sprite.name = string.IsNullOrEmpty(spriteName) ? texture.name : spriteName;
            return sprite;
        }
    }
}
