// The vehicle shadow (docs/race-screen.md, "The vehicle shadows").
//
// The original draws every car a second time as its shadow.  The car's entity carries a second draw
// body at +0x40 = FUN_00011EEC (registered by FUN_00026F03 when the car is built): the scene pass
// collects the entities that have one into a small list (`0x33EF2` count, <= 10 handles at `0x33EF4`;
// FUN_000397FB tests `entity+0x40 != 0`) and FUN_0003977A calls it through FUN_00026B84 for each.
//
// What it draws is not the ship's own mesh: FUN_00011EEC takes the model record's *second* LOD chain -
// the .ART node's bank 2 (art.md) with the header's second threshold table (+0x48: 63440, 195200,
// 3904000) - the handle `word[node + 0x4C + 2*slot]` (FUN_00011ED3), and hands it to FUN_00025EFD.
// Those meshes are simplified copies of the craft: RACER0's are RACER0S (50 vertices, 24 faces),
// RACER0SS (14, 8) and RACER0SD (7, 4), the DRONE's DRONES and DRONESS (the latter 18 vertices, 10
// faces, already almost planar - a flat body and a fin).  FUN_00025EFD draws every face with palette
// index 0 - the black - and no texture at all: no material name of the mesh is consulted.
//
// The geometry: the mesh is rotated with the craft's own attitude (FUN_00011EEC multiplies the entity
// matrix by the view's, FUN_00026FDC -> FUN_0002298F) and then projected along the world's vertical
// onto the plane of the road panel the shadow is drawn for (FUN_0001CC70: a vertex is moved along the
// view's vertical to the plane through B0 with normal D, and a vertex behind that plane is rejected).
// That projection is what flattens the copy into the silhouette.  Measured on the frame of
// build32\tmp-fb9 (Single Race Arizona, 0'56"25) on the DRONE entity's draw (handle 0x10fe): all 18
// transformed shadow vertices lay on one plane 0.405 world units below the craft's own origin, sloping
// with the road, their x and z equal to the craft's own transform of the mesh.
//
// This class is the port's transcription: the model's bank-2 slot 0 mesh, painted black by an unlit
// material, rotated with the craft and projected along the vertical onto the plane of the road panel
// under the craft (TrackModel.TryFindShadowPlane - route-list panels with flags bit 1 set, the ones
// FUN_0003948C hands to FUN_00039738 -, ranked by the vertical distance below the craft so a banked
// embankment cannot take the shadow from the road).  Only when the track has no such panel under the
// craft does the port fall back to the measured drop (PlaneDrop) on a horizontal plane.
using System.Collections.Generic;
using Slipstream.Content;
using Slipstream.Sim;
using UnityEngine;

namespace Slipstream.Game
{
    /// <summary>One craft's shadow: its model's bank-2 silhouette, laid on the road below the craft.</summary>
    public sealed class CraftShadow
    {
        /// <summary>
        /// The craft origin's distance to the shadow plane in world units - measured where the
        /// original's shadow vertices were read out of the pen (docs/race-screen.md).
        /// </summary>
        public const float PlaneDrop = 0.405f;

        /// <summary>
        /// The shadow material's shader (Game/Rendering/Resources/Shadow.shader): unlit, one colour,
        /// no back-face cull - the original's flat pen.  Not Unity's `Unlit/Color`: a player build
        /// holds no built-in shader that no packed asset references, so Shader.Find returned null
        /// there and the material fell back to the palette shader, which drew the shadows white.
        /// </summary>
        public const string ShadowShader = "Slipstream/Shadow";

        readonly GameObject _object;
        readonly Mesh _mesh;
        readonly MeshRenderer _renderer;
        readonly Vector3[] _local;
        readonly Vector3[] _world;
        int _slot;                                                              // FindSlotAt hint

        CraftShadow(GameObject host, Mesh mesh, MeshRenderer renderer, Vector3[] local)
        {
            _object = host;
            _mesh = mesh;
            _renderer = renderer;
            _local = local;
            _world = new Vector3[local.Length];
        }

        /// <summary>The mesh entry the shadow is built from, e.g. "RACER0S" (empty when there is none).</summary>
        public string MeshName { get; private set; }

        /// <summary>
        /// Builds the shadow of the craft whose .ART is <paramref name="model"/> ("racer0.art").
        /// Returns null when the model, its bank-2 slot 0 or that .SHP cannot be read - a car without
        /// a shadow is the original's own behaviour when the bank is empty.
        /// </summary>
        public static CraftShadow Attach(string model, Transform parent)
        {
            if (string.IsNullOrEmpty(model)) return null;
            if (!ContentId.TryParse(model, out var artId)) return null;
            if (!ContentRuntime.Store.TryRead(artId, out var artBytes, out _)) return null;

            var art = ArtFile.Parse(artBytes, artId.FileName);
            if (!art.Ok || art.Value == null) return null;
            var slots = art.Value.Root.Meshes2;
            if (slots == null || slots.Count == 0 || slots[0].IsEmpty) return null;

            string name = slots[0].MeshName;
            if (!ContentId.TryParse(name + ".shp", out var meshId)) return null;
            if (!ContentRuntime.Store.TryRead(meshId, out var meshBytes, out _)) return null;
            var shape = ShpFile.Parse(meshBytes, meshId.FileName);
            if (!shape.Ok || shape.Value == null) return null;

            Vector3[] local;
            int[] triangles;
            BuildGeometry(shape.Value, out local, out triangles);
            if (local.Length == 0 || triangles.Length == 0) return null;

            var shader = Shader.Find(ShadowShader);
            if (shader == null)
            {
                Debug.LogError("CraftShadow: the \"" + ShadowShader + "\" shader is missing - no shadow is drawn");
                return null;
            }

            var mesh = new Mesh { name = meshId.FileName + " shadow" };
            var world = new Vector3[local.Length];
            mesh.vertices = world;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();

            var host = new GameObject("Shadow " + name);
            if (parent != null) host.transform.SetParent(parent, true);
            host.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            host.transform.localScale = Vector3.one;

            var filter = host.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            var renderer = host.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = new Material(shader) { name = name + " shadow", color = Color.black };
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            return new CraftShadow(host, mesh, renderer, local) { MeshName = name };
        }

        /// <summary>
        /// The silhouette's vertices (pool / 64, the craft root's own local unit) and its triangle
        /// list: every face of the mesh fanned from its first index, both sides drawn (the filler is
        /// a flat colour, the original has no back-face cull on this pen).
        /// </summary>
        public static void BuildGeometry(ShpFile shape, out Vector3[] positions, out int[] triangles)
        {
            var verts = shape.Vertices;
            positions = new Vector3[verts.Count];
            for (int i = 0; i < verts.Count; i++)
                positions[i] = new Vector3(verts[i].X, verts[i].Y, verts[i].Z) * ShpMeshBuilder.VertexScale;

            var tris = new List<int>();
            foreach (var face in shape.Faces)
            {
                var idx = face.Indices;
                for (int k = 1; k + 1 < idx.Length; k++)
                {
                    tris.Add(idx[0]);
                    tris.Add(idx[k]);
                    tris.Add(idx[k + 1]);
                }
            }
            triangles = tris.ToArray();
        }

        /// <summary>
        /// Where a shadow vertex lands: the craft's own transform of the silhouette vertex, dropped
        /// along the world's vertical onto the plane at <paramref name="planeY"/> (the fallback when
        /// the track offers no road panel under the craft).
        /// </summary>
        public static Vector3 Project(Vector3 craftWorld, float planeY) =>
            new Vector3(craftWorld.x, planeY, craftWorld.z);

        /// <summary>
        /// The original's projection (FUN_0001CC70): the craft's own transformed vertex, moved along
        /// the world's vertical onto the road panel's plane `dot(P - anchor, normal) = 0` - x and z
        /// stay, the height becomes the road's.
        /// </summary>
        public static Vector3 ProjectOntoPlane(Vector3 craftWorld, Vector3 anchor, Vector3 normal)
        {
            float distance = Vector3.Dot(craftWorld - anchor, normal);
            return craftWorld - Vector3.up * (distance / normal.y);
        }

        /// <summary>Lays the shadow under the craft for this frame, on the road panel below it.</summary>
        public void Place(Transform craft, TrackModel track)
        {
            Vector3 origin = craft.position;
            Vector3 anchor = default, normal = default;
            bool onPlane = false;
            if (track != null)
            {
                int x = Mathf.RoundToInt(origin.x * 65536f);
                int y = Mathf.RoundToInt(origin.y * 65536f);
                int z = Mathf.RoundToInt(origin.z * 65536f);
                _slot = track.FindSlotAt(_slot, x, y, z);
                TrackVector3 a, n;
                if (_slot != 0 && track.TryFindShadowPlane(_slot, x, y, z, out a, out n))
                {
                    anchor = new Vector3(a.RawX, a.RawY, a.RawZ) / 65536f;
                    normal = new Vector3(n.RawX, n.RawY, n.RawZ) / 16384f;
                    onPlane = normal.y > 1e-3f;
                }
            }

            float planeY = origin.y - PlaneDrop;
            var matrix = craft.localToWorldMatrix;
            for (int i = 0; i < _local.Length; i++)
            {
                Vector3 world = matrix.MultiplyPoint3x4(_local[i]);
                _world[i] = onPlane ? ProjectOntoPlane(world, anchor, normal) : Project(world, planeY);
            }
            _mesh.vertices = _world;
            _mesh.RecalculateBounds();
        }

        public void SetVisible(bool visible)
        {
            if (_renderer != null) _renderer.enabled = visible;
        }

        public void Destroy()
        {
            if (_mesh != null) Object.Destroy(_mesh);
            if (_object != null) Object.Destroy(_object);
        }
    }
}

