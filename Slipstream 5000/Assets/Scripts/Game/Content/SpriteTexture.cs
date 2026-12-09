// A decoded .SPR as a Unity texture/Sprite (docs/formats/spr.md, docs/asset-pipeline.md).
//
// The .SPR is 8-bit indices; the colour comes from the palette the sprite carries (58 of 886 files)
// or from a fallback palette.  Three conventions matter and all are deliberate:
//   * rows run top-down in the file and bottom-up in a Unity texture, so y is flipped;
//   * Point filtering, no mipmaps, clamp - the game has no filtering and neither may the port;
//   * the header's +0x08 word is the transparent index (0xFFFF = opaque), exactly the byte the
//     blitter at 0x328e8 skips, so that pixel becomes alpha 0.  When an index lies outside the
//     palette it stays black, which is what the palette lookup does anyway.
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    public static class SpriteTexture
    {
        public static Texture2D Build(SpriteFile sprite, PaletteFile fallbackPalette, string textureName) =>
            Build(sprite, fallbackPalette, textureName, -1);

        /// <summary>
        /// As <see cref="Build(SpriteFile, PaletteFile, string)"/>, additionally dropping one palette index.
        /// The original's cloud pictures are opaque rectangles whose background is the track's sky index
        /// (CANCLD1A: index 0x90, CAN.MAT's "Sky" base); the original's own sky is painted in that index,
        /// so the rectangle is invisible against it.  A caller with a different sky keys that index out.
        /// </summary>
        public static Texture2D Build(SpriteFile sprite, PaletteFile fallbackPalette, string textureName,
                                      int backgroundIndex)
        {
            if (sprite == null) return null;

            byte[] rgb = sprite.ToRgb(fallbackPalette);
            int transparent = sprite.TransparentIndex;
            var pixels = new Color32[sprite.Width * sprite.Height];
            for (int y = 0; y < sprite.Height; y++)
            {
                int sourceRow = y * sprite.Width;
                int targetRow = (sprite.Height - 1 - y) * sprite.Width;
                for (int x = 0; x < sprite.Width; x++)
                {
                    int pixel = sourceRow + x;
                    int at = pixel * 3;
                    int index = sprite.Indices[pixel];
                    bool clear = (transparent >= 0 && index == transparent) ||
                                 (backgroundIndex >= 0 && index == backgroundIndex);
                    byte alpha = clear ? (byte)0 : (byte)255;
                    pixels[targetRow + x] = new Color32(rgb[at], rgb[at + 1], rgb[at + 2], alpha);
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

        /// <summary>
        /// A sprite for a SpriteRenderer or a uGUI Image: 100 pixels per unit like the original and the
        /// pivot at the top-left, because the original blitter places the bitmap's top-left corner at the
        /// destination X/Y (docs/formats/spr.md).
        /// </summary>
        public static Sprite ToSprite(Texture2D texture, string spriteName = null)
        {
            if (texture == null) return null;
            var sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height),
                                       new Vector2(0f, 1f), 100f, 0, SpriteMeshType.FullRect);
            sprite.name = string.IsNullOrEmpty(spriteName) ? texture.name : spriteName;
            return sprite;
        }
    }
}
