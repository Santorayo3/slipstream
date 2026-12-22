// The rear-view mirror and the weapons monitor, transcribed from the race loop's calls to
// FUN_00044A25 and FUN_00044946 (docs/race-screen.md section 14).
//
// The race loop (FUN_000586F2) calls them in order:
//
//   if ([0x492FE] != 0) FUN_0003AF50        the track map (RaceMinimap)
//   if ([0x492DC] != 0) FUN_00044946        the weapons monitor; carry clear = drawn, skip mirror
//   if ([0x492DA] != 0) FUN_00044A25        the rear-view mirror
//
// Both box routines draw the same authored box at (0xD2, 0x63)-(0x12D, 0x93), inset by one pixel,
// with the same centred `TIME.FNT` label at the interior's top row + 2 in ink 0xFF.  The mirror
// (FUN_00044A25) takes the player's view pose and turns it 180 degrees about its own up axis.  The
// weapons monitor (FUN_00044946) instead renders from the active player-fired shot `[0x43237]`: its
// pose (`FUN_000271B0`/`FUN_0002723A`) and its weapon name (`FUN_0005D5F8` -> `FUN_0005C00F`,
// table 0x5D612) with no turn.  When `[0x43237]` is zero the routine returns carry set and the race
// loop falls through to the mirror.
//
// `[0x43237]` is set by `FUN_00043E92` when the firing entity is the player's craft (`[0x543DD]`),
// for exactly the eight weapon helpers that spawn a monitored projectile body (0x5CB03, 0x5D24B,
// 0x5D33A); the body's free callback (`FUN_00043E7F`) clears it when that shot is released.  The
// port tracks the same new-shot/lifetime transitions over the race state's entity records.
//
// The scene content is the original's: both monitors render the same 3D scene the main view does,
// into a point-sampled render texture the size of the box on screen (the original's own 90x47 when
// OriginalResolution is set), which the HUD canvas displays in the interior rectangle.  The
// projection is the original's fixed 64-pixel focal whatever the view camera's field of view is -
// both routines set 0x4000 themselves - so the box keeps the original's own framing (70.3 x 40.3
// degrees).  Nothing is placed by eye; the box, the inset, the label, the focal length and the poses
// are the constants above.  The General configuration's Rear Monitor / Weapons Monitor flags gate
// the two branches live (`docs/formats/configuration.md`).
using Slipstream.Content;
using Slipstream.Sim;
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

        /// <summary>The two 3D-entity bodies the eight monitored weapon helpers spawn.</summary>
        public const uint MissileBody = 0x5D24B;   // Frag 2, Super Frag 3, Seeker 4, Super Seeker 5, Bomber 10
        public const uint EnergyBody = 0x5CB03;    // Ambler 6, Hyper Neuro 8
        public const uint ScramblerBody = 0x5D33A; // Scrambler 7

        /// <summary>The weapon ids whose fire helpers call `FUN_00043E92` (the weapons monitor's set).</summary>
        public static readonly int[] MonitoredWeapons = { 2, 3, 4, 5, 6, 7, 8, 10 };

        /// <summary>Which branch of the shared box is on screen.</summary>
        public enum MonitorKind
        {
            None = 0,
            RearView = 1,
            WeaponMonitor = 2,
        }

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

        [Tooltip("Render the box at the original 90 x 47 pixels.  Off = one texel per screen pixel, the " +
                 "same policy as the main view; the display config will drive this later.")]
        [SerializeField] bool originalResolution;

        RenderTexture _texture;
        bool _cameraConfigured;
        bool _coloursApplied;
        string _labelText;

        // [0x43237]: the active player-fired monitored shot, as a handle, maintained whether or not
        // the monitor is drawn; the bits hold the player's monitored shots seen on the previous frame.
        int _monitorHandle = -1;
        ulong _monitorSeen;
        int _monitorPlayer = -1;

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

        /// <summary>The branch currently drawn (None when both settings are off or no shot is active).</summary>
        public MonitorKind Showing { get; private set; }

        /// <summary>
        /// 0x43237: the handle of the active player-fired shot for the weapons monitor, or -1 when
        /// the original's word would be zero.  Kept up to date even while the option is off.
        /// </summary>
        public int WeaponMonitorHandle => _monitorHandle;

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

        /// <summary>True for the eight weapon ids whose fire helpers set the weapons monitor.</summary>
        public static bool MonitorsWeapon(int weaponId)
        {
            for (int i = 0; i < MonitoredWeapons.Length; i++)
                if (MonitoredWeapons[i] == weaponId) return true;
            return false;
        }

        /// <summary>The projectile body the helper for <paramref name="weaponId"/> spawns, or 0.</summary>
        public static uint ShotBodyOf(int weaponId)
        {
            switch (weaponId)
            {
                case 2: case 3: case 4: case 5: case 10: return MissileBody;
                case 6: case 8: return EnergyBody;
                case 7: return ScramblerBody;
                default: return 0;
            }
        }

        /// <summary>
        /// A live record that `FUN_00043E92` would accept for `[0x43237]`: a shot with one of the
        /// eight monitored bodies and matching weapon id, fired by <paramref name="playerEntity"/>
        /// (its +0x6A owner is the shooter's handle, the original's SI, and the player's handle is
        /// `EntityRecordTable.HandleOf(playerEntity)`).
        /// </summary>
        public static bool IsMonitoredShot(EntityRecordTable entities, int record, int playerEntity,
                                           out int weaponId)
        {
            weaponId = -1;
            if (entities == null || record <= 0 || record >= EntityRecordTable.Records) return false;
            if (!entities.Live(record)) return false;
            int id = entities.ShotWeaponId(record);
            uint body = entities.Handler(record);
            if (body != ShotBodyOf(id) || body == 0) return false;
            if (playerEntity <= 0 || entities.ShotOwner(record) != EntityRecordTable.HandleOf(playerEntity))
                return false;
            weaponId = id;
            return true;
        }

        /// <summary>
        /// Maintains the port's `[0x43237]`: a newly seen player monitored shot becomes the active
        /// one at fire time, and the active shot clears when its record stops being one (the
        /// original's free callback).  Returns the active shot's weapon id, or -1 without one.
        /// </summary>
        public static int AdvanceWeaponMonitor(RaceState state, int playerEntity, ref ulong seen,
                                               ref int handle)
        {
            if (state == null || playerEntity <= 0)
            {
                seen = 0;
                handle = -1;
                return -1;
            }

            EntityRecordTable entities = state.Entities;
            ulong current = 0;
            int newest = -1;
            for (int record = 1; record < EntityRecordTable.Records; record++)
            {
                if (!IsMonitoredShot(entities, record, playerEntity, out _)) continue;
                ulong bit = 1UL << record;
                current |= bit;
                if ((seen & bit) == 0) newest = record;
            }
            if (newest >= 0) handle = EntityRecordTable.HandleOf(newest);

            int active = EntityRecordTable.RecordOfHandle(handle);
            int weaponId = -1;
            if (active <= 0 || !IsMonitoredShot(entities, active, playerEntity, out weaponId))
            {
                handle = -1;
                weaponId = -1;
            }
            seen = current;
            return weaponId;
        }

        /// <summary>
        /// FUN_00044946's pose: the shot record's own position (+0x14..+0x1C) and attitude matrix
        /// (+0x48, copied from the shooter at fire time), with no mirror turn.
        /// </summary>
        public static void WeaponMonitorPose(RaceState state, int shotEntity, out Vector3 position,
                                             out Quaternion rotation)
        {
            position = RaceSession.WorldOf(state, shotEntity);
            rotation = RaceSession.HeadingOf(state, shotEntity);
        }

        /// <summary>FUN_0005D5F8 -> FUN_0005C00F: the shot's weapon name from table 0x5D612.</summary>
        public static string WeaponMonitorName(RaceSession race, int weaponId)
        {
            if (race == null || !RaceWeapons.HasName(weaponId)) return null;
            return race.ImageText(RaceWeapons.NameAddress(weaponId));
        }

        /// <summary>
        /// The race loop's branch order: an active player shot takes the box when the weapons
        /// monitor is on (`0x492DC`); without one the rear mirror draws when it is on (`0x492DA`);
        /// otherwise the box is hidden.
        /// </summary>
        public static MonitorKind ResolveMonitor(bool weaponsMonitor, bool rearMonitor, bool weaponShotActive)
        {
            if (weaponsMonitor && weaponShotActive) return MonitorKind.WeaponMonitor;
            if (rearMonitor) return MonitorKind.RearView;
            return MonitorKind.None;
        }

        // ---- the frame ----------------------------------------------------------------------------

        void Awake()
        {
            EnsureTexture();
            SetLabel(LabelText);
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

            RaceState state = session != null ? session.State : null;
            // 0x58B32: the race loop's two-player branch never reads the rear-view key (0x49F3F)
            // or draws the monitor box, so a split-screen race shows neither view
            if (state == null || session.IsSplitScreen)
            {
                ResetWeaponMonitor();
                Showing = MonitorKind.None;
                SetVisible(false);
                if (mirror != null && mirror.enabled) mirror.enabled = false;
                return;
            }

            int player = session.PlayerEntity;
            if (player != _monitorPlayer)
            {
                _monitorPlayer = player;
                _monitorSeen = 0;
                _monitorHandle = -1;
            }
            int weaponId = AdvanceWeaponMonitor(state, player, ref _monitorSeen, ref _monitorHandle);

            ConfigurationSettings settings = ConfigurationSettings.EnsureLoaded();
            bool weaponsMonitor = settings != null && settings.weaponsMonitor;
            bool rearMonitor = settings != null && settings.rearMonitor;
            bool haveBox = mirror != null && view != null && target != null;

            MonitorKind kind = ResolveMonitor(weaponsMonitor, rearMonitor, weaponId >= 0);
            bool weapon = kind == MonitorKind.WeaponMonitor && haveBox;
            bool rear = kind == MonitorKind.RearView && haveBox;
            if (!weapon && !rear)
            {
                Showing = MonitorKind.None;
                SetVisible(false);
                return;
            }

            if (!_cameraConfigured) ConfigureCamera();
            mirror.clearFlags = view.clearFlags;
            mirror.backgroundColor = view.backgroundColor;
            mirror.farClipPlane = view.farClipPlane;

            Vector3 position;
            Quaternion rotation;
            if (weapon)
            {
                int record = EntityRecordTable.RecordOfHandle(_monitorHandle);
                WeaponMonitorPose(state, record, out position, out rotation);
                Showing = MonitorKind.WeaponMonitor;
                SetLabel(WeaponMonitorName(session, weaponId));
            }
            else
            {
                RearViewPose(view.transform, out position, out rotation);
                Showing = MonitorKind.RearView;
                SetLabel(LabelText);
            }

            mirror.transform.SetPositionAndRotation(position, rotation);
            if (!mirror.enabled) mirror.enabled = true;

            if (!_coloursApplied) ApplyColours();
            SetVisible(true);
        }

        void OnDisable()
        {
            Showing = MonitorKind.None;
            SetVisible(false);
        }

        void OnDestroy() => ReleaseTexture();

        void ResetWeaponMonitor()
        {
            _monitorHandle = -1;
            _monitorSeen = 0;
            _monitorPlayer = -1;
        }

        void SetLabel(string text)
        {
            if (label == null) return;
            string value = text ?? string.Empty;
            if (_labelText == value && label.text == value) return;
            _labelText = value;
            label.text = value;
        }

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
                antiAliasing = Mathf.Max(1, QualitySettings.antiAliasing),
            };
            _texture.Create();
            if (mirror != null) mirror.targetTexture = _texture;
            if (target != null && IsVisible) target.texture = _texture;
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
            mirror.allowMSAA = true;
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
                // a RawImage with no texture draws white, so the authored element is transparent and
                // untextured while hidden
                Color colour = target.color;
                colour.a = visible ? 1f : 0f;
                target.color = colour;
                target.texture = visible ? _texture : null;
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
