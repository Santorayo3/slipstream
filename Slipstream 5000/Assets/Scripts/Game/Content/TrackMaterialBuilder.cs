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
                    // Water reflection experiment (Tier B): the flat-water tracks' water surfaces get
                    // the planar-reflection branch (WaterReflection turns off groups off the track's
                    // plane); with it off the shader is the plain textured panel.
                    if (WaterReflection.IsEnabledTrack(trackName) &&
                        WaterReflection.IsWaterMaterial(group.MaterialName))
                    {
                        material.SetFloat("_WaterReflection", 1f);
                        material.SetFloat("_WaterReflectionStrength", WaterReflection.DefaultStrength);
                        material.SetFloat("_WaterDistortion", WaterReflection.DefaultDistortion);
                        material.SetColor("_WaterReflectionTint", WaterReflection.DefaultTint);
                    }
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
                // a flat panel is a shade inside the record's ramp (TrackShading.ShadeIndex): the walker's
                // flat fill and a high mode's passes read different shade channels baked from the original's
                // slot light and material factors (TrackMeshBuilder.ShadeChannel)
                flat.SetFloat("_PaletteIndex", group.PaletteIndex);
                flat.SetFloat("_PaletteTop", group.PaletteTop);
                flat.SetFloat("_PaletteOffset", group.PaletteOffset);
                flat.SetFloat("_PaletteBelow", group.PaletteBelow);
                flat.SetFloat("_UseShadeRamp", 1f);
                flat.SetFloat("_UseBakedShade", 1f);
                flat.SetFloat("_FlatShadeSource", group.UsesFlatFillShade ? 1f : 0f);
                flat.SetFloat("_NoiseMask", group.NoiseMask);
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
                }
                // a span, a light quad or a later strip pass leans towards the camera by a world distance
                // (the original has no depth buffer and simply paints later), so it wins the coincidence
                // and still loses to a wall in front of it
                if (group.ViewDepthBias != 0f) flat.SetFloat("_ViewDepthBias", group.ViewDepthBias);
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
            // Every wide panel's UVs lie inside [0, 1] (docs/formats/trc-geometry.md, "the corner
            // payload").  Wrapping a UV that interpolation pushes a hair past 1 samples the opposite
            // edge of the picture instead of clamping to its own edge, which drew hairline seams along
            // shared panel edges (NORWAY's rock caps and rock/floor boundaries).
            if (texture != null) texture.wrapMode = TextureWrapMode.Clamp;
            return texture;
        }
    }
}
