// One Unity material per .SHP material slot, for every shape the game draws: the crafts
// (ShipMeshHydrator) and the track's scenery objects (TrackMeshHydrator).
//
// A `.MAT` record is either a shade ramp of palette indices or a picture plus that ramp: `CROWD` names
// `gscrowd.spr` on NEWYORK, `GLOBE.MAT`'s Earth1..4 name `EARTH1..4.SPR`, and a `.SHP` face carries the
// texture coordinates for those (docs/formats/shp.md, bit 15).  So a slot whose record names a picture
// becomes a textured surface and the rest stay flat ramps through the palette LUT, shaded by
// ShipShading - the ramp the original's shape drawer picks per face from the material record and the
// face normal.
using System;
using System.Collections.Generic;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    public static class ShpMaterialBuilder
    {
        /// <summary>Decodes a picture the .MAT record names; null when the archive has no such entry.</summary>
        public delegate Texture2D TextureSource(string textureName);

        /// <summary>
        /// The shaders' cull-mode property and the value a shape's material takes.  `FUN_000193FF` is the
        /// original's face test: dot(plane normal, view vector) and the face is skipped when it is
        /// positive, i.e. a face is drawn only when its own stored normal points at the camera - the
        /// shape drawer culls back faces and never draws both sides of one.  `ShpMeshBuilder` winds each
        /// fan to agree with that stored normal, so a winding cull gives the same answer.
        /// </summary>
        public const string CullProperty = "_Cull";
        public const float BackFaceCull = 2f;

        /// <summary>
        /// Builds one material per group.  <paramref name="textures"/> may be null (then every group is a
        /// flat ramp); it is asked only for the pictures the records name, once each.
        /// </summary>
        public static Material[] Build(ShpMeshResult result, MaterialFile materials, PaletteFile palette,
                                       string meshName, TextureSource textures)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));

            var groups = result.Groups;
            var shader = Shader.Find("Slipstream/PaletteLit");
            if (shader == null)
            {
                Debug.LogError("ShpMaterialBuilder: the Slipstream/PaletteLit shader is missing");
                shader = Shader.Find("Unlit/Color");
            }

            var texturedShader = Shader.Find("Slipstream/PaletteTexturedLit");
            var records = Records(materials);
            var decoded = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
            var lut = palette != null ? ShpMeshBuilder.PaletteTexture(palette, meshName + " palette") : null;
            var built = new Material[groups.Count];
            for (int i = 0; i < groups.Count; i++)
            {
                var group = groups[i];
                Texture2D texture = null;
                if (records.TryGetValue(group.Name, out var record) &&
                    !string.IsNullOrEmpty(record.TextureName) && textures != null)
                {
                    if (!decoded.TryGetValue(record.TextureName, out texture))
                    {
                        texture = textures(record.TextureName);
                        decoded[record.TextureName] = texture;
                    }
                }

                if (texture != null && texturedShader != null)
                {
                    ShipMeshHydrator.ProjectPicture(result, i, texture);
                    var textured = new Material(texturedShader)
                    {
                        name = meshName + " " + group.Name,
                        hideFlags = HideFlags.DontSave,
                    };
                    textured.SetTexture("_MainTex", texture);
                    textured.SetFloat("_RecessInMeshUnits", 1f);
                    // the .SPR already carries the palette's own shading, so no light term is added; the
                    // cutoff stays at the shader's default, so a picture with a transparent index
                    // (CHICAGO's bridge, CHICBRI3.SPR, index 0) is cut out as the blitter does
                    textured.SetFloat("_Ambient", 1f);
                    textured.SetFloat(CullProperty, BackFaceCull);
                    built[i] = textured;
                    continue;
                }

                var material = new Material(shader) { name = meshName + " " + group.Name };
                if (lut != null) material.SetTexture("_MainTex", lut);
                ShipShading.Configure(material, group);
                material.SetFloat(CullProperty, BackFaceCull);
                built[i] = material;
            }
            return built;
        }

        static Dictionary<string, MaterialRecord> Records(MaterialFile materials)
        {
            var map = new Dictionary<string, MaterialRecord>(StringComparer.OrdinalIgnoreCase);
            if (materials == null) return map;
            foreach (var record in materials.Materials) map[record.RuntimeName] = record;
            return map;
        }

        /// <summary>
        /// The record's picture: a plain `.SPR` name, or a family pattern resolved to a member
        /// (docs/formats/mat.md).  Clamped, never repeated: the original's filler reads the picture's own
        /// rows through a table it builds from the first row to the last (FUN_0002d91a), so a coordinate
        /// at 0x4000 is the last texel and one at 0 is the first - Repeat would wrap the former to the
        /// latter, which was the one-texel seam on the earth.
        /// </summary>
        public static Texture2D ReadTexture(string textureName, PaletteFile palette, string label)
        {
            if (ContentRuntime.Store == null || string.IsNullOrEmpty(textureName)) return null;

            // A .MAT record's texture is a family name with a `*` ("chctwal*.spr" -> CHCTWHL3.SPR) as
            // often as it is a concrete file; ContentId.TryParse accepts any non-empty string, so it
            // cannot be used to tell the two apart - Resolve looks the name up in the registry, which
            // holds only the real entries.
            var resolved = TextureFamily.Resolve(ContentRuntime.Store.Registry, textureName);
            if (!resolved.HasValue) return null;
            ContentId id = resolved.Value;

            if (!ContentRuntime.Store.TryRead(id, out byte[] bytes, out _)) return null;

            var parsed = SpriteFile.Parse(bytes, id.FileName);
            if (!parsed.Ok) return null;

            var texture = SpriteTexture.Build(parsed.Value, palette, label + " " + id.FileName);
            if (texture != null) texture.wrapMode = TextureWrapMode.Clamp;
            return texture;
        }
    }
}
