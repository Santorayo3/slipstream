// The two screens after a Championship round: Championship Positions (FUN_0005623e) and Final
// Positions (FUN_00056ff0).  Both draw the ten driver records in standing order (+0x0A), one row
// every 13 pixels from y = 40: the place "%d." at x = 20, the racer's name at x = 40 and the
// Championship points at x = 250 - RESULTSA/RESULTSB on the positions screen, RESULTSC/RESULTSD
// on the final one.  The title and the framed buttons, and the AI rows (slot +0x02 == 2), keep
// RESULTSA / RESULTSC, the globally selected font; the human records use RESULTSB / RESULTSD.
//
// The assets are the original's:
//   positions: RACERES.SPR / RACERESD.SPR, CHAMPPOS.ST<lang>, RESULTSA/B.FNT,
//              title (59,10)-(258,26) (FUN_00056137), buttons Save Game (40,175)-(127,191) and
//              Continue (190,175)-(277,191); Escape returns 1 (Save Game), hovered Enter/click
//              returns the hovered row 1 or 2.
//   final:     FINALPOS.SPR / FINPOSD.SPR, FINALPOS.ST<lang>, RESULTSC/D.FNT,
//              title (92,11)-(226,27) and Ok (109,175)-(209,191), both through FUN_0005609f
//              (its label starts five pixels below the box top, not four); only Enter/click on
//              the hovered Ok returns - Escape is not checked.
//
// The canvas, 320x200 screen, framed title and buttons and ten rows are scene-authored in
// 11_Menus.unity; this component loads the pictures, fonts and strings and runs the hover and
// keyboard state, the same way RaceResults does in 20_Race.unity.
using System;
using System.Collections.Generic;
using Slipstream.Content;
using Slipstream.Sim;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Championship standings")]
    public sealed class ChampionshipStandingsScreen : MonoBehaviour
    {
        /// <summary>CHAMPPOS.ST&lt;lang&gt; / FINALPOS.ST&lt;lang&gt;.</summary>
        public const string PositionsTableStem = "champpos";
        public const string FinalTableStem = "finalpos";

        public const string PositionsBackdropId = "raceres.spr";
        public const string PositionsDarkBackdropId = "raceresd.spr";
        public const string FinalBackdropId = "finalpos.spr";
        public const string FinalDarkBackdropId = "finposd.spr";

        public const string PositionsFontA = "resultsa.fnt";
        public const string PositionsFontB = "resultsb.fnt";
        public const string FinalFontA = "resultsc.fnt";
        public const string FinalFontB = "resultsd.fnt";

        public const string TitleTag = "TITL";
        public const string ButtonTag1 = "BUT1";
        public const string ButtonTag2 = "BUT2";

        /// <summary>0x56137's label top: the text's first row four pixels below the box top.</summary>
        public const int PositionsLabelTop = 4;
        /// <summary>0x5609f's label top: five pixels below the box top (the final screen's helper).</summary>
        public const int FinalLabelTop = 5;

        /// <summary>RESULTSA/B are 12x11 glyph cells (the results screen's GlyphHeight).</summary>
        public const int PositionsGlyphHeight = 11;

        /// <summary>RESULTSC/D are 14x12 glyph cells (docs/formats/fnt.md).</summary>
        public const int FinalGlyphHeight = 12;

        /// <summary>The positions screen's cell height; the final screen uses <see cref="FinalGlyphHeight"/>.</summary>
        public const int GlyphHeight = PositionsGlyphHeight;

        public const int PictureWidth = 320;
        public const int PictureHeight = 200;

        /// <summary>The rows start at y = 40 and step 13 (0x2a631).</summary>
        public const int RowTop = 40;
        public const int RowStep = 13;

        /// <summary>0x56506 / 0x57222: the three columns.</summary>
        public const int RankColumn = 20;
        public const int NameColumn = 40;
        public const int PointsColumn = 250;

        public static readonly int[] PositionsTitleRect = { 59, 10, 258, 26 };
        public static readonly int[] FinalTitleRect = { 92, 11, 226, 27 };

        public static readonly int[][] PositionsButtonRects =
        {
            new[] { 40, 175, 127, 191 },     // Save Game
            new[] { 190, 175, 277, 191 },    // Continue
        };

        public static readonly int[][] FinalButtonRects =
        {
            new[] { 109, 175, 209, 191 },    // Ok
        };

        public static readonly string[] PositionsFallbackButtons = { "Save Game", "Continue" };
        public static readonly string[] FinalFallbackButtons = { "Ok" };

        public const string PositionsTitleFallback = "Championship Positions";
        public const string FinalTitleFallback = "Final Positions";

        /// <summary>The four border lines' palette indices, shared by both frame helpers.</summary>
        public const int EdgeLeftIndex = 0x25;
        public const int EdgeTopIndex = 0x2B;
        public const int EdgeDarkIndex = 0x0A;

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

        [Serializable]
        public sealed class Row
        {
            public GameObject root;
            public TMP_Text rank;
            public TMP_Text name;
            public TMP_Text points;
        }

        [Tooltip("The 320x200 RectTransform the screen is measured in.")]
        [SerializeField] RectTransform screen;

        [Tooltip("The Canvas switched on while the screen is up.")]
        [SerializeField] Canvas canvas;

        [Tooltip("RACERES.SPR (positions) or FINALPOS.SPR (final).")]
        [SerializeField] Image background;

        [Tooltip("The title frame: (59,10)-(258,26) positions, (92,11)-(226,27) final.")]
        [SerializeField] Frame title;

        [Tooltip("Positions: Save Game and Continue.  Final: Ok.")]
        [SerializeField] Frame[] buttons = new Frame[2];

        [Tooltip("One row per standing place, in the original's 13-pixel steps from y = 40.")]
        [SerializeField] Row[] rows = new Row[10];

        [Tooltip("True for FUN_00056ff0 (Final Positions), false for FUN_0005623e (Championship Positions).")]
        [SerializeField] bool finalPositions;

        [Tooltip("Poll the pointer and keyboard while the screen is up (off in probe tests).")]
        [SerializeField] bool pollInput = true;

        /// <summary>FUN_0005623e's row 1 (or Escape): Save Game.</summary>
        public event Action SaveRequested;

        /// <summary>FUN_0005623e's row 2: Continue to the next round.</summary>
        public event Action ContinueRequested;

        /// <summary>FUN_00056ff0's Ok.</summary>
        public event Action OkRequested;

        public bool Ready { get; private set; }
        public string Problem { get; private set; }
        public bool IsOpen { get; private set; }
        public bool IsFinal => finalPositions;

        /// <summary>The 1-based hovered button (positions 1 Save Game / 2 Continue, final 1 Ok), 0 none.</summary>
        public int HoveredButton { get; private set; }

        /// <summary>The amber box over the hovered button's frame and under its label.</summary>
        public UiHighlightBox Highlight => _highlight;

        /// <summary>The rows currently shown, in standing order.</summary>
        public IReadOnlyList<ChampionshipSeries.StandingRow> Rows { get; private set; } =
            new List<ChampionshipSeries.StandingRow>();

        /// <summary>The series the table is drawn from.</summary>
        public ChampionshipSeries Series { get; private set; }

        public bool PollInput
        {
            get => pollInput;
            set => pollInput = value;
        }

        Texture2D _bright;
        Texture2D _dim;
        PaletteFile _palette;
        Color32 _edgeLeft, _edgeTop, _edgeDark;
        Sprite[] _bodyBright;
        Sprite[] _bodyDim;
        Sprite _titleBody;
        int _openedFrame = -1;
        Vector2 _lastMouse;
        bool _hasMouse;
        UiHighlightBox _highlight;

        int ButtonCount => finalPositions ? 1 : 2;
        string TableStem => finalPositions ? FinalTableStem : PositionsTableStem;
        string BackdropId => finalPositions ? FinalBackdropId : PositionsBackdropId;
        string DarkBackdropId => finalPositions ? FinalDarkBackdropId : PositionsDarkBackdropId;
        string FontA => finalPositions ? FinalFontA : PositionsFontA;
        string FontB => finalPositions ? FinalFontB : PositionsFontB;
        int LabelTop => finalPositions ? FinalLabelTop : PositionsLabelTop;
        int CellHeight => finalPositions ? FinalGlyphHeight : PositionsGlyphHeight;
        int[] TitleRect => finalPositions ? FinalTitleRect : PositionsTitleRect;
        int[][] ButtonRects => finalPositions ? FinalButtonRects : PositionsButtonRects;

        /// <summary>For the scene builder and the tests.</summary>
        public void Configure(RectTransform screenRect, Image backdrop, Frame titleFrame, Frame[] buttonFrames,
                              Row[] rowList, bool isFinal = false)
        {
            screen = screenRect;
            background = backdrop;
            title = titleFrame;
            buttons = buttonFrames ?? new Frame[isFinal ? 1 : 2];
            rows = rowList ?? new Row[10];
            finalPositions = isFinal;
            if (canvas == null) canvas = GetComponent<Canvas>();
        }

        void Awake()
        {
            if (canvas == null) canvas = GetComponent<Canvas>();
            if (!Ready) SetUp();
            if (!IsOpen) SetCanvasVisible(false);
        }

        void OnDisable() => SetCanvasVisible(false);

        void OnDestroy()
        {
            if (_bright != null) Destroy(_bright);
            if (_dim != null) Destroy(_dim);
        }

        /// <summary>Loads the pictures, palette and fonts, dresses the frames and validates the scene.</summary>
        public bool SetUp()
        {
            Ready = false;
            Problem = null;
            if (canvas == null) canvas = GetComponent<Canvas>();
            if (screen == null || background == null || title == null || buttons == null ||
                buttons.Length < ButtonCount || rows == null || rows.Length < 1)
            {
                Problem = "the standings screen's screen, backdrop, title, buttons and rows have to be assigned";
                Debug.LogError("ChampionshipStandingsScreen: " + Problem, this);
                return false;
            }

            if (!LoadPictures()) return false;
            ResolveColours();
            Dress();

            // FUN_0005623e / FUN_00056ff0 select RESULTSA / RESULTSC before the framed boxes, so
            // the title and button labels use the same font as the AI rows (0x56348, 0x570c5).
            TMP_FontAsset uiFont = ScreenFonts.Build(FontA, BackdropId);
            if (title.label != null)
            {
                if (uiFont != null) title.label.font = uiFont;
                ScreenText.Place(title.label, 0f, LabelTop, TitleRect[2] - TitleRect[0], CellHeight,
                    ScreenText.AlignCentre);
            }

            for (int i = 0; i < ButtonCount; i++)
            {
                var frame = buttons[i];
                if (frame == null || frame.label == null)
                {
                    Problem = "standings button " + (i + 1) + " has no label";
                    Debug.LogError("ChampionshipStandingsScreen: " + Problem, this);
                    return false;
                }

                int hit = i + 1;
                if (frame.button != null)
                {
                    frame.button.transition = Selectable.Transition.None;
                    frame.button.targetGraphic = frame.body;
                    frame.button.onClick.RemoveAllListeners();
                    frame.button.onClick.AddListener(() => ConfirmButton(hit));
                }

                if (uiFont != null) frame.label.font = uiFont;
                int[] rect = ButtonRects[i];
                ScreenText.Place(frame.label, 0f, LabelTop, rect[2] - rect[0], CellHeight,
                    ScreenText.AlignCentre);
            }

            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                if (row == null) continue;
                if (row.root != null)
                {
                    var rt = row.root.transform as RectTransform;
                    if (rt != null)
                    {
                        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
                        rt.pivot = new Vector2(0f, 1f);
                        rt.anchoredPosition = new Vector2(0f, -(RowTop + RowStep * i));
                        rt.sizeDelta = new Vector2(PictureWidth, CellHeight);
                    }
                }
                if (row.rank != null)
                    ScreenText.Place(row.rank, RankColumn, 0f, PointsColumn - 1, CellHeight,
                        ScreenText.AlignLeft);
                if (row.name != null)
                    ScreenText.Place(row.name, NameColumn, 0f, PointsColumn - 1, CellHeight,
                        ScreenText.AlignLeft);
                if (row.points != null)
                    ScreenText.Place(row.points, PointsColumn, 0f, PictureWidth - 1, CellHeight,
                        ScreenText.AlignLeft);
            }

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
                Problem = "the standings backdrop " + BackdropId + " is not in the archive";
                Debug.LogError("ChampionshipStandingsScreen: " + Problem, this);
                return false;
            }
            _palette = bright.Palette;
            if (_palette == null)
            {
                Problem = BackdropId + " carries no palette";
                Debug.LogError("ChampionshipStandingsScreen: " + Problem, this);
                return false;
            }

            _bright = SpriteTexture.Build(bright, _palette, BackdropId);
            background.sprite = SpriteTexture.ToSprite(_bright, BackdropId);

            Texture2D dim = _bright;
            if (TryPicture(DarkBackdropId, out SpriteFile dark))
                dim = SpriteTexture.Build(dark, _palette, DarkBackdropId);
            else
                Debug.LogWarning("ChampionshipStandingsScreen: " + DarkBackdropId + " is not in the archive - " +
                                 "the frames keep the bright interior", this);
            _dim = dim;

            _titleBody = Crop(_dim, TitleRect, "standings title");
            _bodyBright = new Sprite[ButtonCount];
            _bodyDim = new Sprite[ButtonCount];
            for (int i = 0; i < ButtonCount; i++)
            {
                _bodyBright[i] = Crop(_bright, ButtonRects[i], "standings button " + (i + 1));
                _bodyDim[i] = Crop(_dim, ButtonRects[i], "standings button " + (i + 1) + " dim");
            }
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

        /// <summary>The interior of a frame box as FUN_00056137/FUN_0005609f's clipped blit shows.</summary>
        Sprite Crop(Texture2D texture, int[] rect, string name)
        {
            if (texture == null || rect == null || rect.Length < 4) return null;
            int x1 = rect[0], y1 = rect[1], x2 = rect[2], y2 = rect[3];
            int width = x2 - x1 - 1, height = y2 - y1 - 1;
            if (width <= 0 || height <= 0) return null;

            var sprite = Sprite.Create(texture, new Rect(x1 + 1, PictureHeight - y2, width, height),
                new Vector2(0f, 1f), 100f, 0, SpriteMeshType.FullRect);
            sprite.name = name;
            return sprite;
        }

        void ResolveColours()
        {
            _edgeLeft = HudContent.Colour(_palette, EdgeLeftIndex, new Color32(150, 150, 150, 255));
            _edgeTop = HudContent.Colour(_palette, EdgeTopIndex, new Color32(220, 220, 220, 255));
            _edgeDark = HudContent.Colour(_palette, EdgeDarkIndex, new Color32(40, 40, 40, 255));
        }

        void Dress()
        {
            Dress(title);
            for (int i = 0; i < ButtonCount && i < buttons.Length; i++) Dress(buttons[i]);
        }

        void Dress(Frame frame)
        {
            if (frame == null) return;
            if (frame.edgeLeft != null) frame.edgeLeft.color = _edgeLeft;
            if (frame.edgeTop != null) frame.edgeTop.color = _edgeTop;
            if (frame.edgeBottom != null) frame.edgeBottom.color = _edgeDark;
            if (frame.edgeRight != null) frame.edgeRight.color = _edgeDark;
            if (frame.label != null) frame.label.color = Color.white;
        }

        // ---------------------------------------------------------------- showing

        /// <summary>Fills the screen with the series' standings and shows it.</summary>
        public void Show(ChampionshipSeries series)
        {
            if (!Ready && !SetUp()) return;

            Series = series;
            var list = series != null ? series.Standings() : new List<ChampionshipSeries.StandingRow>();
            Rows = list;

            RefreshStrings();
            Dress();
            FillRows(list);

            HoveredButton = 0;
            _hasMouse = false;
            _openedFrame = Time.frameCount;
            IsOpen = true;
            SetCanvasVisible(true);
            RefreshHover();
        }

        public void Close()
        {
            IsOpen = false;
            HoveredButton = 0;
            RefreshHover();
            SetCanvasVisible(false);
        }

        void SetCanvasVisible(bool visible)
        {
            if (canvas == null) canvas = GetComponent<Canvas>();
            if (canvas != null) canvas.enabled = visible;
        }

        /// <summary>The title and button labels, from CHAMPPOS.ST&lt;lang&gt; or FINALPOS.ST&lt;lang&gt;.</summary>
        public void RefreshStrings()
        {
            StringTableFile table = null;
            Localisation.TryReadTable(TableStem, out table, out _);

            if (title != null && title.label != null)
            {
                string text = table != null ? table.Get(TitleTag) : null;
                if (string.IsNullOrEmpty(text))
                    text = finalPositions ? FinalTitleFallback : PositionsTitleFallback;
                title.label.text = text;
            }

            string[] fallback = finalPositions ? FinalFallbackButtons : PositionsFallbackButtons;
            string[] tags = finalPositions ? new[] { ButtonTag1 } : new[] { ButtonTag1, ButtonTag2 };
            for (int i = 0; i < ButtonCount && buttons != null && i < buttons.Length; i++)
            {
                var label = buttons[i]?.label;
                if (label == null) continue;
                string text = table != null ? table.Get(tags[i]) : null;
                label.text = string.IsNullOrEmpty(text) ? fallback[i] : text;
            }
        }

        /// <summary>Puts each standing row's place, name and points in place and picks its font.</summary>
        void FillRows(List<ChampionshipSeries.StandingRow> list)
        {
            TMP_FontAsset fontA = ScreenFonts.Build(FontA, BackdropId);
            TMP_FontAsset fontB = ScreenFonts.Build(FontB, BackdropId);

            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                if (row == null) continue;

                bool used = i < list.Count;
                if (row.root != null && row.root.activeSelf != used) row.root.SetActive(used);
                if (!used) continue;

                var entry = list[i];
                // 0x5641a/0x5717b: slot +0x02 == 2 (an AI driver) keeps RESULTSA/RESULTSC;
                // every other record (the human players) switches to RESULTSB/RESULTSD.
                var font = !entry.Ai && fontB != null ? fontB : fontA;
                SetLabel(row.rank, entry.Place + ".", font);
                SetLabel(row.name, entry.Name, font);
                SetLabel(row.points, entry.Points.ToString(), font);
            }
        }

        static void SetLabel(TMP_Text label, string text, TMP_FontAsset font)
        {
            if (label == null) return;
            if (font != null) label.font = font;
            label.color = Color.white;
            label.text = text ?? "";
        }

        // ---------------------------------------------------------------- input

        void Update()
        {
            if (!pollInput || !IsOpen || !Ready) return;
            if (Time.frameCount <= _openedFrame) return;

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
            Vector2Int step = GamepadUi.Navigate();
            if (step != Vector2Int.zero) Navigate(step.x, step.y);
            if (GamepadUi.Connected) PreselectForGamepad();

            bool confirmKey = keyboard != null &&
                (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame);

            if (!finalPositions && (GamepadUi.BackButtonPressed() ||
                                    (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)))
            {
                // FUN_0005623e checks key 1 first and returns 1 (Save Game) whatever is hovered.
                ConfirmButton(1);
                return;
            }

            if (click || confirmKey || GamepadUi.ConfirmButtonPressed()) ConfirmHovered();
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

        /// <summary>The pointer at (x, y): the inclusive hit test over the screen's button table.</summary>
        public void Point(float x, float y)
        {
            if (!Ready) return;
            int found = RacePauseMenu.RowAt(ButtonRects, x, y);
            if (found == HoveredButton) return;
            HoveredButton = found;
            RefreshHover();
        }

        /// <summary>Swaps the button interiors: the bright picture when hovered, the dim one when not.</summary>
        public void RefreshHover()
        {
            if (title != null && title.body != null && _titleBody != null) title.body.sprite = _titleBody;
            for (int i = 0; i < ButtonCount && buttons != null && i < buttons.Length; i++)
            {
                var body = buttons[i]?.body;
                if (body == null || _bodyBright == null || _bodyDim == null) continue;
                bool hovered = HoveredButton == i + 1;
                var sprite = hovered ? _bodyBright[i] : _bodyDim[i];
                if (sprite != null) body.sprite = sprite;
            }
            RefreshHighlight();
        }

        /// <summary>
        /// Gamepad navigation of the screen's buttons (Save Game and Continue, or the final
        /// screen's Ok), wrapping round.  Right/down moves on, left/up moves back.
        /// </summary>
        public void Navigate(int dx, int dy)
        {
            if (!Ready) return;
            bool forward = dy > 0 || (dy == 0 && dx > 0);
            bool backward = dy < 0 || (dy == 0 && dx < 0);
            if (!forward && !backward) return;

            int count = ButtonCount;
            int current = HoveredButton;
            int next;
            if (current < 1 || current > count) next = backward ? count : 1;
            else next = forward ? (current % count) + 1 : ((current - 2 + count) % count) + 1;
            if (next == HoveredButton) return;
            HoveredButton = next;
            RefreshHover();
        }

        /// <summary>
        /// With a gamepad connected the screen starts on the first button (Save Game, or the final
        /// screen's Ok), so the highlight is visible before any button is pressed.  True when it
        /// selected a button.
        /// </summary>
        public bool PreselectForGamepad()
        {
            if (!Ready || !IsOpen || HoveredButton != 0) return false;
            HoveredButton = 1;
            RefreshHover();
            return true;
        }

        /// <summary>The amber box over the hovered button's frame, under its label.</summary>
        void RefreshHighlight()
        {
            if (_highlight == null) _highlight = new UiHighlightBox();
            if (!Ready || !IsOpen || HoveredButton < 1 || HoveredButton > ButtonCount)
            {
                _highlight.Hide();
                return;
            }

            int index = HoveredButton - 1;
            var frame = buttons != null && index < buttons.Length ? buttons[index] : null;
            var parent = FrameRoot(frame);
            if (parent == null)
            {
                _highlight.Hide();
                return;
            }

            int[] rect = ButtonRects[index];
            _highlight.Show((RectTransform)parent, 0, 0, rect[2] - rect[0] + 1, rect[3] - rect[1] + 1,
                            frame.label != null ? frame.label.transform : null);
        }

        static Transform FrameRoot(Frame frame) =>
            frame == null ? null :
            frame.button != null ? frame.button.transform :
            frame.body != null ? frame.body.transform.parent : null;

        /// <summary>Enter or the left button with a hovered button confirms it; nothing hovered loops.</summary>
        public void ConfirmHovered()
        {
            if (!Ready || HoveredButton <= 0) return;
            int index = HoveredButton - 1;
            var button = buttons != null && index < buttons.Length ? buttons[index]?.button : null;
            if (button != null) button.onClick.Invoke();
            else ConfirmButton(HoveredButton);
        }

        /// <summary>Confirms a 1-based button (a Button click or a probe).</summary>
        public void ConfirmButton(int hit)
        {
            if (!Ready) return;
            if (finalPositions)
            {
                if (hit == 1) OkRequested?.Invoke();
                return;
            }
            if (hit == 1) SaveRequested?.Invoke();
            else if (hit == 2) ContinueRequested?.Invoke();
        }
    }
}
