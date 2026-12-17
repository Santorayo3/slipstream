// The race HUD, transcribed from the original's draw code (docs/race-screen.md sections 4-6).
//
// Nothing here is placed by eye.  The screen is the original's 320x200 pixel space; every coordinate is
// the constant its routine uses, expressed against the viewport rectangle FUN_00044812 installs:
//
//   x0 = 4, x1 = 0x13B, y0 = 8, y1 = 0xA6
//
// y0 is 8 in the frames the game actually draws: FUN_00044812 reads the cockpit-overlay flag at
// 0x492FC, which starts 0 and which only a pointer-table callback (0x49E6F) ever sets, so the 0x20
// branch is not the state a race is drawn in - `build32/frame-race-grey.png`, a dump of the original's
// 320x200 framebuffer with the dashboard up, puts the clock's ink on row 14 = y0 + 6.
//
// Left-hand elements hang off x0, right-hand ones off x1 (the original reads CX = ECX = x1 for those),
// top ones off y0.  The clock format, the speed divisor, the bar percentages and the console sprite
// family are all the original's own.
//
// The elements themselves live in the scene (the scene carries them; the port never builds a HUD
// at run time), anchored to the screen's top-left, top-right and bottom-centre, so the layout survives
// any aspect ratio.  This component only feeds them the values: text, sprites, fills, visibility.
//
// One original column is 5/6 of a row - 320x200 was shown on a 4:3 screen - so the horizontal half of
// the design is scaled by PixelAspect (anchored positions, sprite widths and each text's localScale.x).
//
// Not drawn yet, because the rule is not read: the view-mode name flash (FUN_00044654's TEXT.FNT line)
// and the sight (FUN_000522C0, docs/race-screen.md section 7.3).
//
// Alignment: the original's text routine has four modes (FUN_0002A439) - 0/1 leave CX where the
// caller put it, 2 centres the line in the clip rectangle, 3 right-aligns it.  The lap line and the
// console's weapon name are drawn in mode 2, so they are centred, not left-aligned; the clock, the
// best lap and the speed are direct blits at an explicit column.
using Slipstream.Content;
using Slipstream.Sim;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Race HUD")]
    [DisallowMultipleComponent]
    public sealed class RaceHud : MonoBehaviour
    {
        // ---------------------------------------------------------------- the original's constants

        public const float ScreenWidth = 320f;
        public const float ScreenHeight = 200f;

        /// <summary>FUN_00044812: the viewport rectangle (docs/race-screen.md section 4).</summary>
        public const float ViewX0 = 4f;
        public const float ViewX1 = 315f;
        public const float ViewY0 = 8f;
        public const float ViewY1 = 166f;

        /// <summary>
        /// One original column in rows: the 320x200 frame was shown on a 4:3 screen, so a column is
        /// 320/200 / (4/3) = 5/6 of a row wide.  Every horizontal design value multiplies by this.
        /// </summary>
        public const float PixelAspect = 5f / 6f;

        const float RankDx = -0x1A, RankDy = 4f;
        const float ClockDx = -0x3C, ClockDy = 6f, BestLapDy = 0x18;
        const float LapDy = 0xF;
        const float SpeedDx = 0xA, SpeedDy = 6f;
        const float CountdownDy = 5f;
        const float BarLeftX0 = 0x18, BarLeftX1 = 0x43, BarRightX0 = 0xFC, BarRightX1 = 0x127;

        /// <summary>The bar rows 0xB8..0xBA sit six rows above the console art's bottom row (0xC0).</summary>
        const float BarYFromBottom = 6f, BarHeight = 3f;

        // ---------------------------------------------------------------- the scene's design

        /// <summary>The clock's left edge: x1 - 0x3C = 255, i.e. 65 columns from the right edge.</summary>
        public const float ClockRight = ScreenWidth - (ViewX1 + ClockDx);
        public const float BestLapRight = ClockRight;
        /// <summary>
        /// The lap line's clip rectangle is columns 0xFD..0x123, 67 columns in from the right edge.
        /// Text mode 2 is *centred* (FUN_0002A439: `CX = left + (right - left + 1 - width) / 2`), so
        /// the line sits in the middle of the rectangle: "LAP  1" (advance 28) starts at column 258,
        /// which is where the original's framebuffer puts its ink.
        /// </summary>
        public const float LapRight = ScreenWidth - 0xFD;
        public const float LapWidth = 0x123 - 0xFD + 1f;
        /// <summary>The rank sprite's right edge is 9 columns from the screen's right edge (289 + 22).</summary>
        public const float RankRight = ScreenWidth - (ViewX1 + RankDx) - 22f;
        public const float SpeedLeft = ViewX0 + SpeedDx;
        public const float SpeedTop = ViewY0 + SpeedDy;
        public const float RankTop = ViewY0 + RankDy;
        public const float ClockTop = ViewY0 + ClockDy;
        public const float LapTop = ViewY0 + LapDy;
        public const float BestLapTop = ViewY0 + BestLapDy;
        public const float CountdownTop = ViewY0 + CountdownDy;

        /// <summary>POS&lt;rank-1&gt;.SPR is 22x27; the console art is 312 wide, 15 + 26 tall.</summary>
        public const float RankWidth = 22f, RankHeight = 27f;
        public const float ConsoleWidth = ViewX1 - ViewX0 + 1f, ConsoleTopHeight = 15f, ConsoleBottomHeight = 26f;

        /// <summary>The bars, in columns from the console's left edge and rows from its bottom edge.</summary>
        public const float BarLeftOffset = BarLeftX0 - ViewX0, BarRightOffset = BarRightX0 - ViewX0;
        public const float BarWidth = BarLeftX1 - BarLeftX0 + 1f;
        public const float BarBottom = BarYFromBottom, BarThickness = BarHeight;

        /// <summary>
        /// The cockpit's weapon display (FUN_000521E4 -> 0x5C12D / 0x5BE65), in columns from the
        /// console's left edge and rows above its bottom edge.  The name and the READY/LOADING line
        /// are **centred** in the clip rectangle 0x80..0xBF - text mode 2 in FUN_0002A439 is
        /// `CX = left + (right - left + 1 - width) / 2`, which is why "Blaster" (28 columns) starts at
        /// column 146 rather than at the rectangle's edge; the charge bar is 0x89..0xB6, whose centre
        /// is the same 159.5.  The READY line is six rows under the name, the bar is on rows
        /// 0xAF..0xB1, and the turbo lamp TURBO_N sits at 0xBE on rows 0xA8..0xB0 (25x9).  The name
        /// is one row higher when an upgraded weapon prints the READY line under it than when the
        /// charge bar is drawn (FUN_0005C12D's 0xA8 vs 0xA9).
        /// </summary>
        public const float WeaponNameOffset = 0x80 - ViewX0;
        public const float WeaponTextWidth = 0xBF - 0x80 + 1f;
        public const float WeaponNameBottom = 19f, WeaponNameBottomBar = 18f;
        public const float WeaponStateBottom = 13f;
        public const float WeaponBarOffset = 0x89 - ViewX0, WeaponBarWidth = 0xB6 - 0x89 + 1f;
        public const float WeaponBarBottom = 15f, WeaponBarHeight = 3f;
        /// <summary>
        /// The turbo lamp's left edge in canvas units, measured from the console's own left edge.
        /// The original blits `TURBO_N` at screen column `0xBE` (190), which is 186 columns from the
        /// viewport's first column - 155 units - but the scene's lamp is tuned to 158.5 and the
        /// builder reproduces that position exactly (a rebuild must not move it back).
        /// </summary>
        public const float TurboLampLeft = 158.5f, TurboLampWidth = 25f, TurboLampHeight = 9f;
        public const float TurboLampBottom = 16f;

        /// <summary>Palette indices the draw code passes to FUN_0002A62A.</summary>
        public const int ClockColour = 0xFE;
        public const int SpeedColour = 0xFC;
        public const int BarColour = 0x39;

        /// <summary>
        /// The opponent comment (docs/race-screen.md section 16): the race loop blits
        /// GAMEF&lt;speaker-1&gt;.SPR at (0x104, 0x28) and then prints the speaker's rank - or
        /// "FINISHED" - with SMALL.FNT in ink 0xFE, centred in columns 0x104..0x137, on the row the
        /// face's own row plus 0x27 lands on (0x58C0E; PUSHAD around the blit leaves EDX at 0x28).
        /// </summary>
        public const float CommentFaceLeft = 0x104, CommentFaceTop = 0x28;
        public const float CommentWidth = 52f, CommentHeight = 48f;
        public const float CommentCaptionTop = 0x28 + 0x27;
        public const float CommentCaptionLeft = 0x104, CommentCaptionWidth = 0x137 - 0x104 + 1f;
        public const int CommentCaptionColour = 0xFE;
        /// <summary>The portrait's right edge is 8 columns from the screen's (260 + 52 = 312).</summary>
        public const float CommentFaceRight = ScreenWidth - (CommentFaceLeft + CommentWidth);
        /// <summary>The caption is centred in its clip rectangle, so the element is anchored by its centre.</summary>
        public const float CommentCaptionCentre = ScreenWidth -
                                                  (CommentCaptionLeft + CommentCaptionWidth * 0.5f);

        /// <summary>FUN_0005733B's five ink indices: the charge bar's two pieces and their outlines.</summary>
        public const int WeaponChargedOutline = 0x85;
        public const int WeaponChargedFill = 0xFC;
        public const int WeaponFullOutline = 0x78;
        public const int WeaponEmptyOutline = 0x33;
        public const int WeaponEmptyFill = 0x39;

        /// <summary>The two divisors at 0x4543B: 715 with the glyph ':' (miles), 444 with ';' (km/h).</summary>
        public const int MilesDivisor = 715;
        public const int KilometreDivisor = 444;

        /// <summary>0x640000: the record's 16.16 damage field at 100 %.</summary>
        public const int FullDamage = 0x640000;

        // ---------------------------------------------------------------- scene references

        [SerializeField] RaceSession session;
        [SerializeField] RaceCamera view;

        [Tooltip("The race palette the ink indices are read from; empty = the track's own.")]
        [SerializeField] string paletteId = "";

        [Tooltip("1 = kilometres (divisor 444, glyph ';'), 0 = miles (715, ':').  0x492DE in the original.")]
        [SerializeField] bool kilometres;

        [Tooltip("The port's own diagnostic line, off by default (never part of the original's screen).")]
        [SerializeField] bool showStatus;

        [Header("Elements authored on the HUD canvas (docs/race-screen.md section 6)")]
        [SerializeField] TMP_Text clock;
        [SerializeField] TMP_Text bestLap;
        [SerializeField] TMP_Text lap;
        [SerializeField] TMP_Text speed;
        [SerializeField] TMP_Text countdown;
        [SerializeField] TMP_Text status;
        [SerializeField] Image rank;
        [SerializeField] Image consoleTop;
        [SerializeField] Image consoleBottom;
        [SerializeField] Image barEngine;
        [SerializeField] Image barControl;

        [Header("The console's weapon display (docs/race-screen.md section 7)")]
        [SerializeField] TMP_Text weaponName;
        [SerializeField] TMP_Text weaponState;
        [SerializeField] WeaponChargeBar weaponBar;
        [SerializeField] Image turboLamp;

        [Header("The opponent comment (docs/race-screen.md section 16)")]
        [SerializeField] RaceComments comments;
        [SerializeField] Image commentFace;
        [SerializeField] TMP_Text commentCaption;

        readonly Color32 _clockFallback = new Color32(255, 255, 0, 255);
        readonly Color32 _speedFallback = new Color32(0, 255, 0, 255);
        readonly Color32 _barFallback = new Color32(146, 28, 28, 255);
        readonly Color32 _weaponChargedOutline = new Color32(113, 65, 24, 255);
        readonly Color32 _weaponChargedFill = new Color32(0, 255, 0, 255);
        readonly Color32 _weaponFullOutline = new Color32(52, 81, 60, 255);
        readonly Color32 _weaponEmptyOutline = new Color32(97, 0, 0, 255);
        readonly Color32 _weaponEmptyFill = new Color32(146, 28, 28, 255);

        string _resolvedPalette;
        bool _coloursApplied;
        int _rank = int.MinValue;
        string _rankId;
        int _consoleIndex = int.MinValue;
        string _commentFaceId;
        string _consoleTopId, _consoleBottomId;
        int _weaponType = int.MinValue, _weaponId, _weaponLevel;
        string _weaponName, _weaponStateText;

        public RaceSession Session
        {
            get => session;
            set => session = value;
        }

        public RaceCamera View
        {
            get => view;
            set => view = value;
        }

        public string PaletteId
        {
            get => paletteId;
            set => paletteId = value;
        }

        public bool Kilometres
        {
            get => kilometres;
            set => kilometres = value;
        }

        public bool ShowStatus
        {
            get => showStatus;
            set => showStatus = value;
        }

        public TMP_Text Clock
        {
            get => clock;
            set => clock = value;
        }

        public TMP_Text BestLap
        {
            get => bestLap;
            set => bestLap = value;
        }

        public TMP_Text Lap
        {
            get => lap;
            set => lap = value;
        }

        public TMP_Text Speed
        {
            get => speed;
            set => speed = value;
        }

        public TMP_Text Countdown
        {
            get => countdown;
            set => countdown = value;
        }

        public TMP_Text Status
        {
            get => status;
            set => status = value;
        }

        public Image Rank
        {
            get => rank;
            set => rank = value;
        }

        public Image ConsoleTop
        {
            get => consoleTop;
            set => consoleTop = value;
        }

        public Image ConsoleBottom
        {
            get => consoleBottom;
            set => consoleBottom = value;
        }

        public Image BarEngine
        {
            get => barEngine;
            set => barEngine = value;
        }

        public Image BarControl
        {
            get => barControl;
            set => barControl = value;
        }

        public TMP_Text WeaponName
        {
            get => weaponName;
            set => weaponName = value;
        }

        public TMP_Text WeaponState
        {
            get => weaponState;
            set => weaponState = value;
        }

        public WeaponChargeBar WeaponBar
        {
            get => weaponBar;
            set => weaponBar = value;
        }

        public Image TurboLamp
        {
            get => turboLamp;
            set => turboLamp = value;
        }

        /// <summary>The machine's comment state this HUD presents (docs/race-screen.md section 16).</summary>
        public RaceComments Comments
        {
            get => comments;
            set => comments = value;
        }

        public Image CommentFace
        {
            get => commentFace;
            set => commentFace = value;
        }

        public TMP_Text CommentCaption
        {
            get => commentCaption;
            set => commentCaption = value;
        }

        void Awake()
        {
            if (status != null) status.gameObject.SetActive(showStatus);
            ApplyColours();
            ApplyConfiguration();
            ConfigurationSettings.Changed += ApplyConfiguration;
        }

        void OnDestroy()
        {
            ConfigurationSettings.Changed -= ApplyConfiguration;
        }

        /// <summary>
        /// The speed row's choice: [0x492de] 0 prints mph over 715, 1 prints km/h over 444
        /// (docs/formats/configuration.md).  The configuration screen raises Changed after saving,
        /// so a choice made from the pause overlay updates the live HUD too.
        /// </summary>
        void ApplyConfiguration()
        {
            var settings = ConfigurationSettings.EnsureLoaded();
            kilometres = settings != null && settings.Kilometres;
        }

        void Update()
        {
            if (session == null) session = FindFirstObjectByType<RaceSession>();
            if (view == null) view = FindFirstObjectByType<RaceCamera>();

            // Before a race the scene's own placeholder values stay on screen, so the canvas is a
            // complete preview of the HUD in the Editor and in the first frames of Play Mode.
            if (session == null || session.State == null) return;

            RaceState state = session.State;
            Sim.DriverRecordTable drivers = state.Drivers;
            int player = RaceSimulation.PlayerRecord;

            if (!_coloursApplied) ApplyColours();

            // clock: the record's +0x0E, formatted by FUN_00017DB4 (docs/race-screen.md 6.1)
            SetText(clock, FormatClock(drivers.LapMs(player)));

            // best lap: the second clock, drawn only when 0x456BC is not -1
            ushort best = drivers.BestLapMs(player);
            SetVisible(bestLap, best != 0);
            if (best != 0) SetText(bestLap, FormatClock(best));

            // lap number: "=%2ld" of the record's +0x20, at y0 + 0xF.  TIME.FNT's '=' glyph is the
            // word "LAP" (its advance is 23 and its ink is L-A-P), and the original skips the whole
            // line while the lap is 0 (`CMP [0x456B4],0` at 0x4550E).
            int lapNumber = drivers.Lap(player);
            SetVisible(lap, lapNumber != 0);
            if (lapNumber != 0) SetText(lap, "=" + lapNumber.ToString().PadLeft(2));

            // speed: FUN_00052014's value over the divisor, then the unit glyph (':' is the SPEED font's
            // "mph" glyph, ';' its "km/h")
            int divisor = kilometres ? KilometreDivisor : MilesDivisor;
            SetText(speed, (session.PlayerSpeed / divisor) + (kilometres ? ";" : ":"));

            // rank sprite: POS<rank-1>.SPR at (x1-0x1A, y0+4); rank 0 means "not drawn"
            SetRank(drivers.Rank(player));

            // countdown: "Prepare to Race <n>" while 0x54408 is non-zero
            ushort countdownValue = state.Countdown;
            SetVisible(countdown, countdownValue != 0);
            if (countdownValue != 0) SetText(countdown, "Prepare to Race " + (char)('0' + countdownValue));

            // the two bars, percent of the 16.16 damage fields
            SetBar(barEngine, drivers.EngineDamage(player));
            SetBar(barControl, drivers.ControlDamage(player));

            SetConsoles(session.PlayerConsoleIndex);
            SetWeapon(state);
            SetComment();

            if (showStatus && status != null)
            {
                string line = "P" + state.Phase.ToString("x2") + "  TRACK " + state.Track + "  SLOT 0x" +
                              drivers.Slot(player).ToString("x3") + "  LAP " + lapNumber + "  MODE " +
                              (view != null ? view.Mode.ToString() : "?") +
                              (view != null && !view.IsTranscribed ? " (not transcribed)" : "");
                if (session.IsTrace) line += "  (measured trace)";
                if (session.Source == RaceSource.Original) line += "  (original machine)";
                if (!string.IsNullOrEmpty(session.Status)) line += "  " + session.Status;
                status.text = line;
            }
        }

        // ---------------------------------------------------------------- palette

        /// <summary>
        /// The ink colours, resolved once the palette is readable: 0xFE and 0xFC are the system tail's
        /// yellow and green, 0x39 the track palette's dark red (docs/race-screen.md section 6).  Until
        /// then the colours authored in the scene stand, so the Editor shows the right ones anyway.
        /// </summary>
        void ApplyColours()
        {
            if (_coloursApplied) return;

            string id = paletteId;
            if (string.IsNullOrEmpty(id) && session != null)
                id = ContentRequirements.TrackName(session.TrackId).ToLowerInvariant() + ".pal";
            // the archive's ids are lower case ("can.pal"); an editor-built scene passes the id verbatim
            id = id.ToLowerInvariant();

            if (!ContentRuntime.Ready) ContentPreview.EnsureStarted(null);
            PaletteFile palette = HudContent.Palette(id);
            if (palette == null) return;   // no content yet: the scene's own colours stand

            _resolvedPalette = id;
            _coloursApplied = true;

            Color32 clockColour = HudContent.Colour(palette, ClockColour, _clockFallback);
            if (clock != null) clock.color = clockColour;
            if (bestLap != null) bestLap.color = clockColour;
            if (lap != null) lap.color = clockColour;
            if (countdown != null) countdown.color = clockColour;
            if (speed != null) speed.color = HudContent.Colour(palette, SpeedColour, _speedFallback);

            Color32 barColour = HudContent.Colour(palette, BarColour, _barFallback);
            if (barEngine != null) barEngine.color = barColour;
            if (barControl != null) barControl.color = barColour;

            if (weaponBar != null)
            {
                weaponBar.SetColours(
                    HudContent.Colour(palette, WeaponChargedOutline, _weaponChargedOutline),
                    HudContent.Colour(palette, WeaponChargedFill, _weaponChargedFill),
                    HudContent.Colour(palette, WeaponFullOutline, _weaponFullOutline),
                    HudContent.Colour(palette, WeaponEmptyOutline, _weaponEmptyOutline),
                    HudContent.Colour(palette, WeaponEmptyFill, _weaponEmptyFill));
            }

            Color32 captionColour = HudContent.Colour(palette, CommentCaptionColour, _clockFallback);
            if (commentCaption != null) commentCaption.color = captionColour;
        }

        // ---------------------------------------------------------------- format, from the code

        /// <summary>
        /// FUN_00017DB4: the buffer holds "HH:MM:SS:hh" and the string is printed from buffer+4, so the
        /// minutes' lead digit is dropped, and the separators are the font's ':' and ';' glyphs - on
        /// screen that is 0'17"57.
        /// </summary>
        public static string FormatClock(uint milliseconds)
        {
            uint minutes = milliseconds / 60000u;
            uint seconds = (milliseconds / 1000u) % 60u;
            uint hundredths = (milliseconds % 1000u) / 10u;
            return (minutes % 10u) + ":" + seconds.ToString("00") + ";" + hundredths.ToString("00");
        }

        /// <summary>FUN_000572F2: the fill is (x1-x0+1)*percent/100 of the field over 0x640000.</summary>
        public static float BarFill(int damage)
        {
            int percent = Mathf.Clamp(damage * 100 / FullDamage, 0, 100);
            return percent / 100f;
        }

        // ---------------------------------------------------------------- the elements

        static void SetText(TMP_Text element, string value)
        {
            if (element != null) element.text = value;
        }

        static void SetVisible(Component element, bool visible)
        {
            if (element != null && element.gameObject.activeSelf != visible)
                element.gameObject.SetActive(visible);
        }

        void SetRank(int rankValue)
        {
            if (rank == null) return;
            if (rankValue != _rank)
            {
                _rank = rankValue;
                _rankId = rankValue >= 1 && rankValue <= 10 ? "pos" + (rankValue - 1) + ".spr" : null;
            }
            // the scene's hydrator may overwrite the Image with its placeholder after the race began,
            // so the comparison is against the sprite we want, not against "already assigned"
            if (_rankId != null && rank.sprite != null && rank.sprite.name == _rankId) return;

            Sprite sprite = _rankId != null ? HudContent.Sprite(_rankId, _resolvedPalette) : null;
            SetVisible(rank, sprite != null);
            if (sprite != null) rank.sprite = sprite;
        }

        /// <summary>
        /// The opponent comment (docs/race-screen.md section 16).  The race loop blits
        /// GAMEF&lt;speaker-1&gt;.SPR at (0x104,0x28) while the machine's [0x52EF4] names a speaker
        /// (0x58BE2), then prints that speaker's rank - or "FINISHED" once their record has the finished
        /// byte - centred under the portrait (0x58C55).  A speaker with no driver record of that vehicle
        /// type gets the face alone: FUN_0005842C's carry skips only the caption, not the blit.
        /// </summary>
        void SetComment()
        {
            int speaker = comments != null && comments.Visible ? comments.Speaker : 0;
            SetVisible(commentFace, speaker > 0);
            if (speaker > 0 && commentFace != null)
            {
                string id = comments.FaceSpriteId;
                // the scene's hydrator may put its placeholder back after a comment began, so the
                // comparison is against the sprite we want (see SetRank)
                if (id != _commentFaceId || (commentFace.sprite != null && commentFace.sprite.name != id))
                {
                    _commentFaceId = id;
                    Sprite sprite = id != null ? HudContent.Sprite(id, _resolvedPalette) : null;
                    if (sprite != null) commentFace.sprite = sprite;
                }
            }

            string caption = speaker > 0 ? comments.Caption : null;
            SetVisible(commentCaption, !string.IsNullOrEmpty(caption));
            if (!string.IsNullOrEmpty(caption)) SetText(commentCaption, caption);
        }

        /// <summary>
        /// FUN_000572F2 fills (x1-x0+1)*percent/100 pixels of the row from x0, so the bar is a rect
        /// whose width is the fill; its left edge stays where the scene put it.  (The scene stores the
        /// full width, which is also the Editor's placeholder.)
        /// </summary>
        void SetBar(Image bar, int damage)
        {
            if (bar == null) return;
            var rect = (RectTransform)bar.transform;
            Vector2 size = rect.sizeDelta;
            size.x = BarWidth * PixelAspect * BarFill(damage);
            rect.sizeDelta = size;
        }

        /// <summary>
        /// CON&lt;index&gt;_TN1 / CON&lt;index&gt;_BN1: the console family's frame 1 is the one-player build
        /// (frame 2 is the second player's, docs/race-screen.md section 5).  Re-assigned when the
        /// scene's hydrator has put its placeholder family back (see SetRank).
        /// </summary>
        void SetConsoles(int consoleIndex)
        {
            if (consoleTop == null && consoleBottom == null) return;
            if (consoleIndex != _consoleIndex)
            {
                _consoleIndex = consoleIndex;
                _consoleTopId = "con" + consoleIndex + "_tn1.spr";
                _consoleBottomId = "con" + consoleIndex + "_bn1.spr";
            }

            bool topOk = consoleTop == null || (consoleTop.sprite != null && consoleTop.sprite.name == _consoleTopId);
            bool bottomOk = consoleBottom == null ||
                            (consoleBottom.sprite != null && consoleBottom.sprite.name == _consoleBottomId);
            if (topOk && bottomOk) return;

            Sprite top = consoleTop != null ? HudContent.Sprite(_consoleTopId, _resolvedPalette) : null;
            Sprite bottom = consoleBottom != null ? HudContent.Sprite(_consoleBottomId, _resolvedPalette) : null;
            SetVisible(consoleTop, top != null);
            SetVisible(consoleBottom, bottom != null);
            if (top != null) consoleTop.sprite = top;
            if (bottom != null) consoleBottom.sprite = bottom;
        }

        // ---------------------------------------------------------------- the weapon display

        /// <summary>
        /// FUN_000521E4's second half: the turbo lamp and the selected weapon (docs/race-screen.md
        /// section 7).  The record read is the player's *vehicle block* at entity +0x60
        /// (<see cref="EntityRecordTable.WeaponType"/> and friends); the weapon ids and levels of
        /// types 1 and 2 come from the driver record's +0x32/+0x36/+0x3A/+0x3E, and the names are the
        /// user's own image data, read where 0x5C00F/0x5BE65 read them.
        /// </summary>
        void SetWeapon(RaceState state)
        {
            if (weaponName == null && weaponState == null && weaponBar == null && turboLamp == null) return;
            int entity = session.PlayerEntity;
            if (entity < 0) return;

            Sim.EntityRecordTable entities = state.Entities;
            Sim.DriverRecordTable drivers = state.Drivers;
            int player = RaceSimulation.PlayerRecord;

            int type = entities.WeaponType(entity);
            int id, level, charge;
            switch (type)
            {
                case 1:
                    id = drivers.WeaponId(player, 1);
                    level = drivers.WeaponLevel(player, 1);
                    charge = entities.Slot1Charge(entity);
                    break;
                case 2:
                    id = drivers.WeaponId(player, 2);
                    level = drivers.WeaponLevel(player, 2);
                    charge = entities.Slot2Charge(entity);
                    break;
                case 3:
                    id = -1;
                    level = -1;
                    charge = entities.TurboCharge(entity);
                    break;
                default:
                    id = 0;
                    level = -1;
                    charge = entities.BlasterCharge(entity);
                    break;
            }

            if (type != _weaponType || id != _weaponId || level != _weaponLevel)
            {
                _weaponType = type;
                _weaponId = id;
                _weaponLevel = level;
                _weaponName = ResolveWeaponName(type, id, level);
                if (_weaponName != null && weaponName != null)
                {
                    SetText(weaponName, _weaponName);
                    PlaceWeaponName(level >= 0);
                }
            }

            // an upgraded weapon prints READY / LOADING under its name; anything else draws the
            // charge bar instead
            bool upgraded = level >= 0;
            if (weaponState != null)
            {
                string text = upgraded
                    ? session.ImageText(charge == RaceWeapons.FullCharge
                        ? RaceWeapons.ReadyName
                        : RaceWeapons.LoadingName)
                    : null;
                SetVisible(weaponState, text != null);
                if (text != null && text != _weaponStateText)
                {
                    _weaponStateText = text;
                    SetText(weaponState, text);
                }
            }
            if (weaponBar != null)
            {
                SetVisible(weaponBar, !upgraded);
                if (!upgraded) weaponBar.SetCharge(charge);
            }

            SetVisible(turboLamp, entities.TurboLampA(entity) != 0 || entities.TurboLampB(entity) != 0);
        }

        /// <summary>FUN_0005C00F: the table's name for the id, plus the upgrade digit BL + '0'.</summary>
        string ResolveWeaponName(int type, int id, int level)
        {
            string name = type == 3
                ? session.ImageText(RaceWeapons.TurboName)
                : RaceWeapons.HasName(id) ? session.ImageText(RaceWeapons.NameAddress(id)) : null;
            if (name == null) return null;
            if (level >= 0) name += (char)(byte)(level + 0x30);
            return name;
        }

        /// <summary>FUN_0005C12D prints the name one row higher when the READY line follows it.</summary>
        void PlaceWeaponName(bool upgraded)
        {
            if (weaponName == null) return;
            var rect = (RectTransform)weaponName.transform;
            Vector2 position = rect.anchoredPosition;
            position.y = upgraded ? WeaponNameBottom : WeaponNameBottomBar;
            rect.anchoredPosition = position;
        }
    }
}
