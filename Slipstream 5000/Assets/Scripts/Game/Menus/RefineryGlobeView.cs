// The 3D globe in the Software Refinery screen (FUN_00056766, 0x569C4-0x569F4).
//
// GLOBE.SHP with SPDTEST.MAT (Earth1..4 all texture SOFTLOGO.SPR) is drawn at (0, 0, depth)
// with the projection's centre at (0x104, 0x28) = (260, 40) and focal 0x100.  The depth comes
// from the 70 Hz tween 0x29BA8(0xC8, 0x4074, 0x15E, 0), clamped to 0x898; the object matrix is
// turned by the two incremental steps FUN_00022EB1/0x22B40, and [0x56AE8] sets the texture's
// vertical scroll through FUN_0002D91A: its row table starts at row scroll and wraps back to
// row 0, which is a V offset of -scroll/height on the picture (V repeats, U stays clamped).
// The camera renders into a transparent texture the refinery canvas lays over SOFTLOGO.SPR;
// the 3D objects sit outside the canvas's scale.
using System.Collections.Generic;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Refinery globe view")]
    public sealed class RefineryGlobeView : MonoBehaviour
    {
        /// <summary>Render texture pixels per original pixel (Tier B: the resolution is a free choice).</summary>
        public const int RenderScale = 4;

        const float Near = 1f;
        const float Far = 20000f;
        const float MeshUnitsPerDistanceUnit = 1f / 64f;

        Camera _camera;
        RenderTexture _texture;
        GameObject _root;
        Transform _globe;
        readonly List<Material> _scrollMaterials = new List<Material>();
        int _scrollHeight;

        readonly RefineryScreen.Rotation _rotation = new RefineryScreen.Rotation();
        readonly RefineryScreen.Tween _tween = new RefineryScreen.Tween();
        readonly RefineryScreen.RetraceClock _clock = new RefineryScreen.RetraceClock();

        public Camera Camera => _camera;
        public RenderTexture Texture => _texture;
        public bool Ready { get; private set; }
        public bool Visible { get; private set; }
        public string Problem { get; private set; }
        public Quaternion Orientation { get; private set; } = Quaternion.identity;
        public float Depth => _tween.Depth;
        public float TweenValue => _tween.Value;
        public int TextureAngle => _rotation.TextureAngle;
        public int ScrollRows => RefineryScreen.TextureScrollRows(_rotation.TextureAngle, _scrollHeight);

        public bool SetUp(PaletteFile palette)
        {
            Ready = false;
            Problem = null;
            if (palette == null)
            {
                Problem = "the refinery globe has no palette";
                return false;
            }
            if (!ContentRuntime.Ready && !ContentPreview.EnsureStarted(null))
            {
                Problem = "no content source is open for the refinery globe";
                return false;
            }

            EnsureCamera();
            _root = new GameObject("Refinery Globe");
            _root.transform.SetParent(null, false);

            _globe = MakeObject("GLOBE", RefineryScreen.MeshId, RefineryScreen.MaterialId, palette);
            if (_globe == null) return false;

            // the 3D pass lights itself, the same way TrackGlobeView does
            var lightObject = new GameObject("Refinery globe light");
            lightObject.transform.SetParent(_root.transform, false);
            lightObject.transform.rotation = Quaternion.Euler(40f, 150f, 0f);
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = Color.white;
            light.intensity = 1.15f;
            light.shadows = LightShadows.None;

            Visible = true;
            Ready = true;
            Show(0f);
            return true;
        }

        Transform MakeObject(string name, string meshId, string materialId, PaletteFile palette)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root.transform, false);

            var hydrator = go.AddComponent<ShipMeshHydrator>();
            hydrator.ForceRuntimePath = true;
            hydrator.PaletteOverride = palette;
            hydrator.Configure(meshId, materialId, TrackGlobeView.TrackFallbackPalette);
            hydrator.LoadContentAsync().GetAwaiter().GetResult();

            if (hydrator.LastProblem != null || hydrator.BuiltMesh == null)
            {
                Problem = name + " did not assemble: " +
                          (hydrator.LastProblem != null ? hydrator.LastProblem.ToString()
                                                        : "no mesh in " + meshId);
                return null;
            }

            var renderer = go.GetComponent<MeshRenderer>();
            if (renderer != null)
            {
                foreach (var material in renderer.sharedMaterials)
                {
                    if (material == null || !material.HasProperty("_MainTex")) continue;
                    var texture = material.GetTexture("_MainTex") as Texture2D;
                    if (texture == null) continue;
                    // PaletteLit's _MainTex is the 256x1 palette LUT; only the picture materials scroll.
                    if (texture.height <= 1) continue;
                    // FUN_0002D91A wraps the picture's rows; Repeat on V lets the material's offset scroll them.
                    texture.wrapModeU = TextureWrapMode.Clamp;
                    texture.wrapModeV = TextureWrapMode.Repeat;
                    if (_scrollHeight == 0) _scrollHeight = texture.height;
                    _scrollMaterials.Add(material);
                    material.SetFloat("_Ambient", 1f);
                }
            }

            return go.transform;
        }

        /// <summary>One rendered frame: run the original 70 Hz frames it covers, then show the result.</summary>
        public void Show(float deltaSeconds)
        {
            if (!Ready || _globe == null) return;
            _clock.AddTime(deltaSeconds);
            while (_clock.TryStep(out int deltaMs))
            {
                _rotation.Advance(deltaMs);
                _tween.AdvanceTick();
            }

            _globe.localPosition = new Vector3(0f, 0f, _tween.Depth * MeshUnitsPerDistanceUnit);
            var matrix = _rotation.ToUnityMatrix();
            Orientation = matrix.rotation;
            _globe.localRotation = Orientation;

            if (_scrollHeight <= 0) return;
            int rows = RefineryScreen.TextureScrollRows(_rotation.TextureAngle, _scrollHeight);
            var offset = new Vector2(0f, -(float)rows / _scrollHeight);
            for (int i = 0; i < _scrollMaterials.Count; i++)
                _scrollMaterials[i].SetTextureOffset("_MainTex", offset);
        }

        public void SetVisible(bool visible)
        {
            Visible = visible;
            if (_camera != null) _camera.enabled = visible;
            if (_root != null) _root.SetActive(visible);
        }

        void OnDestroy()
        {
            if (_root != null) Discard(_root);
            if (_camera != null) Discard(_camera.gameObject);
            if (_texture != null) Discard(_texture);
            _texture = null;
        }

        static void Discard(Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) Destroy(value);
            else DestroyImmediate(value);
        }

        void EnsureCamera()
        {
            int width = RefineryScreen.ScreenWidth * RenderScale;
            int height = RefineryScreen.ScreenHeight * RenderScale;
            if (_texture == null || _texture.width != width || _texture.height != height)
            {
                if (_texture != null) Discard(_texture);
                _texture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
                {
                    name = "refinery globe",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    antiAliasing = Mathf.Max(1, QualitySettings.antiAliasing),
                };
            }

            if (_camera == null)
            {
                var go = new GameObject("Refinery globe camera");
                go.transform.SetParent(null, false);
                _camera = go.AddComponent<Camera>();
                _camera.clearFlags = CameraClearFlags.SolidColor;
                _camera.backgroundColor = new Color(0f, 0f, 0f, 0f);
                _camera.allowHDR = false;
                _camera.allowMSAA = true;
                _camera.useOcclusionCulling = false;
                _camera.nearClipPlane = Near;
                _camera.farClipPlane = Far;
                _camera.cullingMask = ~0;
            }

            _camera.transform.position = Vector3.zero;
            _camera.transform.rotation = Quaternion.identity;
            _camera.enabled = true;
            _camera.targetTexture = _texture;
            UpdateProjection();
        }

        void UpdateProjection()
        {
            float focal = RefineryScreen.GlobeFocalPixels;
            float columns = RefineryScreen.ScreenWidth;
            float rows = RefineryScreen.ScreenHeight;
            float centreX = RefineryScreen.GlobeCentreX;
            float centreY = RefineryScreen.GlobeCentreY;

            var projection = new Matrix4x4();
            projection[0, 0] = 2f * focal / columns;
            projection[0, 2] = 1f - 2f * centreX / columns;
            projection[1, 1] = 2f * focal / rows;
            projection[1, 2] = 2f * centreY / rows - 1f;
            projection[2, 2] = -(Far + Near) / (Far - Near);
            projection[2, 3] = -2f * Far * Near / (Far - Near);
            projection[3, 2] = -1f;
            _camera.projectionMatrix = projection;
        }
    }
}
