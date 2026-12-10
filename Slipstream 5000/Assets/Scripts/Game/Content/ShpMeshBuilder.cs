// The mesh a .SHP describes, as Unity sees it (docs/formats/shp.md, "What the Unity side will need").
//
// The decode is the game's own: positions are the pool vertices in 1/64 world units, one triangle
// list per face (a fan for faces with more than three vertices), the per-vertex normals when the face
// carries them and the face normal otherwise, and one submesh per .SHP material name so a face's
// material is a real material slot.
//
// The axes are the game's own, unchanged - read out of the code, not chosen:
//   * the entity matrix's third column is the craft's direction of travel
//     (FUN_0002260a writes it to word 6..8 of the 3x3, i.e. column 2, and the chase camera reads that
//     same +0xC as "forward", docs/race-screen.md section 3), and the point transform dots the model
//     point with each column in turn (FUN_00021fab / FUN_00022023: component j is x*M[j] + y*M[3+j] +
//     z*M[6+j]).  So the model's own +Z is its nose, and its +X is the horizontal perpendicular the
//     builder stores in column 0 ((CX, 0, -AX), which is +x for a craft looking down +Z).
//   * the race screen's projection puts +X to the right of the screen and +Y up
//     (FUN_0001cb9b: screenX = centre + x*K/z, screenY = centre - y*K/z) - the same right-handed
//     screen convention Unity uses.
// A vertex therefore stays (x, y, z) / 64 and a normal (nx, ny, nz) / 16384.  The track mesh is built
// in the same frame (docs/formats/trc-geometry.md), so a craft and its track share one coordinate
// system with no correction anywhere.
//
// One presentation choice is marked as such: the palette LUT index of a material is the nearest entry
// of the track palette to the .MAT record's RGB.  The original shades with that RGB directly; the
// viewer samples the real palette because the plan's PaletteLit material is built around the LUT, and
// the material's exact index is not decoded.
using System;
using System.Collections.Generic;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    /// <summary>One material slot of a built ship mesh.</summary>
    public sealed class ShpMeshGroup
    {
        public ShpMeshGroup(string name, int paletteIndex)
        {
            Name = name;
            PaletteIndex = paletteIndex;
        }

        /// <summary>The .SHP name-table name (or "NONE" for faces without one).</summary>
        public string Name { get; }
        /// <summary>The nearest track-palette entry to the material's RGB, or 0 without a record.</summary>
        public int PaletteIndex { get; }
        /// <summary>The first face of the group, across the whole mesh (for logging and tests).</summary>
        public int FirstFace { get; set; }
        /// <summary>How many faces the group holds.</summary>
        public int FaceCount { get; set; }
    }

    public sealed class ShpMeshResult
    {
        public ShpMeshResult(Mesh mesh, IReadOnlyList<ShpMeshGroup> groups)
        {
            Mesh = mesh;
            Groups = groups;
        }

        public Mesh Mesh { get; }
        public IReadOnlyList<ShpMeshGroup> Groups { get; }
    }

    public static class ShpMeshBuilder
    {
        /// <summary>
        /// Pool vertices are in 1/64 of the `.TRC` pool word (docs/formats/shp.md), so dividing by 64
        /// gives pool words - the unit a baked ship prefab is authored in, not world units.  The craft
        /// root converts the last step (`RaceSession.CraftScale` = 1/1024, the same factor
        /// <see cref="TrackMeshBuilder.VertexScale"/> applies to the track's own pool).
        /// </summary>
        public const float VertexScale = 1f / 64f;
        /// <summary>Normals and texture coordinates are in 1/16384.</summary>
        public const float DirectionScale = 1f / 16384f;

        /// <summary>
        /// Builds the mesh.  <paramref name="materials"/> may be null (then every group's palette
        /// index is 0); it is the .MAT library the .SHP's material names resolve against.
        /// </summary>
        public static ShpMeshResult Build(ShpFile shape, MaterialFile materials, PaletteFile palette,
                                          string meshName = "ship")
        {
            if (shape == null) throw new ArgumentNullException(nameof(shape));

            // the face -> group mapping first, in name-table order so the submesh order is stable
            var groupOfFace = new int[shape.Faces.Count];
            var indexByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var groups = new List<ShpMeshGroup>();
            var groupFaces = new List<List<int>>();

            var order = new List<string>();
            foreach (var name in shape.MaterialNames)
                if (!indexByName.ContainsKey(name.Name))
                {
                    indexByName.Add(name.Name, order.Count);
                    order.Add(name.Name);
                }
            if (shape.MaterialNames.Count == 0) order.Add("NONE");

            for (int f = 0; f < shape.Faces.Count; f++)
            {
                var face = shape.Faces[f];
                var name = shape.MaterialOf(face);
                string key = name.HasValue ? name.Value.Name : "NONE";
                int group;
                if (!indexByName.TryGetValue(key, out group))
                {
                    group = order.Count;
                    indexByName.Add(key, group);
                    order.Add(key);
                }
                groupOfFace[f] = group;
                while (groupFaces.Count <= group) groupFaces.Add(new List<int>());
                groupFaces[group].Add(f);
            }

            for (int g = 0; g < order.Count; g++)
            {
                var record = materials?.Find(order[g]);
                int paletteIndex = record.HasValue && palette != null
                    ? NearestPaletteIndex(palette, record.Value.Red, record.Value.Green, record.Value.Blue)
                    : 0;
                var built = new ShpMeshGroup(order[g], paletteIndex);
                if (g < groupFaces.Count && groupFaces[g].Count > 0)
                {
                    built.FirstFace = groupFaces[g][0];
                    built.FaceCount = groupFaces[g].Count;
                }
                groups.Add(built);
            }

            // one Quad per face corner: the index buffer is the face fan, 0,1,2 / 0,2,3 / ...
            int corners = 0;
            foreach (var face in shape.Faces) corners += face.VertexCount;

            var positions = new Vector3[corners];
            var normals = new Vector3[corners];
            var uvs = new Vector2[corners];
            var colors = new Color32[corners];
            var triangles = new List<int>[order.Count];
            for (int g = 0; g < triangles.Length; g++) triangles[g] = new List<int>(64);

            int at = 0;
            for (int f = 0; f < shape.Faces.Count; f++)
            {
                var face = shape.Faces[f];
                var group = groups[groupOfFace[f]];
                var record = materials?.Find(group.Name);
                var tint = record.HasValue
                    ? new Color32((byte)record.Value.Red, (byte)record.Value.Green, (byte)record.Value.Blue, 255)
                    : new Color32(255, 255, 255, 255);

                int first = at;
                for (int v = 0; v < face.VertexCount; v++)
                {
                    var vertex = shape.Vertices[face.Indices[v]];
                    positions[at] = new Vector3(vertex.X * VertexScale, vertex.Y * VertexScale,
                                                vertex.Z * VertexScale);

                    var normal = face.VertexNormals != null ? face.VertexNormals[v] : face.Normal;
                    normals[at] = new Vector3(normal.X * DirectionScale, normal.Y * DirectionScale,
                                              normal.Z * DirectionScale);

                    if (face.TextureCoordinates != null)
                    {
                        var uv = face.TextureCoordinates[v];
                        uvs[at] = new Vector2(uv.U * DirectionScale, uv.V * DirectionScale);
                    }
                    else uvs[at] = Vector2.zero;

                    colors[at] = tint;
                    at++;
                }

                var list = triangles[groupOfFace[f]];
                for (int v = 1; v + 1 < face.VertexCount; v++)
                {
                    list.Add(first);
                    list.Add(first + v);
                    list.Add(first + v + 1);
                }
            }

            var mesh = new Mesh { name = meshName };
            if (corners > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = positions;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.colors32 = colors;

            int submeshes = 0;
            foreach (var list in triangles) if (list.Count != 0) submeshes++;
            mesh.subMeshCount = Math.Max(1, submeshes);
            int slot = 0;
            foreach (var list in triangles)
            {
                if (list.Count == 0) continue;
                mesh.SetTriangles(list, slot);
                slot++;
            }
            if (submeshes == 0) mesh.SetTriangles(new int[0], 0);
            mesh.RecalculateBounds();
            return new ShpMeshResult(mesh, groups);
        }

        /// <summary>The nearest of the palette's 248 entries to an RGB triple (squared distance).</summary>
        public static int NearestPaletteIndex(PaletteFile palette, int red, int green, int blue)
        {
            byte[] rgb = palette.ToEightBitImage();
            int best = 0, bestDistance = int.MaxValue;
            for (int i = 0; i < PaletteFile.TrackPaletteEntries; i++)
            {
                int dr = rgb[i * 3] - red;
                int dg = rgb[i * 3 + 1] - green;
                int db = rgb[i * 3 + 2] - blue;
                int distance = dr * dr + dg * dg + db * db;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = i;
                }
            }
            return best;
        }

        /// <summary>A 256×1 palette LUT texture: point filtered, no mips, clamped.</summary>
        public static Texture2D PaletteTexture(PaletteFile palette, string textureName)
        {
            if (palette == null) throw new ArgumentNullException(nameof(palette));

            byte[] rgb = palette.ToEightBitImage();
            var texture = new Texture2D(256, 1, TextureFormat.RGBA32, false)
            {
                name = textureName,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            var pixels = new Color32[256];
            for (int i = 0; i < 256; i++)
                pixels[i] = new Color32(rgb[i * 3], rgb[i * 3 + 1], rgb[i * 3 + 2], 255);
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return texture;
        }
    }
}
