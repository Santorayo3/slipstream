// The turning model in the View panel - FUN_00046a94's 0x46be9..0x46ee0.
//
// The original loads the craft's `.ART` (racer<n>.art, 0x46be9), makes one object of it, sets the view
// window and the projection centre, and draws it once per frame while it turns:
//
//   0x46c42   FUN_00018b71(0x1f, 0x0e, 0x11f, 0xb7, 0x9f, 0x62 + rowOffset)
//             the 3D window is (31,14)-(287,183) and the *projection centre* is (159, 98 + rowOffset) -
//             the window's own middle would be (159, 98), so the record's -17..-20 rows lift the ship
//   0x46c6e   the spin starts at 0; the yaw [0x46fa8] stays 0 for the whole screen
//   0x46ca4   FUN_00046e7e: the camera's matrix = rotate about X by the record's pitch, then
//             orthonormalise (0x22b40 / 0x23003).  The angle unit is 0x10000 per turn (FUN_000233ad
//             turns it into radians as value * pi/2 / 0x4000), so -0x1000 is -22.5 degrees; craft 7's
//             -0x300 is -16.875 and the matrix FUN_00046e7e leaves at 0x46faa was measured at exactly
//             that (cos 0x3d3e = 0.9569, sin 0x1294 = 0.2903)
//   0x46ca9   FUN_00046dd1 winds the fans and the jet pods off the ping-pong angle [0x46f9e]
//   0x46cba   FUN_00046ee0 places the object at base + matrix * (0, 0, -distance) and draws it
//   0x46eb9   the object's own tick: on message 0x104 it turns the model about Y by
//             (0x4000 * delta) >> 14 - one turn per 16 384 ms.  That is the rotation the screen shows,
//             and it is the object's, not the camera's (measured: the object's matrix at +0x48 is a
//             pure Y rotation - cos 0x3edf / sin 0x0bf4 at one frame, cos 0xc022 / sin 0x0416 later)
//
// The projection is the 3D library's hook 0x1cb9b - <c>screen = centre + v * focal / depth</c> with the
// focal at [0x18108] = 0x100 - so the port writes the projection matrix out by hand: the -20 rows of
// the centre are an off-centre frustum, which a Unity field of view (a centred principal point) cannot
// express.
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Vehicle model view")]
    public sealed class VehicleModelView : MonoBehaviour
    {
        /// <summary>
        /// Render texture pixels per original pixel.  Tier B: the resolution is a free choice, the
        /// geometry, the window and the projection are the original's.
        /// </summary>
        public const int RenderScale = 4;

        const float Near = 1f;
        const float Far = 20000f;

        /// <summary>A `.SHP` vertex is 1/64 of a `.TRC` pool word, and the baked assembly is in pool words.</summary>
        const float MeshUnitsPerDistanceUnit = 1f / 64f;

        /// <summary>The palette id the hydrator reads when no override is given; the View always sets one.</summary>
        public const string ViewFallbackPalette = "norway.pal";

        Camera _camera;
        RenderTexture _texture;
        GameObject _root;
        Transform _model;

        public Camera Camera => _camera;
        public RenderTexture Texture => _texture;
        public bool Visible { get; private set; }

        /// <summary>The model's turn in degrees; 0 when the view opens (0x46c6e).</summary>
        public float Yaw { get; private set; }

        /// <summary>The model's distance from the camera, in the assembled model's own units.</summary>
        public float Distance { get; private set; }

        /// <summary>
        /// Shows <paramref name="model"/>'s assembly with the View panel's palette and starts the turn
        /// from zero.  <paramref name="palette"/> is <c>viewcar&lt;n&gt;.spr</c>'s own block, the DAC the
        /// screen uploads at 0x46b82 - the model's material ramps resolve through it.
        /// </summary>
        public bool Show(VehicleViewModel model, PaletteFile palette, out string problem)
        {
            problem = null;
            Hide();

            if (model.Distance <= 0)
            {
                problem = "the view table has no distance for " + model.Assembly;
                return false;
            }

            Distance = model.Distance * MeshUnitsPerDistanceUnit;
            Yaw = 0f;
            EnsureCamera();

            // 0x221ed: the object sits on the camera's axis, `distance` along it
            _root = new GameObject("Model " + model.Assembly);
            _root.transform.SetParent(transform, false);

            _camera.transform.localPosition = Vector3.zero;
            _camera.transform.localRotation = Quaternion.Euler(VehicleView.TiltDegrees(model.Pitch), 0f, 0f);

            var holder = new GameObject("Assembly");
            holder.transform.SetParent(_root.transform, false);
            holder.transform.localPosition = _camera.transform.localRotation * Vector3.forward * Distance;
            holder.transform.localRotation = Quaternion.identity;
            _model = holder.transform;

            var hydrator = holder.AddComponent<ShipAssemblyHydrator>();
            hydrator.ForceRuntimePath = true;
            hydrator.PaletteOverride = palette;
            hydrator.Configure(model.Assembly, model.Materials, ViewFallbackPalette);
            hydrator.LoadContentAsync().GetAwaiter().GetResult();

            if (hydrator.LastProblem != null || hydrator.MeshCount == 0)
            {
                problem = "the model " + model.Assembly + " did not assemble" +
                          (hydrator.LastProblem != null ? ": " + hydrator.LastProblem : "");
                return false;
            }

            Visible = true;
            UpdateProjection(model.RowOffset);
            return true;
        }

        /// <summary>One frame of the turn: 0x46eb9's <c>(0x4000 * delta) >> 14</c> per millisecond.</summary>
        public void Tick(float deltaTime)
        {
            if (_model == null) return;

            Yaw += 360f * deltaTime / VehicleView.TurnSeconds;
            if (Yaw >= 360f) Yaw -= 360f;

            // the engine's positive rotation about +Y shows m02 = -sin and m20 = +sin in its own matrix,
            // which is a *negative* yaw in Unity's convention
            _model.localRotation = Quaternion.Euler(0f, -Yaw, 0f);
        }

        public void Hide()
        {
            Visible = false;
            if (_camera != null) _camera.enabled = false;
            if (_root != null)
            {
                if (Application.isPlaying) Destroy(_root);
                else DestroyImmediate(_root);
                _root = null;
            }
            _model = null;
        }

        void OnDestroy()
        {
            if (_texture == null) return;

            if (Application.isPlaying) Destroy(_texture);
            else DestroyImmediate(_texture);
            _texture = null;
        }

        void EnsureCamera()
        {
            int width = VehicleView.ViewWidth * RenderScale;
            int height = VehicleView.ViewHeight * RenderScale;

            if (_texture == null || _texture.width != width || _texture.height != height)
            {
                if (_texture != null) Destroy(_texture);
                _texture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
                {
                    name = "vehicle view",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    antiAliasing = 1,
                };
            }

            if (_camera == null)
            {
                var go = new GameObject("View camera");
                go.transform.SetParent(transform, false);
                _camera = go.AddComponent<Camera>();
                _camera.clearFlags = CameraClearFlags.SolidColor;
                _camera.backgroundColor = new Color(0f, 0f, 0f, 0f);   // the panel picture shows through
                _camera.allowHDR = false;
                _camera.allowMSAA = false;
                _camera.useOcclusionCulling = false;
                _camera.nearClipPlane = Near;
                _camera.farClipPlane = Far;
                // the menu scene holds no other geometry - its canvases are overlay, which no camera draws
                _camera.cullingMask = ~0;
            }

            _camera.enabled = true;
            _camera.targetTexture = _texture;
        }

        /// <summary>
        /// 0x1cb9b: <c>screenX = centreX + right * focal / depth</c> and
        /// <c>screenY = centreY - up * focal / depth</c>, with the focal at 0x100 pixels and the centre at
        /// (0x9f, 0x62 + rowOffset).
        /// </summary>
        void UpdateProjection(int rowOffset)
        {
            float focal = VehicleView.FocalPixels;
            float columns = VehicleView.ViewWidth;
            float rows = VehicleView.ViewHeight;

            // the centre in window pixels, from the window's left and top edges
            float centreX = VehicleView.CentreX - VehicleView.ViewLeft;
            float centreY = VehicleView.CentreY + rowOffset - VehicleView.ViewTop;

            var projection = new Matrix4x4();
            projection[0, 0] = 2f * focal / columns;
            // a point on the axis lands at the centre: ndcX = 2 * centreX / columns - 1 (0 for the
            // window's own middle, which is where the original's 0x9f sits within (31..287))
            projection[0, 2] = 2f * centreX / columns - 1f;
            projection[1, 1] = 2f * focal / rows;
            // ndcY = 1 - 2 * (centreY - focal * y / z) / rows, so the -17..-20 row shift of the centre
            // lands in the y row's z column
            projection[1, 2] = 2f * centreY / rows - 1f;
            projection[2, 2] = -(Far + Near) / (Far - Near);
            projection[2, 3] = -2f * Far * Near / (Far - Near);
            projection[3, 2] = -1f;

            _camera.projectionMatrix = projection;
        }
    }
}
