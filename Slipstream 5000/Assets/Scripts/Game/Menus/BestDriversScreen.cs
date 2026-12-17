// The Best Drivers screen - the fastest laps of each track - and its name entry, transcribed
// from FUN_0004208E, FUN_000427BE and FUN_00042389 (docs/formats/results.md).
//
// The original blits BESTBACK.SPR over the whole 320x200 screen, frames four boxes with
// FUN_0005609F - the title (40,5)-(278,23), whose string-table tag is "BU<n>1" for the track
// index n (0..9), then "<" (88,177)-(109,195), ">" (206,177)-(227,195) and "Ok"
// (115,177)-(200,195), their interiors the clipped picture (BESTBACK when hovered, BESTDARK when
// not) - and draws three entry rows at (32,30), (32,78) and (32,126), each 256x46:
//
//   x=1..48, y=1..44    BESTF<vehicle>.SPR, the craft that set the time (entry +0x00)
//   x=207..254, y=1..44 BEST3DBK.SPR with the craft's RACER<n>.SHP model drawn in it (a gap in the
//                       port - see docs/formats/results.md)
//   x=49..206, y=12     the driver's name, centred, RESULTS.FNT in solid ink 0xFF
//   x=49..206, y=26     the time MM'SS"hh, centred, the same font and ink
//
// The pointer hit-tests the four rectangles (0x4203E): a hit on the title counts as no hit, "<"
// steps to the previous track, ">" to the next (both wrap round the ten), "Ok" closes the screen,
// and Escape closes it too.  In the name entry the same screen is drawn, with a caret after the
// character under the cursor, blinking every 600 ms while the entry's new-entry flag is set: the
// player types the name (31 characters at most) into the entry FUN_000422EC just filled.
//
// The screen is scene-authored in 11_Menus.unity; this component fills in the pictures, the
// palette, the strings, the fonts, the hover state and the caret.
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

        /// <summary>The name and the time are centred in this x-range of the row (49..206).</summary>
        public const int TextLeft = 49;
        public const int TextRight = 206;

        /// <summary>Their rows inside the row buffer (0x42862, 0x428CD).</summary>
        public const int NameRow = 12;
        public const int TimeRow = 26;
        public const int CaretHeight = 9;

        /// <summary>The caret blinks every 0x258 ms (0x4208A).</summary>
        public const int CaretBlinkMs = 600;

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

        /// <summary>True while the screen is reading a name for a new entry (FUN_00042389).</summary>
        public bool Naming { get; private set; }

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
            if (texture == null || rect == null || rect.Length < 4) return null;
            int x1 = rect[0], y1 = rect[1], x2 = rect[2], y2 = rect[3];
            int width = x2 - x1 - 1, height = y2 - y1 - 1;
            if (width <= 0 || height <= 0) return null;

            var sprite = Sprite.Create(texture, new Rect(x1 + 1, 200 - y2, width, height),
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

        /// <summary>Opens the screen on <paramref name="trackIndex"/> (0..9): the main menu's row 5.</summary>
        public void Show(int trackIndex = 0)
        {
            if (!Ready && !SetUp()) return;
            Naming = false;
            NamingEntry = null;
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
            RefreshRows();
            RefreshHover();
            Hovered = 0;
            _hasMouse = false;
            for (int i = 0; i < 3 && buttons != null && i < buttons.Length; i++)
                ShowFrame(buttons[i], !Naming);            // the name entry draws the title only
            _openedFrame = Time.frameCount;
            IsOpen = true;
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
            Hovered = 0;
            UnhookText();
            RefreshHover();
            SetCanvasVisible(false);
        }

        void SetCanvasVisible(bool visible)
        {
            if (canvas == null) canvas = GetComponent<Canvas>();
            if (canvas != null) canvas.enabled = visible;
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
                if (entry == null) continue;

                if (row.icon != null)
                {
                    int vehicle = Mathf.Clamp(entry.vehicle, 0, _icons.Length - 1);
                    if (_icons[vehicle] != null) row.icon.sprite = _icons[vehicle];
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

        // ---------------------------------------------------------------- the two loops

        void Update()
        {
            if (!pollInput || !IsOpen || !Ready) return;
            if (Time.frameCount <= _openedFrame) return;

            if (Naming)
            {
                // the name entry's own loop (0x42389): the clock, the blink and the typed
                // character - the pointer is not read and the buttons are not drawn
                _blinkClock -= Time.unscaledDeltaTime * 1000f;
                if (_blinkClock <= 0f)
                {
                    _blinkClock += CaretBlinkMs;
                    CaretOn = !CaretOn;
                    RefreshRows();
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
            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
            {
                Exit();
                return;
            }

            bool confirm = click || (keyboard != null &&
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
        }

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

