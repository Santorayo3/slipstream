// The craft in the Best Drivers row's 3D window - FUN_000427BE's last stamp (0x428D7..0x42921).
//
// Each row stamps BEST3DBK at (207, 1) and then hands that window to the 3D library:
//
//   FUN_00018B71(207, 1, 254, 44, 230, 22)      the window (207, 1)-(254, 44) and its projection
//                                               centre (230, 22); focal [0x18108] = 0x100
//   FUN_00025D5C(0, 0, 0xF7D0, 0, 0, 0xF7D0)    the object placed 63440 distance units down the view
//                                               axis
//   FUN_00025D80(RACER<vehicle>.SHP, 0x42020)   the craft drawn through the screen's shared basis
//   FUN_0002C9D8                                the 3D pass closed
//
// RACER0..9.SHP are the same craft meshes the race and the View panel draw (1/64-pool-word meshes,
// ShipMeshHydrator; materials from CARS.MAT), with the screen's own palette - BESTBACK.SPR's block,
// which FUN_0004256A uploads before the first row is built.  The attitude is the screen's 0x42020
// (FUN_0004292A turns it every frame): the same in all three windows.
//
// The window is 48x44 original pixels; the render texture is them at RenderScale x (Tier B: the
// resolution is a free choice, the window, the projection and the depth are the original's).
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Best drivers craft view")]
    public sealed class BestDriversModelView : MonoBehaviour
    {
        /// <summary>Render texture pixels per original pixel (Tier B: the resolution is a free choice).</summary>
        public const int RenderScale = 4;

        /// <summary>The window FUN_00018B71 is handed: (207, 1)-(254, 44) inclusive.</summary>
        public const int WindowLeft = 207;
        public const int WindowTop = 1;
        public const int WindowRight = 254;
        public const int WindowBottom = 44;
        public const int CentreX = 230;
        public const int CentreY = 22;
        public const int FocalPixels = 0x100;

        /// <summary>0xF7D0: the distance FUN_00025D5C places every craft at, down the view axis.</summary>
        public const int DepthUnits = 0xF7D0;

        public static int WindowWidth => WindowRight - WindowLeft + 1;
        public static int WindowHeight => WindowBottom - WindowTop + 1;

        public const string MeshFormat = "racer{0}.shp";
        public const string MaterialId = "cars.mat";
        public const string FallbackPalette = "norway.pal";

        /// <summary>
        /// The first of the layers the three windows use - one per window, because all three crafts sit
        /// at the same depth down their own view axis: a camera that culled a shared layer would see
        /// all three meshes stacked and draw the same picture in every window (measured: three
        /// windows, one hash).  Layers 28..30 are unused.
        /// </summary>
        public const int FirstModelLayer = 28;
        const int ModelSlots = 3;

        int _slot;

        /// <summary>Which window this is (0..2): picks its layer, so only its own camera draws it.</summary>
        public int Slot
        {
            get => _slot;
            set => _slot = Mathf.Clamp(value, 0, ModelSlots - 1);
        }

        /// <summary>The layer this window's craft and camera live on.</summary>
        public int ModelLayer => FirstModelLayer + _slot;

        const float Near = 1f;
        const float Far = 20000f;

        /// <summary>
        /// Where the window's camera and craft live in the world.  11_Menus' orthographic Main Camera
        /// culls every layer with a 1000-unit far plane, so a craft left at the origin - 991 units down
        /// the view axis - would be drawn by it too (behind the overlay canvas).  Far below it, only
        /// this window's own camera sees the craft.
        /// </summary>
        static readonly Vector3 RigOffset = new Vector3(0f, -10000f, 0f);

        /// <summary>A `.SHP` vertex is 1/64 of a `.TRC` pool word (VehicleModelView's own rule).</summary>
        const float MeshUnitsPerDistanceUnit = 1f / 64f;

        Camera _camera;
        RenderTexture _texture;
        GameObject _root;
        Transform _model;

        public Camera Camera => _camera;
        public RenderTexture Texture => _texture;
        public bool Visible { get; private set; }

        /// <summary>The craft in the window (0..9), or -1 while none is shown.</summary>
        public int Vehicle { get; private set; } = -1;

        /// <summary>Why the last craft could not be built; null when it could.</summary>
        public string Problem { get; private set; }

        /// <summary>The mesh id of vehicle <paramref name="vehicle"/>: the table at 0x4200C.</summary>
        public static string MeshId(int vehicle) => string.Format(MeshFormat, Mathf.Clamp(vehicle, 0, 9));

        /// <summary>
        /// Shows RACER&lt;vehicle&gt;.SHP with the screen's palette in the window.  A vehicle already
        /// loaded is kept (the mesh is not rebuilt on every refresh).
        /// </summary>
        public bool Show(int vehicle, PaletteFile palette)
        {
            vehicle = Mathf.Clamp(vehicle, 0, 9);
            if (Vehicle == vehicle && _model != null) return true;

            ReleaseModel();
            EnsureCamera();
            EnsureRoot();

            string mesh = MeshId(vehicle);
            var go = new GameObject(mesh);
            go.layer = ModelLayer;
            go.transform.SetParent(_root.transform, false);
            // 0x25D5C: the object sits on the view axis, 63440 distance units in
            go.transform.localPosition = new Vector3(0f, 0f, DepthUnits * MeshUnitsPerDistanceUnit);
            go.transform.localRotation = Quaternion.identity;

            var hydrator = go.AddComponent<ShipMeshHydrator>();
            hydrator.ForceRuntimePath = true;
            hydrator.PaletteOverride = palette;
            hydrator.Configure(mesh, MaterialId, FallbackPalette);
            hydrator.LoadContentAsync().GetAwaiter().GetResult();

            if (hydrator.LastProblem != null || hydrator.BuiltMesh == null)
            {
                Problem = mesh + " did not assemble" +
                          (hydrator.LastProblem != null ? ": " + hydrator.LastProblem
                                                        : ": the archive carries no mesh");
                Discard(go);
                Vehicle = -1;
                return false;
            }

            Problem = null;
            Vehicle = vehicle;
            _model = go.transform;
            return true;
        }

        /// <summary>The screen's shared basis (0x42020) as the craft's attitude in the window.</summary>
        public void SetOrientation(Quaternion rotation)
        {
            if (_model != null) _model.localRotation = rotation;
        }

        public void SetVisible(bool visible)
        {
            Visible = visible && _model != null;
            if (_camera != null) _camera.enabled = Visible;
        }

        void EnsureRoot()
        {
            if (_root != null) return;
            _root = new GameObject("Best drivers craft");
            _root.transform.SetParent(null, false);
            _root.transform.position = RigOffset;
            _root.transform.rotation = Quaternion.identity;

            // Slipstream/PaletteTexturedLit is a ForwardBase pass, so the craft's textured materials
            // render black without a light.  Direction and strength are a Tier B choice, as they are
            // for TrackGlobeView's own globe.
            var lightObject = new GameObject("Craft light");
            lightObject.transform.SetParent(_root.transform, false);
            lightObject.transform.rotation = Quaternion.Euler(40f, 150f, 0f);
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = Color.white;
            light.intensity = 1.15f;
            light.shadows = LightShadows.None;
        }

        void EnsureCamera()
        {
            int width = WindowWidth * RenderScale;
            int height = WindowHeight * RenderScale;
            if (_texture == null || _texture.width != width || _texture.height != height)
            {
                if (_texture != null) Discard(_texture);
                _texture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
                {
                    name = "best drivers craft",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    antiAliasing = Mathf.Max(1, QualitySettings.antiAliasing),
                };
            }

            if (_camera == null)
            {
                var go = new GameObject("Best drivers craft camera");
                go.transform.SetParent(null, false);
                _camera = go.AddComponent<Camera>();
                _camera.clearFlags = CameraClearFlags.SolidColor;
                _camera.backgroundColor = new Color(0f, 0f, 0f, 0f);   // BEST3DBK shows through
                _camera.allowHDR = false;
                _camera.allowMSAA = true;
                _camera.useOcclusionCulling = false;
                _camera.nearClipPlane = Near;
                _camera.farClipPlane = Far;
                _camera.cullingMask = 1 << ModelLayer;
            }

            _camera.transform.position = RigOffset;
            _camera.transform.rotation = Quaternion.identity;
            _camera.enabled = true;
            _camera.targetTexture = _texture;
            UpdateProjection();
        }

        /// <summary>
        /// 0x1CB9B's projection <c>screenX = centreX + x * focal / depth</c> and
        /// <c>screenY = centreY - y * focal / depth</c>, written out as a matrix: the centre (230, 22)
        /// is not the window's own middle (230.5, 22.5), which a Unity field of view cannot express.
        /// The window's pixels run from its left/top edge, so the offsets are 23 and 21 of 48 x 44.
        /// </summary>
        void UpdateProjection()
        {
            float focal = FocalPixels;
            float columns = WindowWidth;
            float rows = WindowHeight;
            float centreX = CentreX - WindowLeft;
            float centreY = CentreY - WindowTop;

            var projection = new Matrix4x4();
            projection[0, 0] = 2f * focal / columns;
            // a point on the axis lands at the centre: ndcX = 2 * centreX / columns - 1
            projection[0, 2] = 1f - 2f * centreX / columns;
            projection[1, 1] = 2f * focal / rows;
            // ndcY = 1 - 2 * centreY / rows for a point on the axis (Unity's y is up, the screen's down)
            projection[1, 2] = 2f * centreY / rows - 1f;
            projection[2, 2] = -(Far + Near) / (Far - Near);
            projection[2, 3] = -2f * Far * Near / (Far - Near);
            projection[3, 2] = -1f;
            _camera.projectionMatrix = projection;
        }

        void ReleaseModel()
        {
            if (_model != null) Discard(_model.gameObject);
            _model = null;
            Vehicle = -1;
        }

        void OnDestroy()
        {
            if (_root != null) Discard(_root);
            if (_camera != null) Discard(_camera.gameObject);
            if (_texture != null) Discard(_texture);
            _root = null;
            _camera = null;
            _texture = null;
            _model = null;
        }

        static void Discard(Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) Destroy(value);
            else DestroyImmediate(value);
        }
    }
}
