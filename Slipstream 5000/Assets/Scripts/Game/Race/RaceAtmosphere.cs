// The track renderer's per-frame view state (docs/formats/track.md, "the draw mask"):
//
//   * the current slot's box at +0x16 & 0x5F is the frame's view mask ([0x33EF0], FUN_00039d5a);
//   * a slot's box is drawn only when (box+0x16 & mask) != 0 and not
//     ((mask & 8) == 0 && (box+0x16 & 8) != 0) (FUN_00039a6e);
//   * a scenery object is drawn only when word[obj+0x36] & mask != 0 (FUN_00037931);
//   * when the mask is exactly 0x10 the view is underwater (FUN_0003aa60): the sky is replaced by
//     the "UnderSea" material's base palette index, the far clip becomes 0xEE480, and the fog
//     FUN_000195f1(0x3B920, 0x8EF80, 0) blends each palette surface's shade towards 0.
//
// The mesh carries a placed-panel id per vertex (TrackMeshBuilder's TEXCOORD2.x); this component
// writes each panel's visibility and its min-corner fog depth (FUN_00019354) to one small RGBA float
// texture that the track shaders sample.  Shapes keep their own materials: PaletteLit's _ShipLit
// branch applies the same fog curve to their flat faces by view depth.
using System.Collections.Generic;
using Slipstream.Content;
using Slipstream.Sim;
using UnityEngine;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Race atmosphere")]
    [DefaultExecutionOrder(110)] // after RaceCamera (0) and RaceClouds (100)
    public sealed class RaceAtmosphere : MonoBehaviour
    {
        [SerializeField] RaceSession session;
        [SerializeField] Camera viewCamera;
        [SerializeField] TrackMeshHydrator trackObject;

        RaceMirror _mirror;
        Camera _mirrorCamera;
        RaceRefuelEffect _refuel;

        CameraClearFlags _baseFlags;
        Color _baseBackground;
        float _baseFar;
        bool _baseSaved;

        TrackMeshResult _panelSource;
        IReadOnlyList<TrackPanelInstance> _panels;
        Texture2D _panelTexture;
        Color[] _panelColors;
        int _panelWidth;
        Texture2D _shapeTexture;
        Color[] _shapeColors;
        int _shapeWidth;
        int _shapeRefresh;
        bool _shapeFogApplied;
        readonly List<ShapeFogEntry> _shapeRenderers = new List<ShapeFogEntry>();
        int _lastMask = -1;
        int _lastSceneryMask = -1;
        TrackMeshResult _lastScenerySource;
        TrackMeshResult _lastPanelSource;
        Vector3 _lastCameraPosition;
        Quaternion _lastCameraRotation;
        bool _hasCameraPose;

        int _currentSlot;

        /// <summary>The frame's `[0x33EF0]` mask (the current slot's box word &amp; 0x5F, or 0xFFFF with no slot).</summary>
        public int ViewMask { get; private set; } = TrackVisibility.NoSlotMask;
        /// <summary>True when the mask is exactly 0x10 (FUN_0003aa60's underwater branch).</summary>
        public bool Underwater { get; private set; }
        /// <summary>The clear colour the underwater background fill uses (the UnderSea base entry).</summary>
        public Color UnderwaterColor { get; private set; } = Color.black;

        public RaceSession Session
        {
            get => session;
            set => session = value;
        }

        public Camera ViewCamera
        {
            get => viewCamera;
            set => viewCamera = value;
        }

        public TrackMeshHydrator TrackObject
        {
            get => trackObject;
            set => trackObject = value;
        }

        // Every atmosphere on the cameras that draw the race: one in one player, two in the
        // split screen (each camera has its own RaceCamera, which adds its own atmosphere).
        // The scenery objects are activated once for the whole frame, so they take the union
        // of the two views' masks; the per-panel data is filled per camera just before that
        // camera renders (OnCameraPreRender), so each view keeps its own visibility.
        static readonly System.Collections.Generic.List<RaceAtmosphere> Active =
            new System.Collections.Generic.List<RaceAtmosphere>();

        void OnEnable()
        {
            if (viewCamera == null) viewCamera = GetComponent<Camera>();
            SaveCamera();
            if (!Active.Contains(this)) Active.Add(this);
            Camera.onPreRender += OnCameraPreRender;
        }

        void OnDisable()
        {
            Active.Remove(this);
            Camera.onPreRender -= OnCameraPreRender;
            RestoreCamera();
            Shader.SetGlobalFloat("_SlipFogActive", 0f);
            ClearShapeFog();
        }

        void OnDestroy()
        {
            ClearShapeFog();
            if (_shapeTexture != null)
            {
                if (Application.isPlaying) Destroy(_shapeTexture);
                else DestroyImmediate(_shapeTexture);
                _shapeTexture = null;
            }
            if (_panelTexture != null)
            {
                if (Application.isPlaying) Destroy(_panelTexture);
                else DestroyImmediate(_panelTexture);
                _panelTexture = null;
            }
        }

        sealed class ShapeFogEntry
        {
            public MeshRenderer Renderer;
            public Vector3[] Vertices;
            public int[] Faces;
            public int FaceCount;
            public int Offset;
            public float[] MinDepths;
            public MaterialPropertyBlock Block;
        }

        void LateUpdate()
        {
            if (session == null) session = FindFirstObjectByType<RaceSession>();
            if (viewCamera == null) viewCamera = GetComponent<Camera>();
            if (viewCamera == null) viewCamera = Camera.main;
            if (trackObject == null)
                trackObject = FindFirstObjectByType<TrackMeshHydrator>(FindObjectsInactive.Include);
            if (_mirror == null) _mirror = FindFirstObjectByType<RaceMirror>();
            if (_mirror != null) _mirrorCamera = _mirror.MirrorCamera;
            if (_refuel == null)
            {
                RaceRefuelEffect[] effects = FindObjectsByType<RaceRefuelEffect>(FindObjectsInactive.Exclude,
                                                                                 FindObjectsSortMode.None);
                for (int i = 0; i < effects.Length; i++)
                    if (effects[i].View == viewCamera) { _refuel = effects[i]; break; }
                if (_refuel == null && effects.Length > 0) _refuel = effects[0];
            }
            if (session == null || viewCamera == null) return;

            SaveCamera();
            UpdateViewState();
            UpdateSceneryAndPanelData();
            UpdateCamera();
        }

        void SaveCamera()
        {
            if (_baseSaved || viewCamera == null) return;
            _baseFlags = viewCamera.clearFlags;
            _baseBackground = viewCamera.backgroundColor;
            _baseFar = viewCamera.farClipPlane;
            _baseSaved = true;
        }

        void RestoreCamera()
        {
            if (!_baseSaved || viewCamera == null) return;
            viewCamera.clearFlags = _baseFlags;
            viewCamera.backgroundColor = _baseBackground;
            viewCamera.farClipPlane = _baseFar;
        }

        void UpdateViewState()
        {
            Vector3 position = viewCamera.transform.position;
            int rx = Mathf.RoundToInt(position.x * 65536f);
            int ry = Mathf.RoundToInt(position.y * 65536f);
            int rz = Mathf.RoundToInt(position.z * 65536f);

            int mask = TrackVisibility.NoSlotMask;
            if (session.Track != null)
            {
                int slot = session.Track.FindSlotAt(_currentSlot, rx, ry, rz);
                _currentSlot = slot;
                if (slot != 0 && session.Track.TryGetViewMask(slot, out int slotMask))
                    mask = slotMask;
            }

            ViewMask = mask;
            Underwater = TrackVisibility.IsUnderwater(mask);
            ViewMaskChanged = mask != _lastMask;
            _lastMask = mask;

            if (trackObject != null && trackObject.UnderwaterPaletteIndex >= 0)
                UnderwaterColor = trackObject.UnderwaterColor;
            else
                UnderwaterColor = Color.black;
        }

        bool ViewMaskChanged { get; set; }

        void UpdateSceneryAndPanelData()
        {
            if (trackObject != null)
            {
                TrackMeshResult built = trackObject.Built;
                // the objects are one scene: a scenery piece visible in either view stays on
                int sceneryMask = ViewMask;
                for (int i = 0; i < Active.Count; i++)
                {
                    RaceAtmosphere other = Active[i];
                    if (other != null && other != this) sceneryMask |= other.ViewMask;
                }
                if (built != _lastScenerySource || sceneryMask != _lastSceneryMask)
                {
                    trackObject.ApplyViewMask(sceneryMask);
                    _lastScenerySource = built;
                    _lastSceneryMask = sceneryMask;
                }
                if (built != null && built != _panelSource)
                {
                    _panelSource = built;
                    _panels = built.PanelInstances;
                    EnsurePanelTexture(_panels != null ? _panels.Count : 0);
                }
            }

            if (_panelTexture == null) EnsurePanelTexture(0);

            bool cameraMoved = !_hasCameraPose ||
                               viewCamera.transform.position != _lastCameraPosition ||
                               viewCamera.transform.rotation != _lastCameraRotation;
            bool needsPanelUpdate = _panelSource != _lastPanelSource || ViewMaskChanged || cameraMoved;

            if (needsPanelUpdate && _panelTexture != null)
            {
                FillPanelData(viewCamera);
                UpdateShapeFog(viewCamera);
            }
            else if (!Underwater)
            {
                ClearShapeFog();
            }

            _lastPanelSource = _panelSource;
            _lastCameraPosition = viewCamera.transform.position;
            _lastCameraRotation = viewCamera.transform.rotation;
            _hasCameraPose = true;

            Shader.SetGlobalTexture("_SlipPanelData", _panelTexture);
            Shader.SetGlobalFloat("_SlipPanelWidth", Mathf.Max(1, _panelWidth));
            Shader.SetGlobalFloat("_SlipFogActive", Underwater ? 1f : 0f);
            Shader.SetGlobalFloat("_SlipFogStart", UnderwaterFog.StartWorld);
            Shader.SetGlobalFloat("_SlipFogEnd", UnderwaterFog.EndWorld);
        }

        void EnsurePanelTexture(int count)
        {
            int width = Mathf.NextPowerOfTwo(Mathf.Max(1, count));
            if (width > 16384) width = 16384;
            if (_panelTexture != null && _panelWidth == width) return;
            if (_panelTexture != null)
            {
                if (Application.isPlaying) Destroy(_panelTexture);
                else DestroyImmediate(_panelTexture);
            }
            _panelWidth = width;
            _panelColors = new Color[width];
            _panelTexture = new Texture2D(width, 1, TextureFormat.RGBAFloat, false, true)
            {
                name = "Slip panel data",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            for (int i = 0; i < width; i++) _panelColors[i] = new Color(0f, 1f, -1f, -1f);
            _panelTexture.SetPixelData(_panelColors, 0);
            _panelTexture.Apply(false, false);
            _lastPanelSource = null;
        }

        void OnCameraPreRender(Camera cam)
        {
            if (!isActiveAndEnabled || cam == null) return;
            if (cam != viewCamera && cam != _mirrorCamera) return;
            if (_panelTexture == null) return;
            FillPanelData(cam);
            if (Underwater) UpdateShapeFog(cam);
            // Each camera of the split screen has its own atmosphere: the panel data and the
            // underwater fog are shader globals, so they are pointed at this view's copy right
            // before this view draws (the other camera's render rebinds them for itself).
            Shader.SetGlobalTexture("_SlipPanelData", _panelTexture);
            Shader.SetGlobalFloat("_SlipPanelWidth", Mathf.Max(1, _panelWidth));
            Shader.SetGlobalFloat("_SlipFogActive", Underwater ? 1f : 0f);
            Shader.SetGlobalFloat("_SlipFogStart", UnderwaterFog.StartWorld);
            Shader.SetGlobalFloat("_SlipFogEnd", UnderwaterFog.EndWorld);
        }

        void FillPanelData(Camera camera)
        {
            if (_panelTexture == null || _panelColors == null || camera == null) return;
            var worldToCamera = camera.worldToCameraMatrix;
            HashSet<int> portalSlots = null;
            if (ViewMask != TrackVisibility.NoSlotMask && _currentSlot != 0)
            {
                portalSlots = new HashSet<int>();
                CollectPortalSlots(camera, portalSlots);
            }
            int count = _panels != null ? _panels.Count : 0;
            int refuelSlot = session != null && session.Track != null ? session.Track.RefuelSlot : 0;
            MaterialFile materials = trackObject != null ? trackObject.Materials : null;
            int refuelAmbient = 0, refuelDiffuse = 0;
            bool refuelLight = false;
            if (refuelSlot != 0 && session.Track.TryGetSlot(refuelSlot, out TrackSlot slotRecord))
            {
                int light = _refuel != null && _refuel.RefuelOccupied
                    ? _refuel.RefuelLight
                    : slotRecord.Flags;
                TrackShading.SlotLight(light, out refuelAmbient, out refuelDiffuse);
                refuelLight = true;
            }
            for (int i = 0; i < _panelColors.Length; i++)
            {
                if (i >= count)
                {
                    _panelColors[i] = new Color(0f, 0f, -1f, -1f);
                    continue;
                }
                TrackPanelInstance panel = _panels[i];
                bool visible = TrackVisibility.IsVisible(panel.BoxVisibility, ViewMask) ||
                               (portalSlots != null && portalSlots.Contains(panel.SlotOffset));
                float fog = 0f;
                if (visible && Underwater && panel.Corners.Count > 0)
                {
                    float minDepth = float.MaxValue;
                    for (int c = 0; c < panel.Corners.Count; c++)
                    {
                        Vector3 view = worldToCamera.MultiplyPoint3x4(panel.Corners[c]);
                        float depth = -view.z;
                        if (depth < minDepth) minDepth = depth;
                    }
                    fog = UnderwaterFog.Factor(minDepth);
                }
                float flatShade = -1f, diffuseShade = -1f;
                if (refuelLight && panel.SlotOffset == refuelSlot)
                {
                    MaterialRecord record = default(MaterialRecord);
                    if (materials != null && panel.MaterialIndex >= 0 &&
                        panel.MaterialIndex < materials.Materials.Count)
                        record = materials.Materials[panel.MaterialIndex];
                    flatShade = TrackShading.FlatFillShade(record, panel.NormalY, refuelAmbient, refuelDiffuse);
                    diffuseShade = refuelDiffuse;
                }
                _panelColors[i] = new Color(fog, visible ? 1f : 0f, flatShade, diffuseShade);
            }
            _panelTexture.SetPixelData(_panelColors, 0);
            _panelTexture.Apply(false, false);
        }

        /// <summary>
        /// FUN_00039e67's portal recursion: from the current slot, follow each neighbour whose portal
        /// panel (slot+0x04/+0x08/+0x0C with its panel offset +0x06/+0x0A/+0x0E, flags&amp;1) is in
        /// front of the camera and overlaps the parent portal's screen rectangle.  The recursively
        /// drawn slot boxes ignore the frame visibility word, which is how HAWAII's tunnel (boxes
        /// 0x89B5/0x8AA4, word 0x9) is visible from the surface slot 0x1BCC (mask 0x1).
        /// </summary>
        void CollectPortalSlots(Camera camera, HashSet<int> result)
        {
            if (session == null || session.Track == null || _currentSlot == 0) return;
            var visited = new HashSet<int> { _currentSlot };
            CollectPortalSlots(session.Track, _currentSlot, new Rect(0f, 0f, 1f, 1f), camera, visited, result, 0);
        }

        void CollectPortalSlots(TrackModel track, int slot, Rect clip, Camera camera, HashSet<int> visited,
                                HashSet<int> result, int depth)
        {
            if (depth >= 32) return;
            IReadOnlyList<TrackPortal> portals = track.PortalsFrom(slot);
            for (int i = 0; i < portals.Count; i++)
            {
                TrackPortal portal = portals[i];
                if (visited.Contains(portal.ToSlot)) continue;
                Rect next;
                if (!TryPortalRect(portal.Corners, camera, clip, out next)) continue;
                visited.Add(portal.ToSlot);
                result.Add(portal.ToSlot);
                CollectPortalSlots(track, portal.ToSlot, next, camera, visited, result, depth + 1);
            }
        }

        static bool TryPortalRect(TrackVector3[] corners, Camera camera, Rect clip, out Rect rect)
        {
            rect = clip;
            if (corners == null || corners.Length < 3) return false;

            Matrix4x4 view = camera.worldToCameraMatrix;
            Matrix4x4 projection = camera.projectionMatrix;
            // Keep portals at (or a hair behind) the camera plane as well: the slot bounds overlap
            // just past the portal, and clipping at the render near plane made the tunnel vanish
            // for the last frames of the approach and for the exact slot hand-over frame.
            const float near = 0.02f;
            int n = corners.Length;
            var points = new Vector3[n];
            bool anyFront = false;
            for (int i = 0; i < n; i++)
            {
                TrackVector3 corner = corners[i];
                Vector3 viewPoint = view.MultiplyPoint3x4(new Vector3(corner.X, corner.Y, corner.Z));
                points[i] = viewPoint;
                if (viewPoint.z <= near) anyFront = true;
            }
            if (!anyFront) return false;

            var clipped = new List<Vector3>(n + 1);
            for (int i = 0; i < n; i++)
            {
                Vector3 a = points[i];
                Vector3 b = points[(i + 1) % n];
                bool aIn = a.z <= near;
                bool bIn = b.z <= near;
                if (aIn) clipped.Add(a);
                if (aIn != bIn)
                {
                    float t = (near - a.z) / (b.z - a.z);
                    clipped.Add(a + (b - a) * t);
                }
            }
            if (clipped.Count < 3) return false;

            float minX = float.MaxValue, minY = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue;
            bool anyProjected = false;
            for (int i = 0; i < clipped.Count; i++)
            {
                Vector3 p = clipped[i];
                Vector3 projected = new Vector3(p.x, p.y, Mathf.Min(p.z, -0.0001f));
                Vector4 c = projection * new Vector4(projected.x, projected.y, projected.z, 1f);
                if (Mathf.Abs(c.w) < 1e-6f) continue;
                float vx = (c.x / c.w + 1f) * 0.5f;
                float vy = (c.y / c.w + 1f) * 0.5f;
                if (vx < minX) minX = vx;
                if (vx > maxX) maxX = vx;
                if (vy < minY) minY = vy;
                if (vy > maxY) maxY = vy;
                anyProjected = true;
            }
            if (!anyProjected) return false;
            float x0 = Mathf.Max(Mathf.Max(minX, clip.xMin), 0f);
            float y0 = Mathf.Max(Mathf.Max(minY, clip.yMin), 0f);
            float x1 = Mathf.Min(Mathf.Min(maxX, clip.xMax), 1f);
            float y1 = Mathf.Min(Mathf.Min(maxY, clip.yMax), 1f);
            if (x1 <= x0 || y1 <= y0) return false;
            rect = Rect.MinMaxRect(x0, y0, x1, y1);
            return true;
        }

        void ClearShapeFog()
        {
            if (!_shapeFogApplied && _shapeRenderers.Count == 0) return;
            for (int i = 0; i < _shapeRenderers.Count; i++)
                if (_shapeRenderers[i].Renderer != null)
                    _shapeRenderers[i].Renderer.SetPropertyBlock(null);
            _shapeRenderers.Clear();
            _shapeFogApplied = false;
            _shapeRefresh = 0;
        }

        void EnsureShapeTexture(int count)
        {
            int width = Mathf.NextPowerOfTwo(Mathf.Max(1, count));
            if (width > 16384) width = 16384;
            if (_shapeTexture != null && _shapeWidth == width) return;
            if (_shapeTexture != null)
            {
                if (Application.isPlaying) Destroy(_shapeTexture);
                else DestroyImmediate(_shapeTexture);
            }
            _shapeWidth = width;
            _shapeColors = new Color[width];
            _shapeTexture = new Texture2D(width, 1, TextureFormat.RGBAFloat, false, true)
            {
                name = "Slip shape fog",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            for (int i = 0; i < width; i++) _shapeColors[i] = new Color(0f, 0f, 0f, 1f);
            _shapeTexture.SetPixelData(_shapeColors, 0);
            _shapeTexture.Apply(false, false);
        }

        void RebuildShapeFog()
        {
            for (int i = 0; i < _shapeRenderers.Count; i++)
                if (_shapeRenderers[i].Renderer != null)
                    _shapeRenderers[i].Renderer.SetPropertyBlock(null);
            _shapeRenderers.Clear();

            var renderers = FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            int total = 0;
            for (int r = 0; r < renderers.Length; r++)
            {
                MeshRenderer renderer = renderers[r];
                if (renderer == null) continue;
                Material[] materials = renderer.sharedMaterials;
                bool ship = false;
                for (int m = 0; m < materials.Length; m++)
                    if (materials[m] != null && materials[m].HasProperty("_ShipLit") &&
                        materials[m].GetFloat("_ShipLit") > 0.5f) { ship = true; break; }
                if (!ship) continue;

                MeshFilter filter = renderer.GetComponent<MeshFilter>();
                Mesh mesh = filter != null ? filter.sharedMesh : null;
                if (mesh == null) continue;
                int vertexCount = mesh.vertexCount;
                Vector2[] uv3 = mesh.uv3;
                if (vertexCount == 0 || uv3 == null || uv3.Length != vertexCount) continue;

                Vector3[] vertices = mesh.vertices;
                int[] faces = new int[vertexCount];
                int maxFace = -1;
                for (int v = 0; v < vertexCount; v++)
                {
                    int face = Mathf.RoundToInt(uv3[v].x);
                    faces[v] = face;
                    if (face > maxFace) maxFace = face;
                }
                if (maxFace < 0) continue;
                int faceCount = maxFace + 1;
                if (total + faceCount > 16384) continue;

                _shapeRenderers.Add(new ShapeFogEntry
                {
                    Renderer = renderer,
                    Vertices = vertices,
                    Faces = faces,
                    FaceCount = faceCount,
                    Offset = total,
                    MinDepths = new float[faceCount],
                    Block = new MaterialPropertyBlock(),
                });
                total += faceCount;
            }

            EnsureShapeTexture(total);
            for (int i = 0; i < _shapeRenderers.Count; i++)
            {
                ShapeFogEntry entry = _shapeRenderers[i];
                entry.Block.SetFloat("_UseShapeFog", 1f);
                entry.Block.SetFloat("_SlipShapeOffset", entry.Offset);
                entry.Renderer.SetPropertyBlock(entry.Block);
            }
            _shapeRefresh = 30;
            if (_shapeRenderers.Count > 0) _shapeFogApplied = true;
        }

        void UpdateShapeFog(Camera camera)
        {
            if (!Underwater || camera == null) return;
            if (_shapeRefresh <= 0) RebuildShapeFog();
            else _shapeRefresh--;
            if (_shapeTexture == null || _shapeColors == null) return;

            var worldToCamera = camera.worldToCameraMatrix;
            for (int e = 0; e < _shapeRenderers.Count; e++)
            {
                ShapeFogEntry entry = _shapeRenderers[e];
                float[] min = entry.MinDepths;
                for (int f = 0; f < min.Length; f++) min[f] = float.MaxValue;
                if (entry.Renderer != null)
                {
                    Matrix4x4 matrix = entry.Renderer.transform.localToWorldMatrix;
                    for (int v = 0; v < entry.Vertices.Length; v++)
                    {
                        Vector3 world = matrix.MultiplyPoint3x4(entry.Vertices[v]);
                        Vector3 view = worldToCamera.MultiplyPoint3x4(world);
                        float depth = -view.z;
                        int face = entry.Faces[v];
                        if (depth < min[face]) min[face] = depth;
                    }
                }
                for (int f = 0; f < min.Length; f++)
                {
                    float factor = min[f] == float.MaxValue ? 0f : UnderwaterFog.Factor(min[f]);
                    _shapeColors[entry.Offset + f] = new Color(factor, 0f, 0f, 1f);
                }
            }
            _shapeTexture.SetPixelData(_shapeColors, 0);
            _shapeTexture.Apply(false, false);
            Shader.SetGlobalTexture("_SlipShapeData", _shapeTexture);
            Shader.SetGlobalFloat("_SlipShapeWidth", Mathf.Max(1, _shapeWidth));
        }

        void UpdateCamera()
        {
            if (Underwater)
            {
                viewCamera.clearFlags = CameraClearFlags.SolidColor;
                viewCamera.backgroundColor = UnderwaterColor;
                viewCamera.farClipPlane = UnderwaterFog.FarClipWorld;
            }
            else
            {
                RestoreCamera();
            }
        }
    }
}
