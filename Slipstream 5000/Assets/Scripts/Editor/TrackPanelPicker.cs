// A face picker for the track mesh: click a face in the Scene view and get the *data identity* of the panel
// it belongs to - the slot record, the box, the panel's position in the box's panel list, its material
// record, flag byte and +0x09 byte - so the same face can be looked up in the .TRD/.TRC/.MAT without
// guessing from a picture.
//
//   Slipstream > Track panel picker
//
// The identity comes from the builder itself: `TrackMeshBuilder.Build` records one TrackCornerSource per
// mesh corner, so the picked triangle's corner names its panel exactly.  The panel outline is drawn in the
// Scene view, and "Copy identifier" puts a one-line identifier on the clipboard.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Slipstream.Content;
using Slipstream.Game;
using UnityEditor;
using UnityEngine;

namespace Slipstream.Editor
{
    public sealed class TrackPanelPicker : EditorWindow
    {
        [MenuItem("Slipstream/Track panel picker")]
        public static void Open()
        {
            var window = GetWindow<TrackPanelPicker>("Track panel");
            window.minSize = new Vector2(480f, 360f);
            window.Show();
        }

        MeshRenderer _renderer;
        TrackMeshResult _built;
        MaterialFile _materials;
        string _track = "can";
        string _loadState = "press \"Rebuild identity\"";
        int _submesh = -1;
        int _triangle = -1;
        int _vertex = -1;
        Vector3[] _outline = new Vector3[0];
        readonly List<Hit> _stack = new List<Hit>();

        /// <summary>One surface the click ray crosses, named by the panel it belongs to.</summary>
        sealed class Hit
        {
            public int Corner;      // the panel's first corner in emission order = the original's paint order
            public float Distance;
            public TrackCornerSource Source;
        }

        void OnEnable()
        {
            SceneView.duringSceneGui += OnSceneGui;
        }

        void OnDisable()
        {
            SceneView.duringSceneGui -= OnSceneGui;
        }

        void OnGUI()
        {
            EditorGUILayout.LabelField("Track", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                _track = EditorGUILayout.TextField("track name", _track);
                if (GUILayout.Button("Rebuild identity", GUILayout.Width(150f))) Rebuild();
            }
            EditorGUILayout.LabelField("identity", _loadState);
            EditorGUILayout.HelpBox("Click a face of the track in the Scene view.  The panel shown below is " +
                                    "the one the original's data draws there.", MessageType.Info);

            if (_vertex < 0)
            {
                EditorGUILayout.LabelField("No face picked yet.");
                return;
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Face", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("submesh / triangle / corner", _submesh + " / " + _triangle + " / " + _vertex);
            var meshRenderer = Target();
            if (meshRenderer != null && _submesh >= 0 && _submesh < meshRenderer.sharedMaterials.Length &&
                meshRenderer.sharedMaterials[_submesh] != null)
                EditorGUILayout.LabelField("scene material", meshRenderer.sharedMaterials[_submesh].name);
            if (_submesh >= 0 && _built != null && _submesh < _built.Groups.Count)
                EditorGUILayout.LabelField("rebuilt group", Describe(_built.Groups[_submesh]));

            var source = Source(_vertex);
            if (source == null)
            {
                EditorGUILayout.HelpBox("This corner is not in the rebuilt identity (the track changed since " +
                                        "the bake?  Press \"Rebuild identity\").", MessageType.Warning);
                return;
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Surfaces the ray crosses", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("The original has no depth buffer: a box's panels are painted in file order " +
                                    "and a later panel overwrites an earlier one whatever its depth.  The last " +
                                    "entry below is therefore the panel the original shows at this ray.", MessageType.None);
            for (int i = 0; i < _stack.Count; i++)
            {
                var hit = _stack[i];
                var label = (i == _stack.Count - 1 ? "WINNER  " : "") + Describe(hit.Source) +
                            "   d " + hit.Distance.ToString("0.00") + "   paint #" + hit.Corner;
                if (i == _stack.Count - 1)
                    EditorGUILayout.LabelField(label, EditorStyles.boldLabel);
                else
                    EditorGUILayout.LabelField(label);
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Picked panel (topmost in the mesh)", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("slot record", "0x" + source.SlotOffset.ToString("x") + "   (slot index " +
                                                      source.SlotIndex + ")");
            EditorGUILayout.LabelField("box in .TRC", "0x" + source.BoxOffset.ToString("x"));
            EditorGUILayout.LabelField("panel in box", source.PanelIndex + "   (.TRC offset 0x" +
                                                        source.PanelOffset.ToString("x") + ")");
            EditorGUILayout.LabelField("material record", source.MaterialIndex + "   " +
                                                        MaterialName(source.MaterialIndex));
            EditorGUILayout.LabelField("flags / +0x09", "0x" + source.Flags.ToString("x2") + " / 0x" +
                                                         source.Unknown09.ToString("x2"));
            var record = Record(source.MaterialIndex);
            if (record.HasValue)
                EditorGUILayout.LabelField("record shade ramp / texture",
                                           record.Value.ShadeBase + ".." + record.Value.ShadeTop + "   " +
                                           (string.IsNullOrEmpty(record.Value.TextureName)
                                               ? "(no texture: the panel is a shade inside the ramp)"
                                               : record.Value.TextureName));

            EditorGUILayout.Space();
            if (GUILayout.Button("Copy identifier")) EditorGUIUtility.systemCopyBuffer = Identifier(source);
            EditorGUILayout.TextArea(Identifier(source), EditorStyles.wordWrappedLabel);
        }

        void OnSceneGui(SceneView view)
        {
            if (_built != null && _outline.Length >= 3)
            {
                Handles.color = new Color(1f, 0.2f, 0.2f, 1f);
                Handles.DrawPolyLine(_outline);
                Handles.DrawLine(_outline[_outline.Length - 1], _outline[0]);
            }

            if (_built == null) return;
            if (Event.current.type != EventType.MouseDown || Event.current.button != 0 || Event.current.alt) return;

            var meshRenderer = Target();
            if (meshRenderer == null) return;
            var ray = HandleUtility.GUIPointToWorldRay(Event.current.mousePosition);
            if (!Pick(meshRenderer, ray, out int submesh, out int triangle, out float _)) return;

            _submesh = submesh;
            _triangle = triangle;
            var indices = meshRenderer.GetComponent<MeshFilter>().sharedMesh.GetIndices(submesh);
            _vertex = indices[triangle * 3];
            _outline = Outline(_vertex);
            _stack.Clear();
            _stack.AddRange(Stack(meshRenderer, ray));
            Event.current.Use();
            Repaint();
            SceneView.RepaintAll();
        }

        /// <summary>
        /// Every panel the ray crosses, in the order the original paints them (one entry per panel, its first
        /// corner in emission order).  A panel's corners are emitted in file order, so the corner index is the
        /// original's paint order - and the original keeps no depth buffer, so the last one is what it shows.
        /// </summary>
        List<Hit> Stack(MeshRenderer meshRenderer, Ray worldRay)
        {
            var hits = new List<Hit>();
            var filter = meshRenderer.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) return hits;
            var mesh = filter.sharedMesh;
            var toLocal = meshRenderer.transform.worldToLocalMatrix;
            var origin = toLocal.MultiplyPoint3x4(worldRay.origin);
            var tip = toLocal.MultiplyPoint3x4(worldRay.origin + worldRay.direction * 10000f);
            var direction = (tip - origin).normalized;
            float far = (tip - origin).magnitude;
            var vertices = mesh.vertices;
            var seen = new Dictionary<string, Hit>();

            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                var indices = mesh.GetIndices(s);
                for (int t = 0; t + 2 < indices.Length; t += 3)
                {
                    int vertex = indices[t];
                    if (vertex < 0 || vertex >= _built.CornerSources.Count) continue;
                    var source = _built.CornerSources[vertex];
                    if (!RayTriangle(origin, direction, vertices[indices[t]], vertices[indices[t + 1]],
                                     vertices[indices[t + 2]], out float distance)) continue;
                    if (distance > far) continue;
                    string key = source.SlotOffset + "/" + source.PanelOffset;
                    Hit known;
                    if (seen.TryGetValue(key, out known))
                    {
                        if (distance < known.Distance) known.Distance = distance;
                        continue;
                    }
                    var hit = new Hit { Corner = vertex, Distance = distance, Source = source };
                    seen[key] = hit;
                    hits.Add(hit);
                }
            }
            hits.Sort((a, b) => a.Corner.CompareTo(b.Corner));
            return hits;
        }

        string Describe(TrackCornerSource source) =>
            "box 0x" + source.BoxOffset.ToString("x") + " panel " + source.PanelIndex +
            " mat " + source.MaterialIndex + " \"" + MaterialName(source.MaterialIndex) + "\"" +
            " flags 0x" + source.Flags.ToString("x2") + " +09 0x" + source.Unknown09.ToString("x2");

        TrackCornerSource Source(int vertex)
        {
            if (_built == null || vertex < 0 || vertex >= _built.CornerSources.Count) return null;
            return _built.CornerSources[vertex];
        }

        /// <summary>The picked panel's corners, in world space, for the Scene view outline.</summary>
        Vector3[] Outline(int vertex)
        {
            var source = Source(vertex);
            var meshRenderer = Target();
            if (source == null || meshRenderer == null) return new Vector3[0];
            var positions = meshRenderer.GetComponent<MeshFilter>().sharedMesh.vertices;
            var local = new List<Vector3>();
            for (int i = vertex - source.CornerIndex; i < positions.Length && i < _built.CornerSources.Count; i++)
            {
                var corner = _built.CornerSources[i];
                if (corner.SlotOffset != source.SlotOffset || corner.PanelOffset != source.PanelOffset) break;
                local.Add(positions[i]);
            }
            var world = new Vector3[local.Count];
            for (int i = 0; i < local.Count; i++) world[i] = meshRenderer.transform.TransformPoint(local[i]);
            return world;
        }

        static string Describe(TrackMeshGroup group) =>
            group.MaterialName + (string.IsNullOrEmpty(group.TextureId) ? " (flat)" : " " + group.TextureId) +
            (group.IsCovered ? " [cut-out]" : "") + "   rank " + group.OverlayOrder;

        string Identifier(TrackCornerSource source) =>
            _track + " slot 0x" + source.SlotOffset.ToString("x") +
            " box 0x" + source.BoxOffset.ToString("x") +
            " panel " + source.PanelIndex + " (0x" + source.PanelOffset.ToString("x") + ")" +
            " mat " + source.MaterialIndex + " \"" + MaterialName(source.MaterialIndex) + "\"" +
            " flags 0x" + source.Flags.ToString("x2") + " +09 0x" + source.Unknown09.ToString("x2");

        MaterialRecord? Record(int index)
        {
            if (_materials == null || index < 0 || index >= _materials.Count) return null;
            return _materials.Materials[index];
        }

        string MaterialName(int index)
        {
            var record = Record(index);
            return record.HasValue && !string.IsNullOrEmpty(record.Value.Name) ? record.Value.Name : "?";
        }

        MeshRenderer Target()
        {
            if (_renderer != null) return _renderer;
            foreach (var candidate in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                var filter = candidate.GetComponent<MeshFilter>();
                if (filter != null && filter.sharedMesh != null &&
                    filter.sharedMesh.name.ToLowerInvariant().Contains(".trd"))
                {
                    _renderer = candidate;
                    break;
                }
            }
            return _renderer;
        }

        static bool Pick(MeshRenderer meshRenderer, Ray worldRay, out int submesh, out int triangle, out float best)
        {
            submesh = -1;
            triangle = -1;
            best = float.MaxValue;
            var filter = meshRenderer.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) return false;
            var mesh = filter.sharedMesh;
            var toLocal = meshRenderer.transform.worldToLocalMatrix;
            var origin = toLocal.MultiplyPoint3x4(worldRay.origin);
            var tip = toLocal.MultiplyPoint3x4(worldRay.origin + worldRay.direction * 10000f);
            var direction = (tip - origin).normalized;
            float far = (tip - origin).magnitude;
            var vertices = mesh.vertices;

            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                var indices = mesh.GetIndices(s);
                for (int t = 0; t + 2 < indices.Length; t += 3)
                {
                    if (!RayTriangle(origin, direction, vertices[indices[t]], vertices[indices[t + 1]],
                                     vertices[indices[t + 2]], out float distance)) continue;
                    if (distance > far || distance >= best) continue;
                    best = distance;
                    submesh = s;
                    triangle = t / 3;
                }
            }
            return submesh >= 0;
        }

        static bool RayTriangle(Vector3 origin, Vector3 direction, Vector3 a, Vector3 b, Vector3 c,
                                out float distance)
        {
            distance = 0f;
            var edge1 = b - a;
            var edge2 = c - a;
            var h = Vector3.Cross(direction, edge2);
            float det = Vector3.Dot(edge1, h);
            if (Math.Abs(det) < 1e-9f) return false;
            float inverse = 1f / det;
            var s = origin - a;
            float u = Vector3.Dot(s, h) * inverse;
            if (u < 0f || u > 1f) return false;
            var q = Vector3.Cross(s, edge1);
            float v = Vector3.Dot(direction, q) * inverse;
            if (v < 0f || u + v > 1f) return false;
            distance = Vector3.Dot(edge2, q) * inverse;
            return distance > 1e-6f;
        }

        /// <summary>
        /// Rebuilds the mesh for the picked track, so the corner numbers are the ones the bake used: the
        /// builder is deterministic and AssetPipelineTests holds the baked mesh to the runtime build.
        /// </summary>
        void Rebuild()
        {
            _built = null;
            _materials = null;
            _vertex = -1;
            _outline = new Vector3[0];
            _loadState = "loading " + _track + " ...";
            try
            {
                string root = BuildAudit.RepositoryRoot();
                var graph = TrackSlotGraph.Parse(Read(root, _track, ".TRD"), _track + ".TRD");
                if (!graph.Ok) { _loadState = "TRD: " + graph.Problem; return; }
                var scenery = TrackScenery.Parse(Read(root, _track, ".TRD"), _track + ".TRD");
                if (!scenery.Ok) { _loadState = "TRD scenery: " + scenery.Problem; return; }
                var geometry = TrackGeometry.Parse(Read(root, _track, ".TRC"),
                                                   TrackMeshBuilder.BoxOffsets(graph.Value, scenery.Value),
                                                   _track + ".TRC");
                if (!geometry.Ok) { _loadState = "TRC: " + geometry.Problem; return; }
                var materials = MaterialFile.Parse(Read(root, _track, ".MAT"), _track + ".MAT");
                if (!materials.Ok) { _loadState = "MAT: " + materials.Problem; return; }
                var palette = PaletteFile.ParseTrackPalette(Read(root, _track, ".PAL"), _track + ".PAL");

                var built = TrackMeshBuilder.Build(graph.Value, geometry.Value, materials.Value, palette.Value,
                                                   _track + ".trd", ResolveTexture, scenery.Value);
                _materials = materials.Value;
                _built = built;
                _loadState = built.Corners + " corners, " + built.Groups.Count + " groups, " + built.Panels +
                             " panels";
                // the identity and the groups are what this window needs; the mesh itself is the scene's
                UnityEngine.Object.DestroyImmediate(built.Mesh);
            }
            catch (Exception error)
            {
                _loadState = "failed: " + error.Message;
            }
        }

        static string ResolveTexture(string family, bool preferTransparent)
        {
            var store = ContentRuntime.Store;
            if (store == null) return null;
            var resolved = TextureFamily.Resolve(store.Registry, family, id =>
            {
                byte[] bytes;
                ContentProblem problem;
                if (!store.TryRead(id, out bytes, out problem)) return false;
                var sprite = SpriteFile.Parse(bytes, id.FileName);
                return sprite.Ok && sprite.Value.TransparentIndex >= 0;
            });
            return resolved.HasValue ? resolved.Value.Value : null;
        }

        static byte[] Read(string root, string track, string extension)
        {
            foreach (string file in new[] { "SLIPCD.RES", "SLIPSTRM.RES" })
            {
                string path = Path.Combine(root, "res", "game", file);
                if (!File.Exists(path)) continue;
                using (var archive = ResArchive.Open(path).Value)
                {
                    var read = archive.Read(ContentId.FromEntry(track, extension));
                    if (read.Ok) return read.Value;
                }
            }
            return null;
        }
    }
}
