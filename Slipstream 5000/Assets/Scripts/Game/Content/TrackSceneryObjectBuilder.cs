// The .TRD's scenery objects (docs/formats/track.md, "the scenery a group draws"): the .SHP shapes a
// scenery group names - NEWYORK's three river boats and its Statue of Liberty - as children of the
// track's own object.
//
// `FUN_00037931` draws such an object through the same shape drawer as a craft (`FUN_00025d80`), so the
// mesh and the materials are the .SHP pipeline's (ShpMeshBuilder through the track's .MAT and .PAL).
// What is new here is only the placement, and it is the record's own words:
//   * the anchor is +0x10/+0x14/+0x18 (16.16 world) plus the lift at +0x20 along world +Y - the loader
//     stores minus the shape's yMin there, so the shape's lowest vertex rests on the anchor;
//   * the rotation is the 3x3 at +0x24 (nine 2.14 words, row-major);
//   * the scale is the shape's own header exponent: the drawer multiplies the raw vertex by 2^exp.
using System.Collections.Generic;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    /// <summary>One scenery shape as the mesh builder built it, with the header's scale exponent.</summary>
    public readonly struct TrackSceneryShape
    {
        public TrackSceneryShape(Mesh mesh, Material[] materials, int scaleExponent)
        {
            Mesh = mesh;
            Materials = materials;
            ScaleExponent = scaleExponent;
        }

        public Mesh Mesh { get; }
        public Material[] Materials { get; }
        /// <summary>The .SHP header's `+0x02`: the drawer draws the shape at 2^this.</summary>
        public int ScaleExponent { get; }
    }

    public static class TrackSceneryObjectBuilder
    {
        /// <summary>16.16 world units per world unit - the .TRD's own representation.</summary>
        public const float WorldPerUnit = 1f / 65536f;

        /// <summary>
        /// World units per unit of a built mesh.  <see cref="ShpMeshBuilder"/> authors a mesh at the
        /// shape's raw vertex over 64 (pool words, <see cref="ShpMeshBuilder.VertexScale"/>), while the
        /// drawer puts a raw vertex at 2^exp of 16.16 units - so one mesh unit is 64/65536 = 1/1024 world
        /// units, the same factor the track's own pool words take (<see cref="TrackMeshBuilder.VertexScale"/>).
        /// </summary>
        public const float WorldPerMeshUnit = 1f / 1024f;

        /// <summary>The child the scenery objects hang under, so a rebuild replaces only them.</summary>
        public const string ContainerName = "Scenery Objects";

        public delegate TrackSceneryShape ShapeSource(string shape);

        /// <summary>A 16.16 track coordinate in world units.</summary>
        public static Vector3 ToWorld(TrackVector3 point) =>
            new Vector3(point.RawX * WorldPerUnit, point.RawY * WorldPerUnit, point.RawZ * WorldPerUnit);

        /// <summary>The anchor a shape is drawn at: the record's position with its lift added along world +Y.</summary>
        public static Vector3 PositionOf(TrackSceneryObject entity) => ToWorld(entity.World);

        /// <summary>
        /// The object's rotation.  The original transforms a vertex as a row vector, `v x M` (`0x21fab`),
        /// i.e. the matrix it applies to a column is M's transpose: the Unity rotation's axes are M's
        /// rows - +Z the third, +Y the second.  On every shipped object the matrix is a yaw
        /// `[cos, 0, -sin; 0, 1, 0; sin, 0, cos]`, which comes out as a rotation of `atan2(sin, cos)`
        /// about +Y.
        /// </summary>
        public static Quaternion RotationOf(TrackSceneryObject entity)
        {
            var m = entity.Rotation;
            if (m.Count < TrackSceneryObject.RotationWords) return Quaternion.identity;
            var forward = new Vector3(m[6], m[7], m[8]);
            var up = new Vector3(m[3], m[4], m[5]);
            if (forward.sqrMagnitude < 1e-6f || up.sqrMagnitude < 1e-6f) return Quaternion.identity;
            return Quaternion.LookRotation(forward.normalized, up.normalized);
        }

        /// <summary>The object's uniform scale: the .SHP header's 2^exponent in mesh units of 1/1024 world.</summary>
        public static float ScaleOf(int scaleExponent) => (1 << scaleExponent) * WorldPerMeshUnit;

        public static float ScaleOf(ShpFile shape) => ScaleOf(shape.ScaleExponent);

        /// <summary>
        /// Adds one child per object under <paramref name="parent"/>.  A shape the source cannot supply
        /// stays as an empty named anchor, so a missing object is visible and named instead of silently
        /// dropped.  Returns how many objects were placed.
        /// </summary>
        public static int Fill(Transform parent, TrackScenery scenery, ShapeSource shapes,
                               List<string> problems = null)
        {
            if (parent == null || scenery == null) return 0;

            int count = 0;
            foreach (var entity in scenery.Objects)
            {
                var host = new GameObject(entity.Shape + " @0x" + entity.Offset.ToString("x"));
                host.transform.SetParent(parent, false);
                host.transform.localPosition = PositionOf(entity);
                host.transform.localRotation = RotationOf(entity);
                var visibility = host.AddComponent<TrackSceneryVisibility>();
                visibility.VisibilityMask = entity.VisibilityMask;

                var shape = shapes != null ? shapes(entity.Shape) : default;
                float scale = 1f;
                if (shape.Mesh != null)
                {
                    scale = ScaleOf(shape.ScaleExponent);
                    host.AddComponent<MeshFilter>().sharedMesh = shape.Mesh;
                    var renderer = host.AddComponent<MeshRenderer>();
                    if (shape.Materials != null) renderer.sharedMaterials = shape.Materials;
                }
                else if (problems != null)
                {
                    problems.Add(entity.Shape + ": no mesh for this object");
                }
                host.transform.localScale = Vector3.one * scale;
                // `word[obj+0x38] != 0` turns the shape towards the eye every frame
                if (entity.Billboard) host.AddComponent<TrackSceneryBillboard>();
                count++;
            }
            return count;
        }
    }
}
