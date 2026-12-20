// The Best Drivers screen - the fastest laps of each track - and its name entry, transcribed
// from FUN_0004208E, FUN_000427BE and FUN_00042389 (docs/formats/results.md).
//
// The original blits BESTBACK.SPR over the whole 320x200 screen, frames four boxes with
// FUN_0005609F - the title (40,5)-(278,23), whose string-table tag is "BU<n>1" for the track
// index n (0..9), then "<" (88,177)-(109,195), ">" (206,177)-(227,195) and "Ok"
// (115,177)-(200,195), their interiors the clipped picture (BESTBACK when hovered, BESTDARK when
// not) - and draws three entry rows at (32,30), (32,78) and (32,126), each 256x46:
//
//   whole row           the picture under it: BESTDARK at (-x,-y), the screen's area of the row
//   x=1..48, y=1..44    BESTF<vehicle>.SPR, the craft that set the time (entry +0x00)
//   x=207..254, y=1..44 BEST3DBK.SPR, the craft's RACER<vehicle>.SHP model drawn in the window
//                       (207,1)-(254,44) at (0, 0, 0xF7D0) through the screen's shared basis
//                       (0x42020, FUN_000427BE's 0x428D7..0x42921 - see BestDriversModelView)
//   x=49..206, y=12     the driver's name, centred, RESULTS.FNT in solid ink 0xFF
//   x=49..206, y=26     the time MM'SS"hh, centred, the same font and ink
//
// The pointer hit-tests the four rectangles (0x4203E): a hit on the title counts as no hit, "<"
// steps to the previous track, ">" to the next (both wrap round the ten), "Ok" closes the screen,
// and Escape closes it too.  In the name entry the same screen is drawn, with a caret after the
// character under the cursor, blinking every 600 ms while the entry's new-entry flag is set: the
// player types the name (31 characters at most) into the entry FUN_000422EC just filled.  The
// gamepad edits the same caret: left/right move it and up/down cycle the character there through
// empty and A..Z (the first slot capitalised, the others lower case); a select button ends the
// entry like Enter and East exits like Escape.
//
// The screen is scene-authored in 11_Menus.unity; this component fills in the pictures, the
// palette, the strings, the fonts, the hover state, the caret and the row dissolve.
//
// The three entry rows are each assembled in their own 256x46 buffer by FUN_000427BE - BESTDARK at
// the row's screen position, the icon, BEST3DBK, the name, the caret and the time - and the buffer
// is then blitted at (32,30)/(32,78)/(32,126) through the 16-bit dissolve (FUN_0003259E, pattern at
// MenuArt.Pattern): three levels [0x42000]/[0x42004]/[0x42008] start at 0, -0x8000 and -0x10000
// (0x4256A, and again on every "<" / ">" step at 0x4212C/0x4216A) and advance each frame by
// (delta_scale * 0xC000) >> 14 (FUN_0004292A) to 0xFFFF.  So flipping tracks re-crystallises the
// rows in a staggered fade, and a negative level draws nothing at all.  The same routine turns the
// shared basis 0x42020 - pitch about its right axis by ((delta_scale & 0xFFFF) * 0x3000) >> 14 and
// roll about its forward axis by twice that, then re-orthonormalises - which is the attitude every
// row's craft is drawn at.
using System;
using System.Collections.Generic;
using Slipstream.Content;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Best drivers screen")]
    public sealed class BestDriversScreen : MonoBehaviour
    {
        public const string BackdropId = "bestback.spr";
        public const string DarkBackdropId = "bestdark.spr";
        public const string EntryBackdropId = "best3dbk.spr";
        public const string IconFormat = "bestf{0}.spr";
        public const string FontId = "bestdrv.fnt";
        public const string TextFontId = "results.fnt";
        public const string TableStem = "bestdrv";

        /// <summary>The frame routine's border palette indices (0x5609F: 0x25/0x2B/0x0A).</summary>
        public const int EdgeLeftIndex = 0x25;
        public const int EdgeTopIndex = 0x2B;
        public const int EdgeDarkIndex = 0x0A;

        /// <summary>The names and times are drawn in solid ink 0xFF (0x42854).</summary>
        public const int TextInkIndex = 0xFF;

        public const int GlyphHeight = 11;

        /// <summary>The four boxes of the hit table at 0x4203E: title, "&lt;", "&gt;", "Ok".</summary>
        public static readonly int[][] Rects =
        {
            new[] { 40, 5, 278, 23 },
            new[] { 88, 177, 109, 195 },
            new[] { 206, 177, 227, 195 },
            new[] { 115, 177, 200, 195 },
        };

        /// <summary>The four tags: the title's is built per track, the rest are BUT2..BUT4.</summary>
        public static readonly string[] ButtonTags = { "", "BUT2", "BUT3", "BUT4" };

        public static readonly string[] FallbackButtons = { "", "<", ">", "Ok" };

        /// <summary>FUN_0005609F puts the text's first row five pixels below the box's top.</summary>
        public const int LabelTop = 5;

        /// <summary>The three rows' top edges and their size: FUN_00042726's (32,30)/(32,78)/(32,126).</summary>
        public static readonly int[] RowTops = { 30, 78, 126 };
        public const int RowLeft = 32;
        public const int RowWidth = 256;
        public const int RowHeight = 46;

        /// <summary>The original frame's height (mode 13h: 320x200); the sprites are cropped from it.</summary>
        public const int ScreenHeight = 200;

        /// <summary>The name and the time are centred in this x-range of the row (49..206).</summary>
        public const int TextLeft = 49;
        public const int TextRight = 206;

        /// <summary>Their rows inside the row buffer (0x42862, 0x428CD).</summary>
        public const int NameRow = 12;
        public const int TimeRow = 26;
        public const int CaretHeight = 9;

        /// <summary>The caret blinks every 0x258 ms (0x4208A).</summary>
        public const int CaretBlinkMs = 600;

        /// <summary>The browse loop's idle wait: [0x422E8] = 0xFA0 (4000 ms) at 0x420AD.</summary>
        public const int IdleTimeoutMs = 0xFA0;

        /// <summary>The level that draws a row whole (0x4292A's clamp at [0x42000]..).</summary>
        public const int DissolveOpaque = 0xFFFF;

        /// <summary>
        /// The three rows' levels when a track is shown (0x4256A, 0x4212C, 0x4216A): a staggered
        /// fade-in - 0, -0x8000 and -0x10000 - and a negative level draws nothing (0x42278).
        /// </summary>
        public static readonly int[] DissolveStart = { 0, -0x8000, -0x10000 };

        public const int TrackCount = FastLapBook.TrackCount;
        public const int EntryCount = FastLapBook.EntriesPerTrack;

        /// <summary>One framed box: the title or a button.</summary>
        [Serializable]
        public sealed class Frame
        {
            public Button button;
            public Image body;
            public Image edgeTop;
            public Image edgeLeft;
            public Image edgeBottom;
            public Image edgeRight;
            public TMP_Text label;
        }

        /// <summary>One entry row: the craft's icon, the backdrop, the name, the time and the caret.</summary>
        [Serializable]
        public sealed class Entry
        {
            public GameObject root;
            public Image icon;
            public Image backdrop;
            public TMP_Text name;
            public TMP_Text time;
            public Image caret;
        }

        [Tooltip("The 320x200 RectTransform the screen is measured in.")]
        [SerializeField] RectTransform screen;

        [Tooltip("The Canvas switched on while the screen is up.")]
        [SerializeField] Canvas canvas;

        [Tooltip("The BESTBACK.SPR picture behind everything.")]
        [SerializeField] Image background;

        [Tooltip("The title box, the track's \"BU<n>1\" line.")]
        [SerializeField] Frame title;

        [Tooltip("\"<\", \">\" and \"Ok\" - the hit table's rows 2, 3 and 4.")]
        [SerializeField] Frame[] buttons = new Frame[3];

        [Tooltip("The three entry rows, top to bottom.")]
        [SerializeField] Entry[] entries = new Entry[3];

        [Tooltip("Poll the pointer and the keyboard while the screen is up (off in probe tests).")]
        [SerializeField] bool pollInput = true;

        /// <summary>Poll the pointer and the keyboard while the screen is up (off in probe tests).</summary>
        public bool PollInput
        {
            get => pollInput;
            set => pollInput = value;
        }

        /// <summary>Raised when the screen closes: Ok, or Escape in either mode.</summary>
        public event Action CloseRequested;

        /// <summary>Raised when the shown track changed (a probe hook; the screen redraws itself).</summary>
        public event Action TrackChanged;

        public bool Ready { get; private set; }
        public string Problem { get; private set; }
        public bool IsOpen { get; private set; }

        /// <summary>0..9: the track whose table is shown ([0x41FF2], the track id - 1).</summary>
        public int TrackIndex { get; private set; }

        /// <summary>The 1-based hovered box (1 title, 2 "&lt;", 3 "&gt;", 4 "Ok"), or 0 for none.</summary>
        public int Hovered { get; private set; }

        /// <summary>The amber box over the hovered button's frame and under its label.</summary>
        public UiHighlightBox Highlight => _highlight;

        /// <summary>True while the screen is reading a name for a new entry (FUN_00042389).</summary>
        public bool Naming { get; private set; }

        /// <summary>True when the caller's flag had bit 0 set ([0x422E4] &amp; 1).</summary>
        public bool IdleTimeoutEnabled { get; private set; }

        /// <summary>The remaining idle time [0x422E8]; starts at <see cref="IdleTimeoutMs"/>.</summary>
        public int IdleTimerMs { get; private set; }

        /// <summary>The entry the name is typed into, or null.</summary>
        public FastLapEntry NamingEntry { get; private set; }

        /// <summary>The character position the caret sits at (0..name length).</summary>
        public int Cursor { get; private set; }

        /// <summary>True while the caret is drawn (it blinks every <see cref="CaretBlinkMs"/>).</summary>
        public bool CaretOn { get; private set; }

        /// <summary>For the tests: the entries of the track on show.</summary>
        public FastLapTrack ShownTrack => FastLapBook.EnsureLoaded().Track(TrackIndex + 1);

        public FastLapBook Book { get; private set; }

        Texture2D _bright;
        Texture2D _dim;
        PaletteFile _palette;
        Color32 _edgeLeft, _edgeTop, _edgeDark, _ink;
        Sprite[] _bodyBright;
        Sprite[] _bodyDim;
        Sprite _titleBody;
        TMP_FontAsset _textFont;
        readonly Sprite[] _icons = new Sprite[10];
        Sprite _entryBackdrop;
        int _openedFrame = -1;
        Vector2 _lastMouse;
        bool _hasMouse;
        float _blinkClock;
        float _idleClock;
        UiHighlightBox _highlight;

        // the three rows' dissolve: their levels ([0x42000], [0x42004], [0x42008]), the 256x46
        // pattern FUN_0003259E walks, and the per-graphic materials that read it in row space
        readonly int[] _levels = { 0, -0x8000, -0x10000 };
        readonly Image[] _rowBackgrounds = new Image[EntryCount];
        readonly RowDissolve[][] _rowParts = new RowDissolve[EntryCount][];
        readonly Vector3[] _rowCorners = new Vector3[4];
        Texture2D _rowPattern;
        float _levelClock;
        Shader _imageShader;
        bool _imageShaderLookedUp;

        /// <summary>One graphic of a row and the material instance that dissolves it with the row.</summary>
        sealed class RowDissolve
        {
            public Graphic image;
            public TMP_Text label;
            public Material material;
        }

        // each row's craft window (FUN_000427BE's 0x428D7..0x42921): the view and the RawImage that
        // shows its texture inside the row
        readonly BestDriversModelView[] _models = new BestDriversModelView[EntryCount];
        readonly RawImage[] _rowModels = new RawImage[EntryCount];

        // 0x42020's basis - right, up, forward - kept from frame to frame: the screen never resets it
        // (0x4256A leaves it alone), so the craft keeps turning while the screen is up and keeps its
        // attitude for the next visit.  Identity at 0x42020's image value.
        Vector3 _basisRight = Vector3.right;
        Vector3 _basisUp = Vector3.up;
        Vector3 _basisForward = Vector3.forward;

        /// <summary>The dissolve level of row <paramref name="row"/> (1..3): [0x42000] + 4*(row-1).</summary>
        public int RowLevel(int row) => row >= 1 && row <= EntryCount ? _levels[row - 1] : 0;

        /// <summary>
        /// 0x4292A's per-frame step: <c>(delta_scale * 0xC000) &gt;&gt; 14</c>, where the clock's own
        /// scale [0x12D70] (FUN_00012F03's EBX) is <c>((delta_ms &gt;&gt; 2) &lt;&lt; 16) / 1000</c> -
        /// delta floored to four milliseconds, as 16.16 fixed point - about 49 level units a
        /// millisecond, so a row runs 0 to 0xFFFF in ~1.33 s.
        /// </summary>
        public static int DissolveStep(int deltaMs)
        {
            if (deltaMs <= 0) return 0;
            uint scale = (uint)(((deltaMs >> 2) << 16) / 1000);
            return (int)((scale * 0xC000u) >> 14);
        }

        /// <summary>One row level one frame on: 0x4292A's add and its clamp at 0xFFFF.</summary>
        public static int AdvanceLevel(int level, int deltaMs)
        {
            if (level >= DissolveOpaque) return DissolveOpaque;
            int next = level + DissolveStep(deltaMs);
            return next > DissolveOpaque ? DissolveOpaque : next;
        }

        /// <summary>
        /// 0x4292A's turn of the shared basis, in units of 1/65536 turn:
        /// <c>((delta_scale &amp; 0xFFFF) * 0x3000) &gt;&gt; 14</c> - 0x3000 per second, 67.5 degrees -
        /// taken from the clock's fractional part (0x12F15).
        /// </summary>
        public static int TurnAngle(int deltaMs)
        {
            if (deltaMs <= 0) return 0;
            uint scale = (uint)(((deltaMs >> 2) << 16) / 1000);
            return (int)(((scale & 0xFFFFu) * 0x3000u) >> 14);
        }

        /// <summary>
        /// 0x22B40(angle) then 0x22D61(angle * 2) then 0x23003: the forward and up axes are mixed about
        /// the right one, the right and up axes about the forward one by twice the angle, and the
        /// basis is re-orthonormalised with up = forward x right.
        /// </summary>
        public static void TurnBasis(int angle, ref Vector3 right, ref Vector3 up, ref Vector3 forward)
        {
            const float Turn = 2f * Mathf.PI / 65536f;

            float pitch = angle * Turn;
            float sinP = Mathf.Sin(pitch);
            float cosP = Mathf.Cos(pitch);
            Vector3 pForward = forward * cosP + up * sinP;
            Vector3 pUp = up * cosP - forward * sinP;
            forward = pForward;
            up = pUp;

            float roll = angle * 2f * Turn;
            float sinR = Mathf.Sin(roll);
            float cosR = Mathf.Cos(roll);
            Vector3 rollRight = right * cosR - up * sinR;
            Vector3 rollUp = up * cosR + right * sinR;
            right = rollRight;
            up = rollUp;

            // 0x23003: forward normalised, right squared up against it, up = forward x right
            forward = forward.sqrMagnitude > 1e-12f ? forward.normalized : Vector3.forward;
            right -= forward * Vector3.Dot(forward, right);
            right = right.sqrMagnitude > 1e-12f ? right.normalized : Vector3.right;
            up = Vector3.Cross(forward, right);
        }

        /// <summary>The shared basis (0x42020) as the rotation every row's craft is drawn at.</summary>
        public Quaternion BasisRotation
        {
            get
            {
                if (_basisForward.sqrMagnitude < 1e-12f) return Quaternion.identity;
                return Quaternion.LookRotation(_basisForward, _basisUp);
            }
        }

        void ApplyBasis()
        {
            var rotation = BasisRotation;
            for (int i = 0; i < EntryCount; i++)
                if (_models[i] != null) _models[i].SetOrientation(rotation);
        }

        /// <summary>For the scene builder and the tests.</summary>
        public void Configure(RectTransform screenRect, Image backdrop, Frame titleFrame, Frame[] buttonFrames,
                              Entry[] entryRows)
        {
            screen = screenRect;
            background = backdrop;
            title = titleFrame;
            buttons = buttonFrames ?? new Frame[3];
            entries = entryRows ?? new Entry[3];
            if (canvas == null) canvas = GetComponent<Canvas>();
        }

        void Awake()
        {
            if (canvas == null) canvas = GetComponent<Canvas>();
            if (!Ready) SetUp();
            if (!IsOpen) SetCanvasVisible(false);
        }

        void OnDisable()
        {
            UnhookText();
            SetCanvasVisible(false);
        }

        void OnDestroy()
        {
            UnhookText();
            if (_bright != null) Destroy(_bright);
            if (_dim != null) Destroy(_dim);
            for (int i = 0; i < EntryCount; i++)
            {
                var parts = _rowParts[i];
                if (parts != null)
                    for (int p = 0; p < parts.Length; p++)
                        if (parts[p] != null && parts[p].material != null) Destroy(parts[p].material);
                if (_models[i] != null) Destroy(_models[i].gameObject);
                if (_rowModels[i] != null) Destroy(_rowModels[i].gameObject);
                _rowParts[i] = null;
                _models[i] = null;
                _rowModels[i] = null;
            }
        }

        /// <summary>Loads the pictures, the palette and the strings, and validates the scene.</summary>
        public bool SetUp()
        {
            Ready = false;
            Problem = null;
            if (canvas == null) canvas = GetComponent<Canvas>();
            if (screen == null || background == null || title == null || buttons == null ||
                buttons.Length < 3 || entries == null || entries.Length < EntryCount)
            {
                Problem = "the best-drivers screen's screen, backdrop, title, three buttons and three entries " +
                          "have to be assigned";
                Debug.LogError("BestDriversScreen: " + Problem, this);
                return false;
            }

            if (!LoadPictures()) return false;
            ResolveColours();
            Dress();
            BuildRowBackgrounds();
            BuildRowModels();

            if (title.label != null)
                ScreenText.Place(title.label, 0f, LabelTop, Rects[0][2] - Rects[0][0], GlyphHeight,
                                 ScreenText.AlignCentre);
            for (int i = 0; i < 3; i++)
            {
                var frame = buttons[i];
                if (frame == null || frame.label == null)
                {
                    Problem = "best-drivers button " + (i + 2) + " has no label";
                    Debug.LogError("BestDriversScreen: " + Problem, this);
                    return false;
                }

                int hit = i + 2;
                if (frame.button != null)
                {
                    frame.button.transition = Selectable.Transition.None;
                    frame.button.targetGraphic = frame.body;
                    frame.button.onClick.RemoveAllListeners();
                    frame.button.onClick.AddListener(() => Activate(hit));
                }

                int[] rect = Rects[i + 1];
                ScreenText.Place(frame.label, 0f, LabelTop, rect[2] - rect[0], GlyphHeight,
                                 ScreenText.AlignCentre);
            }

            for (int i = 0; i < EntryCount; i++)
            {
                var row = entries[i];
                if (row == null) continue;
                if (row.name != null)
                    ScreenText.Place(row.name, TextLeft, NameRow, TextRight, GlyphHeight, ScreenText.AlignCentre);
                if (row.time != null)
                    ScreenText.Place(row.time, TextLeft, TimeRow, TextRight, GlyphHeight, ScreenText.AlignCentre);
            }

            Book = FastLapBook.EnsureLoaded();
            Ready = true;
            RefreshStrings();
            RefreshHover();
            return true;
        }

        bool LoadPictures()
        {
            if (!ContentRuntime.Ready && !ContentPreview.EnsureStarted(null)) return false;

            if (!TryPicture(BackdropId, out SpriteFile bright))
            {
                Problem = "the best-drivers backdrop " + BackdropId + " is not in the archive";
                Debug.LogError("BestDriversScreen: " + Problem, this);
                return false;
            }
            _palette = bright.Palette;
            if (_palette == null)
            {
                Problem = BackdropId + " carries no palette";
                Debug.LogError("BestDriversScreen: " + Problem, this);
                return false;
            }

            _bright = SpriteTexture.Build(bright, _palette, BackdropId);
            background.sprite = SpriteTexture.ToSprite(_bright, BackdropId);

            Texture2D dim = _bright;
            if (TryPicture(DarkBackdropId, out SpriteFile dark))
                dim = SpriteTexture.Build(dark, _palette, DarkBackdropId);
            else
                Debug.LogWarning("BestDriversScreen: " + DarkBackdropId + " is not in the archive - the " +
                                 "frames keep the bright interior", this);
            _dim = dim;

            _titleBody = Crop(_dim, Rects[0], "best drivers title");
            _bodyBright = new Sprite[3];
            _bodyDim = new Sprite[3];
            for (int i = 0; i < 3; i++)
            {
                _bodyBright[i] = Crop(_bright, Rects[i + 1], "best drivers button " + (i + 2));
                _bodyDim[i] = Crop(_dim, Rects[i + 1], "best drivers button " + (i + 2) + " dim");
            }

            for (int v = 0; v < _icons.Length; v++)
                _icons[v] = HudContent.Sprite(string.Format(IconFormat, v));
            _entryBackdrop = HudContent.Sprite(EntryBackdropId);
            return true;
        }

        static bool TryPicture(string id, out SpriteFile picture)
        {
            picture = null;
            if (!MenuArt.TryRead(id, out byte[] bytes, out _)) return false;
            var parsed = SpriteFile.Parse(bytes, id);
            if (!parsed.Ok) return false;
            picture = parsed.Value;
            return true;
        }

        Sprite Crop(Texture2D texture, int[] rect, string name)
        {
            if (rect == null || rect.Length < 4) return null;
            int x1 = rect[0], y1 = rect[1], x2 = rect[2], y2 = rect[3];
            return CropArea(texture, x1 + 1, y1 + 1, x2 - x1 - 1, y2 - y1 - 1, name);
        }

        /// <summary>A sprite of the texture's own pixels at (x, y) from the top-left.</summary>
        Sprite CropArea(Texture2D texture, int x, int yFromTop, int width, int height, string name)
        {
            if (texture == null || width <= 0 || height <= 0) return null;
            var sprite = Sprite.Create(texture, new Rect(x, ScreenHeight - yFromTop - height, width, height),
                                       new Vector2(0f, 1f), 100f, 0, SpriteMeshType.FullRect);
            sprite.name = name;
            return sprite;
        }

        void ResolveColours()
        {
            _edgeLeft = HudContent.Colour(_palette, EdgeLeftIndex, new Color32(150, 150, 150, 255));
            _edgeTop = HudContent.Colour(_palette, EdgeTopIndex, new Color32(220, 220, 220, 255));
            _edgeDark = HudContent.Colour(_palette, EdgeDarkIndex, new Color32(40, 40, 40, 255));
            _ink = HudContent.Colour(_palette, TextInkIndex, new Color32(255, 255, 255, 255));
        }

        void Dress()
        {
            Dress(title);
            for (int i = 0; i < buttons.Length && i < 3; i++) Dress(buttons[i]);
            for (int i = 0; i < EntryCount && entries != null && i < entries.Length; i++)
            {
                var row = entries[i];
                if (row == null) continue;
                if (row.name != null) row.name.color = _ink;
                if (row.time != null) row.time.color = _ink;
                if (row.caret != null) row.caret.color = _ink;
            }
        }

        void Dress(Frame frame)
        {
            if (frame == null) return;
            if (frame.edgeLeft != null) frame.edgeLeft.color = _edgeLeft;
            if (frame.edgeTop != null) frame.edgeTop.color = _edgeTop;
            if (frame.edgeBottom != null) frame.edgeBottom.color = _edgeDark;
            if (frame.edgeRight != null) frame.edgeRight.color = _edgeDark;
            if (frame.label != null) frame.label.color = Color.white;   // the glyph's own ink
        }

        // ---------------------------------------------------------------- showing

        /// <summary>
        /// Opens the screen on <paramref name="trackIndex"/> (0..9): the main menu's row 5
        /// (0x55943 passes EAX = 0, so its browse loop has no idle timeout).  <paramref name="callerFlag"/>
        /// is the original's [0x422E4] argument; bit 0 enables the 4 000 ms wait at 0x420C1..0x420D8.
        /// </summary>
        public void Show(int trackIndex = 0, int callerFlag = 0)
        {
            if (!Ready && !SetUp()) return;
            Naming = false;
            NamingEntry = null;
            IdleTimeoutEnabled = (callerFlag & 1) != 0;
            IdleTimerMs = IdleTimeoutMs;
            _idleClock = 0f;
            TrackIndex = Mathf.Clamp(trackIndex, 0, TrackCount - 1);
            Open();
        }

        /// <summary>
        /// FUN_00042389: the same screen, reading a name for <paramref name="entry"/> - the entry
        /// FUN_000422EC has just filled - instead of browsing.
        /// </summary>
        public void ShowNameEntry(int trackIndex, FastLapEntry entry)
        {
            if (!Ready && !SetUp()) return;
            Naming = true;
            NamingEntry = entry;
            IdleTimeoutEnabled = false;                  // FUN_00042389's own loop has no [0x422E4] check
            IdleTimerMs = IdleTimeoutMs;
            _idleClock = 0f;
            TrackIndex = Mathf.Clamp(trackIndex, 0, TrackCount - 1);
            Cursor = Mathf.Clamp(Cursor, 0, entry != null ? entry.name.Length : 0);
            Cursor = 0;                                  // 0x4208C
            CaretOn = true;                              // 0x42088
            _blinkClock = CaretBlinkMs;                  // 0x4208A
            Open();
            HookText();
        }

        void Open()
        {
            RefreshStrings();
            Dress();
            IsOpen = true;
            RefreshRows();
            Hovered = 0;
            RefreshHover();
            ResetDissolve();
            _hasMouse = false;
            for (int i = 0; i < 3 && buttons != null && i < buttons.Length; i++)
                ShowFrame(buttons[i], !Naming);            // the name entry draws the title only
            _openedFrame = Time.frameCount;
            SetCanvasVisible(true);
        }

        static void ShowFrame(Frame frame, bool visible)
        {
            if (frame == null) return;
            var go = frame.button != null ? frame.button.gameObject
                 : frame.body != null ? frame.body.gameObject : null;
            if (go != null && go.activeSelf != visible) go.SetActive(visible);
        }

        public void Close()
        {
            IsOpen = false;
            Naming = false;
            NamingEntry = null;
            IdleTimeoutEnabled = false;
            Hovered = 0;
            UnhookText();
            RefreshHover();
            SetCanvasVisible(false);
        }

        void SetCanvasVisible(bool visible)
        {
            if (canvas == null) canvas = GetComponent<Canvas>();
            if (canvas != null) canvas.enabled = visible;
            SetModelsVisible(visible && IsOpen);
        }

        void SetModelsVisible(bool visible)
        {
            for (int i = 0; i < EntryCount; i++)
            {
                var model = _models[i];
                if (model == null) continue;
                var row = entries != null && i < entries.Length ? entries[i] : null;
                bool rowShown = row != null && row.root != null && row.root.activeSelf;
                model.SetVisible(visible && rowShown);
            }
        }

        /// <summary>The title ("BU&lt;n&gt;1") and the three button labels, from BESTDRV.ST&lt;lang&gt;.</summary>
        public void RefreshStrings()
        {
            StringTableFile table = null;
            Localisation.TryReadTable(TableStem, out table, out _);

            if (title != null && title.label != null)
            {
                string text = table != null ? table.Get(TitleTag(TrackIndex)) : null;
                title.label.text = string.IsNullOrEmpty(text) ? TitleFallback(TrackIndex) : text;
            }

            for (int i = 0; i < 3 && buttons != null && i < buttons.Length; i++)
            {
                var label = buttons[i]?.label;
                if (label == null) continue;
                string text = table != null ? table.Get(ButtonTags[i + 1]) : null;
                label.text = string.IsNullOrEmpty(text) ? FallbackButtons[i + 1] : text;
            }
        }

        /// <summary>The title's tag: "BU" + the track index + "1" (0x421CE with AH = index + '0').</summary>
        public static string TitleTag(int trackIndex) => "BU" + Mathf.Clamp(trackIndex, 0, 9) + "1";

        /// <summary>The title when the string table cannot be read.</summary>
        public static string TitleFallback(int trackIndex)
        {
            string track = RaceResultsModel.TrackTitles[Mathf.Clamp(trackIndex, 0, 9)];
            return "Fastest Laps - " + track;
        }

        /// <summary>Fills the three rows from the book's table for the shown track.</summary>
        public void RefreshRows()
        {
            var track = Book != null ? Book.Track(TrackIndex + 1) : null;
            if (_textFont == null) _textFont = ScreenFonts.Build(TextFontId, null);

            for (int i = 0; i < EntryCount && entries != null && i < entries.Length; i++)
            {
                var row = entries[i];
                if (row == null) continue;

                var entry = track != null && i < track.entries.Length ? track.entries[i] : null;
                if (row.root != null) row.root.SetActive(entry != null);
                if (entry == null)
                {
                    if (_models[i] != null) _models[i].SetVisible(false);
                    continue;
                }

                if (row.icon != null)
                {
                    int vehicle = Mathf.Clamp(entry.vehicle, 0, _icons.Length - 1);
                    if (_icons[vehicle] != null) row.icon.sprite = _icons[vehicle];
                    ShowCraft(i, vehicle);
                }
                if (row.backdrop != null && _entryBackdrop != null) row.backdrop.sprite = _entryBackdrop;

                if (row.name != null)
                {
                    if (_textFont != null) row.name.font = _textFont;
                    row.name.color = _ink;
                    row.name.text = entry.name ?? "";
                }
                if (row.time != null)
                {
                    if (_textFont != null) row.time.font = _textFont;
                    row.time.color = _ink;
                    row.time.text = RaceResultsModel.FormatClock(entry.timeMs);
                }

                bool showCaret = Naming && entry.isNew && CaretOn;
                if (row.caret != null)
                {
                    if (row.caret.gameObject.activeSelf != showCaret) row.caret.gameObject.SetActive(showCaret);
                    if (showCaret) PlaceCaret(row, entry);
                }
            }

            SetModelsVisible(IsOpen);
        }

        /// <summary>
        /// FUN_000427BE's 3D stamp (0x428D7..0x42921): the craft RACER&lt;vehicle&gt;.SHP in row
        /// <paramref name="index"/>'s window, at the screen's shared basis.
        /// </summary>
        void ShowCraft(int index, int vehicle)
        {
            if (_models[index] == null) return;
            var model = _models[index];
            if (!model.Show(vehicle, _palette)) Debug.LogWarning("BestDriversScreen: " + model.Problem, this);
            if (_rowModels[index] != null) _rowModels[index].texture = model.Texture;
            model.SetOrientation(BasisRotation);
        }

        /// <summary>
        /// The caret's column (0x4287D..0x428B3): the text is centred on x = 127, the caret sits
        /// after the characters before the cursor, one pixel wide and nine rows tall from the
        /// name's row - in ink 0xFF.
        /// </summary>
        void PlaceCaret(Entry row, FastLapEntry entry)
        {
            var font = ScreenText.FontOf(TextFontId);
            string text = entry.name ?? "";
            int cursor = Mathf.Clamp(Cursor, 0, text.Length);
            int full = font != null ? font.Measure(text) : text.Length * 6;
            int before = font != null ? font.Measure(text.Substring(0, cursor)) : cursor * 6;
            float x = 127 - full / 2 + before;

            var rect = row.caret.rectTransform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -NameRow);
            rect.sizeDelta = new Vector2(1f, CaretHeight);
            row.caret.color = _ink;
        }

        // ---------------------------------------------------------------- the dissolve (FUN_0004292A)

        /// <summary>
        /// FUN_000427BE's first fill: each row's 256x46 buffer starts as the picture under the row -
        /// BESTDARK blitted at (-x, -y), i.e. the screen's own dark backdrop at the row's position -
        /// before the icon, the backdrop, the text and the caret are stamped over it.  The authored
        /// rows have no such layer, so it is the row root's own Image.
        /// </summary>
        void BuildRowBackgrounds()
        {
            if (entries == null) return;
            for (int i = 0; i < EntryCount && i < entries.Length; i++)
            {
                var row = entries[i];
                if (row == null || row.root == null) continue;

                var image = row.root.GetComponent<Image>();
                if (image == null) image = row.root.AddComponent<Image>();
                image.raycastTarget = false;
                image.preserveAspect = false;
                if (image.sprite == null)
                    image.sprite = CropArea(_dim, RowLeft, RowTops[i], RowWidth, RowHeight,
                                            "best drivers row " + (i + 1) + " backdrop");
                _rowBackgrounds[i] = image;
            }
        }

        /// <summary>
        /// FUN_000427BE's 3D stamp: each row gets a craft window (BestDriversModelView) and a RawImage
        /// over BEST3DBK at (207, 1), 48x44 - the window the row is stamped with before it dissolves.
        /// </summary>
        void BuildRowModels()
        {
            if (entries == null) return;
            for (int i = 0; i < EntryCount && i < entries.Length; i++)
            {
                var row = entries[i];
                if (row == null || row.root == null) continue;

                if (_models[i] == null)
                {
                    var host = new GameObject("Best drivers craft view " + (i + 1));
                    host.transform.SetParent(null, false);
                    _models[i] = host.AddComponent<BestDriversModelView>();
                    _models[i].Slot = i;                        // each window has its own layer
                }

                if (_rowModels[i] == null)
                {
                    var go = new GameObject("Craft", typeof(RectTransform));
                    go.layer = 5;                                   // Unity's UI layer, as the row's images
                    go.transform.SetParent(row.root.transform, false);

                    var rect = (RectTransform)go.transform;
                    rect.anchorMin = new Vector2(0f, 1f);
                    rect.anchorMax = new Vector2(0f, 1f);
                    rect.pivot = new Vector2(0f, 1f);
                    rect.anchoredPosition = new Vector2(BestDriversModelView.WindowLeft,
                                                        -BestDriversModelView.WindowTop);
                    rect.sizeDelta = new Vector2(BestDriversModelView.WindowWidth,
                                                 BestDriversModelView.WindowHeight);

                    var raw = go.AddComponent<RawImage>();
                    raw.raycastTarget = false;
                    raw.color = Color.white;
                    _rowModels[i] = raw;
                }
            }
        }

        /// <summary>
        /// The row dissolve's materials: one per row for the pictures (Slipstream/Menu Dissolve in its
        /// row-space mode) and one for the name and time lines (an instance of the font's TMP Bitmap
        /// Palette material, which carries the same row-space dissolve) - all off the one 256x46
        /// sequence the row buffer's pixels are tested against.
        /// </summary>
        void EnsureRowMaterials()
        {
            if (_rowPattern == null) _rowPattern = MenuArt.Pattern(RowWidth, RowHeight);
            if (entries == null) return;
            var imageShader = ImageShader();

            for (int i = 0; i < EntryCount && i < entries.Length; i++)
            {
                if (_rowParts[i] != null) continue;
                var row = entries[i];
                if (row == null) continue;

                var parts = new List<RowDissolve>(7);
                AddImagePart(parts, _rowBackgrounds[i], imageShader, i, "backdrop");
                AddImagePart(parts, row.icon, imageShader, i, "icon");
                AddImagePart(parts, row.backdrop, imageShader, i, "window backdrop");
                AddImagePart(parts, _rowModels[i], imageShader, i, "craft");
                AddImagePart(parts, row.caret, imageShader, i, "caret");
                AddTextPart(parts, row.name, i, "name");
                AddTextPart(parts, row.time, i, "time");
                _rowParts[i] = parts.ToArray();
            }
        }

        void AddImagePart(List<RowDissolve> parts, Graphic graphic, Shader shader, int index, string what)
        {
            if (graphic == null || shader == null || _rowPattern == null) return;

            var material = new Material(shader)
            {
                name = "best drivers row " + (index + 1) + " " + what + " (dissolve)",
                hideFlags = HideFlags.DontSave,
            };
            material.SetTexture("_Pattern", _rowPattern);
            material.SetVector("_PatternSize", new Vector4(RowWidth, RowHeight, 0f, 0f));
            material.SetFloat("_Level", DissolveOpaque);
            parts.Add(new RowDissolve { image = graphic, material = material });
        }

        void AddTextPart(List<RowDissolve> parts, TMP_Text label, int index, string what)
        {
            if (label == null || _rowPattern == null) return;
            var source = label.fontSharedMaterial;
            if (source == null) return;

            var material = new Material(source)
            {
                name = "best drivers row " + (index + 1) + " " + what + " (dissolve)",
                hideFlags = HideFlags.DontSave,
            };
            material.SetTexture("_Pattern", _rowPattern);
            material.SetVector("_PatternSize", new Vector4(RowWidth, RowHeight, 0f, 0f));
            material.SetFloat("_Level", DissolveOpaque);
            parts.Add(new RowDissolve { label = label, material = material });
        }

        Shader ImageShader()
        {
            if (!_imageShaderLookedUp)
            {
                _imageShaderLookedUp = true;
                _imageShader = Shader.Find("Slipstream/Menu Dissolve");
            }
            return _imageShader;
        }

        /// <summary>
        /// The canvas the row is drawn on.  A UI vertex is in the canvas root's local space (measured
        /// in Play Mode: the Best Drivers rows' vertices are canvas-local - the icon sits at x
        /// -127..-79 - and a CanvasRenderer's unity_ObjectToWorld is not the RectTransform's world
        /// matrix), so the row's rect has to be measured in that same space.
        /// </summary>
        static Transform CanvasSpace(RowDissolve[] parts)
        {
            for (int p = 0; p < parts.Length; p++)
            {
                var part = parts[p];
                if (part == null) continue;
                Graphic graphic = part.image != null ? part.image : part.label;
                if (graphic != null && graphic.canvas != null) return graphic.canvas.transform;
            }
            return null;
        }

        /// <summary>
        /// The three rows' levels on their materials (the dissolve blits at 0x42263..0x422B2): a
        /// negative level is clamped to 0 and draws nothing (0x42278), 0xFFFF draws the row whole.
        /// </summary>
        public void ApplyDissolve()
        {
            EnsureRowMaterials();
            if (entries == null) return;
            for (int i = 0; i < EntryCount && i < entries.Length; i++)
            {
                var row = entries[i];
                var parts = _rowParts[i];
                if (row == null || parts == null || parts.Length == 0) continue;

                var rowRect = row.root != null ? row.root.transform as RectTransform : null;
                var space = CanvasSpace(parts);
                if (rowRect == null || space == null) continue;

                // the row's rect in the canvas: (x, y, width, height), x right, y up
                rowRect.GetWorldCorners(_rowCorners);
                Vector3 low = space.InverseTransformPoint(_rowCorners[0]);
                Vector3 high = space.InverseTransformPoint(_rowCorners[2]);
                var rect = new Vector4(low.x, low.y, high.x - low.x, high.y - low.y);

                float level = Mathf.Clamp(_levels[i], 0, DissolveOpaque);
                for (int p = 0; p < parts.Length; p++)
                {
                    var part = parts[p];
                    if (part == null || part.material == null) continue;

                    // RefreshRows sets the labels' font again on every step, which puts the font's own
                    // material back; the row's material is put on the graphic every time it is applied
                    if (part.image != null && part.image.material != part.material)
                        part.image.material = part.material;
                    if (part.label != null && part.label.fontSharedMaterial != part.material)
                        part.label.fontMaterial = part.material;

                    part.material.SetVector("_RowRect", rect);
                    part.material.SetFloat("_Level", level);
                }
            }
        }

        /// <summary>0x4256A / 0x4212C / 0x4216A: the staggered start of every track shown.</summary>
        public void ResetDissolve()
        {
            for (int i = 0; i < _levels.Length; i++) _levels[i] = DissolveStart[i];
            _levelClock = 0f;
            ApplyDissolve();
        }

        /// <summary>
        /// 0x420CD..0x420D8: subtract FUN_00012F03's frame delta (the clock's 0..1000 ms word from
        /// FUN_00012E7B) from [0x422E8] and exit at 0x422D4 when the signed result goes below zero
        /// (<c>JS</c>).  The timer is not reset by hovering or stepping.  Returns true if it expired.
        /// </summary>
        public bool AdvanceIdleTimeout(float deltaTime)
        {
            if (!IdleTimeoutEnabled || Naming) return false;
            if (deltaTime <= 0f) return false;

            _idleClock += deltaTime * 1000f;
            int deltaMs = (int)_idleClock;
            if (deltaMs <= 0) return false;
            if (deltaMs > 1000)
            {
                deltaMs = 1000;
                _idleClock = 0f;
            }
            else
            {
                _idleClock -= deltaMs;
            }

            IdleTimerMs -= deltaMs;
            if (IdleTimerMs >= 0) return false;
            Exit();
            return true;
        }

        /// <summary>
        /// One frame of FUN_0004292A: the clock's delta - whole milliseconds, the frame rule's
        /// 1000 ms cap (0x12E9F) - advances all three levels, turns the shared basis, and the rows are
        /// redrawn at them.  (The original draws the craft with the basis every frame, whether or not
        /// the level moved, so it keeps turning while the screen is up.)
        /// </summary>
        public void AdvanceDissolve(float deltaTime)
        {
            if (deltaTime <= 0f) return;

            _levelClock += deltaTime * 1000f;
            int deltaMs = (int)_levelClock;
            if (deltaMs < 4) return;              // the clock scale's own (delta >> 2) would be 0
            if (deltaMs > 1000)
            {
                deltaMs = 1000;
                _levelClock = 0f;
            }
            else
            {
                _levelClock -= deltaMs;
            }

            int angle = TurnAngle(deltaMs);
            if (angle != 0)
            {
                TurnBasis(angle, ref _basisRight, ref _basisUp, ref _basisForward);
                ApplyBasis();
            }

            bool changed = false;
            for (int i = 0; i < _levels.Length; i++)
            {
                int next = AdvanceLevel(_levels[i], deltaMs);
                if (next == _levels[i]) continue;
                _levels[i] = next;
                changed = true;
            }
            if (changed) ApplyDissolve();
        }

        // ---------------------------------------------------------------- the two loops

        void Update()
        {
            if (!pollInput || !IsOpen || !Ready) return;
            if (Time.frameCount <= _openedFrame) return;

            // 0x420BC..0x420DE: the clock is read; the caller's [0x422E4] & 1 idle wait is subtracted
            // first (0x420C1..0x420D8), then FUN_0004292A advances the levels and turns the shared
            // basis before the pointer and the keys are polled
            if (!Naming && AdvanceIdleTimeout(Time.unscaledDeltaTime)) return;
            AdvanceDissolve(Time.unscaledDeltaTime);

            if (Naming)
            {
                // the name entry's own loop (0x42389): the clock, the blink and the typed
                // character - the pointer is not read and the buttons are not drawn.  The gamepad
                // edits in place: left/right move the caret, up/down cycle the character there.
                _blinkClock -= Time.unscaledDeltaTime * 1000f;
                if (_blinkClock <= 0f)
                {
                    _blinkClock += CaretBlinkMs;
                    CaretOn = !CaretOn;
                    RefreshRows();
                }

                Vector2Int padStep = GamepadUi.Navigate();
                if (padStep != Vector2Int.zero) NameEntryNavigate(padStep.x, padStep.y);
                if (GamepadUi.BackButtonPressed() || GamepadUi.ConfirmButtonPressed())
                {
                    Exit();
                    return;
                }

                var typing = Keyboard.current;
                if (typing == null) return;
                if (typing.escapeKey.wasPressedThisFrame) { Exit(); return; }
                if (typing.enterKey.wasPressedThisFrame || typing.numpadEnterKey.wasPressedThisFrame)
                {
                    Exit();
                    return;
                }
                if (typing.backspaceKey.wasPressedThisFrame) { Backspace(); return; }
                if (typing.leftArrowKey.wasPressedThisFrame) MoveCursor(-1);
                else if (typing.rightArrowKey.wasPressedThisFrame) MoveCursor(1);
                return;
            }

            var mouse = Mouse.current;
            bool click = false;
            if (mouse != null)
            {
                Vector2 position = mouse.position.ReadValue();
                click = mouse.leftButton.wasPressedThisFrame;
                if (!_hasMouse || position != _lastMouse || click)
                {
                    _hasMouse = true;
                    _lastMouse = position;
                    if (TryPoint(position, out float x, out float y)) Point(x, y);
                }
            }

            var keyboard = Keyboard.current;
            if (GamepadUi.BackButtonPressed() ||
                (keyboard != null && keyboard.escapeKey.wasPressedThisFrame))
            {
                Exit();
                return;
            }

            Vector2Int step = GamepadUi.Navigate();
            if (step != Vector2Int.zero) Navigate(step.x, step.y);
            if (GamepadUi.Connected) PreselectForGamepad();

            bool confirm = click || GamepadUi.ConfirmButtonPressed() ||
                (keyboard != null &&
                 (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame));
            if (confirm) ConfirmHovered();
        }

        /// <summary>Maps a screen point to this screen's 320x200 pixels (origin top-left).</summary>
        public bool TryPoint(Vector2 screenPosition, out float x, out float y)
        {
            x = y = 0f;
            if (screen == null) return false;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(screen, screenPosition, null,
                                                                        out var local))
                return false;

            var rect = screen.rect;
            float fromLeft = local.x + rect.width * screen.pivot.x;
            float fromBottom = local.y + rect.height * screen.pivot.y;
            x = fromLeft;
            y = rect.height - fromBottom;
            return true;
        }

        /// <summary>The pointer at (x, y): the hit table at 0x4203E, whose row 1 counts as no hit.</summary>
        public void Point(float x, float y)
        {
            if (!Ready) return;
            int hit = RacePauseMenu.RowAt(Rects, x, y);
            if (hit == 1) hit = 0;                      // 0x420F2
            if (hit == Hovered) return;
            Hovered = hit;
            RefreshHover();
        }

        /// <summary>BESTBACK's interior on the hovered box, BESTDARK on the rest.</summary>
        public void RefreshHover()
        {
            if (title != null && title.body != null && _titleBody != null) title.body.sprite = _titleBody;
            for (int i = 0; i < 3 && buttons != null && i < buttons.Length; i++)
            {
                var body = buttons[i]?.body;
                if (body == null || _bodyBright == null || _bodyDim == null) continue;
                var sprite = Hovered == i + 2 ? _bodyBright[i] : _bodyDim[i];
                if (sprite != null) body.sprite = sprite;
            }
            RefreshHighlight();
        }

        /// <summary>
        /// The three boxes left to right: "&lt;" (hit 2), "Ok" (hit 4) and "&gt;" (hit 3).  The hit
        /// table's order is not the visual order - Ok sits between the two arrows - so navigation
        /// follows the screen's layout.
        /// </summary>
        static readonly int[] NavOrder = { 2, 4, 3 };

        /// <summary>
        /// Gamepad navigation of the three boxes "&lt;", "Ok" and "&gt;" in their on-screen order,
        /// wrapping round.  Right/down moves on, left/up moves back.
        /// </summary>
        public void Navigate(int dx, int dy)
        {
            if (!Ready || Naming) return;
            bool forward = dy > 0 || (dy == 0 && dx > 0);
            bool backward = dy < 0 || (dy == 0 && dx < 0);
            if (!forward && !backward) return;

            int index = Array.IndexOf(NavOrder, Hovered);
            int next;
            if (index < 0)
                next = backward ? NavOrder[NavOrder.Length - 1] : NavOrder[0];
            else
                next = forward ? NavOrder[(index + 1) % NavOrder.Length]
                               : NavOrder[(index + NavOrder.Length - 1) % NavOrder.Length];
            if (next == Hovered) return;
            Hovered = next;
            RefreshHover();
        }

        /// <summary>
        /// With a gamepad connected the browse screen starts on the first option, "&lt;", so the
        /// highlight is visible before any button is pressed.  True when it selected an option.
        /// </summary>
        public bool PreselectForGamepad()
        {
            if (!Ready || !IsOpen || Naming || Hovered != 0) return false;
            Hovered = NavOrder[0];
            RefreshHover();
            return true;
        }

        /// <summary>The amber box over the hovered button's frame, under its label.</summary>
        void RefreshHighlight()
        {
            if (_highlight == null) _highlight = new UiHighlightBox();
            if (!Ready || !IsOpen || Naming || Hovered < 2 || Hovered > 4)
            {
                _highlight.Hide();
                return;
            }

            int index = Hovered - 2;
            var frame = buttons != null && index < buttons.Length ? buttons[index] : null;
            var parent = FrameRoot(frame);
            if (parent == null)
            {
                _highlight.Hide();
                return;
            }

            int[] rect = Rects[Hovered - 1];
            _highlight.Show((RectTransform)parent, 0, 0, rect[2] - rect[0] + 1, rect[3] - rect[1] + 1,
                            frame.label != null ? frame.label.transform : null);
        }

        static Transform FrameRoot(Frame frame) =>
            frame == null ? null :
            frame.button != null ? frame.button.transform :
            frame.body != null ? frame.body.transform.parent : null;

        /// <summary>Enter or the left button on the hovered box (0x4211E).</summary>
        public void ConfirmHovered()
        {
            if (Hovered > 0) Confirm(Hovered);
        }

        /// <summary>Confirms a 1-based box: 2 "&lt;", 3 "&gt;", 4 "Ok".</summary>
        public void Confirm(int hit)
        {
            if (!Ready) return;
            var button = hit >= 2 && hit <= 4 && buttons != null && hit - 2 < buttons.Length
                ? buttons[hit - 2]?.button : null;
            if (button != null && !Naming) button.onClick.Invoke();
            else Activate(hit);
        }

        /// <summary>The box's own action (a Button's onClick, or a probe).</summary>
        public void Activate(int hit)
        {
            if (!Ready) return;
            switch (hit)
            {
                case 2: Step(-1); return;
                case 3: Step(1); return;
                case 4: Exit(); return;
            }
        }

        /// <summary>"&lt;" / "&gt;": the previous or next track, wrapping round the ten.</summary>
        public void Step(int delta)
        {
            if (Naming) return;
            TrackIndex = (TrackIndex + delta + TrackCount) % TrackCount;
            RefreshStrings();
            RefreshRows();
            ResetDissolve();                              // 0x4212C / 0x4216A: the rows fade in again
            var changed = TrackChanged;
            if (changed != null) changed();
        }

        void Exit()
        {
            if (Naming) FinishNameEntry();
            var close = CloseRequested;
            if (close != null) close();
        }

        // ---------------------------------------------------------------- the name entry

        void HookText()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null) keyboard.onTextInput -= OnTextInput;
            if (keyboard != null) keyboard.onTextInput += OnTextInput;
        }

        void UnhookText()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null) keyboard.onTextInput -= OnTextInput;
        }

        void OnTextInput(char character)
        {
            // the control characters are read from the keys themselves (see Update): this only
            // takes the printable ones the keyboard produced, shifted or not
            if (!pollInput || !IsOpen || !Naming || NamingEntry == null) return;
            if (character < 0x20 || character == 0x7F) return;
            Insert(character);
        }

        /// <summary>FUN_000283F4's default case: insert the character if the name is under 31.</summary>
        public void Insert(char character)
        {
            if (NamingEntry == null) return;
            string name = NamingEntry.name ?? "";
            if (name.Length >= FastLapBook.MaxNameLength) return;
            int cursor = Mathf.Clamp(Cursor, 0, name.Length);
            NamingEntry.name = name.Insert(cursor, character.ToString());
            Cursor = cursor + 1;
            CaretOn = true;
            _blinkClock = CaretBlinkMs;
            RefreshRows();
        }

        /// <summary>AL = 8: erase the character before the cursor.</summary>
        public void Backspace()
        {
            if (NamingEntry == null) return;
            string name = NamingEntry.name ?? "";
            int cursor = Mathf.Clamp(Cursor, 0, name.Length);
            if (cursor > 0)
            {
                NamingEntry.name = name.Remove(cursor - 1, 1);
                Cursor = cursor - 1;
            }
            CaretOn = true;
            _blinkClock = CaretBlinkMs;
            RefreshRows();
        }

        /// <summary>AL = 3 / 4: move the caret one character left or right.</summary>
        public void MoveCursor(int delta)
        {
            if (NamingEntry == null) return;
            int length = (NamingEntry.name ?? "").Length;
            Cursor = Mathf.Clamp(Cursor + delta, 0, length);
            CaretOn = true;
            _blinkClock = CaretBlinkMs;
            RefreshRows();
        }

        /// <summary>The gamepad's name-entry alphabet: 0 is empty, 1..26 are A..Z.</summary>
        public const int NameChoices = 27;

        /// <summary>
        /// The character for gamepad name-entry choice <paramref name="choice"/> at position
        /// <paramref name="slot"/>: 0 is empty (NUL), 1..26 are A..Z - the first slot upper case
        /// and the others lower case.  The choice wraps round.
        /// </summary>
        public static char NameChoice(int slot, int choice)
        {
            choice = (choice % NameChoices + NameChoices) % NameChoices;
            if (choice == 0) return '\0';
            return (char)((slot == 0 ? 'A' : 'a') + choice - 1);
        }

        /// <summary>
        /// The gamepad name entry: left/right move the caret, up/down step the character at it
        /// through empty and A..Z (the first slot capitalised, the others lower case).
        /// </summary>
        public void NameEntryNavigate(int dx, int dy)
        {
            if (!Naming || NamingEntry == null) return;
            if (dx != 0) MoveCursor(dx > 0 ? 1 : -1);
            if (dy != 0) CycleNameCharacter(dy > 0 ? 1 : -1);
        }

        /// <summary>
        /// Steps the character at the caret one place through the gamepad alphabet (empty, then
        /// A..Z, wrapping; a negative direction walks it backwards).  Empty removes the character,
        /// and a letter at the end of the name appends it (up to the 31-character limit).
        /// </summary>
        public void CycleNameCharacter(int direction)
        {
            if (!Naming || NamingEntry == null || direction == 0) return;
            string name = NamingEntry.name ?? "";
            int cursor = Mathf.Clamp(Cursor, 0, name.Length);
            int choice = 0;
            if (cursor < name.Length)
            {
                char c = char.ToUpperInvariant(name[cursor]);
                if (c >= 'A' && c <= 'Z') choice = c - 'A' + 1;
            }
            int next = (choice + direction) % NameChoices;
            if (next < 0) next += NameChoices;

            if (next == 0)
            {
                if (cursor < name.Length) name = name.Remove(cursor, 1);
            }
            else if (cursor < name.Length)
            {
                name = name.Remove(cursor, 1).Insert(cursor, NameChoice(cursor, next).ToString());
            }
            else if (name.Length < FastLapBook.MaxNameLength)
            {
                name = name.Insert(cursor, NameChoice(cursor, next).ToString());
            }
            else
            {
                return;
            }

            NamingEntry.name = name;
            Cursor = Mathf.Clamp(cursor, 0, name.Length);
            CaretOn = true;
            _blinkClock = CaretBlinkMs;
            RefreshRows();
        }

        /// <summary>Leaves the name entry: the entry keeps the name typed and loses its caret.</summary>
        void FinishNameEntry()
        {
            if (NamingEntry != null)
            {
                NamingEntry.name = FastLapBook.ClampName(NamingEntry.name);
                NamingEntry.isNew = false;
            }
            NamingEntry = null;
            Naming = false;
            CaretOn = false;
            UnhookText();
            FastLapBook.EnsureLoaded().Save();
            RefreshRows();
        }
    }
}

