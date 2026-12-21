// The .ART hydrator (docs/assemblies.md): a whole ship assembled from its model in the player.
//
// In the Editor the baked prefab already holds the hierarchy (nodes, meshes, mounts) and this
// component does nothing; the build strip nulls the generated meshes and materials, and in the player
// Fill() puts them back from the user's archive - the same call the bake made, so the two cannot
// differ.  This is the first hydrator that owns more than one object; the strip does not remove
// GameObjects, so the hierarchy survives and only the meshes and materials are rebuilt.
using System.Collections.Generic;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Ship assembly hydrator")]
    public sealed class ShipAssemblyHydrator : ContentHydrator
    {
        [Tooltip("The .ART entry to assemble, e.g. \"racer0.art\".")]
        [SerializeField] string modelId = "racer0.art";

        [Tooltip("The .MAT library the parts' material names resolve against (\"cars.mat\" for ships).")]
        [SerializeField] string materialId = "cars.mat";

        [Tooltip("The track .PAL whose LUT the parts sample.")]
        [SerializeField] string paletteId = "norway.pal";

        [Tooltip("Rehydrate from the archive even when the baked hierarchy is present, i.e. the shipping path.")]
        [SerializeField] bool runtimePath;

        public ArtAssembly Assembly { get; private set; }
        public int MeshCount { get; private set; }
        public IReadOnlyList<string> Problems { get; private set; }
        public ContentProblem LastProblem { get; private set; }

        /// <summary>
        /// An already-decoded palette instead of <see cref="paletteId"/>.  The View panel sets this to
        /// <c>viewcar&lt;n&gt;.spr</c>'s own block: FUN_00046a94 uploads that picture's palette as the DAC
        /// (0x46b82) and the model's material ramps resolve through it.
        /// </summary>
        public PaletteFile PaletteOverride { get; set; }

        /// <summary>Forces the shipping path in the Editor - used by AssetPipelineTests and the viewer.</summary>
        public bool ForceRuntimePath
        {
            get => runtimePath;
            set => runtimePath = value;
        }

        void Reset()
        {
            SetAssetId(modelId);
        }

        protected override void OnEnable()
        {
#if UNITY_EDITOR
            if (!runtimePath && HasBakedParts()) return;
#endif
            ContentPreview.EnsureStarted(null);
            base.OnEnable();
        }

        bool HasBakedParts()
        {
            foreach (var filter in GetComponentsInChildren<MeshFilter>(true))
                if (filter.sharedMesh != null) return true;
            return false;
        }

        /// <summary>The ids, for the Editor script and the tests.</summary>
        public void Configure(string model, string materials = "cars.mat", string palette = "norway.pal")
        {
            modelId = model;
            materialId = materials;
            paletteId = palette;
            SetAssetId(modelId);
        }

        protected override void OnContent(ContentId id, byte[] bytes)
        {
            var parsed = ArtFile.Parse(bytes, id.FileName);
            if (!parsed.Ok)
            {
                LastProblem = parsed.Problem;
                Debug.LogError("ShipAssemblyHydrator: " + parsed.Problem + " on " + name, this);
                return;
            }

            var palette = ReadPalette();
            if (palette == null) return;
            var materials = ReadMaterials();

            var assembly = ArtAssembly.Create(parsed.Value);
            var meshes = new Dictionary<string, Mesh>(System.StringComparer.OrdinalIgnoreCase);
            var slots = new Dictionary<string, Material[]>(System.StringComparer.OrdinalIgnoreCase);
            var problems = new List<string>();

            Mesh MeshFor(string meshName)
            {
                if (meshes.TryGetValue(meshName, out var cached)) return cached;

                ContentId partId;
                if (!ContentId.TryParse(meshName + ".shp", out partId))
                {
                    problems.Add(meshName + ": is not a content id");
                    meshes[meshName] = null;
                    return null;
                }

                if (!ContentRuntime.Store.TryRead(partId, out var partBytes, out var problem))
                {
                    problems.Add(meshName + ": " + problem);
                    meshes[meshName] = null;
                    return null;
                }

                var shape = ShpFile.Parse(partBytes, partId.FileName);
                if (!shape.Ok)
                {
                    problems.Add(meshName + ": " + shape.Problem);
                    meshes[meshName] = null;
                    return null;
                }

                var built = ShpMeshBuilder.Build(shape.Value, materials, partId.FileName);
                built.Mesh.name = partId.FileName;
                meshes[meshName] = built.Mesh;

                var groupMaterials = new Material[built.Groups.Count];
                var lut = ShpMeshBuilder.PaletteTexture(palette, partId.FileName + " palette");
                var shader = Shader.Find("Slipstream/PaletteLit") ?? Shader.Find("Unlit/Color");
                for (int i = 0; i < built.Groups.Count; i++)
                {
                    var material = new Material(shader) { name = partId.FileName + " " + built.Groups[i].Name };
                    material.SetTexture("_MainTex", lut);
                    ShipShading.Configure(material, built.Groups[i]);
                    // the original's shape drawer culls a face by its own normal (`FUN_000193FF`), and
                    // `ShpMeshBuilder` wound each fan to agree with it
                    material.SetFloat(ShpMaterialBuilder.CullProperty, ShpMaterialBuilder.BackFaceCull);
                    groupMaterials[i] = material;
                }
                slots[meshName] = groupMaterials;
                return built.Mesh;
            }

            // the hierarchy may be the baked one (stripped) or absent; either way it is rebuilt from the
            // model, so the ids and the model are the only inputs
            for (int i = transform.childCount - 1; i >= 0; i--) Object.DestroyImmediate(transform.GetChild(i).gameObject);
            ShipAssemblyBuilder.Fill(transform, assembly, MeshFor, meshName => slots.TryGetValue(meshName, out var s) ? s : null,
                                     problems);

            Assembly = assembly;
            MeshCount = meshes.Count;
            Problems = problems;
            foreach (string problem in problems) Debug.LogWarning("ShipAssemblyHydrator: " + problem + " on " + name, this);
            Debug.Log("ShipAssemblyHydrator: " + id.FileName + " -> " + assembly.NodeCount + " nodes, " +
                      assembly.Placements.Count + " placements, " + meshes.Count + " meshes, " +
                      assembly.Mounts.Count + " mounts", this);
        }

        MaterialFile ReadMaterials()
        {
            ContentId id;
            if (!ContentId.TryParse(materialId, out id)) return null;
            if (!ContentRuntime.Store.TryRead(id, out var bytes, out var problem)) return null;
            var parsed = MaterialFile.Parse(bytes, id.FileName);
            if (!parsed.Ok)
            {
                LastProblem = parsed.Problem;
                Debug.LogWarning("ShipAssemblyHydrator: " + parsed.Problem + " on " + name, this);
                return null;
            }
            return parsed.Value;
        }

        PaletteFile ReadPalette()
        {
            if (PaletteOverride != null) return PaletteOverride;

            ContentId id;
            if (!ContentId.TryParse(paletteId, out id))
            {
                Debug.LogError("ShipAssemblyHydrator: '" + paletteId + "' is not a content id on " + name, this);
                return null;
            }

            if (!ContentRuntime.Store.TryRead(id, out var bytes, out var problem))
            {
                LastProblem = problem;
                Debug.LogError("ShipAssemblyHydrator: " + problem + " on " + name, this);
                return null;
            }

            var parsed = PaletteFile.ParseTrackPalette(bytes, id.FileName);
            if (!parsed.Ok) parsed = PaletteFile.Parse(bytes, id.FileName);
            if (!parsed.Ok)
            {
                LastProblem = parsed.Problem;
                Debug.LogError("ShipAssemblyHydrator: " + parsed.Problem + " on " + name, this);
                return null;
            }
            return parsed.Value;
        }
    }
}
