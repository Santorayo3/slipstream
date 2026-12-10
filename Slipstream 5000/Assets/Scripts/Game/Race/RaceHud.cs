// The race HUD, transcribed from the original's draw code (docs/race-screen.md sections 4-6).
//
// Nothing here is placed by eye.  The screen is the original's 320x200 pixel space; every coordinate is
// the constant its routine uses, expressed against the viewport rectangle FUN_00044812 installs:
//
//   x0 = 4, x1 = 0x13B, y0 = 8 (0x20 with the cockpit overlay), y1 = 0xA6
//   (FUN_00018B71/FUN_00018BAD, docs/race-screen.md section 4)
//
// Left-hand elements hang off x0, right-hand ones off x1 (the original reads CX = ECX = x1 for those),
// top ones off y0.  The clock format, the speed divisor, the bar percentages and the console sprite
// family are all the original's own.
//
// Not drawn yet, because the rule is not read: the view-mode name flash (FUN_00044654's TEXT.FNT line),
// the turbo lamp (its two record fields are not identified), the weapon value and the sight
// (FUN_000521E4/FUN_000522C0, docs/race-screen.md section 7).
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

        /// <summary>FUN_00044812: the viewport rectangle and its centre.</summary>
        public const float ViewX0 = 4f;
        public const float ViewX1 = 315f;
        public const float ViewY0 = 8f;
        public const float ViewY0Cockpit = 32f;
        public const float ViewY1 = 166f;

        const float RankDx = -0x1A, RankDy = 4f;
        const float ClockDx = -0x3C, ClockDy = 6f, BestLapDy = 0x18;
        const float LapClipX1 = 0x123, LapDy = 0xF;
        const float SpeedDx = 0xA, SpeedDy = 6f;
        const float CountdownDy = 5f;
        const float BarLeftX0 = 0x18, BarLeftX1 = 0x43, BarRightX0 = 0xFC, BarRightX1 = 0x127;
        const float BarY0 = 0xB8, BarY1 = 0xBA;

        /// <summary>Palette indices the draw code passes to FUN_0002A62A.</summary>
        public const int ClockColour = 0xFE;
        public const int SpeedColour = 0xFC;
        public const int BarColour = 0x39;

        /// <summary>The two divisors at 0x4543B: 715 with the glyph ':' (miles), 444 with ';' (km/h).</summary>
        public const int MilesDivisor = 715;
        public const int KilometreDivisor = 444;

        /// <summary>0x640000: the record's 16.16 damage field at 100 %.</summary>
        public const int FullDamage = 0x640000;

        // ---------------------------------------------------------------- scene references

        [SerializeField] RaceSession session;
        [SerializeField] RaceCamera view;

        [Tooltip("TIME.FNT as a TextMeshPro asset (Assets/Generated/Fonts/time.fnt), the clock's font.")]
        [SerializeField] TMP_FontAsset timeFont;

        [Tooltip("SPD.FNT as a TextMeshPro asset, the speed's font.")]
        [SerializeField] TMP_FontAsset speedFont;

        [Tooltip("The race palette the ink indices are read from; empty = the track's own.")]
        [SerializeField] string paletteId = "";

        [Tooltip("1 = kilometres (divisor 444, glyph ';'), 0 = miles (715, ':').  0x492DE in the original.")]
        [SerializeField] bool kilometres;

        [Tooltip("The port's own diagnostic line, off by default (never part of the original's screen).")]
        [SerializeField] bool showStatus;

        readonly Color32 _clockFallback = new Color32(255, 240, 90, 255);
        readonly Color32 _speedFallback = new Color32(90, 255, 90, 255);
        readonly Color32 _barFallback = new Color32(200, 60, 60, 255);

        RectTransform _screen;
        TextMeshProUGUI _clock, _bestLap, _speed, _lap, _countdown, _status;
        Image _rank, _consoleTop, _consoleBottom, _barEngine, _barControl;
        string _consoleFamily;
        string _resolvedPalette;
        float _y0 = float.NaN;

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

        public TMP_FontAsset TimeFont
        {
            get => timeFont;
            set => timeFont = value;
        }

        public TMP_FontAsset SpeedFont
        {
            get => speedFont;
            set => speedFont = value;
        }

        public string PaletteId
        {
            get => paletteId;
            set => paletteId = value;
        }

        void Awake()
        {
            // The canvas scales to the window; the HUD must stay in the original's 320x200 pixel space,
            // so it hangs off a fixed rect of exactly that size, centred (letterboxed) in the canvas.
            var frame = new GameObject("Screen", typeof(RectTransform));
            frame.transform.SetParent(transform, false);
            _screen = (RectTransform)frame.transform;
            _screen.anchorMin = _screen.anchorMax = new Vector2(0.5f, 0.5f);
            _screen.pivot = new Vector2(0.5f, 0.5f);
            _screen.anchoredPosition = Vector2.zero;
            _screen.sizeDelta = new Vector2(ScreenWidth, ScreenHeight);

            if (!ContentRuntime.Ready) ContentPreview.EnsureStarted(null);

            PaletteFile palette = ResolvePalette();
            _clock = BuildText("Clock", timeFont, HudContent.Colour(palette, ClockColour, _clockFallback));
            _bestLap = BuildText("Best lap", timeFont, HudContent.Colour(palette, ClockColour, _clockFallback));
            _lap = BuildText("Lap", timeFont, HudContent.Colour(palette, ClockColour, _clockFallback));
            _countdown = BuildText("Countdown", timeFont, HudContent.Colour(palette, ClockColour, _clockFallback));
            _speed = BuildText("Speed", speedFont, HudContent.Colour(palette, SpeedColour, _speedFallback));
            _lap.alignment = TextAlignmentOptions.TopRight;
            _countdown.alignment = TextAlignmentOptions.Top;

            _rank = BuildImage("Rank");
            _consoleTop = BuildImage("Console top");
            _consoleBottom = BuildImage("Console bottom");
            Color32 barColour = HudContent.Colour(palette, BarColour, _barFallback);
            _barEngine = BuildBar("Engine damage", barColour);
            _barControl = BuildBar("Control damage", barColour);

            _status = BuildText("Status", timeFont, new Color32(200, 210, 230, 255));
            _status.fontSize = 6f;
            _status.gameObject.SetActive(showStatus);
        }

        PaletteFile ResolvePalette()
        {
            string id = paletteId;
            if (string.IsNullOrEmpty(id) && session != null)
                id = ContentRequirements.TrackName(session.TrackId).ToLowerInvariant() + ".pal";
            // the archive's ids are lower case ("can.pal"); an editor-built scene passes the id verbatim
            id = id.ToLowerInvariant();
            _resolvedPalette = id;
            return HudContent.Palette(id);
        }

        void Update()
        {
            if (session == null) session = FindFirstObjectByType<RaceSession>();
            if (view == null) view = FindFirstObjectByType<RaceCamera>();
            if (session == null || session.State == null) return;

            RaceState state = session.State;
            Sim.DriverRecordTable drivers = state.Drivers;
            int player = RaceSimulation.PlayerRecord;

            Layout();

            // clock: the record's +0x0E, formatted by FUN_00017DB4 (docs/race-screen.md 6.1)
            _clock.text = FormatClock(drivers.LapMs(player));

            // best lap: the second clock, drawn only when 0x456BC is not -1
            ushort best = drivers.BestLapMs(player);
            _bestLap.gameObject.SetActive(best != 0);
            if (best != 0) _bestLap.text = FormatClock(best);

            // lap number: "=%2ld" of the record's +0x20; TIME.FNT's '=' glyph is blank, so it indents
            _lap.text = "=" + drivers.Lap(player).ToString().PadLeft(2);

            // speed: FUN_00052014's value over the divisor, then the unit glyph (':' is the SPEED font's
            // "mph" glyph, ';' its "km/h")
            int divisor = kilometres ? KilometreDivisor : MilesDivisor;
            _speed.text = (session.PlayerSpeed / divisor) + (kilometres ? ";" : ":");

            // rank sprite: POS<rank-1>.SPR at (x1-0x1A, y0+4)
            SetRank(drivers.Rank(player));

            // countdown: "Prepare to Race <n>" while 0x54408 is non-zero
            ushort countdown = state.Countdown;
            _countdown.gameObject.SetActive(countdown != 0);
            if (countdown != 0) _countdown.text = "Prepare to Race " + (char)('0' + countdown);

            // the two bars, percent of the 16.16 damage fields
            SetBar(_barEngine, drivers.EngineDamage(player));
            SetBar(_barControl, drivers.ControlDamage(player));

            SetConsoles(session.PlayerConsoleIndex);

            if (_status != null && showStatus)
            {
                string status = "P" + state.Phase.ToString("x2") + "  TRACK " + state.Track + "  SLOT 0x" +
                                drivers.Slot(player).ToString("x3") + "  LAP " + drivers.Lap(player) + "  MODE " +
                                (view != null ? view.Mode.ToString() : "?") +
                                (view != null && !view.IsTranscribed ? " (not transcribed)" : "");
                if (session.IsTrace) status += "  (measured trace)";
                if (session.Source == RaceSource.Original) status += "  (original machine)";
                if (!string.IsNullOrEmpty(session.Status)) status += "  " + session.Status;
                _status.text = status;
            }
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

        // ---------------------------------------------------------------- layout

        void Layout()
        {
            float y0 = view != null && view.Mode == RaceViewMode.Cockpit ? ViewY0Cockpit : ViewY0;
            _y0 = y0;

            Place(_clock.rectTransform, ViewX1 + ClockDx, y0 + ClockDy, 120f, 12f);
            Place(_bestLap.rectTransform, ViewX1 + ClockDx, y0 + BestLapDy, 120f, 12f);
            Place(_lap.rectTransform, LapClipX1 - 60f, y0 + LapDy, 60f, 12f);
            Place(_speed.rectTransform, ViewX0 + SpeedDx, y0 + SpeedDy, 120f, 16f);
            Place(_countdown.rectTransform, ScreenWidth * 0.5f - 80f, y0 + CountdownDy, 160f, 12f);
            Place(_rank.rectTransform, ViewX1 + RankDx, y0 + RankDy, 32f, 16f);
            Place(_status.rectTransform, ViewX0, ScreenHeight - 10f, ScreenWidth - 8f, 10f);

            Place(_barEngine.rectTransform, BarLeftX0, BarY0, BarLeftX1 - BarLeftX0 + 1f, BarY1 - BarY0 + 1f);
            Place(_barControl.rectTransform, BarRightX0, BarY0, BarRightX1 - BarRightX0 + 1f, BarY1 - BarY0 + 1f);
        }

        void SetRank(int rank)
        {
            Sprite sprite = rank >= 1 && rank <= 10 ? HudContent.Sprite("pos" + (rank - 1) + ".spr", _resolvedPalette) : null;
            _rank.gameObject.SetActive(sprite != null);
            if (sprite == null) return;
            _rank.sprite = sprite;
            Place(_rank.rectTransform, ViewX1 + RankDx, _y0 + RankDy, sprite.rect.width, sprite.rect.height);
        }

        void SetBar(Image bar, int damage)
        {
            bar.fillAmount = BarFill(damage);
        }

        void SetConsoles(int consoleIndex)
        {
            // CON<index>_TN1 / CON<index>_BN1: the console family's frame 1 is the one-player build
            // (frame 2 is the second player's, docs/race-screen.md section 5).
            string family = "con" + consoleIndex;
            if (family == _consoleFamily) return;
            _consoleFamily = family;

            Sprite top = HudContent.Sprite(family + "_tn1.spr", _resolvedPalette);
            Sprite bottom = HudContent.Sprite(family + "_bn1.spr", _resolvedPalette);
            _consoleTop.gameObject.SetActive(top != null);
            _consoleBottom.gameObject.SetActive(bottom != null);

            if (top != null)
            {
                _consoleTop.sprite = top;
                float height = top.rect.height;
                // the cockpit overlay's bottom sits on the viewport's bottom (DX = y1 - (h-1))
                Place(_consoleTop.rectTransform, ViewX0, ViewY1 - height, top.rect.width, height);
            }
            if (bottom != null)
            {
                _consoleBottom.sprite = bottom;
                // the console compositor blits it at (4, y1+1)
                Place(_consoleBottom.rectTransform, ViewX0, ViewY1 + 1f, bottom.rect.width, bottom.rect.height);
            }
        }

        // ---------------------------------------------------------------- element construction

        TextMeshProUGUI BuildText(string elementName, TMP_FontAsset font, Color32 colour)
        {
            var rect = NewRect(elementName, _screen);
            var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            if (font != null) text.font = font;
            text.fontSize = font != null ? font.faceInfo.pointSize : 8f;
            text.color = colour;
            text.richText = false;
            text.raycastTarget = false;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.alignment = TextAlignmentOptions.TopLeft;
            text.text = string.Empty;
            return text;
        }

        Image BuildImage(string elementName)
        {
            var rect = NewRect(elementName, _screen);
            var image = rect.gameObject.AddComponent<Image>();
            image.raycastTarget = false;
            image.preserveAspect = false;
            image.enabled = true;
            return image;
        }

        Image BuildBar(string elementName, Color32 colour)
        {
            Image bar = BuildImage(elementName);
            bar.sprite = WhiteSprite();
            bar.color = colour;
            bar.type = Image.Type.Filled;
            bar.fillMethod = Image.FillMethod.Horizontal;
            bar.fillOrigin = (int)Image.OriginHorizontal.Left;
            bar.fillAmount = 1f;
            return bar;
        }

        static Sprite _white;

        /// <summary>Image.Filled needs a sprite; one white texel is enough for a solid bar.</summary>
        static Sprite WhiteSprite()
        {
            if (_white != null) return _white;
            var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false) { name = "HUD bar" };
            texture.SetPixel(0, 0, Color.white);
            texture.Apply();
            _white = Sprite.Create(texture, new Rect(0f, 0f, 1f, 1f), Vector2.zero);
            _white.name = "HUD bar";
            return _white;
        }

        RectTransform NewRect(string elementName, Transform parent)
        {
            var go = new GameObject(elementName, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.sizeDelta = new Vector2(64f, 12f);
            return rect;
        }

        static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }
    }
}
