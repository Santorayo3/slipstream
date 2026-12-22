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
        [Tooltip("The .TRD slot graph to show, e.g. \"norway.trd\".  Empty is a placeholder: the race session points it at the chosen track.")]
        [SerializeField] string trackId = "";

        [Tooltip("The track's .MAT library (\"norway.mat\").")]
        [SerializeField] string materialId = "";

        [Tooltip("The track's .PAL, whose LUT the materials sample (\"norway.pal\").")]
        [SerializeField] string paletteId = "";

        [Tooltip("The content settings the preview opens the source with (paths only).")]
        [SerializeField] ContentSettings settings;

        [Tooltip("Rehydrate from the archive even when a baked asset is present, i.e. the shipping path.")]
        [SerializeField] bool runtimePath;

        bool _enabled;
        string _builtTrack = "";
        readonly List<TrackSceneryVisibility> _sceneryVisibility = new List<TrackSceneryVisibility>();

        public Mesh BuiltMesh { get; private set; }
        public IReadOnlyList<TrackMeshGroup> Groups { get; private set; }
        public TrackMeshResult Built { get; private set; }
        /// <summary>The moving-door table `FUN_0003C324` scans from the track's groups and geometry.</summary>
        public TrackDoorTable Doors { get; private set; }
        public MaterialFile Materials { get; private set; }
        public PaletteFile Palette { get; private set; }
        /// <summary>The "UnderSea" material's base palette index (HAWAII: 164), or -1 when absent.</summary>
        public int UnderwaterPaletteIndex { get; private set; } = -1;
        /// <summary>The .PAL colour at <see cref="UnderwaterPaletteIndex"/> (the underwater clear colour).</summary>
        public Color32 UnderwaterColor { get; private set; }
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
            // The race session calls ShowTrack, which forces the runtime path - a race never shows a
            // different track's baked mesh, even when the scene's object was a prefab for that same track.
            if (!runtimePath)
            {
                var baked = GetComponent<MeshFilter>();
                if (baked != null && baked.sharedMesh != null) return;
            }
#endif
            if (string.IsNullOrEmpty(AssetId)) return;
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
        /// one scene with the track as content, so the track object follows whichever track the front
        /// end picked (docs/formats/garage.md section 7.6).  The build is always the runtime build: a
        /// baked prefab left in the scene is only Editor preview material and is never trusted for a
        /// race, even when the prefab happens to name the same track.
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
            bool built = Built != null && SameId(_builtTrack, trd);
            Configure(trd, mat, pal);
            runtimePath = true;
            if (!_enabled || built) return;

            // the component may already have run - a scene can add the session before this object's
            // OnEnable, but not always - so a rebuilt id set has to ask for its own load
            ContentPreview.EnsureStarted(settings);
            var loading = LoadContentAsync();
        }

        static bool SameId(string a, string b) =>
            string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        protected override void OnContent(ContentId id, byte[] bytes)
        {
            Doors = null;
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

            // the scenery groups name every slot the renderer draws (the driving graph's slots are a subset
            // of them on all ten tracks) - NEWYORK's towers, skyline and river are only reachable here
            var scenery = TrackScenery.Parse(bytes, id.FileName);
            if (!scenery.Ok)
            {
                LastProblem = scenery.Problem;
                Debug.LogError("TrackMeshHydrator: " + scenery.Problem + " on " + name, this);
                return;
            }

            // The door scan walks every slot of every group's slot run, so its boxes are parsed too
            // even when neither the driving graph nor the one-slot scenery walker names them.
            var boxOffsets = TrackMeshBuilder.BoxOffsets(graph.Value, scenery.Value);
            var doorBoxes = TrackDoorTable.BoxOffsets(bytes, id.FileName);
            if (doorBoxes.Ok)
            {
                foreach (int offset in doorBoxes.Value)
                    if (!boxOffsets.Contains(offset)) boxOffsets.Add(offset);
            }
            else
            {
                Debug.LogWarning("TrackMeshHydrator: " + doorBoxes.Problem + " on " + name, this);
            }
            var geometry = TrackGeometry.Parse(trcBytes, boxOffsets, TrackId(id, ".trc"), materials.Value);
            if (!geometry.Ok)
            {
                LastProblem = geometry.Problem;
                Debug.LogError("TrackMeshHydrator: " + geometry.Problem + " on " + name, this);
                return;
            }

            var doors = TrackDoorTable.Parse(bytes, geometry.Value, id.FileName);
            if (doors.Ok)
            {
                Doors = doors.Value;
            }
            else
            {
                Doors = null;
                Debug.LogWarning("TrackMeshHydrator: " + doors.Problem + " on " + name, this);
            }

            var built = TrackMeshBuilder.Build(graph.Value, geometry.Value, materials.Value, palette.Value,
                                               id.FileName + " track",
                                               ResolveTexture, scenery.Value);
            Built = built;
            BuiltMesh = built.Mesh;
            Groups = built.Groups;
            Materials = materials.Value;
            Palette = palette.Value;
            UnderwaterPaletteIndex = -1;
            UnderwaterColor = new Color32(0, 0, 0, 255);
            var undersea = materials.Value.Find("UnderSea");
            if (undersea.HasValue && undersea.Value.ShadeBase >= 0 &&
                palette.Value.TryComponent(undersea.Value.ShadeBase, out byte ur, out byte ug, out byte ub))
            {
                UnderwaterPaletteIndex = undersea.Value.ShadeBase;
                UnderwaterColor = new Color32(PaletteFile.ToEightBit(ur), PaletteFile.ToEightBit(ug),
                                              PaletteFile.ToEightBit(ub), 255);
            }
            _builtTrack = id.Value;

            var filter = GetComponent<MeshFilter>();
            if (filter == null) filter = gameObject.AddComponent<MeshFilter>();
            filter.sharedMesh = built.Mesh;
            SitOnTheGameOrigin();

            var renderer = GetComponent<MeshRenderer>();
            if (renderer == null) renderer = gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = TrackMaterialBuilder.Build(
                built.Groups, palette.Value, id.FileName, ReadTextureBytes);

            BuildSceneryObjects(scenery.Value, materials.Value, palette.Value, id.FileName);

            Debug.Log("TrackMeshHydrator: " + id.FileName + " -> " + built.Slots + " slot(s), " + built.Panels +
                      " panels, " + built.Mesh.vertexCount + " corners, " + built.Mesh.subMeshCount +
                      " material slots (" + Describe(built.Groups) + ")", this);
        }

        /// <summary>
        /// The .SHP scenery objects the .TRD's groups name (docs/formats/track.md, "the scenery a group
        /// draws"): NEWYORK's three river boats and its Statue of Liberty, LONDON's towers and dome,
        /// CHICAGO's bridge, HAWAII's ships and palms, EGYPT's sphinx.  `FUN_00037931` draws each one
        /// through the same shape drawer as a craft, so each is a child object carrying its own .SHP mesh
        /// through the track's .MAT and .PAL, placed at the record's anchor, rotation and 2^exponent
        /// scale (<see cref="TrackSceneryObjectBuilder"/>).
        /// </summary>
        void BuildSceneryObjects(TrackScenery scenery, MaterialFile materials, PaletteFile palette, string label)
        {
            // the container is rebuilt on every ShowTrack (a scene keeps the object across tracks), and a
            // track that names no objects - NORWAY, CAN, TOKYO, CAVE, AMAZON - still ends up without one
            _sceneryVisibility.Clear();
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                var child = transform.GetChild(i);
                if (child.name != TrackSceneryObjectBuilder.ContainerName) continue;
                if (Application.isPlaying) Destroy(child.gameObject);
                else DestroyImmediate(child.gameObject);
            }
            if (scenery.Objects.Count == 0) return;

            var container = new GameObject(TrackSceneryObjectBuilder.ContainerName);
            container.transform.SetParent(transform, false);

            // three boats share one shape: one mesh and one material list, three placements
            var built = new Dictionary<string, TrackSceneryShape>(StringComparer.OrdinalIgnoreCase);
            TrackSceneryShape ShapeFor(string shapeName)
            {
                if (built.TryGetValue(shapeName, out var cached)) return cached;
                var made = default(TrackSceneryShape);
                ContentId shapeId;
                byte[] bytes;
                ContentProblem problem;
                if (ContentId.TryParse(shapeName, out shapeId) &&
                    ContentRuntime.Store.TryRead(shapeId, out bytes, out problem))
                {
                    var shape = ShpFile.Parse(bytes, shapeId.FileName);
                    if (shape.Ok)
                    {
                        var mesh = ShpMeshBuilder.Build(shape.Value, materials, shapeId.FileName);
                        mesh.Mesh.name = shapeId.FileName;
                        var slots = ShpMaterialBuilder.Build(mesh, materials, palette, shapeId.FileName,
                            textureName => ShpMaterialBuilder.ReadTexture(textureName, palette, shapeId.FileName));
                        made = new TrackSceneryShape(mesh.Mesh, slots, shape.Value.ScaleExponent);
                    }
                    else
                    {
                        Debug.LogError("TrackMeshHydrator: " + shape.Problem + " on " + name, this);
                    }
                }
                else
                {
                    Debug.LogError("TrackMeshHydrator: '" + shapeName + "' is not a readable content id on " + name, this);
                }
                built[shapeName] = made;
                return made;
            }

            var problems = new List<string>();
            int placed = TrackSceneryObjectBuilder.Fill(container.transform, scenery, ShapeFor, problems);
            foreach (string problem in problems) Debug.LogWarning("TrackMeshHydrator: " + problem + " on " + name, this);
            _sceneryVisibility.AddRange(container.GetComponentsInChildren<TrackSceneryVisibility>(true));
            Debug.Log("TrackMeshHydrator: " + label + " -> " + placed + " scenery object(s) (" + DescribeObjects(scenery) + ")", this);
        }

        /// <summary>
        /// Applies the frame's view mask ([0x33EF0]) to the scenery objects: `FUN_00037931` draws an
        /// object only when `word[obj+0x36] &amp; mask` is non-zero.
        /// </summary>
        public void ApplyViewMask(int viewMask)
        {
            for (int i = 0; i < _sceneryVisibility.Count; i++)
            {
                var visibility = _sceneryVisibility[i];
                if (visibility == null) continue;
                bool visible = (visibility.VisibilityMask & viewMask) != 0;
                if (visibility.gameObject.activeSelf != visible) visibility.gameObject.SetActive(visible);
            }
        }

        static string DescribeObjects(TrackScenery scenery)
        {
            var text = new System.Text.StringBuilder();
            foreach (var entity in scenery.Objects)
            {
                if (text.Length != 0) text.Append(", ");
                text.Append(entity.Shape).Append(" at (").Append(entity.World.X.ToString("F1")).Append(", ")
                    .Append(entity.World.Y.ToString("F1")).Append(", ").Append(entity.World.Z.ToString("F1"))
                    .Append(')');
                if (entity.Billboard) text.Append(" billboard");
            }
            return text.ToString();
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

