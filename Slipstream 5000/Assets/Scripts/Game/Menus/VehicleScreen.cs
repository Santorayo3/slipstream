// The vehicle selection screen (docs/formats/vehicle-select.md), as FUN_000458c8 runs it.
//
// One canvas, five states:
//
//   Showroom   CH_TEAM.SPR, the title, and the ten crafts drawn over their own places in it.  The
//              pointer is hit-tested against CH_TEAMZ.ZON (FUN_0005b801), not against rectangles, and
//              the hovered craft cycles its four frames every 100 ticks while the others rewind
//              (FUN_00047150 at 0x471b4).
//   Fading     a craft was confirmed: the palette dissolves toward its own grey ramp, level [0x462E0]
//              running 0 -> 0x4000, each frame adding twice the level it already has (0x45c4a).
//   Zooming    the panel's portrait picture is blitted with an interpolated destination rectangle
//              (FUN_0005ba9c): level 0 collapses it onto the selected craft's centre, 0x4000 is the
//              portrait's own place at (27,10); the count at 0x45faf steps it by 0x400.
//   Panel      the grey copy of the background, the portrait with Accept / Cancel / View in its slots,
//              and the lit picture of the button under the pointer (0x46032).
//   View       the portrait becomes viewcar<n>.spr, the driver's description is drawn under it and a
//              model of the ship turns in the window (31,14)-(287,183) (FUN_00046a94, VehicleView).
//
// Cancelling (the pointer on Cancel, or Escape) reverses the zoom and lets the palette come back to
// colour by setting the target back to 0 (0x45a36).  Accept answers with the craft's zone and sets
// <see cref="AcceptRequested"/>; the screen that follows in the original is the track list
// (FUN_0005ad44, TrackSelectScreen), which the MenuController opens.
using Slipstream.Content;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Vehicle screen")]
    public sealed class VehicleScreen : MonoBehaviour
    {
        /// <summary>0x4000: the level at which the palette is fully grey (FUN_0005b9ed's divisor).</summary>
        public const int GreyTarget = 0x4000;

        /// <summary>0x45faf: the zoom adds 0x400 per frame, so the grow takes 16 frames.</summary>
        public const int ZoomStep = 0x400;

        /// <summary>FUN_00047150 advances or rewinds one frame per 100 milliseconds ([0x457ea]).</summary>
        public const float AnimationSeconds = 0.1f;

        /// <summary>The screen's own frame loop: the display retrace the original waits on is 70 Hz.</summary>
        public const float ScreenHz = 70f;

        /// <summary>0x457d0 = 0x5DC: 1500 ms, how long the title stays before alternating.</summary>
        public const float TitleSeconds = 1.5f;

        /// <summary>0x458da: the scripted idle timer's reload, 1000 ms ([0x46A90]).</summary>
        public const int IdleTimeoutMs = 1000;

        /// <summary>arrow.png's own size: the selection arrow over the hovered craft.</summary>
        public const int ArrowSize = 32;

        /// <summary>How far the selection arrow bobs above and below its base row, in screen pixels.</summary>
        public const float ArrowBobAmplitude = 3f;

        /// <summary>Seconds for one full up-and-down loop of the selection arrow.</summary>
        public const float ArrowBobPeriod = 1f;

        public enum Stage
        {
            Showroom,
            Fading,
            ZoomingIn,
            Panel,
            View,
            ZoomingOut,
        }

        [Tooltip("The 320x200 rect the showroom lives in.")]
        [SerializeField] RectTransform screen;

        [Tooltip("CH_TEAM.SPR - the showroom backdrop (faded to grey with the crafts).")]
        [SerializeField] Image _background;

        [Tooltip("The ten craft Images in zone order 1..10; CAR<n>_FR1..4 are assigned at run time.")]
        [SerializeField] Image[] _crafts = new Image[VehicleArt.CraftCount];

        [Tooltip("CAR<n>P1.SPR - the craft the showroom was entered with ([0x457F4]); hidden when zero.")]
        [SerializeField] Image _reserved;

        [Tooltip("arrow.png - the selection arrow drawn above the hovered craft in the showroom.")]
        [SerializeField] Image _arrow;

        [Tooltip("The TITL / PLY1 / PLY2 title line (TEAMFONT, solid ink 0x90).")]
        [SerializeField] TMP_Text _titleText;

        [Tooltip("DRIVER<n>.SPR - the zoomed panel portrait in the showroom's place.")]
        [SerializeField] Image _portrait;

        [Tooltip("The View panel's model window (RawImage, (31,14)-(287,183)).")]
        [SerializeField] RawImage _modelImage;

        [Tooltip("The panel's Accept / Cancel / View slot labels, children of the portrait.")]
        [SerializeField] TMP_Text[] _panelLabels = new TMP_Text[VehicleArt.ButtonCount];

        [Tooltip("The View panel's description lines, children of the screen (VIEWDESC.FNT).")]
        [SerializeField] TMP_Text[] _viewLines = new TMP_Text[VehicleView.MaxLines];

        [Tooltip("The View panel's turning model controller.")]
        [SerializeField] VehicleModelView _modelView;

        Canvas _canvas;
        VehicleArt _art;
        VehiclePanelArt _panel;
        VehicleViewArt _view;
        AudioSource _voice;
        Material _grey;
        Material _titleGrey;
        Material _titleGreySource;
        string _titleNormal;
        string _titleAlternate;

        readonly int[] _frames = new int[VehicleArt.CraftCount];
        float _animationClock;
        float _titleClock;
        float _frameClock;
        float _arrowClock;
        int _titleSide;
        int _idleIndex;
        int _idleTimer = IdleTimeoutMs;
        bool _idleArmed;

        public Stage Phase { get; private set; }
        public int Level { get; private set; }
        public int ZoomLevel { get; private set; }
        public int HoverZone { get; private set; }
        public int SelectedZone { get; private set; }
        public int HoverSlot { get; private set; }

        /// <summary>
        /// True while the pointer is over the craft's own silhouette in the panel (the hit list's
        /// appended record, result 4): a mouse click there plays the per-craft sample (0x460B3) and
        /// does not accept, while Enter/gamepad on it still accepts.
        /// </summary>
        public bool PointerOnCraft { get; private set; }

        /// <summary>
        /// The scripted idle sequence the screen is run with: the pointer to the words at
        /// [0x46A8C] - the argument FUN_000458C8 takes in EBX (0x458D4).  A null or empty array is
        /// the interactive screen.  Word 0 is the showroom zone the pointer "moves to" once the
        /// 1000 ms timer [0x46A90] runs out, and every following word is one panel answer, one
        /// timer each: 0 accepts, anything else cancels (0x45FF7..0x4602B reads the word, AX = 2
        /// when it is non-zero and 1 when it is zero, and the handler 0x460E9 takes AX = 1 as
        /// Accept).  With the pointer set the screen reads no input at all - the zone map hit test
        /// (0x45A8A), the panel hit test (0x45FEE) and the Enter/mouse tests are all in the
        /// <c>[0x46A8C] == 0</c> branch - except Escape, which still cancels.  No shipped call site
        /// passes one: all six (0x55A22, 0x55A50, 0x55AEB, 0x55B19, 0x55C15, 0x55C43) do
        /// <c>XOR EBX,EBX</c>, so this is the screen's attract/demo hook, reachable from a script.
        /// </summary>
        public int[] IdleWords { get; set; }

        /// <summary>The word [0x46A8C] currently points at, for tests and probes.</summary>
        public int IdleIndex => _idleIndex;

        /// <summary>True while the armed word's own second is running ([0x46A92] != 0).</summary>
        public bool IdleArmed => _idleArmed;

        /// <summary>The View panel's own data while it is up (FUN_00046a94); null otherwise.</summary>
        public VehicleViewArt ViewArt => _view;

        /// <summary>The turning model inside the View panel; null when the view is closed.</summary>
        public VehicleModelView ModelView => _modelView;

        /// <summary>
        /// The craft the showroom refuses to hover: the original compares the zone with the vehicle the
        /// screen was entered with ([0x457F4], 0x45add) and answers zone 0 - "you already have that one".
        /// </summary>
        public int ReservedZone { get; set; }

        /// <summary>True while CAR&lt;n-1&gt;P1.SPR is drawn for <see cref="ReservedZone"/> (0x470E7).</summary>
        public bool ReservedVisible => _reserved != null && _reserved.gameObject.activeSelf;

        /// <summary>The selection arrow the showroom shows above the hovered craft.</summary>
        public Image Arrow => _arrow;

        /// <summary>True while the selection arrow is drawn.</summary>
        public bool ArrowVisible => _arrow != null && _arrow.gameObject.activeSelf;

        /// <summary>
        /// Set when Escape is pressed in the showroom (0x45A76): FUN_000458C8 returns 0, so the mode
        /// branch (0x55AF3/0x55B21) cancels the showroom.  The controller clears the request.
        /// </summary>
        public bool CancelRequested { get; set; }

        /// <summary>
        /// Which player's name the title alternates to.  The screen is entered with the player number in
        /// [0x457F4]; the title alternation at 0x4717e picks PLY1 when it is 0 and PLY2 when it is set.
        /// </summary>
        public bool PlayerTwo { get; set; }

        /// <summary>
        /// True when the screen is on the split-screen path ([0x543F4] == 1): only then does the title
        /// alternate TITL &lt;-&gt; PLY1/PLY2 (FUN_00047150 compares [0x543F4] with 1 at 0x47151).
        /// </summary>
        public bool SplitScreen { get; set; }

        /// <summary>The fade level the palette is heading for: 0x4000 grey, 0 colour.</summary>
        public int RampTarget { get; private set; }

        /// <summary>
        /// Set when Accept is answered (0x46134): the craft's zone, for the screen that follows.  The
        /// controller clears the request once it has opened the track list.
        /// </summary>
        public bool AcceptRequested { get; set; }

        /// <summary>The craft zone the panel's Accept answered with (1..10), or 0.</summary>
        public int AcceptedZone { get; private set; }

        /// <summary>True once every picture came out of the content source.</summary>
        public bool Ready { get; private set; }

        public bool Visible { get; private set; }
        public VehicleArt Art => _art;
        public RectTransform Screen => screen;

        /// <summary>The title line's current text, for tests and probes.</summary>
        public string TitleText => _titleText != null ? _titleText.text : null;

        /// <summary>One panel slot label's current text (0 Accept, 1 Cancel, 2 View).</summary>
        public string PanelLabelText(int index) =>
            _panelLabels != null && index >= 0 && index < _panelLabels.Length && _panelLabels[index] != null
                ? _panelLabels[index].text : null;

        /// <summary>One View description line's current text, for tests and probes.</summary>
        public string ViewLineText(int index) =>
            _viewLines != null && index >= 0 && index < _viewLines.Length && _viewLines[index] != null
                ? _viewLines[index].text : null;

        /// <summary>0..4 per craft: the animation frame the showroom is showing (0 = the background).</summary>
        public int FrameAt(int index) => _frames[index];

        /// <summary>For the scene builder and the tests.</summary>
        public void Configure(RectTransform screenRect) => screen = screenRect;

        void Awake()
        {
            _canvas = GetComponent<Canvas>();
            if (screen == null) screen = transform as RectTransform;
        }

        void OnEnable()
        {
            ConfigurationSettings.Changed += OnConfigurationChanged;
            if (Ready) RefreshLanguage();
        }

        void OnDisable()
        {
            ConfigurationSettings.Changed -= OnConfigurationChanged;
        }

        void OnDestroy()
        {
            ConfigurationSettings.Changed -= OnConfigurationChanged;
            if (_grey != null) Destroy(_grey);
            if (_titleGrey != null) Destroy(_titleGrey);
            if (_voice != null && _voice.clip != null) Destroy(_voice.clip);
            FrontEnd()?.StopVehiclePanelSample();
            _art?.Release();
        }

        void OnConfigurationChanged()
        {
            if (!ConfigurationSettings.EnsureLoaded().speech)
            {
                if (_voice != null && _voice.isPlaying) _voice.Stop();
                FrontEnd()?.StopVehiclePanelSample();
            }
            RefreshLanguage();
        }

        /// <summary>
        /// Re-reads CH_TEAM.ST&lt;language&gt; (title and panel labels) and VIEWCAR.ST&lt;language&gt;
        /// (the open View description) after the configuration language changed.
        /// </summary>
        public bool RefreshLanguage()
        {
            if (!Ready || _art == null) return false;
            int language = Localisation.Language;
            if (language == _art.Language) return true;

            if (!_art.ReloadStrings(language, out ContentProblem problem))
            {
                Debug.LogError("VehicleScreen: the vehicle string table failed: " + problem, this);
                return false;
            }

            _titleNormal = _art.TextOf(VehicleArt.TitleTag, out _) ?? string.Empty;
            _titleAlternate = _art.TextOf(PlayerTwo ? VehicleArt.PlayerTwoTag : VehicleArt.PlayerOneTag, out _) ??
                              string.Empty;
            if (_titleText != null)
                _titleText.text = !SplitScreen || _titleSide == 0 || string.IsNullOrEmpty(_titleAlternate)
                    ? _titleNormal : _titleAlternate;

            if (_panel != null)
            {
                for (int i = 0; i < _panel.Labels.Length && i < _panelLabels.Length; i++)
                {
                    string label = _art.TextOf(VehicleArt.ButtonTags[i], out _);
                    if (label == null) continue;
                    _panel.Labels[i] = label;
                    if (_panelLabels[i] != null && _panelLabels[i].gameObject.activeSelf)
                        _panelLabels[i].text = label;
                }
            }

            if (_view != null)
            {
                if (!_art.TryBuildView(SelectedZone, language, out var view, out problem))
                {
                    Debug.LogError("VehicleScreen: the view for zone " + SelectedZone +
                                   " could not be relabelled: " + problem, this);
                    return false;
                }

                _view = view;
                if (_portrait != null) _portrait.sprite = _view.Picture;
                ShowViewLines();
            }

            return true;
        }

        /// <summary>Builds the screen from the scene's authored layers and the user's archive.</summary>
        public bool SetUp(out ContentProblem problem)
        {
            Ready = false;
            if (screen == null) screen = transform as RectTransform;
            if (screen == null)
            {
                problem = new ContentProblem(ContentError.NotFound, "the vehicle screen has no 320x200 rect");
                return false;
            }

            if (_background == null || _crafts == null || _crafts.Length < VehicleArt.CraftCount ||
                _arrow == null || _arrow.sprite == null || _titleText == null || _portrait == null ||
                _modelImage == null || _panelLabels == null || _panelLabels.Length < VehicleArt.ButtonCount ||
                _viewLines == null || _viewLines.Length < VehicleView.MaxLines || _modelView == null)
            {
                problem = new ContentProblem(ContentError.MissingEntry,
                    "the vehicle screen's layers are not all assigned in the scene");
                return false;
            }

            for (int i = 0; i < VehicleArt.CraftCount; i++)
            {
                if (_crafts[i] != null) continue;
                problem = new ContentProblem(ContentError.MissingEntry,
                    "the vehicle screen's craft " + (i + 1) + " is not assigned in the scene");
                return false;
            }

            for (int i = 0; i < VehicleArt.ButtonCount; i++)
            {
                if (_panelLabels[i] != null) continue;
                problem = new ContentProblem(ContentError.MissingEntry,
                    "the vehicle screen's slot label " + (i + 1) + " is not assigned in the scene");
                return false;
            }

            for (int i = 0; i < VehicleView.MaxLines; i++)
            {
                if (_viewLines[i] != null) continue;
                problem = new ContentProblem(ContentError.MissingEntry,
                    "the vehicle screen's description line " + (i + 1) + " is not assigned in the scene");
                return false;
            }

            _art = new VehicleArt();
            if (!_art.TryBuild(out problem)) return false;

            _grey = CreateGreyMaterial();
            _background.raycastTarget = false;
            _background.preserveAspect = false;
            if (_grey != null) _background.material = _grey;
            _background.sprite = _art.Background;
            Place(_background, 0, 0, VehicleArt.ScreenWidth, VehicleArt.ScreenHeight);

            _titleText.color = _art.TitleColour();
            BuildTitleLine();

            for (int i = 0; i < _crafts.Length; i++)
            {
                var craft = _art.Crafts[i];
                var image = _crafts[i];
                image.raycastTarget = false;
                image.preserveAspect = false;
                if (_grey != null) image.material = _grey;
                Place(image, craft.X, craft.Y, craft.Width, craft.Height);
                SetCraftFrame(i, 0);
            }

            _portrait.raycastTarget = false;
            _portrait.preserveAspect = false;
            _portrait.gameObject.SetActive(false);
            _modelImage.raycastTarget = false;
            _modelImage.gameObject.SetActive(false);
            if (_reserved != null)
            {
                _reserved.raycastTarget = false;
                _reserved.preserveAspect = false;
                if (_grey != null) _reserved.material = _grey;
                _reserved.gameObject.SetActive(false);
            }

            var arrowRect = (RectTransform)_arrow.transform;
            arrowRect.anchorMin = new Vector2(0f, 1f);
            arrowRect.anchorMax = new Vector2(0f, 1f);
            arrowRect.pivot = new Vector2(0f, 1f);
            arrowRect.sizeDelta = new Vector2(ArrowSize, ArrowSize);
            _arrow.raycastTarget = false;
            _arrow.preserveAspect = false;
            _arrow.gameObject.SetActive(false);
            ClearPanelLabels();
            ClearViewLines();
            _panel = null;
            _view = null;

            _titleNormal = _art.TextOf(VehicleArt.TitleTag, out problem);
            if (_titleNormal == null)
                Debug.LogWarning("VehicleScreen: the title could not be read: " + problem, this);
            _titleNormal = _titleNormal ?? string.Empty;
            _titleAlternate = _art.TextOf(PlayerTwo ? VehicleArt.PlayerTwoTag : VehicleArt.PlayerOneTag, out _) ??
                              string.Empty;
            if (_titleText != null) _titleText.text = _titleNormal;

            Ready = true;
            Reset();
            problem = null;
            return true;
        }

        /// <summary>Back to the showroom in colour, with every craft at its background frame.</summary>
        public void Reset()
        {
            SelectedZone = 0;
            HoverZone = 0;
            HoverSlot = 0;
            PointerOnCraft = false;
            Level = 0;
            ZoomLevel = 0;
            Phase = Stage.Showroom;
            AcceptRequested = false;
            CancelRequested = false;
            AcceptedZone = 0;
            RampTarget = 0;            // 0x45A36: [0x462E2] = 0 - back to full colour
            _animationClock = 0f;
            _titleClock = 0f;
            _titleSide = 0;
            _frameClock = 0f;
            _arrowClock = 0f;

            // 0x458DA/0x458E3: the scripted idle state is set up once per entry into the screen -
            // the timer at 1000 ms, the flag and the pointer at its first word
            _idleIndex = 0;
            _idleTimer = IdleTimeoutMs;
            _idleArmed = false;

            // 0x46FCC on entry: the title's own state starts at TITL on every call
            if (_art != null)
                _titleAlternate = _art.TextOf(PlayerTwo ? VehicleArt.PlayerTwoTag : VehicleArt.PlayerOneTag, out _) ??
                                  string.Empty;
            if (_titleText != null) _titleText.text = _titleNormal ?? string.Empty;

            for (int i = 0; i < _frames.Length; i++) _frames[i] = 0;
            if (_crafts != null)
                for (int i = 0; i < _crafts.Length; i++) SetCraftFrame(i, 0);

            ReleaseView();
            ReleasePanel();
            ApplyReserved();
            ApplyLevel();
            RefreshArrow();
        }

        /// <summary>
        /// 0x470E7..0x47108: when [0x457F4] is not zero the showroom draws CAR&lt;n-1&gt;P1.SPR at the
        /// table position 0x47128 + (n-1)*4 - player 2's screen, entered with player 1's vehicle.
        /// </summary>
        void ApplyReserved()
        {
            if (_reserved == null) return;
            if (_art == null || ReservedZone < 1 || ReservedZone > VehicleArt.CraftCount ||
                !_art.TryBuildReserved(ReservedZone, out Sprite sprite, out _))
            {
                _reserved.gameObject.SetActive(false);
                return;
            }

            VehicleArt.ReservedPosition(ReservedZone, out int x, out int y);
            _reserved.sprite = sprite;
            Place(_reserved, x, y, (int)sprite.rect.width, (int)sprite.rect.height);
            _reserved.gameObject.SetActive(true);
        }

        public void SetVisible(bool visible)
        {
            if (_canvas == null) _canvas = GetComponent<Canvas>();
            if (_canvas != null) _canvas.enabled = visible;
            Visible = visible;
            RefreshArrow();
        }

        /// <summary>
        /// One frame of the screen's own clock.  <paramref name="confirm"/> is the mouse button or Enter
        /// (the handler at 0x1FED6 posts the button as key 0x80) and <paramref name="cancel"/> is Escape.
        /// </summary>
        public void Tick(float deltaTime, bool confirm, bool cancel) => Tick(deltaTime, confirm, cancel, false);

        /// <summary>
        /// The same tick with the confirm split by source: <paramref name="pointerClick"/> is the
        /// mouse button alone (the posted key 0x80), which over the craft silhouette plays the panel's
        /// sample instead of accepting (0x4609C..0x460E4); Enter/gamepad keeps the Accept answer.
        /// </summary>
        public void Tick(float deltaTime, bool confirm, bool cancel, bool pointerClick)
        {
            if (!Ready) return;

            _arrowClock += deltaTime;

            switch (Phase)
            {
                case Stage.Showroom:
                    TickShowroom(deltaTime, confirm, cancel);
                    break;

                case Stage.Fading:
                    RampLevel(deltaTime);
                    if (Level >= GreyTarget) BeginZoomIn();
                    break;

                case Stage.ZoomingIn:
                    StepZoom(deltaTime, 1);
                    if (ZoomLevel >= GreyTarget)
                    {
                        ZoomLevel = GreyTarget;
                        ApplyZoom();
                        Phase = Stage.Panel;
                        SetHoverSlot(-1);
                    }
                    break;

                case Stage.Panel:
                    TickPanel(deltaTime, confirm, cancel, pointerClick);
                    break;

                case Stage.View:
                    // 0x46d4f..0x46d77: any key, the mouse button or Escape closes the panel (tested with
                    // FUN_000204f5, which *clears* the key, so the click that opened it cannot close it)
                    TickView(deltaTime, confirm || cancel);
                    break;

                case Stage.ZoomingOut:
                    StepZoom(deltaTime, -1);
                    if (ZoomLevel <= 0)
                    {
                        ZoomLevel = 0;
                        ApplyZoom();
                        ReleasePanel();
                        Phase = Stage.Showroom;
                        RampTarget = 0;
                    }
                    break;
            }

            RefreshArrow();
        }

        /// <summary>Where the pointer is: the showroom's zone, or the panel's slot (0 = none).</summary>
        public void Point(float x, float y)
        {
            if (!Ready) return;

            // with a script the pointer is not read at all (0x45A8A, 0x45FEE take the [0x46A8C] != 0
            // branch instead of the hit tests)
            if (IdleWords != null) return;

            if (Phase == Stage.Showroom)
            {
                int zone = _art.Zones.ZoneAt(Mathf.FloorToInt(x), Mathf.FloorToInt(y));
                if (zone == ReservedZone) zone = 0;
                if (zone >= 1 && zone <= VehicleArt.CraftCount) SetHoverZone(zone);
                else SetHoverZone(0);
                return;
            }

            if (Phase != Stage.Panel) return;

            // 0x4603c: the panel's hit list is tested with the pointer moved by the panel's own origin
            int panelX = Mathf.FloorToInt(x) - VehicleArt.PanelX;
            int panelY = Mathf.FloorToInt(y) - VehicleArt.PanelY;

            // records 0..2 of the list (0x4699e) are Accept / Cancel / View, in that order
            // (FUN_0005b84e returns 1 + index)
            for (int i = 0; i < VehicleArt.PanelSlots.Length; i++)
            {
                var slot = VehicleArt.PanelSlots[i];
                if (panelX < slot.x || panelX >= slot.xMax) continue;
                if (panelY < slot.y || panelY >= slot.yMax) continue;
                SetHoverSlot(i);
                return;
            }

            // record 3 (0x469b6, filled at 0x45ef4 from the table at 0x469be and moved by the panel
            // origin) is the selected craft's own silhouette: the handler's else branch answers it
            // Accept, but no lit picture is drawn for it (0x4604d skips the blit) and a mouse click
            // there plays the craft's sample instead (0x460b3)
            var craft = VehicleArt.PanelCraftRects[Mathf.Clamp(SelectedZone, 1, VehicleArt.CraftCount) - 1];
            int cx = craft.x - VehicleArt.PanelX, cy = craft.y - VehicleArt.PanelY;
            if (panelX >= cx && panelX <= cx + craft.width - 1 &&
                panelY >= cy && panelY <= cy + craft.height - 1)
            {
                SetHoverSlot(0, false);
                PointerOnCraft = true;
                RefreshArrow();
                return;
            }

            SetHoverSlot(-1);
        }

        /// <summary>The name of the panel's slot <paramref name="slot"/>: 0 Accept, 1 Cancel, 2 View.</summary>
        public static string SlotName(int slot) =>
            slot == 1 ? "Cancel" : slot == 2 ? "View" : slot == 0 ? "Accept" : "none";


        /// <summary>
        /// FUN_0005ba9c: the destination rectangle at <paramref name="level"/>, interpolated from the
        /// selected craft's centre (level 0, a single pixel) to the portrait's own place (0x4000).
        /// The original interpolates the rectangle's two corners:
        /// <c>result = to + (from - to) * level / 16384</c> with <c>from</c> the panel's rect and
        /// <c>to</c> the craft's centre, so level 0 collapses onto the craft and 0x4000 is the panel.
        /// </summary>
        public static RectInt ZoomRect(int level, int craftX, int craftY, int craftWidth, int craftHeight,
                                       int panelX, int panelY, int width, int height)
        {
            int centreX = craftX + craftWidth / 2;
            int centreY = craftY + craftHeight / 2;

            int x1 = Interpolate(panelX, centreX, level);
            int y1 = Interpolate(panelY, centreY, level);
            int x2 = Interpolate(panelX + width - 1, centreX, level);
            int y2 = Interpolate(panelY + height - 1, centreY, level);

            return new RectInt(x1, y1, x2 - x1 + 1, y2 - y1 + 1);
        }

        /// <summary>The original's <c>to + (from - to) * level / 16384</c>.</summary>
        static int Interpolate(int from, int to, int level) =>
            to + (from - to) * level / GreyTarget;

        void TickShowroom(float deltaTime, bool confirm, bool cancel)
        {
            // 0x45A76: Escape in the showroom leaves FUN_000458C8 with AX = 0
            if (cancel)
            {
                CancelRequested = true;
                return;
            }

            RampLevel(deltaTime);
            AnimateCrafts(deltaTime);
            AlternateTitle(deltaTime);

            if (IdleWords != null)
            {
                TickShowroomIdle(deltaTime);
                return;
            }

            if (confirm && HoverZone != 0)
            {
                SelectedZone = HoverZone;
                SetHoverZone(0);
                RampTarget = GreyTarget; // 0x45d09
                Phase = Stage.Fading;
            }
        }

        /// <summary>
        /// 0x45A8A..0x45ACF and 0x45C9D..0x45CEB with the script pointer set: the showroom's hover
        /// zone is cleared and read back from the script's current word after a 1000 ms timer, and
        /// the word's own second later confirms that zone, which starts the palette fade.
        /// </summary>
        void TickShowroomIdle(float deltaTime)
        {
            int deltaMs = DeltaMilliseconds(deltaTime);

            if (!_idleArmed)
            {
                if (HoverZone != 0) SetHoverZone(0);          // 0x45A9D: [0x457EC] = 0
                if (IdleElapsed(deltaMs))                      // 0x45AAB..0x45ACF
                {
                    _idleTimer = IdleTimeoutMs;
                    _idleArmed = true;
                    int zone = IdleWord(_idleIndex);
                    SetHoverZone(zone == ReservedZone ? 0 : zone);   // 0x45ADD
                }
            }

            // 0x45CA6..0x45CEB runs in the same frame as the arming above, so the flag's own second
            // is counted from the moment the word was read
            if (_idleArmed && IdleElapsed(deltaMs))
            {
                _idleTimer = IdleTimeoutMs;
                _idleArmed = false;
                if (HoverZone != 0)                            // 0x45CEE
                {
                    SelectedZone = HoverZone;
                    SetHoverZone(0);
                    RampTarget = GreyTarget;                   // 0x45D09
                    Phase = Stage.Fading;
                }
            }
        }

        /// <summary>
        /// The script's word <paramref name="index"/>.  The original reads past the table where the
        /// caller's own words end (no terminator exists), so a missing word reads as 0: "no zone" in
        /// the showroom, Accept in the panel.
        /// </summary>
        int IdleWord(int index) =>
            IdleWords != null && index >= 0 && index < IdleWords.Length ? IdleWords[index] : 0;

        /// <summary>The frame delta in whole milliseconds, clamped like FUN_00012F2C's 1000.</summary>
        static int DeltaMilliseconds(float deltaTime) =>
            Mathf.Clamp(Mathf.RoundToInt(deltaTime * 1000f), 0, 1000);

        /// <summary>
        /// 0x45AAB / 0x45CB5 / 0x45FFC: <c>SUB word [0x46A90], AX</c> - a 16-bit countdown whose
        /// "fired" branch is the signed borrow the JNS skips, so only a negative result fires.
        /// </summary>
        bool IdleElapsed(int deltaMs) => (_idleTimer -= deltaMs) < 0;

        void TickPanel(float deltaTime, bool confirm, bool cancel, bool pointerClick)
        {
            if (cancel)
            {
                BeginCancel();
                return;
            }

            if (IdleWords != null)
            {
                // 0x45FEE..0x4602B: the pointer hit test and the Enter/mouse tests are skipped; each
                // 1000 ms the pointer advances one word and its answer is taken - AX = 2 when the
                // word is non-zero (Cancel) and 1 when it is zero (Accept)
                if (!IdleElapsed(DeltaMilliseconds(deltaTime))) return;
                _idleTimer = IdleTimeoutMs;
                _idleIndex++;
                Answer(IdleWord(_idleIndex) == 0 ? 1 : 2);
                return;
            }

            if (!confirm) return;

            // 0x4609C..0x460E4: the mouse button (0x80) over the craft silhouette stops the previous
            // panel sample, plays this craft's own sample (FUN_00011184, Speech-gated) and loops
            // without accepting.  Enter and the buttons below go to 0x460E9's confirm branch.
            if (pointerClick && PointerOnCraft)
            {
                PlayPanelSample();
                return;
            }

            switch (HoverSlot)
            {
                case 1:
                    Answer(2);
                    break;

                case 2:
                    Answer(3);
                    break;

                case 0:
                    Answer(1);
                    break;
            }
        }

        /// <summary>0x460E9: AX = 2 cancels, 3 opens the View, anything else (1) accepts.</summary>
        void Answer(int answer)
        {
            FrontEnd()?.StopVehiclePanelSample();

            switch (answer)
            {
                case 2:
                    BeginCancel();
                    break;

                case 3:
                    BeginView();
                    break;

                default:
                    // 0x46134: Accept answers the race set-up with the craft's zone; the next screen in
                    // the original is the track list (FUN_0005ad44), which the controller opens
                    AcceptedZone = SelectedZone;
                    AcceptRequested = true;
                    break;
            }
        }

        /// <summary>The panel's per-craft sample (table 0x45842, played at 0x460B3), Speech-gated.</summary>
        void PlayPanelSample()
        {
            FrontEnd()?.PlayVehiclePanelSample(SelectedZone);
        }

        FrontEndAudio FrontEnd()
        {
            var bootstrap = GameBootstrap.Instance != null ? GameBootstrap.Instance
                                                           : FindFirstObjectByType<GameBootstrap>();
            return bootstrap != null ? bootstrap.FrontEndAudio : null;
        }

        /// <summary>
        /// The click that opens the panel: the target becomes 0x4000 and the level ramps.  The step is
        /// twice the level (0x45c4a: AX = (0x8000 * level) >> 14), which triples it every frame; the
        /// original's level starts at 0, where that step is 0, so the first step here is one unit.
        /// </summary>
        void RampLevel(float deltaTime)
        {
            if (Level == RampTarget) return;

            _frameClock += deltaTime;
            float frame = 1f / ScreenHz;
            int steps = Mathf.FloorToInt(_frameClock / frame);
            if (steps <= 0) return;
            _frameClock -= steps * frame;

            for (int i = 0; i < steps && Level != RampTarget; i++) Level = Ramp(Level, RampTarget);
            ApplyLevel();
        }

        /// <summary>
        /// One frame of the palette ramp: the level moves by twice itself toward the target, so it
        /// triples (0x45c4a: <c>AX = (0x8000 * level) >> 14</c>).  The original's level is 0 in the
        /// showroom, where that step is 0, so a step of at least one is taken here instead.
        /// </summary>
        public static int Ramp(int level, int target)
        {
            if (level == target) return level;

            int step = 2 * level;
            if (step <= 0) step = 1;

            return target > level ? Mathf.Min(level + step, target) : Mathf.Max(level - step, target);
        }

        /// <summary>
        /// FUN_00047150's 100-tick step: the craft under the pointer advances one of its four frames
        /// (and stops at the fourth, 0x471cf compares with 4), every other craft rewinds toward its
        /// background state.  <paramref name="frames"/> is indexed by craft, zone = index + 1.
        /// </summary>
        public static void StepFrames(int[] frames, int hoverZone)
        {
            if (frames == null) return;

            for (int i = 0; i < frames.Length; i++)
            {
                if (i + 1 == hoverZone)
                {
                    if (frames[i] != 4) frames[i]++;
                }
                else if (frames[i] != 0)
                {
                    frames[i]--;
                }
            }
        }

        /// <summary>FUN_00047150: one step per 100 ticks, the hovered craft forward, the rest back.</summary>
        void AnimateCrafts(float deltaTime)
        {
            _animationClock += deltaTime;

            while (_animationClock >= AnimationSeconds)
            {
                _animationClock -= AnimationSeconds;
                StepFrames(_frames, HoverZone);
                for (int i = 0; i < _frames.Length; i++) SetCraftFrame(i, _frames[i]);
            }
        }

        /// <summary>
        /// 0x47150: every 1500 ms the title swaps between TITL and PLY1 / PLY2 - the player's own name on
        /// the two-player path (0x47176 compares [0x457F4] with 0 and takes "PLY2" when set).
        /// </summary>
        void AlternateTitle(float deltaTime)
        {
            // 0x47151: the alternation is the split-screen path's alone ([0x543F4] == 1)
            if (!SplitScreen) return;
            if (string.IsNullOrEmpty(_titleAlternate) || _titleText == null) return;

            _titleClock += deltaTime;
            if (_titleClock < TitleSeconds) return;

            _titleClock -= TitleSeconds;
            _titleSide ^= 1;
            _titleText.text = _titleSide == 0 ? _titleNormal : _titleAlternate;
        }

        void SetHoverZone(int zone)
        {
            HoverZone = zone;
            RefreshArrow();
        }

        void SetHoverSlot(int slot) => SetHoverSlot(slot, true);

        void SetHoverSlot(int slot, bool light)
        {
            HoverSlot = slot;
            PointerOnCraft = false;
            if (_portrait != null && _panel != null)
            {
                // 0x46032/0x46052: the panel is redrawn with the picture under the pointer blitted
                // over it; the craft's own record (4) has no picture (0x4604d), so the bare panel stays
                int index = light && slot >= 0 && slot < _panel.Panels.Length - 1 ? slot + 1 : 0;
                _portrait.sprite = _panel.Panels[index];
            }
            RefreshArrow();
        }

        /// <summary>
        /// The showroom's three horizontal rows, top to bottom, listed by the zones that sit on
        /// each (CH_TEAM's own layout: three crafts in the back, four across the middle, three in
        /// the front; the measured FR1 rectangles in docs/formats/vehicle-select.md put their
        /// centres at y 58-61, 86-105 and 131-159).  The order within a row is taken from the
        /// crafts' x positions (<see cref="SelectableRow"/>), not from this table.
        /// </summary>
        static readonly int[][] Rows =
        {
            new[] { 10, 9, 5 },
            new[] { 7, 6, 8, 4 },
            new[] { 2, 1, 3 },
        };

        /// <summary>
        /// Gamepad navigation by where the options are drawn.  The showroom keeps its three rows
        /// whole: left/right step to the craft beside the hovered one on the same row (a row's ends
        /// hold, and the reserved craft is passed over); up/down move to the row above/below and
        /// land on the craft of that row nearest in x.  The panel's Accept / Cancel / View are
        /// stacked, so up/down walk them and left/right stay put.
        /// </summary>
        public void Navigate(int dx, int dy)
        {
            if (!Ready || (dx == 0 && dy == 0)) return;
            // the scripted screen reads no input: the key and pointer tests are all in the
            // [0x46A8C] == 0 branches
            if (IdleWords != null) return;

            if (Phase == Stage.Showroom)
            {
                int next = NearestCraft(HoverZone, dx, dy);
                if (next != 0) SetHoverZone(next);
                return;
            }

            if (Phase == Stage.Panel)
            {
                int next = NearestSlot(HoverSlot, dx, dy);
                if (next >= 0) SetHoverSlot(next);
            }
        }

        /// <summary>
        /// The craft one press toward (<paramref name="dx"/>, <paramref name="dy"/>) reaches from
        /// <paramref name="from"/>, or 0 when there is nowhere to go.  With nothing hovered the
        /// first selectable craft is returned.
        /// </summary>
        int NearestCraft(int from, int dx, int dy)
        {
            if (_art == null || _art.Crafts == null) return 0;
            int row = RowOf(from);
            if (row < 0) return FirstCraft();

            int[] zones = SelectableRow(row);
            int index = System.Array.IndexOf(zones, from);
            if (index < 0) return FirstCraft();

            if (dx != 0)
            {
                int beside = index + (dx > 0 ? 1 : -1);
                return beside >= 0 && beside < zones.Length ? zones[beside] : 0;
            }

            int target = row + (dy > 0 ? 1 : -1);
            if (target < 0 || target >= Rows.Length) return 0;

            int[] others = SelectableRow(target);
            if (others.Length == 0) return 0;

            int px = CentreX(from);
            int best = 0;
            int bestDistance = int.MaxValue;
            for (int i = 0; i < others.Length; i++)
            {
                int distance = Mathf.Abs(CentreX(others[i]) - px);
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                best = others[i];
            }
            return best;
        }

        static int RowOf(int zone)
        {
            for (int row = 0; row < Rows.Length; row++)
                for (int i = 0; i < Rows[row].Length; i++)
                    if (Rows[row][i] == zone) return row;
            return -1;
        }

        /// <summary>The row's own crafts left to right (by FR1 centre x) that may be hovered.</summary>
        int[] SelectableRow(int row)
        {
            var zones = new System.Collections.Generic.List<int>(Rows[row].Length);
            foreach (int zone in Rows[row])
            {
                var craft = _art.Crafts[zone - 1];
                if (zone != ReservedZone && craft.Width > 0 && craft.Height > 0) zones.Add(zone);
            }
            zones.Sort((a, b) => CentreX(a).CompareTo(CentreX(b)));
            return zones.ToArray();
        }

        /// <summary>The craft's centre column: x + width / 2 (0x45ec6).</summary>
        int CentreX(int zone) => _art.Crafts[zone - 1].X + _art.Crafts[zone - 1].Width / 2;

        int FirstCraft()
        {
            for (int zone = 1; zone <= VehicleArt.CraftCount; zone++)
            {
                var craft = _art.Crafts[zone - 1];
                if (zone != ReservedZone && craft.Width > 0 && craft.Height > 0) return zone;
            }
            return 0;
        }

        /// <summary>
        /// The panel slot one press toward (<paramref name="dx"/>, <paramref name="dy"/>) reaches
        /// from <paramref name="from"/>, or -1 when no slot lies that way.
        /// </summary>
        int NearestSlot(int from, int dx, int dy)
        {
            int count = VehicleArt.ButtonCount;
            if (from < 0 || from >= count) return dy < 0 || (dy == 0 && dx < 0) ? count - 1 : 0;

            var origin = VehicleArt.PanelSlots[from];
            int px = origin.x + origin.width / 2, py = origin.y + origin.height / 2;
            int best = -1;
            float bestScore = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                if (i == from) continue;
                var slot = VehicleArt.PanelSlots[i];
                int x = slot.x + slot.width / 2, y = slot.y + slot.height / 2;
                if (!Direction(px, py, x, y, dx, dy, out float score) || score >= bestScore) continue;
                bestScore = score;
                best = i;
            }
            return best;
        }

        /// <summary>
        /// True (with the score) when the step from (<paramref name="px"/>, <paramref name="py"/>)
        /// to (<paramref name="x"/>, <paramref name="y"/>) lies in the pressed direction: the
        /// distance along the press plus three times the perpendicular offset.  A target behind the
        /// press or outside its cone (sideways further than 1.5 times the step along) is rejected.
        /// </summary>
        static bool Direction(int px, int py, int x, int y, int dx, int dy, out float score)
        {
            score = 0f;
            int vx = x - px, vy = y - py;
            int along = vx * dx + vy * dy;
            if (along <= 0) return false;
            int across = Mathf.Abs(vx * dy - vy * dx);
            if (across > DirectionCone * along) return false;
            score = along + DirectionSidewaysWeight * across;
            return true;
        }

        /// <summary>A press owns a ~56-degree cone: sideways offset up to 1.5 times the step along.</summary>
        const float DirectionCone = 1.5f;

        /// <summary>A sideways offset counts three times its length against a candidate.</summary>
        const float DirectionSidewaysWeight = 3f;

        /// <summary>
        /// With a gamepad connected the showroom starts on the first selectable craft and the panel
        /// on Accept, so the highlight is already there before any button is pressed.  True when it
        /// selected an option.
        /// </summary>
        public bool PreselectForGamepad()
        {
            if (!Ready) return false;
            if (IdleWords != null) return false;
            if (Phase == Stage.Showroom)
            {
                if (HoverZone >= 1 && HoverZone <= VehicleArt.CraftCount) return false;
                int zone = FirstCraft();
                if (zone == 0) return false;
                SetHoverZone(zone);
                return true;
            }
            if (Phase == Stage.Panel && HoverSlot < 0)
            {
                SetHoverSlot(0);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Shows the selection arrow above the hovered craft in the showroom and hides it everywhere
        /// else; the panel's hover is already drawn by its lit button pictures.
        /// </summary>
        void RefreshArrow()
        {
            if (_arrow == null) return;

            bool show = Ready && Visible && Phase == Stage.Showroom && _art != null && _crafts != null &&
                        HoverZone >= 1 && HoverZone <= VehicleArt.CraftCount &&
                        _crafts[HoverZone - 1] != null;
            if (!show)
            {
                if (_arrow.gameObject.activeSelf) _arrow.gameObject.SetActive(false);
                return;
            }

            if (!_arrow.gameObject.activeSelf) _arrow.gameObject.SetActive(true);

            var craft = _art.Crafts[HoverZone - 1];
            var rect = (RectTransform)_arrow.transform;
            int x = Mathf.RoundToInt(craft.X + craft.Width * 0.5f - ArrowSize * 0.5f);
            int baseY = craft.Y - ArrowSize;
            float phase = _arrowClock / ArrowBobPeriod * 2f * Mathf.PI;
            int bob = Mathf.RoundToInt(Mathf.Sin(phase) * ArrowBobAmplitude);
            rect.anchoredPosition = new Vector2(x, -(baseY + bob));
        }

        void SetCraftFrame(int index, int frame)
        {
            _frames[index] = frame;
            var image = _crafts[index];
            if (image == null) return;

            bool show = frame >= 1 && _art.Crafts[index].IsValid;
            image.enabled = show;
            if (show) image.sprite = _art.Crafts[index].Frames[frame - 1];
        }

        void BeginZoomIn()
        {
            Level = GreyTarget;
            ApplyLevel();

            // 0x45D37: with the fade done the craft's theme is named (FUN_00055EFC(zone)); the HMI
            // driver jumps the front-end sequence to that branch at the next controller 119.
            var bootstrap = GameBootstrap.Instance;
            if (bootstrap != null && bootstrap.Music != null)
                bootstrap.Music.SetTheme(VehicleThemes.ForZone(SelectedZone));

            if (!_art.TryBuildPanel(SelectedZone, out _panel, out var problem))
            {
                Debug.LogError("VehicleScreen: the panel for zone " + SelectedZone + " failed: " + problem, this);
                _panel = null;
                Phase = Stage.Showroom;
                RampTarget = 0;
                return;
            }

            _portrait.sprite = _panel.Portrait;
            _portrait.gameObject.SetActive(true);
            BuildPanelLabels();
            SetHoverSlot(-1);

            ZoomLevel = 0;
            ApplyZoom();
            Phase = Stage.ZoomingIn;
        }

        void BeginCancel()
        {
            FrontEnd()?.StopVehiclePanelSample();
            // 0x46172: Cancel answers FUN_00055EFC(0) before the panel zooms out - the default theme.
            var bootstrap = GameBootstrap.Instance;
            if (bootstrap != null && bootstrap.Music != null)
                bootstrap.Music.ClearTheme();

            SetHoverSlot(-1);
            ZoomLevel = GreyTarget;
            ApplyZoom();
            Phase = Stage.ZoomingOut;
        }

        /// <summary>
        /// FUN_00046a94, the panel's third slot (0x46101): the picture <c>viewcar&lt;n&gt;.spr</c> replaces
        /// the portrait in the portrait's own place, the driver's description is stamped under it, a model
        /// of the ship turns in the window (31,14)-(287,183) and the voice line plays.
        /// </summary>
        void BeginView()
        {
            if (!_art.TryBuildView(SelectedZone, out _view, out var problem))
            {
                Debug.LogError("VehicleScreen: the view for zone " + SelectedZone + " failed: " + problem, this);
                _view = null;
                return;
            }

            PlacePortrait(_view.X, _view.Y, _view.Width, _view.Height);
            _portrait.sprite = _view.Picture;
            _portrait.gameObject.SetActive(true);

            // the panel's picture - and its three labels with it - is gone while the View is up
            ClearPanelLabels();
            ShowViewLines();

            if (_modelImage != null)
            {
                if (_modelView.Show(_view.Model, _art.ViewPalette, out string modelProblem))
                {
                    _modelImage.texture = _modelView.Texture;
                    _modelImage.gameObject.SetActive(true);
                }
                else
                {
                    Debug.LogWarning("VehicleScreen: " + modelProblem, this);
                    _modelImage.gameObject.SetActive(false);
                }
            }

            PlayVoice(_view.Model.Voice);
            Phase = Stage.View;
            RefreshArrow();
        }

        /// <summary>
        /// The View's own frame: the model turns and any key, the mouse button or Escape closes the panel
        /// (0x46d4f..0x46d77 test scancode 0x1c, the posted button 0x80 and 0x01 with FUN_000204f5, which
        /// *clears* the key - so the click that opened the panel cannot close it again).
        /// </summary>
        void TickView(float deltaTime, bool leave)
        {
            if (_modelView != null) _modelView.Tick(deltaTime);
            if (!leave) return;

            ReleaseView();
            HoverSlot = -1;
            Phase = Stage.Panel;
            if (_panel != null)
            {
                PlacePortrait(_panel.X, _panel.Y, _panel.Width, _panel.Height);
                _portrait.sprite = _panel.Panels[0];
                BuildPanelLabels();
            }
            RefreshArrow();
        }

        /// <summary>
        /// Puts the View's pictures and its model away.  The original frees them and re-uploads the
        /// portrait's and the background's palettes (0x46117, 0x46123) before the panel draws again.
        /// </summary>
        void ReleaseView()
        {
            if (_modelView != null) _modelView.Hide();
            if (_modelImage != null) _modelImage.gameObject.SetActive(false);
            ClearViewLines();
            if (_voice != null) _voice.Stop();
            _view = null;
        }

        /// <summary>
        /// The voice line: sample (zone - 1) of sound bank 2, the bank FUN_00052f10 loads at 0x46be4 and
        /// FUN_000530b8 plays at 0x46c95 (the table at 0x46f54 is the identity).  The original passes no
        /// volume word, so it plays at full volume (FUN_00011184 sets [0x79532] = 0).
        /// </summary>
        void PlayVoice(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            if (!ConfigurationSettings.EnsureLoaded().speech) return;   // FUN_00011184's Speech gate

            if (_voice == null)
            {
                _voice = GetComponent<AudioSource>();
                if (_voice == null) _voice = gameObject.AddComponent<AudioSource>();
                _voice.playOnAwake = false;
                _voice.loop = false;
                _voice.spatialBlend = 0f;
                _voice.volume = 1f;
            }

            _voice.Stop();
            var previous = _voice.clip;

            if (!MenuArt.TryRead(id, out byte[] bytes, out var problem))
            {
                Debug.LogWarning("VehicleScreen: no voice line " + id + ": " + problem, this);
                return;
            }

            var sample = SoundSample.Parse(bytes, id);
            if (!sample.Ok)
            {
                Debug.LogWarning("VehicleScreen: " + sample.Problem, this);
                return;
            }

            var clip = SoundClip.Build(sample.Value, id);
            if (clip == null) return;

            _voice.clip = clip;
            _voice.Play();
            if (previous != null)
            {
                if (Application.isPlaying) Destroy(previous);
                else DestroyImmediate(previous);
            }
        }

        void StepZoom(float deltaTime, int direction)
        {
            _frameClock += deltaTime;
            float frame = 1f / ScreenHz;
            int steps = Mathf.FloorToInt(_frameClock / frame);
            if (steps <= 0) return;
            _frameClock -= steps * frame;

            ZoomLevel += direction * ZoomStep * steps;
            if (ZoomLevel < 0) ZoomLevel = 0;
            if (ZoomLevel > GreyTarget) ZoomLevel = GreyTarget;
            ApplyZoom();
        }

        void ApplyZoom()
        {
            if (_panel == null || _portrait == null) return;

            var craft = _art.Crafts[SelectedZone - 1];
            var rect = ZoomRect(ZoomLevel, craft.X, craft.Y, craft.Width, craft.Height,
                                VehicleArt.PanelX, VehicleArt.PanelY, _panel.Width, _panel.Height);

            // the portrait keeps its own size and is *scaled* into the interpolated rectangle, so its
            // slot labels - children of it - are resampled with the picture, as FUN_0005BA9C does
            var place = (RectTransform)_portrait.transform;
            place.anchoredPosition = new Vector2(rect.x, -rect.y);
            place.sizeDelta = new Vector2(_panel.Width, _panel.Height);
            place.localScale = new Vector3(rect.width / (float)_panel.Width,
                                           rect.height / (float)_panel.Height, 1f);
        }

        /// <summary>Puts the portrait at a picture's own place and size, unscaled (the View panel).</summary>
        void PlacePortrait(int x, int y, int width, int height)
        {
            Place(_portrait, x, y, width, height);
            _portrait.transform.localScale = Vector3.one;
        }

        void ReleasePanel()
        {
            ClearPanelLabels();
            if (_portrait != null) _portrait.gameObject.SetActive(false);
            _panel = null;
            HoverSlot = -1;
            PointerOnCraft = false;
            FrontEnd()?.StopVehiclePanelSample();
            RefreshArrow();
        }
        void ApplyLevel()
        {
            if (_grey != null) _grey.SetFloat("_Grey", Mathf.Clamp01(Level / (float)GreyTarget));
            ApplyTitleGrey();
        }

        /// <summary>
        /// The title is part of the showroom, so it greys with it.  The label's colours live in its font
        /// atlas, so the grey is the atlas shader's own <c>_Grey</c> mix - each colour toward its mean,
        /// the law the original applied to the palette entries it stamped with (FUN_0005b9ed).
        /// </summary>
        void ApplyTitleGrey()
        {
            if (_titleText == null) return;

            var source = _titleText.fontSharedMaterial;
            if (source == null || source.shader == null) return;

            if (_titleGrey == null || _titleGreySource != source)
            {
                if (_titleGrey != null) Destroy(_titleGrey);
                _titleGrey = new Material(source) { name = "vehicle title (grey)", hideFlags = HideFlags.DontSave };
                _titleGreySource = source;
            }

            if (_titleText.fontMaterial != _titleGrey) _titleText.fontMaterial = _titleGrey;
            if (_titleGrey.HasProperty("_Grey"))
                _titleGrey.SetFloat("_Grey", Mathf.Clamp01(Level / (float)GreyTarget));
        }

        void LateUpdate()
        {
            if (Visible) ApplyTitleGrey();
        }

        /// <summary>
        /// The title's line: TITL across the whole width at y = 10 (0x470b6, ink 0x90), a TMP label like
        /// every other screen's text.  It is part of the showroom, so the fade's grey material is put on
        /// it - the original greys the title by greying the palette it is drawn through.
        /// </summary>
        void BuildTitleLine()
        {
            if (_titleText == null) return;

            _titleText.color = _art.TitleColour();

            int glyph = _art.TitleFont != null ? _art.TitleFont.Height : 10;
            ScreenText.Place(_titleText, 0f, VehicleArt.TitleY, VehicleArt.ScreenWidth - 1, glyph,
                             ScreenText.AlignCentre);
        }

        /// <summary>
        /// The panel's three slot labels (Accept / Cancel / View): SMALL.FNT centred in each slot's box one
        /// row below its top (0x45e52), the same box the lit button pictures carry them in (0x45df8).  They
        /// hang off the portrait so they zoom and hide with it.
        /// </summary>
        void BuildPanelLabels()
        {
            ClearPanelLabels();
            if (_panel == null || _portrait == null) return;

            int glyph = _art.LabelFont != null ? _art.LabelFont.Height : 10;
            for (int i = 0; i < VehicleArt.ButtonCount && i < _panelLabels.Length; i++)
            {
                var label = _panelLabels[i];
                if (label == null) continue;

                var slot = VehicleArt.PanelSlots[i];
                label.text = i < _panel.Labels.Length ? _panel.Labels[i] : string.Empty;
                label.color = _panel.LabelInk;
                ScreenText.Place(label, slot.x, slot.y + 1, slot.xMax - 1, glyph, ScreenText.AlignCentre);
                label.gameObject.SetActive(true);
            }
        }

        void ClearPanelLabels()
        {
            if (_panelLabels == null) return;
            for (int i = 0; i < _panelLabels.Length; i++)
                if (_panelLabels[i] != null) _panelLabels[i].gameObject.SetActive(false);
        }

        /// <summary>
        /// The View's description: VIEWDESC.FNT, each line centred in the box the front end hands the text
        /// routine (left <see cref="VehicleView.TextLeft"/>, right <see cref="VehicleView.TextRight"/>,
        /// justify 2 at 0x2a4be), at the rows <see cref="VehicleView.Layout"/> wrapped it to.
        /// </summary>
        void ShowViewLines()
        {
            ClearViewLines();
            if (_view == null) return;

            string palette = VehicleView.PictureId(_view.Zone);
            int count = _view.Lines != null ? _view.Lines.Length : 0;
            if (count > _viewLines.Length)
            {
                Debug.LogError("VehicleScreen: the view needs " + count + " description lines, the scene has " +
                               _viewLines.Length, this);
                count = _viewLines.Length;
            }

            for (int i = 0; i < count; i++)
            {
                var label = _viewLines[i];
                if (label == null) continue;

                label.text = _view.Lines[i];
                var hydrator = label.GetComponent<TmpFontHydrator>();
                if (hydrator != null)
                {
                    hydrator.ConfigurePalette(palette);
                    hydrator.ForceRuntimePath = true;
                }
                ScreenText.Place(label, VehicleView.TextLeft, _view.LineY[i], VehicleView.TextRight,
                                 _view.LineHeight, ScreenText.AlignCentre);
                label.gameObject.SetActive(true);
            }
        }

        void ClearViewLines()
        {
            if (_viewLines == null) return;
            for (int i = 0; i < _viewLines.Length; i++)
                if (_viewLines[i] != null) _viewLines[i].gameObject.SetActive(false);
        }

        static void Place(Image image, int x, int y, int width, int height)
        {
            var rect = (RectTransform)image.transform;
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }

        static Material CreateGreyMaterial()
        {
            var shader = Shader.Find("Slipstream/Menu Grey");
            if (shader == null)
            {
                Debug.LogWarning("VehicleScreen: the grey shader is missing - the fade will not show");
                return null;
            }

            return new Material(shader) { name = "vehicle screen (grey)", hideFlags = HideFlags.DontSave };
        }

        /// <summary>
        /// Maps a screen point into the 320x200 rect's top-left coordinates, the space CH_TEAMZ.ZON and
        /// the panel's rectangles are in.
        /// </summary>
        public bool TryPoint(Vector2 screenPosition, out float x, out float y)
        {
            x = y = 0f;
            if (screen == null) return false;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(screen, screenPosition, null, out var local))
                return false;

            var rect = screen.rect;
            x = local.x + rect.width * screen.pivot.x;
            y = rect.height - (local.y + rect.height * screen.pivot.y);
            return true;
        }
    }
}
