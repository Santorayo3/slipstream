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
// A material's colour is not a guessed RGB: the `.MAT` record is a shade ramp of palette indices and the
// renderer walks it with the face's own light term, which is transcribed in `ShipShading` and evaluated
// by the `PaletteLit` shader (`_ShipLit`).  The nearest-RGB read the viewer used to do painted every ship
// the same colour, because a ramp's two ends are not a colour.
//
// A face whose vertex set repeats an earlier face's is not drawn: a model authors every two-sided surface
// twice (outside material one way, inside material the other) and the pair is one plane, so a depth
// buffer shows them fighting.  `Build` keeps the first of the pair.
using System;
using System.Collections.Generic;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    /// <summary>One material slot of a built ship mesh.</summary>
    public sealed class ShpMeshGroup
    {
        public ShpMeshGroup(string name, int paletteIndex, int paletteTop, int shadeConstant, int shadeGain)
        {
            Name = name;
            PaletteIndex = paletteIndex;
            PaletteTop = paletteTop;
            ShadeConstant = shadeConstant;
            ShadeGain = shadeGain;
        }

        /// <summary>The .SHP name-table name (or "NONE" for faces without one).</summary>
        public string Name { get; }
        /// <summary>
        /// The bottom of the material's shade ramp: the `.MAT` record's `+0x10`, the runtime entry's
        /// `+0x10`.  A face is painted with an index inside [PaletteIndex, PaletteTop], never with one
        /// fixed colour - <see cref="ShipShading"/> is the formula (0 for a material with no record).
        /// </summary>
        public int PaletteIndex { get; }
        /// <summary>The top of the same ramp: the runtime entry's `+0x14`.</summary>
        public int PaletteTop { get; }
        /// <summary>The record's normal-independent shade, in 2.14 (<see cref="ShipShading"/>).</summary>
        public int ShadeConstant { get; }
        /// <summary>The record's diffuse factor, in 2.14.</summary>
        public int ShadeGain { get; }
        /// <summary>The first face of the group, across the whole mesh (for logging and tests).</summary>
        public int FirstFace { get; set; }
        /// <summary>How many faces the group holds.</summary>
        public int FaceCount { get; set; }
    }

    public sealed class ShpMeshResult
    {
        public ShpMeshResult(Mesh mesh, IReadOnlyList<ShpMeshGroup> groups, int[] cornerGroups,
                             int coincidentFaces, int recessedFaces)
        {
            Mesh = mesh;
            Groups = groups;
            CornerGroups = cornerGroups;
            CoincidentFaces = coincidentFaces;
            RecessedFaces = recessedFaces;
        }

        public Mesh Mesh { get; }
        public IReadOnlyList<ShpMeshGroup> Groups { get; }

        /// <summary>
        /// The material group of each vertex of <see cref="Mesh"/>, in the same order as its positions, or
        /// -1 for a corner whose face carries no texture coordinates (there is nothing to project on it).
        /// The mesh's texture coordinates are the face's raw words (0..0x4000 over 0..1), which are
        /// stretched over the picture only once the picture is known - a caller that resolves a group's
        /// picture rewrites exactly that group's corners with
        /// <see cref="ShpMeshBuilder.PictureCoordinate"/>.
        /// </summary>
        public int[] CornerGroups { get; }

        /// <summary>
        /// How many faces were not drawn because their vertex set repeats an earlier face's - a surface the
        /// model authors twice with the same outline (<see cref="ShpMeshBuilder"/>).
        /// </summary>
        public int CoincidentFaces { get; }

        /// <summary>
        /// How many faces were stepped back because their plane already carried an earlier face - one
        /// surface authored as several pieces, which otherwise fight in a depth buffer
        /// (<see cref="ShpMeshBuilder.PlaneToleranceWords"/>).
        /// </summary>
        public int RecessedFaces { get; }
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
        /// <summary>
        /// Normals and texture coordinates are in 1/16384.  The mesh carries a face's texture *word*
        /// through this scale, i.e. the quadrant's own 0..1 range; the picture's texels only enter once the
        /// picture is known (<see cref="PictureCoordinate"/>).
        /// </summary>
        public const float DirectionScale = 1f / 16384f;

        /// <summary>
        /// Two faces whose planes are this close (in pool words) are the same surface as far as a depth
        /// buffer is concerned: `RACER0`'s tail has a `REDMETAL` lining and an `INTAKES` panel 0.3 and 1.2
        /// words apart, while the nearest genuinely separated pair is 17 words.  Such a group is *ordered*:
        /// see <see cref="StackStepWords"/>.
        /// </summary>
        public const float PlaneToleranceWords = 4f;

        /// <summary>
        /// How far each later face of one plane group steps back, in pool words - more than a depth quantum
        /// at any scale the port draws a craft at, and 0.03 % of `RACER0`'s length, so the step itself is
        /// invisible.  The first face of a group therefore wins the depth test, which is what the original's
        /// painter shows: it draws a mesh's faces in face-table order.
        /// </summary>
        public const float StackStepWords = 3f;

        /// <summary>
        /// Builds the mesh.  <paramref name="materials"/> may be null (then every group's palette
        /// index is 0); it is the .MAT library the .SHP's material names resolve against, and it decides
        /// each group's shade ramp (<see cref="ShipShading"/>).
        /// </summary>
        public static ShpMeshResult Build(ShpFile shape, MaterialFile materials, string meshName = "ship")
        {
            if (shape == null) throw new ArgumentNullException(nameof(shape));

            // A model authors a two-sided surface twice: the same face again with the winding reversed, and
            // often with the inside's material (INTAKES for a duct's lining, DARK INSIDE for a cockpit, the
            // two faces of every fan blade).  Measured over the ten racers: 100 such pairs, every pair with
            // *opposite* stored normals and the coloured surface first.  The original draws only the one
            // whose normal faces the eye (`FUN_000193FF`, and the sort tree's node test `0x273e2`), so both
            // stay here: the cull picks the visible side per view, and a depth buffer cannot have them
            // fight because only one is ever drawn.  A repeat that points the *same* way as the first (a
            // genuine duplicate) is dropped, and is what `CoincidentFaces` counts.
            var drawn = new bool[shape.Faces.Count];
            var seen = new Dictionary<string, Vector3>(StringComparer.Ordinal);
            int coincident = 0;
            for (int f = 0; f < shape.Faces.Count; f++)
            {
                var face = shape.Faces[f];
                // `FUN_000260FC` skips a face whose attribute word (+0x0A) has bit 2 set; the shapes use
                // it for the Dummy closing boxes and the odd hidden panel (CHICAGO's towers, LIBERTX).
                if (face.Hidden) continue;
                var indices = new int[face.Indices.Length];
                Array.Copy(face.Indices, indices, indices.Length);
                Array.Sort(indices);
                var key = string.Join(",", indices);
                var normal = new Vector3(face.Normal.X, face.Normal.Y, face.Normal.Z);
                Vector3 first;
                if (seen.TryGetValue(key, out first))
                {
                    if (Vector3.Dot(normal, first) > 0f) { coincident++; continue; }
                }
                else seen[key] = normal;
                drawn[f] = true;
            }

            // A lining that shares its plane with a skin of *different* outline is not a repeat, so it stays
            // in the mesh - it is the backdrop of a vent - but the two are one plane and z-fight.  Worse, one
            // plane can carry several of them (`RACER0`'s tail: a `REDMETAL` lining at x = 1055 and an
            // `INTAKES` panel on the very same plane, under skins of yet another outline, some of them only
            // a fraction of a pool word apart).  Every such group is therefore *ordered*: the faces of one
            // plane step back by StackStepWords each, in face order, so no two are at one depth any more and
            // the earliest face of the group wins - which is what the original's painter, drawing a mesh's
            // faces in that same order with no depth buffer, shows.
            var recess = new Vector3[shape.Faces.Count];
            int recessed = 0;
            {
                var byPlane = new Dictionary<string, List<int>>(StringComparer.Ordinal);
                var canonical = new Dictionary<string, Vector3>(StringComparer.Ordinal);
                for (int f = 0; f < shape.Faces.Count; f++)
                {
                    if (!drawn[f]) continue;
                    var face = shape.Faces[f];
                    var n = new Vector3(face.Normal.X, face.Normal.Y, face.Normal.Z);
                    if (n.sqrMagnitude < 1e-6f) continue;
                    n.Normalize();
                    if (n.x < 0f || (n.x == 0f && (n.y < 0f || (n.y == 0f && n.z < 0f)))) n = -n;

                    var v0 = shape.Vertices[face.Indices[0]];
                    float offset = Vector3.Dot(n, new Vector3(v0.X, v0.Y, v0.Z)) / PlaneToleranceWords;
                    string plane = Mathf.RoundToInt(n.x * 512f) + "," + Mathf.RoundToInt(n.y * 512f) + "," +
                                   Mathf.RoundToInt(n.z * 512f) + "," + Mathf.RoundToInt(offset);
                    List<int> list;
                    if (!byPlane.TryGetValue(plane, out list))
                    {
                        list = new List<int>();
                        byPlane[plane] = list;
                        canonical[plane] = n;
                    }
                    list.Add(f);
                }

                foreach (var plane in byPlane)
                {
                    if (plane.Value.Count < 2) continue;
                    var n = canonical[plane.Key];

                    // which way out of the solid this plane faces: away from the mesh's own centre
                    var centre = Vector3.zero;
                    foreach (int f in plane.Value)
                    {
                        var face = shape.Faces[f];
                        foreach (int index in face.Indices)
                        {
                            var v = shape.Vertices[index];
                            centre += new Vector3(v.X, v.Y, v.Z);
                        }
                    }
                    centre /= plane.Value.Count;
                    var spot = Vector3.zero;
                    {
                        var face = shape.Faces[plane.Value[0]];
                        foreach (int index in face.Indices)
                        {
                            var v = shape.Vertices[index];
                            spot += new Vector3(v.X, v.Y, v.Z);
                        }
                        spot /= face.Indices.Length;
                    }
                    if (Vector3.Dot(n, spot - centre) < 0f) n = -n;

                    // the faces of one plane step back in face order, so the earliest one is nearest
                    for (int rank = 1; rank < plane.Value.Count; rank++)
                    {
                        recess[plane.Value[rank]] = -n * (StackStepWords * rank);
                        recessed++;
                    }
                }
            }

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
                if (!drawn[f]) continue;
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
                int baseIndex = record.HasValue ? record.Value.ShadeBase : 0;
                int topIndex = record.HasValue ? Mathf.Max(baseIndex, record.Value.ShadeTop) : 0;
                var built = new ShpMeshGroup(order[g], baseIndex, topIndex,
                                             record.HasValue ? ShipShading.ShadeConstant(record.Value) : 0,
                                             record.HasValue ? ShipShading.ShadeGain(record.Value) : 0);
                if (g < groupFaces.Count && groupFaces[g].Count > 0)
                {
                    built.FirstFace = groupFaces[g][0];
                    built.FaceCount = groupFaces[g].Count;
                }
                groups.Add(built);
            }

            // one Quad per drawn face corner: the index buffer is the face fan, 0,1,2 / 0,2,3 / ...
            int corners = 0;
            for (int f = 0; f < shape.Faces.Count; f++)
                if (drawn[f]) corners += shape.Faces[f].VertexCount;

            var positions = new Vector3[corners];
            var normals = new Vector3[corners];
            var uvs = new Vector2[corners];
            // x = the drawn face's index in face order; the track fog samples a per-face depth factor
            // with it (`PaletteLit`'s `_ShipLit` path, `FUN_0001cce9`'s per-face `FUN_00019354`).
            var faces = new Vector2[corners];
            var colors = new Color32[corners];
            for (int i = 0; i < corners; i++) colors[i] = new Color32(255, 255, 255, 255);
            var cornerGroups = new int[corners];
            var triangles = new List<int>[order.Count];
            for (int g = 0; g < triangles.Length; g++) triangles[g] = new List<int>(64);

            int at = 0;
            int faceId = 0;
            for (int f = 0; f < shape.Faces.Count; f++)
            {
                if (!drawn[f]) continue;
                var face = shape.Faces[f];

                int first = at;
                for (int v = 0; v < face.VertexCount; v++)
                {
                    var vertex = shape.Vertices[face.Indices[v]];
                    positions[at] = new Vector3(vertex.X * VertexScale, vertex.Y * VertexScale,
                                                vertex.Z * VertexScale);
                    // a face that shares its plane with an earlier one steps back, so only one of them is
                    // at the plane and they stop fighting (RecessFraction)
                    if (recess[f] != Vector3.zero) positions[at] += recess[f] * VertexScale;

                    var normal = face.VertexNormals != null ? face.VertexNormals[v] : face.Normal;
                    normals[at] = new Vector3(normal.X * DirectionScale, normal.Y * DirectionScale,
                                              normal.Z * DirectionScale);

                    if (face.TextureCoordinates != null)
                    {
                        var uv = face.TextureCoordinates[v];
                        uvs[at] = new Vector2(uv.U * DirectionScale, uv.V * DirectionScale);
                    }
                    else uvs[at] = Vector2.zero;

                    cornerGroups[at] = face.TextureCoordinates != null ? groupOfFace[f] : -1;
                    faces[at] = new Vector2(faceId, 0f);
                    at++;
                }

                faceId++;
                var list = triangles[groupOfFace[f]];
                // `FUN_000193FF` culls a face by its *stored normal* - the dot of the plane normal with the
                // view vector, called from the face walk (`0x26610`) and from the sort tree's node test
                // (`0x273e2`) - and never by its winding.  A renderer culls by the winding, so each fan is
                // wound to agree with the face's normal here: 194 of RACER0's 198 faces already do, and the
                // four that do not are followed as well, because the original's cull follows the normal.
                bool flip = false;
                if (face.VertexCount >= 3)
                {
                    // the polygon's own normal (the fan's cross products summed) - a face whose first three
                    // corners are collinear still has one
                    var p0 = shape.Vertices[face.Indices[0]];
                    var origin = new Vector3(p0.X, p0.Y, p0.Z);
                    var wound = Vector3.zero;
                    for (int v = 1; v + 1 < face.VertexCount; v++)
                    {
                        var pa = shape.Vertices[face.Indices[v]];
                        var pb = shape.Vertices[face.Indices[v + 1]];
                        wound += Vector3.Cross(new Vector3(pa.X, pa.Y, pa.Z) - origin,
                                               new Vector3(pb.X, pb.Y, pb.Z) - origin);
                    }
                    var stored = new Vector3(face.Normal.X, face.Normal.Y, face.Normal.Z);
                    flip = Vector3.Dot(wound, stored) < 0f;
                }
                for (int v = 1; v + 1 < face.VertexCount; v++)
                {
                    list.Add(first);
                    list.Add(flip ? first + v + 1 : first + v);
                    list.Add(flip ? first + v : first + v + 1);
                }
            }

            var mesh = new Mesh { name = meshName };
            if (corners > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = positions;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.uv3 = faces;
            // white: a textured .SHP group multiplies its picture by the vertex colour
            mesh.colors32 = colors;
            // one slot per group, empty or not: `ShpMaterialBuilder` builds one material per group, so a
            // slot dropped here shifts every later group's material.  RACER4's `DUMMY` group has no face
            // and sits before its glass, so the canopy was being drawn with `DUMMY`'s ramp (250..250 in
            // CARS.MAT, palette entry 250 = black); RACER1's `SPARK`, RACER3's and RACER6's `DUMMY` and
            // RACER0SH's `SHINYMETAL` sit in the same place.
            mesh.subMeshCount = Math.Max(1, triangles.Length);
            for (int slot = 0; slot < triangles.Length; slot++)
                mesh.SetTriangles(triangles[slot], slot);
            mesh.RecalculateBounds();
            return new ShpMeshResult(mesh, groups, cornerGroups, coincident, recessed);
        }

        /// <summary>
        /// A face's texture word as the original's filler turns it into a texel coordinate.  FUN_0002D99C
        /// multiplies the word by <c>((size - 1) &lt;&lt; 16) | 0xFFFF</c> and shifts the 64-bit product right
        /// by 14, which leaves a 16.16 coordinate whose integer part names the sample's texel;
        /// FUN_0002D91A builds the row pointers from the picture's own rows, first row first.  With
        /// <c>a = size - 1</c> the product is <c>word * a * 4 + ((word * 65535) &gt;&gt; 14)</c>, i.e.
        /// <c>word * size * 4 - 1</c> for a nonzero word: the picture stretches over the whole quadrant and
        /// word 0x4000 lands exactly on the last texel, never past it.
        /// </summary>
        public static int TexelCoordinate16(int word, int size)
        {
            if (size < 2) return 0;
            return (int)(((long)(ushort)word * ((((long)size - 1) << 16) | 0xFFFF)) >> 14);
        }

        /// <summary>
        /// The Unity texture coordinate a face corner takes on a picture of the given size:
        /// <see cref="TexelCoordinate16"/> over the picture, with V flipped because the picture's first row
        /// is its top one and <see cref="SpriteTexture"/> uploads row 0 at V = 1.  A point-filtered,
        /// clamped picture then samples the same texel the original's span filler does, including the last
        /// texel at word 0x4000 (Repeat would wrap that to the first one - the seam the earth showed).
        /// </summary>
        public static Vector2 PictureCoordinate(int u, int v, int width, int height) =>
            new Vector2(TexelCoordinate16(u, width) / (65536f * width),
                        1f - TexelCoordinate16(v, height) / (65536f * height));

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
