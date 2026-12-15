// The track's materials (docs/formats/mat.md, docs/formats/trc-geometry.md "the texture pass").
//
// A .MAT record is a colour plus a texture *family*: "TrackFloor1" has no texture (a flat palette
// surface), "Dark Wall 1" names "candk1*.spr" and the archive holds the family's members.  So a panel
// group becomes either
//
//   * a palette surface (Slipstream/PaletteLit) - the colour the record names, through the track LUT, or
//   * a textured surface (Slipstream/PaletteTexturedLit) - the family's picture through the panel's own
//     UVs, multiplied by the record's colour.
//
// The bake and the runtime both go through here, so the Editor's authored prefab and the player's
// rebuild cannot differ - the same rule the other hydrators follow.
using System;
using System.Collections.Generic;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    public static class TrackMaterialBuilder
    {
        /// <summary>Builds one material per group.  <paramref name="readTexture"/> may return null.</summary>
        public static Material[] Build(IReadOnlyList<TrackMeshGroup> groups, PaletteFile palette, string trackName,
                                       Func<string, byte[]> readTexture, Vector2? tiling = null)
        {
            if (groups == null) throw new ArgumentNullException(nameof(groups));

            var lut = palette != null ? ShpMeshBuilder.PaletteTexture(palette, trackName + " palette") : null;
            var built = new Material[groups.Count];
            var textures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < groups.Count; i++)
            {
                var group = groups[i];
                Texture2D texture = null;
                if (!string.IsNullOrEmpty(group.TextureId) && readTexture != null)
                {
                    if (!textures.TryGetValue(group.TextureId, out texture))
                    {
                        texture = LoadTexture(group.TextureId, readTexture, palette, trackName);
                        textures[group.TextureId] = texture;
                    }
                }

                if (texture != null)
                {
                    var shader = Shader.Find("Slipstream/PaletteTexturedLit");
                    if (shader == null)
                    {
                        Debug.LogError("TrackMaterialBuilder: the Slipstream/PaletteTexturedLit shader is missing");
                        shader = Shader.Find("Unlit/Texture");
                    }
                    var material = new Material(shader) { name = trackName + " " + group.MaterialName };
                    material.SetTexture("_MainTex", texture);
                    material.mainTextureScale = tiling ?? Vector2.one;
                    // A coincident surface is settled by the paint order the mesh carries per panel
                    // (TEXCOORD1, TrackMeshBuilder.PaintChannel): the material supplies the size of one
                    // step, not a rank of its own.
                    material.SetFloat("_LayerDepthBias", TrackMeshBuilder.LayerDepthBias);
                    material.SetFloat("_UsePanelData", 1f);
                    built[i] = material;
                    continue;
                }

                var flatShader = Shader.Find("Slipstream/PaletteLit");
                if (flatShader == null)
                {
                    Debug.LogError("TrackMaterialBuilder: the Slipstream/PaletteLit shader is missing");
                    flatShader = Shader.Find("Unlit/Color");
                }
                var flat = new Material(flatShader) { name = trackName + " " + group.MaterialName };
                if (lut != null) flat.SetTexture("_MainTex", lut);
                // a flat panel is a shade inside the record's ramp (TrackMeshBuilder.ShadeIndex); the shader
                // computes the light term from the panel's normal against the track's own constant light
                flat.SetFloat("_PaletteIndex", group.PaletteIndex);
                flat.SetFloat("_PaletteTop", group.PaletteTop);
                flat.SetFloat("_PaletteOffset", group.PaletteOffset);
                flat.SetFloat("_UseShadeRamp", 1f);
                flat.SetFloat("_Shade", TrackMeshBuilder.Shade / 16384f);
                // the walker's own fill takes its shade from the panel normal and stipples the ramp
                // neighbours (TrackMeshGroup.IsShadedFill); a high mode's passes keep the constant shade
                flat.SetFloat("_ShadedFill", group.IsShadedFill ? 1f : 0f);
                flat.SetFloat("_FillShade", group.FillShade);
                if (group.IsCeilingLight)
                {
                    // a light pattern is a palette ramp, not one fixed colour: the base the record's +0x10
                    // names (_PaletteIndex, already set) and the top its runtime +0x14 names (PaletteTop) -
                    // the ceiling lights blink between the two, mode 0x1E's refuel quads pulse through it
                    if (group.IsLightPulse)
                    {
                        flat.SetFloat("_UseLightPulse", 1f);
                    }
                    else
                    {
                        flat.SetFloat("_UseLightBlink", 1f);
                        flat.SetFloat("_LightLit", group.PaletteTop);
                    }
                    // the quads sit on the roof panel's bilinear surface, the panel is drawn as a fan of
                    // its corners: lean them towards the camera by that gap in *world* units, so they win
                    // the tie against the roof and still lose it against a wall in front of them
                    flat.SetFloat("_ViewDepthBias", TrackMeshBuilder.LightQuadsLean);
                }
                if (group.IsSpan)
                {
                    // a span is painted over the panel it belongs to (the original has no depth buffer and
                    // simply overwrites) - lean it by a world distance, because half a paint step is far
                    // below one quantum of the depth buffer at track distances
                    flat.SetFloat("_ViewDepthBias", TrackMeshBuilder.SpanQuadsLean);
                }
                flat.SetFloat("_LayerDepthBias", TrackMeshBuilder.LayerDepthBias);
                flat.SetFloat("_UsePanelData", 1f);
                built[i] = flat;
            }
            return built;
        }

        /// <summary>Decodes a .SPR into a repeat-wrapped texture; null when the archive has no such entry.</summary>
        public static Texture2D LoadTexture(string textureId, Func<string, byte[]> read, PaletteFile palette,
                                            string label)
        {
            ContentId id;
            if (!ContentId.TryParse(textureId, out id)) return null;
            byte[] bytes = read(id.Value);
            if (bytes == null) return null;

            var sprite = SpriteFile.Parse(bytes, id.FileName);
            if (!sprite.Ok)
            {
                Debug.LogError("TrackMaterialBuilder: " + sprite.Problem);
                return null;
            }

            var texture = SpriteTexture.Build(sprite.Value, palette, label + " " + id.FileName);
            if (texture != null) texture.wrapMode = TextureWrapMode.Repeat;   // panels tile their picture
            return texture;
        }
    }
}
