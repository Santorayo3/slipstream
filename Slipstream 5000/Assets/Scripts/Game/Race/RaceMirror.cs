// The rear-view mirror, transcribed from the race loop's call to FUN_00044A25 (docs/race-screen.md
// section 14).
//
// The race loop (FUN_000586F2) hands the routine the box in registers at 0x58BA0..0x58BB4 and the
// player's view handle in ESI at 0x58BD1, and FUN_00044A25 does, in order:
//
//   0x44A26  FUN_00026A75                   mark the player's view active
//   0x44A2C  EBP = 0x8000; FUN_0002CCD0     draw the box's outline (bit 15 of EBP = outline) in ink 0
//   0x44A36  INC/DEC the four edges          the interior is the box inset by one pixel
//   0x44A46  FUN_00018B71                    set the viewport, centred on the interior's middle pixel
//   0x44A4B  FUN_00018A97                    begin the 3D scene
//   0x44A50  FUN_00018CC0 / FUN_00018C29     save the projection, set it to 0x4000
//   0x44A60  FUN_000271B0 / FUN_0002723A     the *current* view's camera position and rotation
//   0x44A6A  NEG words +0,+2,+4 (right row) and +0xC,+0xE,+0x10 (forward row), keeping the up row:
//                                            the camera looks the other way
//   0x44A81  ESI = 0; FUN_000270ED/27152     put that pose on the render view (handle 0)
//   0x44A8D  FUN_00019268 / FUN_00034187     draw the scene (the per-track callback at 0x42C40)
//   0x44AA6  FUN_00018BAD .. 0x44ADE         draw the label at 0x44AF1: TIME.FNT (0x4319D), ink 0xFF,
//                                            centred (mode 2) on the interior's top row + 2
//   0x44AE4  FUN_00018C29                    restore the projection
//
// The mirror therefore sits at the eye of whatever camera the current view installed (the cockpit's
// `head` node for mode 3, the chase point for mode 4, ...), turned 180 degrees about that camera's up
// axis, with the original's own fixed projection for the box: [0x18100] = 0x4000 over the screen's
// [0x18104] = 0x100 (set at 0x1E2AD), so FUN_00018C91 gives a focal length of 0x40 = 64 pixels - a
// quarter of the race view's 0x100 = 256, so the box (a little over a quarter of the screen's width)
// shows a wider angle than the view behind it.
//
// The mirror is not drawn while the centre message window is up (0x44946 draws that in the same box
// and returns carry clear) and only when the flag [0x492DA] is set (0x49F36 toggles it; the shipped
// image has it clear).  The message window is not implemented in the port, so only the flag has a
// counterpart here - `shown` - and it starts on, because the race the original shows in
// build32 screenshots has the mirror up.
//
// The scene content is the original's: the mirror renders the same 3D scene the main view does, into a
// point-sampled render texture the size of the box on screen (the original's own 90x47 when
// OriginalResolution is set), which the HUD canvas displays in the interior rectangle.  The projection
// is the original's fixed 64-pixel focal whatever the view camera's field of view is - 0x44A25 sets
// 0x4000 itself - so the box keeps the original's own framing (70.3 x 40.3 degrees).  Nothing is
// placed by eye; the box, the inset, the label, the focal length and the pose are the constants above.
using Slipstream.Content;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Race mirror")]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(120)] // after RaceCamera, the billboards and RaceAtmosphere, before rendering
    public sealed class RaceMirror : MonoBehaviour
    {
        // ---- the box (0x58BA0..0x58BB4: EAX, EBX, ECX, EDX = left, top, right, bottom) ----------

        public const int BoxLeft = 0xD2;      // 210
        public const int BoxTop = 0x63;       // 99
        public const int BoxRight = 0x12D;    // 301
        public const int BoxBottom = 0x93;    // 147

        /// <summary>0x44A36..0x44A39: the interior is the box grown in by one pixel on each side.</summary>
        public const int Border = 1;

        public const int InteriorLeft = BoxLeft + Border;
        public const int InteriorTop = BoxTop + Border;
        public const int InteriorRight = BoxRight - Border;
        public const int InteriorBottom = BoxBottom - Border;

        /// <summary>The 3D viewport FUN_00018B71 installs: 90 x 47 pixels.</summary>
        public const int InteriorWidth = InteriorRight - InteriorLeft + 1;
        public const int InteriorHeight = InteriorBottom - InteriorTop + 1;

        // ---- the label (0x44AA6..0x44ADE, FUN_0002A5FD/FUN_0002A631/FUN_0002A62A/FUN_00029DF4) ---

        /// <summary>The string at 0x44AF1, drawn with TIME.FNT (0x4319D) in ink 0xFF, centred.</summary>
        public const string LabelText = "Rear";
        public const int LabelInk = 0xFF;

        /// <summary>0x44AD5..0x44AD6: the label's cursor row is the viewport's top row + 2.</summary>
        public const int LabelRow = InteriorTop + 2;

        /// <summary>0x44AAC..0x44AB8: the text rectangle spans the interior, in mode 2 (centred).</summary>
        public const int LabelAlignment = 2;

        // ---- the projection (0x44A56..0x44A5B over 0x1E2AD) ---------------------------------------

        /// <summary>0x44A5C: the projection constant the mirror routine switches to.</summary>
        public const int Projection = 0x4000;

        /// <summary>[0x18104] after the 3D library's own init at 0x1E2AD.</summary>
        public const int ProjectionScale = 0x100;

        /// <summary>FUN_00018C91: (0x4000 * 0x100) >> 16 = 0x40, the focal length in pixels.</summary>
        public const int FocalLength = (Projection * ProjectionScale) >> 16;

        /// <summary>
        /// FUN_00018B71's centre for the interior: ((x0 + x1) >> 1, (y0 + y1) >> 1).  The vertical
        /// centre is the middle of the 47 rows; the horizontal one is the original's own integer
        /// average, half a pixel left of the box's middle.
        /// </summary>
        public const int CentreX = (InteriorLeft + InteriorRight) >> 1;   // 0xFF
        public const int CentreY = (InteriorTop + InteriorBottom) >> 1;   // 0x7B

        /// <summary>Unity's vertical field of view for a 47-row viewport and a 64-pixel focal length.</summary>
        public static readonly float FieldOfView =
            2f * Mathf.Atan(InteriorHeight * 0.5f / FocalLength) * Mathf.Rad2Deg;

        /// <summary>The render texture's own aspect; the box is wider than the screen's rows.</summary>
        public const float Aspect = (float)InteriorWidth / InteriorHeight;

        /// <summary>
        /// The render texture's size.  The box covers <see cref="InteriorHeight"/> of the 200 design rows
        /// and the canvas maps 200 rows onto the screen's height (CanvasScaler MatchWidthOrHeight = 1),
        /// so at native resolution the box is <c>InteriorHeight * screenHeight / 200</c> pixels tall; its
        /// width keeps the original's 90:47 texel grid, because that is the camera's projection - the
        /// original's pixels are 5:6, so one screen pixel is three quarters of a column.  With
        /// <paramref name="originalResolution"/> the box renders at the original's own 90 x 47 pixels.
        /// </summary>
        public static Vector2Int RenderSize(int screenHeight, bool originalResolution)
        {
            if (originalResolution) return new Vector2Int(InteriorWidth, InteriorHeight);
            float rows = Mathf.Max(1, screenHeight) / RaceHud.ScreenHeight;
            int height = Mathf.Max(InteriorHeight, Mathf.RoundToInt(InteriorHeight * rows));
            int width = Mathf.Max(InteriorWidth, Mathf.RoundToInt(height * Aspect));
            return new Vector2Int(width, height);
        }

        static readonly Color32 LabelFallbackColour = new Color32(255, 255, 255, 255);

        // ---- scene references ---------------------------------------------------------------------

        [SerializeField] RaceSession session;

        [Tooltip("The race view camera the mirror follows (FUN_000271B0/0x2723A: its position and rotation).")]
        [SerializeField] Camera view;

        [Tooltip("The camera that renders the mirror's render texture.")]
        [SerializeField] Camera mirror;

        [Tooltip("The authored mirror box (frame, texture and label); hidden when there is no race.")]
        [SerializeField] RectTransform box;

        [Tooltip("The RawImage that shows the mirror's render texture inside the box's interior.")]
        [SerializeField] RawImage target;

        [Tooltip("The 'Rear' label (TIME.FNT, ink 0xFF).")]
        [SerializeField] TMP_Text label;

        [Tooltip("The race palette the label's ink index is read from; empty = the track's own.")]
        [SerializeField] string paletteId = "";

        [Tooltip("0x492DA: draw the mirror box.  The shipped image has this clear; the port starts it on.")]
        [SerializeField] bool shown = true;

        [Tooltip("Render the box at the original 90 x 47 pixels.  Off = one texel per screen pixel, the " +
                 "same policy as the main view; the display config will drive this later.")]
        [SerializeField] bool originalResolution;

        RenderTexture _texture;
        bool _cameraConfigured;
        bool _coloursApplied;

        // ---- public surface -----------------------------------------------------------------------

        public RaceSession Session
        {
            get => session;
            set => session = value;
        }

        public Camera View
        {
            get => view;
            set => view = value;
        }

        public Camera MirrorCamera
        {
            get => mirror;
            set
            {
                if (mirror == value) return;
                mirror = value;
                _cameraConfigured = false;
            }
        }

        public RectTransform Box
        {
            get => box;
            set => box = value;
        }

        public RawImage Target
        {
            get => target;
            set => target = value;
        }

        public TMP_Text Label
        {
            get => label;
            set => label = value;
        }

        public string PaletteId
        {
            get => paletteId;
            set => paletteId = value;
        }

        /// <summary>0x492DA: whether the box is drawn at all.</summary>
        public bool Shown
        {
            get => shown;
            set => shown = value;
        }

        /// <summary>
        /// True = the mirror renders at the original's 90 x 47 pixels.  Off (the default) it renders at
        /// the box's size on screen, the same native-resolution policy the main view follows; the
        /// display configuration will switch this later.
        /// </summary>
        public bool OriginalResolution
        {
            get => originalResolution;
            set => originalResolution = value;
        }

        /// <summary>The mirror's 90x47 render texture, or null before Awake.</summary>
        public RenderTexture Texture => _texture;

        /// <summary>The box is on screen this frame (a race exists and the flag is set).</summary>
        public bool IsVisible { get; private set; }

        // ---- the rules, as static functions so a test can pin them --------------------------------

        /// <summary>
        /// 0x44A6A..0x44A7D: the mirror negates the camera matrix's right row and forward row and keeps
        /// the up row, which is a 180-degree turn about the camera's own up axis.
        /// </summary>
        public static Quaternion RearViewRotation(Quaternion viewRotation) =>
            viewRotation * Quaternion.Euler(0f, 180f, 0f);

        /// <summary>The camera pose FUN_000271B0/0x270ED give the mirror: the view's own eye.</summary>
        public static void RearViewPose(Transform viewCamera, out Vector3 position, out Quaternion rotation)
        {
            position = viewCamera.position;
            rotation = RearViewRotation(viewCamera.rotation);
        }

        // ---- the frame ----------------------------------------------------------------------------

        void Awake()
        {
            EnsureTexture();
            if (label != null) label.text = LabelText;
            SetVisible(false);
        }

        void LateUpdate()
        {
            if (session == null) session = FindFirstObjectByType<RaceSession>();
            if (view == null)
            {
                Camera main = Camera.main;
                if (main != null) view = main;
            }

            EnsureTexture();

            // The box is drawn only from the race loop, and only when [0x492DA] is set.
            bool visible = shown && mirror != null && view != null && target != null &&
                           session != null && session.State != null;
            if (!visible)
            {
                SetVisible(false);
                return;
            }

            if (!_cameraConfigured) ConfigureCamera();
            mirror.clearFlags = view.clearFlags;
            mirror.backgroundColor = view.backgroundColor;
            mirror.farClipPlane = view.farClipPlane;

            Vector3 position;
            Quaternion rotation;
            RearViewPose(view.transform, out position, out rotation);
            mirror.transform.SetPositionAndRotation(position, rotation);
            if (!mirror.enabled) mirror.enabled = true;

            if (!_coloursApplied) ApplyColours();
            SetVisible(true);
        }

        void OnDisable() => SetVisible(false);

        void OnDestroy() => ReleaseTexture();

        // ---- the texture and the camera ------------------------------------------------------------

        /// <summary>Creates (or resizes) the render texture to the box's size on screen.</summary>
        public void EnsureTexture()
        {
            Vector2Int size = RenderSize(Screen.height, originalResolution);
            if (_texture != null && _texture.width == size.x && _texture.height == size.y) return;

            ReleaseTexture();
            _texture = new RenderTexture(size.x, size.y, 24, RenderTextureFormat.ARGB32)
            {
                name = "Rear view",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
                autoGenerateMips = false,
                antiAliasing = 1,
            };
            _texture.Create();
            if (mirror != null) mirror.targetTexture = _texture;
            if (target != null) target.texture = _texture;
        }

        void ReleaseTexture()
        {
            if (_texture == null) return;
            if (mirror != null && mirror.targetTexture == _texture) mirror.targetTexture = null;
            if (target != null && target.texture == _texture) target.texture = null;
            _texture.Release();
            if (Application.isPlaying) Destroy(_texture);
            else DestroyImmediate(_texture);
            _texture = null;
        }

        void ConfigureCamera()
        {
            mirror.enabled = false;
            mirror.cameraType = CameraType.Game;
            mirror.targetTexture = _texture;
            mirror.clearFlags = view.clearFlags;
            mirror.backgroundColor = view.backgroundColor;
            mirror.nearClipPlane = view.nearClipPlane;
            mirror.farClipPlane = view.farClipPlane;
            mirror.fieldOfView = FieldOfView;
            mirror.aspect = Aspect;
            mirror.cullingMask = view.cullingMask;
            mirror.allowHDR = false;
            mirror.allowMSAA = false;
            mirror.useOcclusionCulling = false;
            mirror.depth = view.depth;
            _cameraConfigured = true;
        }

        void SetVisible(bool visible)
        {
            IsVisible = visible;
            if (box != null) box.gameObject.SetActive(visible);
            if (target != null)
            {
                // a RawImage with no texture draws white, so the authored element starts transparent
                Color colour = target.color;
                colour.a = visible ? 1f : 0f;
                target.color = colour;
                if (visible && _texture != null) target.texture = _texture;
            }
            if (mirror != null && mirror.targetTexture == _texture) mirror.enabled = visible;
        }

        /// <summary>
        /// The label's ink is palette index 0xFF (0x44ACB), resolved the way RaceHud resolves the HUD's
        /// own indices: the archive's ids are lower case, and a missing palette leaves the scene's white.
        /// </summary>
        void ApplyColours()
        {
            if (_coloursApplied) return;

            string id = paletteId;
            if (string.IsNullOrEmpty(id) && session != null)
                id = ContentRequirements.TrackName(session.TrackId).ToLowerInvariant() + ".pal";
            id = id.ToLowerInvariant();

            if (!ContentRuntime.Ready) ContentPreview.EnsureStarted(null);
            PaletteFile palette = HudContent.Palette(id);
            if (palette == null) return;   // no content yet: the scene's own colour stands

            _coloursApplied = true;
            if (label != null) label.color = HudContent.Colour(palette, LabelInk, LabelFallbackColour);
        }
    }
}
