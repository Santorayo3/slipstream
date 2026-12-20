// The in-race pause popup, transcribed from the original's pause menu.
//
// The original toggles the phase word [0x592DA] from the pause button at 0x58D5E.  While phase 1 is
// active FUN_0005A34C draws the four rows in the table at 0x5401A with the labels of PAUSED.ST<n>
// (OPT1..OPT4 = Continue Race / Configuration / Quit Race / Exit To Dos), and 0x58F33..0x59003
// hit-tests them with FUN_0005B84E and dispatches the confirmed row:
//
//   1 Continue Race   -> set the continue flag [0x54080] (the next input poll forces pause to resume)
//   2 Configuration   -> FUN_00055FEA -> FUN_000472FB (the Configuration screen, back to the popup)
//   3 Quit Race       -> 0x591CE, returns from the race loop to the front end
//   4 Exit To Dos     -> 0x55DEE, restores the saved stack and returns out of the program
//
// FUN_0005A3CB draws each row: top and left edges in palette index 0x1C, bottom and right in 0x0C,
// interior in 0x14 (0xFD when hovered), SMALL.FNT text (7x8) centred in the box in ink 0xFF, its
// row centred vertically in the rectangle by FUN_00029EA8 with the font's 9-row line pitch.
//
// The rows are scene-authored uGUI Buttons (Body + four one-pixel edge Images + TMP label), like the
// Configuration screen; the component only assigns colours, strings and the hover state.
using System;
using Slipstream.Content;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Race pause menu")]
    public sealed class RacePauseMenu : MonoBehaviour
    {
        [Serializable]
        public sealed class Row
        {
            public Button button;
            public Image body;
            public Image edgeTop;
            public Image edgeLeft;
            public Image edgeBottom;
            public Image edgeRight;
            public TMP_Text label;
        }

        public const string TableStem = "paused";

        public static readonly string[] Tags = { "OPT1", "OPT2", "OPT3", "OPT4" };

        public static readonly string[] FallbackLabels =
        {
            "Continue Race", "Configuration", "Quit Race", "Exit To Dos",
        };

        /// <summary>The hit table at 0x5401A: count 4, inclusive (x1, y1, x2, y2) rows.</summary>
        public static readonly int[][] Rects =
        {
            new[] { 101, 46, 220, 60 },
            new[] { 101, 64, 220, 78 },
            new[] { 101, 83, 220, 96 },
            new[] { 101, 100, 220, 114 },
        };

        // Option list 0x5403C installed by FUN_0001FF22 at pause time.
        public static readonly int[] Up = { -1, 0, 1, 2 };
        public static readonly int[] Down = { 1, 2, 3, -1 };
        public static readonly int[] Left = { -1, -1, -1, -1 };
        public static readonly int[] Right = { -1, -1, -1, -1 };
        public static readonly int[][] Centres =
        {
            new[] { 160, 53 },
            new[] { 160, 71 },
            new[] { 160, 89 },
            new[] { 160, 107 },
        };

        public const int GlyphHeight = 8;   // SMALL.FNT cell height
        public const int LinePitch = 9;     // cell height + 1 (FUN_0002A66A)

        public const int BorderLightIndex = 0x1C;
        public const int BorderDarkIndex = 0x0C;
        public const int BodyIndex = 0x14;
        public const int BodyHoverIndex = 0xFD;
        public const int InkIndex = 0xFF;

        static readonly Color32 FallbackBorderLight = new Color32(150, 150, 150, 255);
        static readonly Color32 FallbackBorderDark = new Color32(60, 60, 60, 255);
        static readonly Color32 FallbackBody = new Color32(105, 105, 105, 255);
        static readonly Color32 FallbackBodyHover = new Color32(255, 0, 0, 255);
        static readonly Color32 FallbackInk = new Color32(255, 255, 255, 255);

        [Tooltip("The 320x200 RectTransform the pause rows are measured in.")]
        [SerializeField] RectTransform screen;

        [Tooltip("The Canvas switched on while the popup is open.")]
        [SerializeField] Canvas canvas;

        [Tooltip("The race session (used for the track palette; optional).")]
        [SerializeField] RaceSession session;

        [Tooltip("The track palette id; empty derives it from the race session's track.")]
        [SerializeField] string paletteId = "";

        [Tooltip("The four rows in table order: Continue Race, Configuration, Quit Race, Exit To Dos.")]
        [SerializeField] Row[] rows = new Row[Rects.Length];

        [Tooltip("Poll the pointer and keyboard while the menu is open (off in probe tests).")]
        [SerializeField] bool pollInput = true;

        public event Action ContinueRequested;
        public event Action ConfigurationRequested;
        public event Action QuitRaceRequested;
        public event Action ExitToDesktopRequested;

        Color32 _borderLight, _borderDark, _body, _bodyHover, _ink;
        int _hoveredRow;
        int _listIndex;
        int _openedFrame = -1;
        Vector2 _lastMouse;
        bool _hasMouse;
        UiHighlightBox _highlight;

        public bool Ready { get; private set; }
        public string Problem { get; private set; }
        public bool IsOpen { get; private set; }

        /// <summary>The 1-based hovered row, or 0 when none is hit (FUN_0005B84E's result).</summary>
        public int HoveredRow => _hoveredRow;

        /// <summary>The amber box over the hovered row's button and under its label.</summary>
        public UiHighlightBox Highlight => _highlight;

        public int ListIndex => _listIndex;

        public bool PollInput
        {
            get => pollInput;
            set => pollInput = value;
        }

        public string LabelText(int index) =>
            rows != null && index >= 0 && index < rows.Length && rows[index] != null &&
            rows[index].label != null ? rows[index].label.text : null;

        /// <summary>For the scene builder and tests.</summary>
        public void Configure(RectTransform screenRect, Row[] menuRows, RaceSession owner = null)
        {
            screen = screenRect;
            rows = menuRows ?? new Row[Rects.Length];
            if (owner != null) session = owner;
            if (canvas == null) canvas = GetComponent<Canvas>();
        }

        void Awake()
        {
            if (session == null) session = FindFirstObjectByType<RaceSession>();
            if (!Ready) SetUp();
            if (!IsOpen) SetCanvasVisible(false);
        }

        void OnEnable()
        {
            ConfigurationSettings.Changed -= OnConfigurationChanged;
            ConfigurationSettings.Changed += OnConfigurationChanged;
        }

        void OnDisable()
        {
            ConfigurationSettings.Changed -= OnConfigurationChanged;
        }

        void OnDestroy()
        {
            ConfigurationSettings.Changed -= OnConfigurationChanged;
        }

        void OnConfigurationChanged()
        {
            if (Ready) RefreshStrings();
        }

        /// <summary>Resolves the palette, dresses the rows and reads the pause table.</summary>
        public bool SetUp()
        {
            Ready = false;
            Problem = null;
            if (canvas == null) canvas = GetComponent<Canvas>();
            if (screen == null || rows == null || rows.Length < Rects.Length)
            {
                Problem = "the pause menu's screen and four rows have to be assigned";
                Debug.LogError("RacePauseMenu: " + Problem, this);
                return false;
            }

            ResolveColours();

            for (int i = 0; i < Rects.Length; i++)
            {
                var row = rows[i];
                if (row == null || row.body == null || row.label == null)
                {
                    Problem = "pause row " + (i + 1) + " has no body or label";
                    Debug.LogError("RacePauseMenu: " + Problem, this);
                    return false;
                }

                int hitRow = i + 1;
                if (row.button != null)
                {
                    row.button.transition = Selectable.Transition.None;
                    row.button.targetGraphic = row.body;
                    row.button.onClick.RemoveAllListeners();
                    row.button.onClick.AddListener(() => ConfirmRow(hitRow));
                }

                PlaceLabel(row, Rects[i]);
            }

            RefreshStrings();
            DressRows();
            _hoveredRow = 0;
            _listIndex = 0;
            Ready = true;
            RefreshHover();
            return true;
        }

        void ResolveColours()
        {
            string id = paletteId;
            if (string.IsNullOrEmpty(id))
            {
                if (session == null) session = FindFirstObjectByType<RaceSession>();
                if (session != null)
                    id = ContentRequirements.TrackName(session.TrackId).ToLowerInvariant() + ".pal";
            }
            if (string.IsNullOrEmpty(id)) id = SpritePaletteTable.DefaultPalette;
            id = id.ToLowerInvariant();

            if (!ContentRuntime.Ready) ContentPreview.EnsureStarted(null);
            PaletteFile palette = HudContent.Palette(id);
            _borderLight = HudContent.Colour(palette, BorderLightIndex, FallbackBorderLight);
            _borderDark = HudContent.Colour(palette, BorderDarkIndex, FallbackBorderDark);
            _body = HudContent.Colour(palette, BodyIndex, FallbackBody);
            _bodyHover = HudContent.Colour(palette, BodyHoverIndex, FallbackBodyHover);
            _ink = HudContent.Colour(palette, InkIndex, FallbackInk);
        }

        void DressRows()
        {
            if (rows == null) return;
            for (int i = 0; i < Rects.Length && i < rows.Length; i++)
            {
                var row = rows[i];
                if (row == null) continue;
                if (row.edgeTop != null) row.edgeTop.color = _borderLight;
                if (row.edgeLeft != null) row.edgeLeft.color = _borderLight;
                if (row.edgeBottom != null) row.edgeBottom.color = _borderDark;
                if (row.edgeRight != null) row.edgeRight.color = _borderDark;
                if (row.label != null) row.label.color = _ink;
            }
        }

        static void PlaceLabel(Row row, int[] rect)
        {
            if (row?.label == null) return;
            // The label is a child of the row's RectTransform, so this is row-local: x from the
            // rectangle's left edge and FUN_00029EA8's centring of the 9-row pitch inside its band.
            int width = rect[2] - rect[0] + 1;
            int top = ((rect[3] - rect[1] + 1) - LinePitch) / 2;
            ScreenText.Place(row.label, 0f, top, width - 1f, GlyphHeight, ScreenText.AlignCentre);
        }

        public void RefreshStrings()
        {
            StringTableFile table = null;
            Localisation.TryReadTable(TableStem, out table, out _);
            for (int i = 0; i < Rects.Length && rows != null && i < rows.Length; i++)
            {
                var label = rows[i]?.label;
                if (label == null) continue;
                string text = table != null ? table.Get(Tags[i]) : null;
                label.text = string.IsNullOrEmpty(text) ? FallbackLabels[i] : text;
            }
        }

        public void RefreshHover()
        {
            if (rows == null) return;
            for (int i = 0; i < Rects.Length && i < rows.Length; i++)
            {
                var body = rows[i]?.body;
                if (body == null) continue;
                body.color = i + 1 == _hoveredRow ? _bodyHover : _body;
            }
            RefreshHighlight();
        }

        /// <summary>The amber box over the hovered row's button, under its label.</summary>
        void RefreshHighlight()
        {
            if (_highlight == null) _highlight = new UiHighlightBox();
            if (!Ready || !IsOpen || rows == null || _hoveredRow < 1 || _hoveredRow > Rects.Length)
            {
                _highlight.Hide();
                return;
            }

            int index = _hoveredRow - 1;
            var row = index < rows.Length ? rows[index] : null;
            var parent = FrameRoot(row);
            if (parent == null)
            {
                _highlight.Hide();
                return;
            }

            int[] rect = Rects[index];
            _highlight.Show((RectTransform)parent, 0, 0, rect[2] - rect[0] + 1, rect[3] - rect[1] + 1,
                            row.label != null ? row.label.transform : null);
        }

        static Transform FrameRoot(Row row) =>
            row == null ? null :
            row.button != null ? row.button.transform :
            row.body != null ? row.body.transform.parent : null;

        /// <summary>Shows the popup and resets the hover/keyboard state.</summary>
        public void Open()
        {
            if (!Ready && !SetUp()) return;
            ResolveColours();
            DressRows();
            RefreshStrings();
            _hoveredRow = 0;
            _listIndex = 0;
            _hasMouse = false;
            _openedFrame = Time.frameCount;
            IsOpen = true;
            SetCanvasVisible(true);
            RefreshHover();
        }

        public void Close()
        {
            IsOpen = false;
            _hoveredRow = 0;
            _listIndex = 0;
            RefreshHover();
            SetCanvasVisible(false);
        }

        void SetCanvasVisible(bool visible)
        {
            if (canvas == null) canvas = GetComponent<Canvas>();
            if (canvas != null) canvas.enabled = visible;
        }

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
            if (keyboard != null) HandleArrows(keyboard);

            Vector2Int step = GamepadUi.Navigate();
            if (step != Vector2Int.zero) Navigate(step.x, step.y);
            if (GamepadUi.Connected) PreselectForGamepad();

            // East is the Escape key's job in the pause: Escape closes the popup (RaceSession's
            // PausePressed), so East leaves it the same way - row 1, Continue Race.
            if (GamepadUi.BackButtonPressed())
            {
                ContinueRequested?.Invoke();
                return;
            }

            bool confirm = click || GamepadUi.ConfirmButtonPressed() || (keyboard != null &&
                (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame));
            if (confirm) ConfirmHovered();
        }

        /// <summary>
        /// With a gamepad connected the popup starts on Continue Race (row 1), so the highlight is
        /// visible before any button is pressed.  True when it selected a row.
        /// </summary>
        public bool PreselectForGamepad()
        {
            if (!Ready || !IsOpen || _hoveredRow != 0) return false;
            _hoveredRow = 1;
            _listIndex = 0;
            RefreshHover();
            return true;
        }

        /// <summary>
        /// Gamepad navigation of the four rows: right/down moves on and left/up moves back, wrapping
        /// round the ends.  The left/right tables are empty, so horizontal presses stay put once a
        /// row is lit.
        /// </summary>
        public void Navigate(int dx, int dy)
        {
            if (!Ready || (dx == 0 && dy == 0)) return;
            if (_hoveredRow <= 0)
            {
                int first = dy < 0 || (dy == 0 && dx < 0) ? Rects.Length - 1 : 0;
                _hoveredRow = first + 1;
                _listIndex = first;
                RefreshHover();
                return;
            }

            int next = NextItem(_hoveredRow - 1, dx, dy);
            if (next < 0 && dy != 0) next = dy < 0 ? Rects.Length - 1 : 0;
            if (next < 0) return;
            _hoveredRow = next + 1;
            _listIndex = next;
            RefreshHover();
        }

        void HandleArrows(Keyboard keyboard)
        {
            int dx = 0, dy = 0;
            if (keyboard.upArrowKey.wasPressedThisFrame) dy = -1;
            else if (keyboard.downArrowKey.wasPressedThisFrame) dy = 1;
            else if (keyboard.leftArrowKey.wasPressedThisFrame) dx = -1;
            else if (keyboard.rightArrowKey.wasPressedThisFrame) dx = 1;
            else return;

            if (_hoveredRow <= 0)
            {
                int first = dy < 0 ? Rects.Length - 1 : 0;
                _hoveredRow = first + 1;
                _listIndex = first;
                RefreshHover();
                return;
            }

            int next = NextItem(_hoveredRow - 1, dx, dy);
            if (next < 0) return;
            _hoveredRow = next + 1;
            _listIndex = next;
            RefreshHover();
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

        /// <summary>The pointer at (x, y): the original's inclusive hit test (FUN_0005B84E).</summary>
        public void Point(float x, float y)
        {
            if (!Ready) return;
            int row = RowAt(Rects, x, y);
            _hoveredRow = row;
            _listIndex = row > 0 ? row - 1 : 0;
            RefreshHover();
        }

        /// <summary>Confirms the hovered row through its Button's onClick (Enter / left click).</summary>
        public void ConfirmHovered()
        {
            if (!Ready) return;
            // EAX == 0 from the hit test falls through to the Continue branch at 0x58FF9.
            if (_hoveredRow <= 0)
            {
                ConfirmRow(1);
                return;
            }
            int index = _hoveredRow - 1;
            var button = rows != null && index < rows.Length ? rows[index]?.button : null;
            if (button != null) button.onClick.Invoke();
            else ConfirmRow(_hoveredRow);
        }

        void ConfirmRow(int hitRow)
        {
            if (!Ready) return;
            switch (hitRow)
            {
                case 1: ContinueRequested?.Invoke(); return;
                case 2: ConfigurationRequested?.Invoke(); return;
                case 3: QuitRaceRequested?.Invoke(); return;
                case 4: ExitToDesktopRequested?.Invoke(); return;
            }
        }

        /// <summary>Confirms a 1-based row (a Button click or a probe).</summary>
        public void ActivateRow(int hitRow)
        {
            if (!Ready || hitRow < 1 || hitRow > Rects.Length) return;
            var button = rows != null && hitRow - 1 < rows.Length ? rows[hitRow - 1]?.button : null;
            if (button != null) button.onClick.Invoke();
            else ConfirmRow(hitRow);
        }

        public static int RowAt(int[][] rects, float x, float y)
        {
            if (rects == null) return 0;
            for (int i = 0; i < rects.Length; i++)
            {
                var r = rects[i];
                if (r == null || r.Length < 4) continue;
                if (x >= r[0] && x <= r[2] && y >= r[1] && y <= r[3]) return i + 1;
            }
            return 0;
        }

        public static int NextItem(int item, int dx, int dy)
        {
            if (item < 0 || item >= Rects.Length) return -1;
            int next = item;
            if (dy < 0) next = Up[item];
            else if (dy > 0) next = Down[item];
            else if (dx < 0) next = Left[item];
            else if (dx > 0) next = Right[item];
            return next >= 0 && next < Rects.Length ? next : -1;
        }
    }
}
