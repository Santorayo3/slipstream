// Water planar reflection - **experiment** (Tier B presentation, docs/unity-plan.md).
//
// The river is a surface the original draws as a flat textured panel (`PaletteTexturedLit`),
// the same one-sided paint as the rest of the track.  This is a free presentation choice, not a
// transcription: a second camera renders the race view mirrored across the river's plane into
// a half-resolution texture, and the water material samples it through the pixel's screen
// position.  Because a point on the mirror plane projects to the same pixel in the main camera
// and in the mirrored one, the pixel-aligned lookup is exact for every panel on that plane.
//
// What the experiment relies on, measured from the shipped track data:
//   * the river/crater water is horizontal (`normalY = 1.0` on the water panels) and lies on one
//     plane - CAN at y = 16.0 (35 of 38 panels; 3 at 16.70 in the raised section), AMAZON at
//     y = 0, NORWAY at y = 0 (one vertical waterfall panel shares the water material and is
//     dropped by the shader's horizontal mask), LONDON at y = 23.71 (28 panels; the one sewer
//     panel at 18.64 belongs to its own material, which is left plain because it is off this
//     plane) and HAWAII's volcano crater at y = 18.10 (one horizontal `Water Crater` panel).
//     Groups whose panels are not on the track's plane keep `_WaterReflection` off;
//   * the track sits above the water, so the mirrored eye is below the plane and the mirror pass
//     must cut away everything below the plane in the track shaders (`_SlipWaterClip`);
//   * the water material's own panels are discarded from the mirror pass, because the panel is
//     double-sided and would otherwise cover the whole reflection.
//
// The shader hook is `_WaterReflection` (set by `TrackMaterialBuilder` for the water groups of
// the five tracks below); with it off this component and the shader change do nothing.
// The Configuration screen's Detail / Reflections row (`ConfigurationSettings.reflections`) turns
// the mirror pass on and off live: `ReflectionActive` reads it every frame.
using System.Collections.Generic;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Water reflection (experiment)")]
    [DefaultExecutionOrder(200)] // after RaceCamera (0), RaceClouds (100) and RaceAtmosphere (110)
    [DisallowMultipleComponent]
    public sealed class WaterReflection : MonoBehaviour
    {
        /// <summary>The tracks this experiment is enabled on (the ones with a flat water plane).</summary>
        public static readonly string[] EnabledTracks = { "CAN", "AMAZON", "LONDON", "NORWAY", "HAWAII" };

        public const float DefaultStrength = 0.85f;
        public const float DefaultDistortion = 0.003f;
        public const float DefaultResolutionScale = 0.5f;

        /// <summary>A water group further than this from the track's plane keeps the plain material.</summary>
        public const float WaterPlaneTolerance = 1f;

        /// <summary>The 2.14 normal-Y threshold that counts as a horizontal water surface.</summary>
        public const int HorizontalNormalY = 8192;

        /// <summary>The reflection is tinted a little blue so it sits in the river's colour family.</summary>
        public static readonly Color DefaultTint = new Color(0.82f, 0.92f, 1f, 1f);

        static readonly int ReflectionTextureId = Shader.PropertyToID("_SlipWaterReflectionTex");
        static readonly int PlaneYId = Shader.PropertyToID("_SlipWaterPlaneY");
        static readonly int ClipId = Shader.PropertyToID("_SlipWaterClip");
        static readonly int ActiveId = Shader.PropertyToID("_SlipWaterReflectionActive");

        [Tooltip("The track being drawn; the river plane is computed from its built panels.")]
        [SerializeField] TrackMeshHydrator trackObject;

        [Tooltip("Another game camera this track's mirror pass serves (the track preview's view camera).")]
        [SerializeField] Camera viewCamera;

        [Tooltip("Height of the mirror camera's render texture, as a fraction of the view.")]
        [SerializeField, Range(0.25f, 1f)] float resolutionScale = DefaultResolutionScale;

        [Tooltip("Off keeps the component mounted but renders no mirror pass.")]
        [SerializeField] bool reflectionEnabled = true;

        Camera _mirrorCamera;
        GameObject _mirrorObject;
        readonly Dictionary<Camera, RenderTexture> _textures = new Dictionary<Camera, RenderTexture>();

        bool _hasPlane;
        float _planeY;
        string _planeAsset = "";
        TrackMeshResult _planeBuilt;
        bool _subscribed;

        /// <summary>True when the mirror pass has a plane, is mounted and the Configuration panel's Reflections row is On.</summary>
        public bool ReflectionActive => _hasPlane && reflectionEnabled && ReflectionsEnabled;

        /// <summary>The Configuration panel's Detail / Reflections setting (On by default).</summary>
        public static bool ReflectionsEnabled
        {
            get
            {
                ConfigurationSettings settings = ConfigurationSettings.EnsureLoaded();
                return settings == null || settings.reflections;
            }
        }

        /// <summary>The river plane height the mirror pass uses (world units, +Y normal).</summary>
        public float PlaneY => _planeY;

        /// <summary>How many mirror renders this component has made (diagnostics and tests).</summary>
        public int RenderCount { get; private set; }

        public TrackMeshHydrator TrackObject
        {
            get => trackObject;
            set => trackObject = value;
        }

        /// <summary>
        /// A second game camera whose view of this track is reflected (the preview camera), in
        /// addition to the scene's Main Camera and the cameras carrying <see cref="RaceCamera"/>.
        /// </summary>
        public Camera ViewCamera
        {
            get => viewCamera;
            set => viewCamera = value;
        }

        /// <summary>The river surface's mirror plane: the median of the water panels' centroid heights.</summary>
        public static bool TryFindWaterPlane(TrackMeshResult built, MaterialFile materials, out float planeY)
        {
            planeY = 0f;
            if (built == null || materials == null) return false;
            IReadOnlyList<TrackPanelInstance> panels = built.PanelInstances;
            if (panels == null || panels.Count == 0) return false;
            var heights = new List<float>();
            for (int i = 0; i < panels.Count; i++)
            {
                TrackPanelInstance panel = panels[i];
                if (panel.Corners == null || panel.Corners.Count == 0) continue;
                // a vertical waterfall panel is not part of the river's plane
                if (panel.NormalY < HorizontalNormalY) continue;
                if (!IsWaterMaterial(MaterialName(materials, panel.MaterialIndex))) continue;
                float sum = 0f;
                for (int c = 0; c < panel.Corners.Count; c++) sum += panel.Corners[c].y;
                heights.Add(sum / panel.Corners.Count);
            }
            if (heights.Count == 0) return false;
            heights.Sort();
            planeY = heights[heights.Count / 2];
            return true;
        }

        /// <summary>True for the `.MAT` records that are the river/water surface (`WaterTRRF`, ...).</summary>
        public static bool IsWaterMaterial(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.IndexOf("Water", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("River", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>True when a track name/id (\"CAN\", \"can.trd\") is one of the enabled tracks.</summary>
        public static bool IsEnabledTrack(string trackName)
        {
            if (string.IsNullOrEmpty(trackName)) return false;
            string name = trackName.Trim();
            int dot = name.IndexOf('.');
            if (dot >= 0) name = name.Substring(0, dot);
            for (int i = 0; i < EnabledTracks.Length; i++)
                if (string.Equals(name, EnabledTracks[i], System.StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static string MaterialName(MaterialFile materials, int index)
        {
            if (materials == null || index < 0 || index >= materials.Count) return null;
            return materials.Materials[index].Name;
        }

        void OnEnable()
        {
            // the race boots with this track object, so the plane is computed lazily once the
            // hydrator's asynchronous build has filled Built
            EnsureSubscribed();
        }

        void LateUpdate()
        {
            EnsureSubscribed();
            RefreshPlane();
            if (!ReflectionActive) DeactivateGlobals();
        }

        void OnDisable()
        {
            if (_subscribed)
            {
                Camera.onPreRender -= OnCameraPreRender;
                _subscribed = false;
            }
            DeactivateGlobals();
            ReleaseMirror();
        }

        void OnDestroy() => ReleaseMirror();

        void EnsureSubscribed()
        {
            if (_subscribed) return;
            Camera.onPreRender += OnCameraPreRender;
            _subscribed = true;
        }

        void RefreshPlane()
        {
            if (trackObject == null) trackObject = GetComponent<TrackMeshHydrator>();
            if (trackObject == null)
            {
                _hasPlane = false;
                return;
            }
            TrackMeshResult built = trackObject.Built;
            if (built == null || trackObject.Materials == null)
            {
                _hasPlane = false;
                return;
            }
            string asset = trackObject.AssetId ?? "";
            if (ReferenceEquals(built, _planeBuilt) && asset == _planeAsset) return;

            _planeBuilt = built;
            _planeAsset = asset;
            _hasPlane = IsEnabledTrack(asset) &&
                        TryFindWaterPlane(built, trackObject.Materials, out _planeY);
            ApplyMaterialPlanes(built);
        }

        /// <summary>
        /// Turns `_WaterReflection` on only for the water groups whose horizontal panels lie on the
        /// track's plane; a water group on another level (LONDON's sewer) keeps the plain material.
        /// </summary>
        void ApplyMaterialPlanes(TrackMeshResult built)
        {
            if (trackObject == null || built == null) return;
            MeshRenderer renderer = trackObject.GetComponent<MeshRenderer>();
            IReadOnlyList<TrackMeshGroup> groups = trackObject.Groups;
            MaterialFile materials = trackObject.Materials;
            if (renderer == null || groups == null || materials == null) return;
            Material[] shared = renderer.sharedMaterials;
            if (shared == null) return;

            var heights = new Dictionary<int, List<float>>();
            IReadOnlyList<TrackPanelInstance> panels = built.PanelInstances;
            for (int i = 0; i < panels.Count; i++)
            {
                TrackPanelInstance panel = panels[i];
                if (panel.Corners == null || panel.Corners.Count == 0) continue;
                if (panel.NormalY < HorizontalNormalY) continue;
                if (!IsWaterMaterial(MaterialName(materials, panel.MaterialIndex))) continue;
                float sum = 0f;
                for (int c = 0; c < panel.Corners.Count; c++) sum += panel.Corners[c].y;
                List<float> list;
                if (!heights.TryGetValue(panel.MaterialIndex, out list))
                    heights[panel.MaterialIndex] = list = new List<float>();
                list.Add(sum / panel.Corners.Count);
            }

            for (int g = 0; g < shared.Length && g < groups.Count; g++)
            {
                Material material = shared[g];
                TrackMeshGroup group = groups[g];
                if (material == null || group == null || !IsWaterMaterial(group.MaterialName)) continue;
                if (!material.HasProperty("_WaterReflection")) continue;
                bool enable = false;
                if (_hasPlane)
                {
                    List<float> list;
                    if (heights.TryGetValue(group.MaterialIndex, out list) && list.Count > 0)
                    {
                        list.Sort();
                        enable = Mathf.Abs(list[list.Count / 2] - _planeY) <= WaterPlaneTolerance;
                    }
                }
                material.SetFloat("_WaterReflection", enable ? 1f : 0f);
            }
        }

        void OnCameraPreRender(Camera cam)
        {
            if (!isActiveAndEnabled || !ReflectionActive || cam == null) return;
            if (_mirrorCamera != null && cam == _mirrorCamera) return;
            if (!IsRaceViewCamera(cam) && cam != viewCamera)
            {
                // a camera that is not this track's view (the rear-view mirror, another view)
                // draws the water with its plain material rather than the previous reflection
                Shader.SetGlobalFloat(ActiveId, 0f);
                return;
            }
            RenderFor(cam);
        }

        static bool IsRaceViewCamera(Camera cam)
        {
            if (cam == null || !cam.isActiveAndEnabled || cam.cameraType != CameraType.Game) return false;
            // the scene's Main Camera is tagged, and the split screen's second view carries RaceCamera
            if (cam.CompareTag("MainCamera")) return true;
            RaceCamera raceCamera = cam.GetComponent<RaceCamera>();
            return raceCamera != null && raceCamera.enabled;
        }

        void RenderFor(Camera cam)
        {
            EnsureMirrorCamera();
            if (_mirrorCamera == null) return;

            int width = Mathf.Max(64, Mathf.RoundToInt(cam.pixelWidth * resolutionScale));
            int height = Mathf.Max(64, Mathf.RoundToInt(cam.pixelHeight * resolutionScale));
            RenderTexture target = TextureFor(cam, width, height);
            if (target == null) return;

            // Mirror the camera across the horizontal river plane.  The view matrix is the main
            // camera's own multiplied by the reflection matrix: that is the reflected camera's
            // true view (and it is left-handed, hence the culling flip below), and a point on the
            // plane therefore lands on the same pixel in both cameras.
            _mirrorCamera.CopyFrom(cam);
            _mirrorCamera.enabled = false;
            _mirrorCamera.targetTexture = target;
            _mirrorCamera.rect = new Rect(0f, 0f, 1f, 1f);
            _mirrorCamera.depth = cam.depth - 1f;
            _mirrorCamera.useOcclusionCulling = false;
            _mirrorCamera.allowMSAA = false;

            Vector3 position = cam.transform.position;
            Vector3 forward = cam.transform.forward;
            Vector3 up = cam.transform.up;
            var mirroredPosition = new Vector3(position.x, 2f * _planeY - position.y, position.z);
            var mirroredForward = new Vector3(forward.x, -forward.y, forward.z);
            var mirroredUp = new Vector3(up.x, -up.y, up.z);
            _mirrorCamera.transform.SetPositionAndRotation(
                mirroredPosition, Quaternion.LookRotation(mirroredForward, mirroredUp));

            var reflection = Matrix4x4.identity;
            reflection.m11 = -1f;
            reflection.m13 = 2f * _planeY;
            _mirrorCamera.worldToCameraMatrix = cam.worldToCameraMatrix * reflection;
            _mirrorCamera.ResetProjectionMatrix();
            _mirrorCamera.aspect = cam.aspect;
            _mirrorCamera.projectionMatrix = cam.projectionMatrix;

            Shader.SetGlobalFloat(PlaneYId, _planeY);
            Shader.SetGlobalFloat(ClipId, 1f);
            Shader.SetGlobalFloat(ActiveId, 0f);

            bool previousCulling = GL.invertCulling;
            GL.invertCulling = true;
            try
            {
                _mirrorCamera.Render();
            }
            finally
            {
                GL.invertCulling = previousCulling;
            }

            Shader.SetGlobalFloat(ClipId, 0f);
            Shader.SetGlobalTexture(ReflectionTextureId, target);
            Shader.SetGlobalFloat(ActiveId, 1f);
            RenderCount++;
        }

        void EnsureMirrorCamera()
        {
            if (_mirrorCamera != null) return;
            _mirrorObject = new GameObject("Water reflection camera");
            _mirrorObject.hideFlags = HideFlags.HideAndDontSave;
            _mirrorObject.transform.SetParent(transform, false);
            _mirrorCamera = _mirrorObject.AddComponent<Camera>();
            _mirrorCamera.enabled = false;
            _mirrorCamera.cameraType = CameraType.Game;
        }

        RenderTexture TextureFor(Camera cam, int width, int height)
        {
            RenderTexture texture;
            if (_textures.TryGetValue(cam, out texture) && texture != null)
            {
                if (texture.width == width && texture.height == height) return texture;
                ReleaseTexture(texture);
                _textures.Remove(cam);
            }
            texture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32,
                                        RenderTextureReadWrite.Default)
            {
                name = "Water reflection",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
                autoGenerateMips = false,
                antiAliasing = 1,
            };
            texture.Create();
            _textures[cam] = texture;
            return texture;
        }

        static void DeactivateGlobals()
        {
            Shader.SetGlobalFloat(ActiveId, 0f);
            Shader.SetGlobalFloat(ClipId, 0f);
        }

        void ReleaseMirror()
        {
            foreach (RenderTexture texture in _textures.Values) ReleaseTexture(texture);
            _textures.Clear();
            if (_mirrorObject != null)
            {
                if (Application.isPlaying) Destroy(_mirrorObject);
                else DestroyImmediate(_mirrorObject);
                _mirrorObject = null;
                _mirrorCamera = null;
            }
        }

        void ReleaseTexture(RenderTexture texture)
        {
            if (texture == null) return;
            texture.Release();
            if (Application.isPlaying) Destroy(texture);
            else DestroyImmediate(texture);
        }
    }
}
