// The first concrete ContentHydrator (docs/content-pipeline.md section 6): a .SHP ship shown with its
// own .MAT materials through the track's .PAL, as a real MeshRenderer.
//
// The scene stores three ids and nothing else - no bytes, no generated assets.  The decode itself is
// Slipstream.Content's (ShpFile, MaterialFile, PaletteFile) and the mesh construction is
// ShpMeshBuilder; this component only connects them to Unity objects.
using System;
using System.Collections.Generic;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Ship mesh hydrator")]
    public sealed class ShipMeshHydrator : ContentHydrator
    {
        [Tooltip("The .SHP entry to show, e.g. \"racer0.shp\".")]
        [SerializeField] string meshId = "racer0.shp";

        [Tooltip("The .MAT library the .SHP material names resolve against (\"cars.mat\" for ships).")]
        [SerializeField] string materialId = "cars.mat";

        [Tooltip("The track .PAL whose LUT the materials sample.")]
        [SerializeField] string paletteId = "norway.pal";

        [Tooltip("Uniform scale applied to the 1/64-unit mesh.")]
        [SerializeField] float meshScale = 1f;

        [Tooltip("The content settings the preview opens the source with (paths only).")]
        [SerializeField] ContentSettings settings;

        [Tooltip("Rehydrate from the archive even when a baked asset is present, i.e. the shipping path.")]
        [SerializeField] bool runtimePath;

        public Mesh BuiltMesh { get; private set; }
        public IReadOnlyList<ShpMeshGroup> Groups { get; private set; }
        public ContentProblem LastProblem { get; private set; }

        /// <summary>Forces the shipping path in the Editor - used by AssetPipelineTests and the viewer.</summary>
        public bool ForceRuntimePath
        {
            get => runtimePath;
            set => runtimePath = value;
        }

        void Reset()
        {
            SetAssetId(meshId);
        }

        protected override void OnEnable()
        {
#if UNITY_EDITOR
            // A baked mesh means the Editor is authoring a real asset (docs/asset-pipeline.md section 6).
            // The player has none - the build strip nulls it - so it always takes the runtime path.
            if (!runtimePath)
            {
                var baked = GetComponent<MeshFilter>();
                if (baked != null && baked.sharedMesh != null) return;
            }
#endif
            ContentPreview.EnsureStarted(settings);
            base.OnEnable();
        }

        /// <summary>The ids, for the Editor script and the tests.</summary>
        public void Configure(string mesh, string materials, string palette, ContentSettings contentSettings = null)
        {
            meshId = mesh;
            materialId = materials;
            paletteId = palette;
            if (contentSettings != null) settings = contentSettings;
            SetAssetId(mesh);
        }

        protected override void OnContent(ContentId id, byte[] bytes)
        {
            var shape = ShpFile.Parse(bytes, id.FileName);
            if (!shape.Ok)
            {
                LastProblem = shape.Problem;
                Debug.LogError("ShipMeshHydrator: " + shape.Problem + " on " + name, this);
                return;
            }

            MaterialFile materials = ReadMaterials();
            PaletteFile palette = ReadPalette();
            if (palette == null) return;

            var built = ShpMeshBuilder.Build(shape.Value, materials, id.FileName);
            BuiltMesh = built.Mesh;
            Groups = built.Groups;

            var filter = GetComponent<MeshFilter>();
            if (filter == null) filter = gameObject.AddComponent<MeshFilter>();
            filter.sharedMesh = built.Mesh;

            var renderer = GetComponent<MeshRenderer>();
            if (renderer == null) renderer = gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = BuildMaterials(built, materials, palette, id.FileName);

            transform.localScale = Vector3.one * meshScale;
            Debug.Log("ShipMeshHydrator: " + id.FileName + " -> " + built.Mesh.vertexCount + " vertices, " +
                      built.Mesh.subMeshCount + " material slots, " + built.CoincidentFaces +
                      " coincident faces dropped (" + Describe(built.Groups) + ")", this);
        }

        static string Describe(IReadOnlyList<ShpMeshGroup> groups)
        {
            var text = new System.Text.StringBuilder();
            foreach (var group in groups)
            {
                if (text.Length != 0) text.Append(", ");
                text.Append(group.Name).Append(" x").Append(group.FaceCount).Append(" @").Append(group.PaletteIndex);
            }
            return text.ToString();
        }

        /// <summary>
        /// One material per `.SHP` material slot.  A `.MAT` record is either a shade ramp of palette
        /// indices - every ship material is - or a picture plus that ramp: `GLOBE.MAT`'s Earth1..4 name
        /// `EARTH1..4.SPR` and its Flag names `eartflag.spr`, and a `.SHP` face carries the texture
        /// coordinates for them (docs/formats/shp.md, bit 15).  So a slot whose record names a picture
        /// becomes a textured surface and the rest stay flat ramps (<see cref="ShpMaterialBuilder"/>).
        /// </summary>
        Material[] BuildMaterials(ShpMeshResult result, MaterialFile materials, PaletteFile palette,
                                  string meshName) =>
            ShpMaterialBuilder.Build(result, materials, palette, meshName,
                                     textureName => ReadTexture(textureName, palette, meshName));

        /// <summary>
        /// Gives one group's corners their picture's own texture coordinates.  The mesh carries the face's
        /// raw word over the quadrant's 0..1 (ShpMeshBuilder.DirectionScale); the original's filler turns
        /// that word into a texel coordinate against the picture's size (FUN_0002D99C, see
        /// <see cref="ShpMeshBuilder.PictureCoordinate"/>), so the stretch is applied here, where the
        /// picture is known and only that group's corners are touched.  Public so a test can hold the
        /// result against the formula without a live ContentRuntime.
        /// </summary>
        public static void ProjectPicture(ShpMeshResult result, int group, Texture2D texture)
        {
            var mesh = result.Mesh;
            var corners = result.CornerGroups;
            if (mesh == null || corners == null) return;

            var uvs = mesh.uv;
            bool changed = false;
            int count = Mathf.Min(corners.Length, uvs.Length);
            for (int at = 0; at < count; at++)
            {
                if (corners[at] != group) continue;
                int u = Mathf.RoundToInt(uvs[at].x * 16384f);
                int v = Mathf.RoundToInt(uvs[at].y * 16384f);
                uvs[at] = ShpMeshBuilder.PictureCoordinate(u, v, texture.width, texture.height);
                changed = true;
            }
            if (changed) mesh.uv = uvs;
        }

        /// <summary>The record's picture, decoded through the palette (<see cref="ShpMaterialBuilder.ReadTexture"/>).</summary>
        static Texture2D ReadTexture(string textureName, PaletteFile palette, string label) =>
            ShpMaterialBuilder.ReadTexture(textureName, palette, label);

        MaterialFile ReadMaterials()
        {
            ContentId id;
            if (!ContentId.TryParse(materialId, out id)) return null;

            byte[] bytes;
            ContentProblem problem;
            if (!ContentRuntime.Store.TryRead(id, out bytes, out problem))
                return null;

            var parsed = MaterialFile.Parse(bytes, id.FileName);
            if (!parsed.Ok)
            {
                LastProblem = parsed.Problem;
                Debug.LogWarning("ShipMeshHydrator: " + parsed.Problem + " on " + name, this);
                return null;
            }
            return parsed.Value;
        }

        /// <summary>
        /// The palette to shade through, when the caller already has one.  The Choose Track screen's DAC
        /// is STARS.SPR's own block rather than a track .PAL (docs/formats/track-select.md), so the
        /// globe's materials need this instead of <see cref="paletteId"/>.
        /// </summary>
        public PaletteFile PaletteOverride { get; set; }

        PaletteFile ReadPalette()
        {
            if (PaletteOverride != null) return PaletteOverride;

            ContentId id;
            if (!ContentId.TryParse(paletteId, out id))
            {
                Debug.LogError("ShipMeshHydrator: '" + paletteId + "' is not a content id on " + name, this);
                return null;
            }

            byte[] bytes;
            ContentProblem problem;
            if (!ContentRuntime.Store.TryRead(id, out bytes, out problem))
            {
                LastProblem = problem;
                Debug.LogError("ShipMeshHydrator: " + problem + " on " + name, this);
                return null;
            }

            var parsed = PaletteFile.ParseTrackPalette(bytes, id.FileName);
            if (!parsed.Ok)
            {
                LastProblem = parsed.Problem;
                Debug.LogError("ShipMeshHydrator: " + parsed.Problem + " on " + name, this);
                return null;
            }
            return parsed.Value;
        }
    }
}
