// The track hydrator (docs/formats/trc-geometry.md, docs/asset-pipeline.md section 6): the .TRD slot
// graph, its .TRC geometry and its .MAT library through that track's .PAL, as one MeshRenderer.
//
// The scene stores four ids and nothing else - no bytes, no generated assets.  The decode is
// Slipstream.Content's (TrackSlotGraph, TrackGeometry, MaterialFile, PaletteFile) and the mesh
// construction is TrackMeshBuilder; this component only connects them to Unity objects.
//
// The mesh is in the game's own coordinates, so the object that carries it sits at the scene origin
// with no rotation and no scale - the courses and the crafts are placed from the same words.
using System;
using System.Collections.Generic;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Track mesh hydrator")]
    public sealed class TrackMeshHydrator : ContentHydrator
    {
        [Tooltip("The .TRD slot graph to show, e.g. \"norway.trd\".")]
        [SerializeField] string trackId = "norway.trd";

        [Tooltip("The track's .MAT library (\"norway.mat\").")]
        [SerializeField] string materialId = "norway.mat";

        [Tooltip("The track's .PAL, whose LUT the materials sample (\"norway.pal\").")]
        [SerializeField] string paletteId = "norway.pal";

        [Tooltip("The content settings the preview opens the source with (paths only).")]
        [SerializeField] ContentSettings settings;

        [Tooltip("Rehydrate from the archive even when a baked asset is present, i.e. the shipping path.")]
        [SerializeField] bool runtimePath;

        bool _enabled;

        public Mesh BuiltMesh { get; private set; }
        public IReadOnlyList<TrackMeshGroup> Groups { get; private set; }
        public TrackMeshResult Built { get; private set; }
        public ContentProblem LastProblem { get; private set; }

        /// <summary>Forces the shipping path in the Editor - used by AssetPipelineTests and the viewer.</summary>
        public bool ForceRuntimePath
        {
            get => runtimePath;
            set => runtimePath = value;
        }

        void Reset()
        {
            SetAssetId(trackId);
        }

        protected override void OnEnable()
        {
            _enabled = true;
            SitOnTheGameOrigin();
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

        /// <summary>
        /// Keeps this object from transforming the course.  <see cref="TrackMeshBuilder"/>'s corners are
        /// the game's own coordinates - a slot origin is where the simulation puts the craft that is on
        /// it - so a mesh with a transform of its own would be drawn away from everything the machine
        /// says.  The baked prefabs are at the origin already; the race scene overrides the instance to
        /// the origin too, and a stray offset there (an authored value from another track, say) would put
        /// the course somewhere the crafts are not, which reads as "the race is on a different track"
        /// (docs/asset-pipeline.md section 6).
        /// </summary>
        void SitOnTheGameOrigin()
        {
            if (transform.localPosition != Vector3.zero) transform.localPosition = Vector3.zero;
            if (transform.localRotation != Quaternion.identity) transform.localRotation = Quaternion.identity;
            if (transform.localScale != Vector3.one) transform.localScale = Vector3.one;
        }

        /// <summary>The ids, for the Editor script and the tests.</summary>
        public void Configure(string track, string materials, string palette, ContentSettings contentSettings = null)
        {
            trackId = track;
            materialId = materials;
            paletteId = palette;
            if (contentSettings != null) settings = contentSettings;
            SetAssetId(track);
        }

        /// <summary>
        /// Points the object at one of the ten tracks, named by its <c>.TRD</c> entry ("amazon.trd"),
        /// and rebuilds it from that track's own <c>.TRC</c>, <c>.MAT</c> and <c>.PAL</c>.  A race is
        /// one scene with the track as content, so the object a scene was authored with (one baked
        /// track) follows whichever track the front end picked (docs/formats/garage.md section 7.6).
        /// A track other than the authored one takes the runtime path even in the Editor, because the
        /// baked mesh belongs to the other track.
        /// </summary>
        public void ShowTrack(string track)
        {
            ContentId id;
            if (!ContentId.TryParse(track, out id))
            {
                Debug.LogError("TrackMeshHydrator: '" + track + "' is not a content id on " + name, this);
                return;
            }

            string baseName = id.Name.ToLowerInvariant();
            string trd = baseName + ".trd", mat = baseName + ".mat", pal = baseName + ".pal";
            bool same = SameId(trackId, trd) && SameId(materialId, mat) && SameId(paletteId, pal);
            Configure(trd, mat, pal);
            if (same) return;

            runtimePath = true;
            // the component may already have run - a scene can add the session before this object's
            // OnEnable, but not always - so a rebuilt id set has to ask for its own load
            if (_enabled) { var loading = LoadContentAsync(); }
        }

        static bool SameId(string a, string b) =>
            string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        protected override void OnContent(ContentId id, byte[] bytes)
        {
            var graph = TrackSlotGraph.Parse(bytes, id.FileName);
            if (!graph.Ok)
            {
                LastProblem = graph.Problem;
                Debug.LogError("TrackMeshHydrator: " + graph.Problem + " on " + name, this);
                return;
            }

            byte[] trcBytes, matBytes;
            ContentProblem problem;
            if (!TryRead(materialId, out matBytes, out problem)) { LastProblem = problem; return; }
            if (!TryRead(TrackId(id, ".trc"), out trcBytes, out problem)) { LastProblem = problem; return; }

            byte[] palBytes;
            if (!TryRead(paletteId, out palBytes, out problem)) { LastProblem = problem; return; }

            var materials = MaterialFile.Parse(matBytes, materialId);
            if (!materials.Ok)
            {
                LastProblem = materials.Problem;
                Debug.LogError("TrackMeshHydrator: " + materials.Problem + " on " + name, this);
                return;
            }

            var palette = PaletteFile.ParseTrackPalette(palBytes, paletteId);
            if (!palette.Ok)
            {
                LastProblem = palette.Problem;
                Debug.LogError("TrackMeshHydrator: " + palette.Problem + " on " + name, this);
                return;
            }

            var boxOffsets = new List<int>();
            foreach (var slot in graph.Value.Slots)
                if (slot.BoxOffset != 0 && !boxOffsets.Contains(slot.BoxOffset)) boxOffsets.Add(slot.BoxOffset);

            var geometry = TrackGeometry.Parse(trcBytes, boxOffsets, TrackId(id, ".trc"));
            if (!geometry.Ok)
            {
                LastProblem = geometry.Problem;
                Debug.LogError("TrackMeshHydrator: " + geometry.Problem + " on " + name, this);
                return;
            }

            var built = TrackMeshBuilder.Build(graph.Value, geometry.Value, materials.Value, palette.Value,
                                               id.FileName + " track",
                                               ResolveTexture);
            Built = built;
            BuiltMesh = built.Mesh;
            Groups = built.Groups;

            var filter = GetComponent<MeshFilter>();
            if (filter == null) filter = gameObject.AddComponent<MeshFilter>();
            filter.sharedMesh = built.Mesh;
            SitOnTheGameOrigin();

            var renderer = GetComponent<MeshRenderer>();
            if (renderer == null) renderer = gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = TrackMaterialBuilder.Build(
                built.Groups, palette.Value, id.FileName, ReadTextureBytes);

            Debug.Log("TrackMeshHydrator: " + id.FileName + " -> " + built.Slots + " slot(s), " + built.Panels +
                      " panels, " + built.Mesh.vertexCount + " corners, " + built.Mesh.subMeshCount +
                      " material slots (" + Describe(built.Groups) + ")", this);
        }

        /// <summary>The same track's other file: the .TRD id is the base, so norway.trd -> norway.trc.</summary>
        static string TrackId(ContentId id, string extension) => id.Name + extension;

        /// <summary>A material record's texture family resolved against the archive's own entries.  The
        /// cut-out member is always preferred: the shore pictures carry the river as a band of colour
        /// (`canfl12`'s blue) and the family's cut-out member is the same shore with that band transparent
        /// (`canfl13`), so the water shows through wherever the shore is drawn.</summary>
        string ResolveTexture(string family, bool preferTransparent)
        {
            if (ContentRuntime.Store == null) return null;
            var resolved = TextureFamily.Resolve(ContentRuntime.Store.Registry, family, TransparentMember);
            return resolved.HasValue ? resolved.Value.Value : null;
        }

        /// <summary>
        /// True for the family member whose picture carries a transparent index - the variant a surface uses
        /// when another layer is laid on top of it (docs/formats/trc-geometry.md, "a surface laid on another").
        /// </summary>
        static bool TransparentMember(ContentId id)
        {
            byte[] bytes;
            ContentProblem problem;
            if (!ContentRuntime.Store.TryRead(id, out bytes, out problem)) return false;
            var parsed = SpriteFile.Parse(bytes, id.FileName);
            return parsed.Ok && parsed.Value.TransparentIndex >= 0;
        }

        /// <summary>One archive entry's bytes by id, for the texture builder.</summary>
        byte[] ReadTextureBytes(string id)
        {
            ContentId parsed;
            if (ContentRuntime.Store == null || !ContentId.TryParse(id, out parsed)) return null;
            byte[] bytes;
            ContentProblem problem;
            return ContentRuntime.Store.TryRead(parsed, out bytes, out problem) ? bytes : null;
        }

        bool TryRead(string source, out byte[] bytes, out ContentProblem problem)
        {
            bytes = null;
            ContentId id;
            if (!ContentId.TryParse(source, out id))
            {
                problem = new ContentProblem(ContentError.BadFormat, "'" + source + "' is not a content id");
                return false;
            }
            if (ContentRuntime.Store.TryRead(id, out bytes, out problem)) return true;
            Debug.LogError("TrackMeshHydrator: " + problem + " on " + name, this);
            return false;
        }

        static string Describe(IReadOnlyList<TrackMeshGroup> groups)
        {
            var text = new System.Text.StringBuilder();
            foreach (var group in groups)
            {
                if (text.Length != 0) text.Append(", ");
                text.Append(group.MaterialName).Append(" x").Append(group.TriangleCount)
                    .Append(" @").Append(group.PaletteIndex);
            }
            return text.ToString();
        }
    }
}

