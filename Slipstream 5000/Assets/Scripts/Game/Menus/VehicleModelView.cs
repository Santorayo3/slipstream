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
//             (0x4000 * delta) >> 14 - one turn per 4 s (the angle unit is 0x10000).  That is the
//             rotation the screen shows, and it is the object's, not the camera's (measured: the
//             object's matrix at +0x48 is a pure Y rotation - cos 0x3edf / sin 0x0bf4 at one frame,
//             cos 0xc022 / sin 0x0416 later)
//
// FUN_00046dd1's delta is the 3D library's [0x12d70] (FUN_00012f15), not milliseconds: the ms delta
// halved twice and divided by 1000 (`VehicleView.ModelDelta`), 0x4000 for a 1000 ms frame.  From it
// the fans' step is (0x7fff * delta) >> 14 (a rotor turns 0x10000 in about 2 s), the ping-pong's
// half step is half of that, and the ping-pong angle [0x46f9e] runs 0 -> 0x4000 -> 0 with the
// direction at [0x46fa0].  fan1..fan4 get the accumulating step on their node angle word (+0x10a),
// jet1..jet4 the ping-pong angle; a node's own class word (+0x0c -> record +0xe0, table 0x11cc6)
// picks the axis the angle turns about (4 = X, 8 = Z, 12 = Y).
//
// The delta is applied as the continuous rate (`VehicleView.FrameDelta`), not the original's integer
// truncation: `>> 2` makes [0x12d70] step in 4 ms chunks (0 at a 3 ms frame, double at 8 ms), which
// is invisible at the original's fixed 70 Hz and would stutter at a variable frame rate.  The rates
// are the original's: the hull turns once in 4 s, a fan in 2 s, the ping-pong cycles in 4 s.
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

        /// <summary>One articulated node: the transform the assembly built and its class word.</summary>
        struct Rotor
        {
            public Transform Node;
            public int Kind;
        }

        readonly Rotor[] _fans = new Rotor[4];
        readonly Rotor[] _jets = new Rotor[4];
        readonly float[] _fanAngles = new float[4];
        float _yawAngle;
        float _podAngle;
        int _podDirection;

        public Camera Camera => _camera;
        public RenderTexture Texture => _texture;
        public bool Visible { get; private set; }

        /// <summary>The model's turn in degrees; 0 when the view opens (0x46c6e).</summary>
        public float Yaw { get; private set; }

        /// <summary>The hull's yaw word in the engine's units (0x10000 per turn).</summary>
        public int YawAngle => VehicleView.AngleWord(_yawAngle);

        /// <summary>The jet pods' ping-pong angle [0x46F9E], 0..0x4000.</summary>
        public int PodAngle => Mathf.RoundToInt(_podAngle);

        /// <summary>The ping-pong's direction [0x46FA0]: 0 rising, 1 falling.</summary>
        public int PodDirection => _podDirection;

        /// <summary>The last frame's delta in the 3D library's units (<see cref="VehicleView.FrameDelta"/>).</summary>
        public float Delta { get; private set; }

        /// <summary>One fan rotor's angle word (node +0x10A), 0x10000 per turn.</summary>
        public int FanAngle(int index) =>
            index >= 0 && index < _fanAngles.Length ? VehicleView.AngleWord(_fanAngles[index]) : 0;

        /// <summary>The transform of fan <paramref name="index"/> (0..3 = fan1..fan4), or null.</summary>
        public Transform FanNode(int index) =>
            index >= 0 && index < _fans.Length ? _fans[index].Node : null;

        /// <summary>The transform of jet pod <paramref name="index"/> (0..3 = jet1..jet4), or null.</summary>
        public Transform JetNode(int index) =>
            index >= 0 && index < _jets.Length ? _jets[index].Node : null;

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

            // 0x46c6e/0x46c78: the turn, the ping-pong angle and its direction start at 0
            _yawAngle = 0f;
            _podAngle = 0f;
            _podDirection = 0;
            Delta = 0f;
            System.Array.Clear(_fanAngles, 0, _fanAngles.Length);
            System.Array.Clear(_fans, 0, _fans.Length);
            System.Array.Clear(_jets, 0, _jets.Length);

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
            FindRotors(hydrator.Assembly);
            return true;
        }

        /// <summary>
        /// One frame of the view: 0x46eb9 turns the hull about +Y and 0x46dd1 winds the fans and the
        /// jet pods, both from the frame delta [0x12D70] (FUN_00012F15).  The delta is taken as the
        /// continuous rate (<see cref="VehicleView.FrameDelta"/>): the original's integer form
        /// truncates it to 4 ms steps, which only holds up at its fixed 70 Hz frame and would make
        /// the turn stutter at a variable frame rate.
        /// </summary>
        public void Tick(float deltaTime)
        {
            if (_model == null) return;

            float delta = VehicleView.FrameDelta(Mathf.Clamp(deltaTime, 0f, 1f));   // [0x12D70]
            Delta = delta;

            // 0x46eb9: CX = (0x4000 * delta) >> 14, then FUN_0002708F turns the object about +Y
            _yawAngle = VehicleView.TurnAngle(_yawAngle, VehicleView.TurnStep(delta));
            Yaw = VehicleView.AngleDegrees(_yawAngle);

            // the engine's positive rotation about +Y as the engine's own matrix would show it is a
            // *negative* yaw here: the port's camera looks along +Z at a model at +distance where
            // the original's looks along -Z at one at -distance
            _model.localRotation = Quaternion.Euler(0f, -Yaw, 0f);

            // 0x46dd1: the fans' step ([0x46FA2]), the ping-pong's half step ([0x46FA4]) and the
            // ping-pong itself ([0x46F9E] / [0x46FA0])
            float step = VehicleView.PodStep(delta);
            VehicleView.StepPods(ref _podAngle, ref _podDirection, VehicleView.PodHalfStep(step));

            for (int i = 0; i < _fans.Length; i++)
            {
                if (_fans[i].Node == null) continue;
                _fanAngles[i] = VehicleView.WrapAngle(_fanAngles[i] + step);      // node +0x10A
                _fans[i].Node.localRotation = VehicleView.NodeRotation(_fans[i].Kind, _fanAngles[i]);
            }

            for (int i = 0; i < _jets.Length; i++)
            {
                if (_jets[i].Node == null) continue;
                _jets[i].Node.localRotation = VehicleView.NodeRotation(_jets[i].Kind, _podAngle);
            }
        }

        /// <summary>
        /// The nodes FUN_00046DD1 names - fan1..fan4 and jet1..jet4 - each with the class word its
        /// ART node carries (+0x0C, copied to the record's +0xE0) and the transform the assembly
        /// built for it.  A craft without a part gets none (RACER1 has fan1/fan2, RACER8 fan1..4,
        /// RACER0 and RACER2 a single fan, the others no fan at all).
        /// </summary>
        void FindRotors(ArtAssembly assembly)
        {
            for (int i = 0; i < 4; i++)
            {
                _fans[i] = FindRotor(assembly, "fan" + (i + 1));
                _jets[i] = FindRotor(assembly, "jet" + (i + 1));
            }
        }

        Rotor FindRotor(ArtAssembly assembly, string tag)
        {
            ArtNode node = assembly != null ? FindNode(assembly.Model.Root, tag) : null;
            Transform nodeTransform = FindTransform(_model, tag);
            if (node == null || nodeTransform == null) return default;
            return new Rotor { Node = nodeTransform, Kind = node.Kind };
        }

        static ArtNode FindNode(ArtNode node, string tag)
        {
            if (node == null) return null;
            if (node.Tag == tag) return node;
            for (int i = 0; i < node.Children.Count; i++)
            {
                ArtNode found = FindNode(node.Children[i], tag);
                if (found != null) return found;
            }
            return null;
        }

        static Transform FindTransform(Transform parent, string tag)
        {
            if (parent == null) return null;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform child = parent.GetChild(i);
                if (child.name == tag) return child;
                Transform found = FindTransform(child, tag);
                if (found != null) return found;
            }
            return null;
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
                    antiAliasing = Mathf.Max(1, QualitySettings.antiAliasing),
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
                _camera.allowMSAA = true;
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
