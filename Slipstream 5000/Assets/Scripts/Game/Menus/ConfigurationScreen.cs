// The Configuration screen - the original's FUN_000472fb (root) and FUN_0004796a (General panel),
// drawn by FUN_0004746a and FUN_00047a67 (docs/formats/configuration.md).
//
// It is its own scene (12_Configuration) on purpose: the original opens the same screen from the
// front end and from inside the race (FUN_00055fea is called from the race setup at 0x586f2), and
// the port loads this scene additively so the race scene can stay loaded and its simulation paused
// underneath it.  The scene is pure uGUI: the 320x200 pictures are Images, every boxed item is a
// Button with its interior and four one-pixel border Images, and every line is TextMeshPro text on
// the baked CNFFONT asset with a TmpFontHydrator for the player's own .FNT.
//
// Coordinates are the original's own 320x200 pixels measured from the screen's top-left:
//
//   root    (FUN_0004746a, hit table 0x4754c)
//     title    (100,10)-(220,28)  TITL       (inert; the hit test's row 1 is skipped)
//     General  (25,43)-(157,61)   BUT1       -> General panel (FUN_0004796a)
//     Controls (163,43)-(281,61)  BUT2       not built yet
//     Detail   (25,65)-(157,83)   BUT3       -> Detail panel (FUN_000475d2's layout)
//     Continue (113,171)-(207,189) BUT4      closes (same exit as Escape)
//     Difficulty (163,65)-(281,83) BUT5      only when [0x47230] != 0; CNFBLOCK covers it when 0
//     Sound    (25,87)-(157,105)  BUT6       not built yet
//
//   General (FUN_00047a67, hit table 0x47c44; five rows 20 apart from y = 43, then Ok and title)
//     row 1 Rear Monitor      label at (31, 46)   value centred 204..281 at y 47
//     row 2 Weapons Monitor   label at (31, 66)   value at y 67
//     row 3 Language          label at (31, 86)   value at y 87
//     row 4 Track map         label at (31, 106)  value at y 107
//     row 5 Speed Display     label at (31, 126)  value at y 127
//     Ok      (100,169)-(195,187) BUT1 centred at y 174
//     title   (100,10)-(220,28)   TITL centred at y 15
//
//   Detail (FUN_000475d2's layout, reduced to the port's single Resolution row)
//     row 1 Resolution        label at (31, 46)   value centred 190..281 at y 47
//     Ok      (100,169)-(195,187)  BUT1
//     title   (100,10)-(220,28)    TITL
//
// The button routine FUN_0005609f draws the four border lines in palette indices 0x25 (top), 0x2b
// (left) and 0x0a (bottom, right), then blits GARAGEB - or GARAGEA for the hovered row - at (0,0)
// clipped to the inside.  The labels are centred at row top + 5; the General panel's labels and
// values are the two separate text calls above.  All text uses ink 0xffff, i.e. the glyph atlas's
// own palette-coloured pixels.
using System;
using System.Collections;
using Slipstream.Content;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Configuration screen")]
    [DefaultExecutionOrder(20)]
    public sealed class ConfigurationScreen : MonoBehaviour
    {
        public enum Panel
        {
            Root,
            General,
            Detail,
        }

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
            public TMP_Text value;
        }

        public const string SceneName = "12_Configuration";

        /// <summary>The row the button routine skips in the root hit table (the title).</summary>
        public const int RootTitleRow = 1;

        /// <summary>The row the button routine skips in the General hit table (the title).</summary>
        public const int GeneralTitleRow = 7;

        /// <summary>The row the button routine skips in the Detail hit table (the title).</summary>
        public const int DetailTitleRow = 3;

        public const int GlyphHeight = 13;

        /// <summary>FUN_0005609f adds 5 to the button's top edge before drawing its label (0x56117).</summary>
        public const int ButtonLabelOffset = 5;

        /// <summary>FUN_00047a67's label call: mode 0, pen x 31, rows 46/66/86/106/126 (DX starts 0x2e).</summary>
        public const int GeneralLabelX = 31;

        public const int GeneralLabelRight = 200;

        public const int GeneralLabelOffset = 3;

        /// <summary>The value call: mode 2 in the box 204..281, rows 47/67/87/107/127 (0x2f + 0x14n).</summary>
        public const int GeneralValueLeft = 204;

        public const int GeneralValueRight = 281;

        public const int GeneralValueOffset = 4;

        public const int GeneralRowStep = 20;

        /// <summary>The Detail panel's text geometry (FUN_000476a5: mode 2 value box 190..281, labels x 31,
        /// rows 20 apart).</summary>
        public const int DetailLabelX = 31;

        public const int DetailLabelRight = 200;

        public const int DetailLabelOffset = 3;

        public const int DetailValueLeft = 190;

        public const int DetailValueRight = 281;

        public const int DetailValueOffset = 4;

        public const int DetailRowStep = 20;

        /// <summary>Root hit table 0x4754c: count 7, rectangles in table order (row 1 = title).</summary>
        public static readonly int[][] RootRects =
        {
            new[] { 100, 10, 220, 28 },
            new[] { 25, 43, 157, 61 },
            new[] { 163, 43, 281, 61 },
            new[] { 25, 65, 157, 83 },
            new[] { 113, 171, 207, 189 },
            new[] { 163, 65, 281, 83 },
            new[] { 25, 87, 157, 105 },
        };

        /// <summary>General hit table 0x47c44: the five setting rows, Ok, then the title.</summary>
        public static readonly int[][] GeneralRects =
        {
            new[] { 25, 43, 281, 59 },
            new[] { 25, 63, 281, 79 },
            new[] { 25, 83, 281, 99 },
            new[] { 25, 103, 281, 119 },
            new[] { 25, 123, 281, 139 },
            new[] { 100, 169, 195, 187 },
            new[] { 100, 10, 220, 28 },
        };

        // Root option list 0x47586 (items General, Controls, Detail, Continue, Difficulty, Sound).
        public static readonly int[] RootUp = { -1, -1, 0, 5, 1, 2 };
        public static readonly int[] RootDown = { 2, 4, 5, -1, 3, 3 };
        public static readonly int[] RootLeft = { -1, 0, -1, -1, 2, -1 };
        public static readonly int[] RootRight = { 1, -1, 4, -1, -1, -1 };

        // General option list 0x47c7e (rows 1..5, then Ok): a single column.
        public static readonly int[] GeneralUp = { -1, 0, 1, 2, 3, 4 };
        public static readonly int[] GeneralDown = { 1, 2, 3, 4, 5, -1 };
        public static readonly int[] GeneralLeft = { -1, -1, -1, -1, -1, -1 };
        public static readonly int[] GeneralRight = { -1, -1, -1, -1, -1, -1 };

        /// <summary>Detail hit table: the single Resolution row, Ok, then the title.  The original
        /// FUN_000475d2's eight-row table is reduced to these three boxes.</summary>
        public static readonly int[][] DetailRects =
        {
            new[] { 25, 43, 281, 59 },
            new[] { 100, 169, 195, 187 },
            new[] { 100, 10, 220, 28 },
        };

        // Detail option list: Resolution, then Ok (a single column).
        public static readonly int[] DetailUp = { -1, 0 };
        public static readonly int[] DetailDown = { 1, -1 };
        public static readonly int[] DetailLeft = { -1, -1 };
        public static readonly int[] DetailRight = { -1, -1 };

        /// <summary>CNFBLOCK is blitted at (163,65) - the Difficulty button's rectangle - when [0x47230] is 0.</summary>
        public const int BlockX = 163;

        public const int BlockY = 65;

        [Tooltip("The 320x200 RectTransform the screen's own pixels are measured in.")]
        [SerializeField] RectTransform screen;

        [Tooltip("The full 320x200 GARAGEA backdrop Image.")]
        [SerializeField] Image backdrop;

        [Tooltip("The root panel's seven Buttons, in hit-table order: title, General..Sound.")]
        [SerializeField] Row[] rootRows = new Row[7];

        [Tooltip("The General panel's seven Buttons: five rows, Ok, title.")]
        [SerializeField] Row[] generalRows = new Row[7];

        [Tooltip("The Detail panel's three Buttons: Resolution, Ok, title.")]
        [SerializeField] Row[] detailRows = new Row[3];

        [SerializeField] GameObject rootPanel;
        [SerializeField] GameObject generalPanel;
        [SerializeField] GameObject detailPanel;

        [Tooltip("CNFBLOCK.SPR, shown over the Difficulty button when the screen is opened from the race.")]
        [SerializeField] Image difficultyBlock;

        [Tooltip("Read the mouse and keyboard directly.  Off lets a host drive Point/ConfirmHovered.")]
        [SerializeField] bool pollInput = true;

        ConfigurationArt _art;
        ConfigurationSettings _settings;
        string _savePath = "";
        Panel _panel = Panel.Root;
        int _hoveredRow;
        int _listIndex;
        bool _fromRace;
        bool _closeRequested;
        Vector2 _lastMouse;
        Sprite[] _rootNormal, _rootHover, _generalNormal, _generalHover, _detailNormal, _detailHover;

        /// <summary>Raised when Continue or Escape leaves the root panel; the host unloads this scene.</summary>
        public event Action CloseRequested;

        public bool Ready { get; private set; }
        public string Problem { get; private set; }
        public Panel CurrentPanel => _panel;
        public int HoveredRow => _hoveredRow;
        public int ListIndex => _listIndex;
        public ConfigurationSettings Settings => _settings;
        public ConfigurationArt Art => _art;

        /// <summary>Read the mouse and keyboard in Update (off lets a test drive Point and ConfirmHovered).</summary>
        public bool PollInput
        {
            get => pollInput;
            set => pollInput = value;
        }

        public bool RootPanelShowing => rootPanel != null && rootPanel.activeSelf;
        public bool GeneralPanelShowing => generalPanel != null && generalPanel.activeSelf;
        public bool DetailPanelShowing => detailPanel != null && detailPanel.activeSelf;
        public bool DifficultyBlockShowing => difficultyBlock != null && difficultyBlock.gameObject.activeSelf;

        /// <summary>The text a label holds, for tests and probes.</summary>
        public string RootLabelText(int index) =>
            rootRows != null && index >= 0 && index < rootRows.Length && rootRows[index]?.label != null
                ? rootRows[index].label.text : null;

        public string GeneralLabelText(int index) =>
            generalRows != null && index >= 0 && index < generalRows.Length && generalRows[index]?.label != null
                ? generalRows[index].label.text : null;

        public string GeneralValueText(int index) =>
            generalRows != null && index >= 0 && index < generalRows.Length && generalRows[index]?.value != null
                ? generalRows[index].value.text : null;

        public string DetailLabelText(int index) =>
            detailRows != null && index >= 0 && index < detailRows.Length && detailRows[index]?.label != null
                ? detailRows[index].label.text : null;

        public string DetailValueText(int index) =>
            detailRows != null && index >= 0 && index < detailRows.Length && detailRows[index]?.value != null
                ? detailRows[index].value.text : null;

        /// <summary>True when the screen was opened from the race: Difficulty is locked and CNFBLOCK covers it.</summary>
        public bool FromRace => _fromRace;

        /// <summary>The scene builder and tests assign the authored UGUI objects here.</summary>
        public void Configure(RectTransform screenRect, Image backdropImage, GameObject root,
                              GameObject general, GameObject detail, Row[] rootRowList,
                              Row[] generalRowList, Row[] detailRowList, Image difficultyBlockImage)
        {
            screen = screenRect;
            backdrop = backdropImage;
            rootPanel = root;
            generalPanel = general;
            detailPanel = detail;
            rootRows = rootRowList;
            generalRows = generalRowList;
            detailRows = detailRowList;
            difficultyBlock = difficultyBlockImage;
        }

        /// <summary>Uses a given settings object and optional file path (tests; the game uses the disk defaults).</summary>
        public void UseSettings(ConfigurationSettings settings, string savePath = null)
        {
            _settings = settings ?? ConfigurationSettings.Defaults();
            _savePath = savePath ?? "";
            if (Ready) RefreshAll();
        }

        /// <summary>Opens from the race context: [0x47230] = 0, so Difficulty is locked and CNFBLOCK is drawn.</summary>
        public void SetFromRace(bool fromRace)
        {
            _fromRace = fromRace;
            if (Ready) RefreshVisibility();
        }

        void Awake()
        {
            if (_settings == null) _settings = ConfigurationSettings.EnsureLoaded();
        }

        void OnEnable()
        {
            if (!Ready) SetUp();
        }

        void OnDestroy()
        {
            _art?.Release();
            _art = null;
        }

        /// <summary>Loads the pictures, strings and settings and lays the buttons out.</summary>
        public bool SetUp()
        {
            Ready = false;
            Problem = null;
            if (_settings == null) _settings = ConfigurationSettings.EnsureLoaded();

            if (screen == null || backdrop == null || rootPanel == null || generalPanel == null ||
                detailPanel == null || rootRows == null || rootRows.Length < RootRects.Length ||
                generalRows == null || generalRows.Length < GeneralRects.Length ||
                detailRows == null || detailRows.Length < DetailRects.Length)
            {
                Problem = "the configuration screen's layers are not all assigned";
                Debug.LogError("ConfigurationScreen: " + Problem, this);
                return false;
            }

            _art?.Release();
            _art = new ConfigurationArt();
            if (!_art.TryBuild(out ContentProblem problem))
            {
                Problem = problem.ToString();
                Debug.LogError("ConfigurationScreen: " + Problem, this);
                return false;
            }

            backdrop.sprite = _art.Backdrop;

            _rootNormal = new Sprite[RootRects.Length];
            _rootHover = new Sprite[RootRects.Length];
            _generalNormal = new Sprite[GeneralRects.Length];
            _generalHover = new Sprite[GeneralRects.Length];
            _detailNormal = new Sprite[DetailRects.Length];
            _detailHover = new Sprite[DetailRects.Length];

            for (int i = 0; i < RootRects.Length; i++)
            {
                _rootNormal[i] = _art.BodySprite(false, RootRects[i], "root " + (i + 1) + " body");
                _rootHover[i] = _art.BodySprite(true, RootRects[i], "root " + (i + 1) + " hover");
                DressRow(rootRows[i], _art, Panel.Root, i + 1);
                PlaceRootLabel(rootRows[i], RootRects[i]);
            }

            for (int i = 0; i < GeneralRects.Length; i++)
            {
                _generalNormal[i] = _art.BodySprite(false, GeneralRects[i], "general " + (i + 1) + " body");
                _generalHover[i] = _art.BodySprite(true, GeneralRects[i], "general " + (i + 1) + " hover");
                DressRow(generalRows[i], _art, Panel.General, i + 1);
                if (i < 5) PlaceGeneralRow(generalRows[i], GeneralRects[i]);
                else PlaceRootLabel(generalRows[i], GeneralRects[i]);
            }

            for (int i = 0; i < DetailRects.Length; i++)
            {
                _detailNormal[i] = _art.BodySprite(false, DetailRects[i], "detail " + (i + 1) + " body");
                _detailHover[i] = _art.BodySprite(true, DetailRects[i], "detail " + (i + 1) + " hover");
                DressRow(detailRows[i], _art, Panel.Detail, i + 1);
                if (i == 0) PlaceDetailRow(detailRows[i], DetailRects[i]);
                else PlaceRootLabel(detailRows[i], DetailRects[i]);
            }

            if (difficultyBlock != null)
            {
                difficultyBlock.sprite = _art.Block;
                difficultyBlock.color = Color.white;
            }

            _panel = Panel.Root;
            _hoveredRow = 0;
            _listIndex = 0;
            _closeRequested = false;
            Ready = true;

            RefreshAll();
            return true;
        }

        /// <summary>
        /// The button's borders and body: the four one-pixel lines get the palette's own colours and
        /// the body is where the GARAGEB/GARAGEA slice shows.  The Button is the dispatch point for
        /// the row's action; the screen invokes it after the original hit test picks the row.
        /// </summary>
        void DressRow(Row row, ConfigurationArt art, Panel panel, int hitRow)
        {
            if (row == null) return;

            if (row.edgeTop != null) row.edgeTop.color = art.PaletteColour(ConfigurationArt.EdgeTop);
            if (row.edgeLeft != null) row.edgeLeft.color = art.PaletteColour(ConfigurationArt.EdgeLeft);
            if (row.edgeBottom != null) row.edgeBottom.color = art.PaletteColour(ConfigurationArt.EdgeDark);
            if (row.edgeRight != null) row.edgeRight.color = art.PaletteColour(ConfigurationArt.EdgeDark);
            if (row.body != null) row.body.color = Color.white;

            if (row.button != null)
            {
                row.button.onClick.RemoveAllListeners();
                row.button.onClick.AddListener(() => ActivateRow(panel, hitRow));
            }
        }

        static void PlaceRootLabel(Row row, int[] rect)
        {
            if (row?.label == null) return;
            ScreenText.Place(row.label, rect[0], rect[1] + ButtonLabelOffset, rect[2], GlyphHeight,
                             ScreenText.AlignCentre);
        }

        static void PlaceGeneralRow(Row row, int[] rect)
        {
            if (row == null) return;
            if (row.label != null)
                ScreenText.Place(row.label, GeneralLabelX, rect[1] + GeneralLabelOffset,
                                 GeneralLabelRight, GlyphHeight, ScreenText.AlignLeft);
            if (row.value != null)
                ScreenText.Place(row.value, GeneralValueLeft, rect[1] + GeneralValueOffset,
                                 GeneralValueRight, GlyphHeight, ScreenText.AlignCentre);
        }

        static void PlaceDetailRow(Row row, int[] rect)
        {
            if (row == null) return;
            if (row.label != null)
                ScreenText.Place(row.label, DetailLabelX, rect[1] + DetailLabelOffset,
                                 DetailLabelRight, GlyphHeight, ScreenText.AlignLeft);
            if (row.value != null)
                ScreenText.Place(row.value, DetailValueLeft, rect[1] + DetailValueOffset,
                                 DetailValueRight, GlyphHeight, ScreenText.AlignCentre);
        }

        // ---------------------------------------------------------------- state

        void RefreshAll()
        {
            if (!Ready) return;
            ApplyStrings();
            RefreshVisibility();
            RefreshHover();
        }

        void RefreshVisibility()
        {
            if (rootPanel != null) rootPanel.SetActive(_panel == Panel.Root);
            if (generalPanel != null) generalPanel.SetActive(_panel == Panel.General);
            if (detailPanel != null) detailPanel.SetActive(_panel == Panel.Detail);
            if (difficultyBlock != null)
                difficultyBlock.gameObject.SetActive(_panel == Panel.Root && _fromRace);
        }

        void RefreshHover()
        {
            if (!Ready) return;
            Row[] rows;
            Sprite[] normal, hover;
            switch (_panel)
            {
                case Panel.General:
                    rows = generalRows; normal = _generalNormal; hover = _generalHover;
                    break;
                case Panel.Detail:
                    rows = detailRows; normal = _detailNormal; hover = _detailHover;
                    break;
                default:
                    rows = rootRows; normal = _rootNormal; hover = _rootHover;
                    break;
            }
            if (rows == null || normal == null || hover == null) return;

            for (int i = 0; i < rows.Length && i < normal.Length; i++)
            {
                var row = rows[i];
                if (row?.body == null) continue;
                bool hot = i + 1 == _hoveredRow;
                row.body.sprite = hot ? hover[i] : normal[i];
                row.body.color = Color.white;
            }
        }

        /// <summary>The panel's labels and Off/On strings for the current language (GENERAL.ST&lt;n&gt;).</summary>
        void ApplyStrings()
        {
            if (!Ready) return;

            var config = _art.Table("config", _settings.language);
            SetLabel(rootRows, 0, config, "TITL", "Configuration");
            SetLabel(rootRows, 1, config, "BUT1", "General");
            SetLabel(rootRows, 2, config, "BUT2", "Controls");
            SetLabel(rootRows, 3, config, "BUT3", "Detail");
            SetLabel(rootRows, 4, config, "BUT4", "Continue");
            SetLabel(rootRows, 5, config, "BUT5", "Difficulty");
            SetLabel(rootRows, 6, config, "BUT6", "Sound");

            var general = _art.Table("general", _settings.language);
            SetLabel(generalRows, 0, general, "CAT1", "Rear Monitor:");
            SetLabel(generalRows, 1, general, "CAT2", "Weapons Monitor:");
            SetLabel(generalRows, 2, general, "CAT3", "Language:");
            SetLabel(generalRows, 3, general, "CAT4", "Track map:");
            SetLabel(generalRows, 4, general, "CAT5", "Speed Display:");
            SetLabel(generalRows, 5, general, "BUT1", "Ok");
            SetLabel(generalRows, 6, general, "TITL", "General");

            var detail = _art.Table("detail", _settings.language);
            SetDetailLabel(detailRows, 0, ConfigurationArt.ResolutionLabel);
            SetLabel(detailRows, 1, detail, "BUT1", "Ok");
            SetLabel(detailRows, 2, detail, "TITL", "Detail");

            RefreshValues(general);
        }

        static void SetDetailLabel(Row[] rows, int index, string text)
        {
            if (rows == null || index < 0 || index >= rows.Length) return;
            var label = rows[index]?.label;
            if (label != null) label.text = text ?? "";
        }

        static void SetLabel(Row[] rows, int index, StringTableFile table, string tag, string fallback)
        {
            if (rows == null || index < 0 || index >= rows.Length) return;
            var label = rows[index]?.label;
            if (label == null) return;
            string text = table != null ? table.Get(tag) : null;
            label.text = string.IsNullOrEmpty(text) ? fallback : text;
        }

        void RefreshValues() => RefreshValues(_art != null ? _art.Table("general", _settings.language) : null);

        void RefreshValues(StringTableFile table)
        {
            if (generalRows == null) return;
            SetValue(generalRows, 0, OffOn(table, _settings.rearMonitor));
            SetValue(generalRows, 1, OffOn(table, _settings.weaponsMonitor));
            SetValue(generalRows, 2, ConfigurationArt.LanguageName(_settings.language));
            SetValue(generalRows, 3, OffOn(table, _settings.trackMap));
            SetValue(generalRows, 4, ConfigurationArt.SpeedLabel(_settings.speedDisplay));
            SetValue(detailRows, 0, ConfigurationArt.ResolutionName(_settings.resolution));
        }

        static void SetValue(Row[] rows, int index, string text)
        {
            if (rows == null || index < 0 || index >= rows.Length) return;
            var value = rows[index]?.value;
            if (value != null) value.text = text ?? "";
        }

        static string OffOn(StringTableFile table, bool on)
        {
            string text = table != null ? table.Get(on ? "OFF1" : "OFF0") : null;
            return string.IsNullOrEmpty(text) ? (on ? "On" : "Off") : text;
        }

        // ---------------------------------------------------------------- input

        void Update()
        {
            if (!pollInput || !Ready) return;

            var mouse = Mouse.current;
            bool click = false;
            if (mouse != null)
            {
                Vector2 position = mouse.position.ReadValue();
                click = mouse.leftButton.wasPressedThisFrame;
                if (position != _lastMouse || click)
                {
                    _lastMouse = position;
                    if (TryPoint(position, out float x, out float y)) Point(x, y);
                }
            }

            var keyboard = Keyboard.current;
            if (keyboard != null) HandleArrows(keyboard);

            bool confirm = click || (keyboard != null &&
                (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame));
            if (confirm) ConfirmHovered();

            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame) Cancel();
        }

        void HandleArrows(Keyboard keyboard)
        {
            if (keyboard == null) return;
            int dx = 0, dy = 0;
            if (keyboard.upArrowKey.wasPressedThisFrame) dy = -1;
            else if (keyboard.downArrowKey.wasPressedThisFrame) dy = 1;
            else if (keyboard.leftArrowKey.wasPressedThisFrame) dx = -1;
            else if (keyboard.rightArrowKey.wasPressedThisFrame) dx = 1;
            else return;

            if (_listIndex < 0) _listIndex = 0;
            int next = NextItem(_panel, _listIndex, dx, dy);
            if (next < 0) return;

            _listIndex = next;
            _hoveredRow = RowForItem(_panel, next);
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

        /// <summary>
        /// The pointer at (x, y): the hit test the original runs every loop (FUN_0005b84e).  The
        /// title row is skipped before the hover index is stored, so hovering it leaves the previous
        /// row lit - the original's own order at 0x4735c / 0x479b4.
        /// </summary>
        public void Point(float x, float y)
        {
            if (!Ready) return;
            int[][] rects;
            int title;
            switch (_panel)
            {
                case Panel.General: rects = GeneralRects; title = GeneralTitleRow; break;
                case Panel.Detail: rects = DetailRects; title = DetailTitleRow; break;
                default: rects = RootRects; title = RootTitleRow; break;
            }
            int row = RowAt(rects, x, y);
            if (row == title) return;

            _hoveredRow = row;
            _listIndex = ItemForRow(_panel, row);
            RefreshHover();
        }

        /// <summary>Confirms the hovered row through its Button's onClick (Enter / left click).</summary>
        public void ConfirmHovered()
        {
            if (!Ready || _hoveredRow <= 0) return;
            var rows = _panel == Panel.Root ? rootRows
                     : _panel == Panel.General ? generalRows : detailRows;
            int index = _hoveredRow - 1;
            if (rows == null || index < 0 || index >= rows.Length) return;
            var button = rows[index]?.button;
            if (button != null) button.onClick.Invoke();
            else ActivateRow(_panel, _hoveredRow);
        }

        /// <summary>Escape (key 1): leaves the General panel for the root, or closes the screen from the root.</summary>
        public void Cancel()
        {
            if (!Ready) return;
            if (_panel == Panel.General || _panel == Panel.Detail)
            {
                ShowRoot();
                return;
            }
            RequestClose();
        }

        void RequestClose()
        {
            if (_closeRequested) return;
            _closeRequested = true;
            if (CloseRequested != null) CloseRequested.Invoke();
            else Debug.Log("ConfigurationScreen: closed (no host subscribed to CloseRequested)");
        }

        /// <summary>The row action the original's dispatch jump table runs.</summary>
        public void ActivateRow(Panel panel, int hitRow)
        {
            if (!Ready || panel != _panel) return;

            if (panel == Panel.Root)
            {
                switch (hitRow)
                {
                    case 1: return;                         // title, inert
                    case 2: ShowGeneral(); return;          // General (FUN_0004796a)
                    case 4: ShowDetail(); return;           // Detail (FUN_000475d2's layout)
                    case 5: RequestClose(); return;         // Continue (the exit at 0x4744e)
                    case 6:
                        // Difficulty (FUN_00047fee) is locked while [0x47230] == 0 (from the race)
                        if (_fromRace) return;
                        Debug.Log("ConfigurationScreen: Difficulty is not built yet");
                        return;
                    case 3:
                    case 7:
                        Debug.Log("ConfigurationScreen: row " + hitRow + " is not built yet");
                        return;
                }
                return;
            }

            if (panel == Panel.Detail)
            {
                switch (hitRow)
                {
                    case 1:
                        _settings.resolution = ConfigurationSettings.NextResolution(_settings.resolution);
                        CommitSettings();
                        return;
                    case 2:
                        ShowRoot();
                        return;
                    case 3:
                        return;                             // title, inert
                }
                return;
            }

            switch (hitRow)
            {
                case 1:
                    _settings.rearMonitor = !_settings.rearMonitor;
                    CommitSettings();
                    return;
                case 2:
                    _settings.weaponsMonitor = !_settings.weaponsMonitor;
                    CommitSettings();
                    return;
                case 3:
                    _settings.language = ConfigurationSettings.NextLanguage(_settings.language);
                    CommitSettings();
                    ApplyStrings();
                    return;
                case 4:
                    _settings.trackMap = !_settings.trackMap;
                    CommitSettings();
                    return;
                case 5:
                    _settings.speedDisplay = _settings.speedDisplay == 0 ? 1 : 0;
                    CommitSettings();
                    return;
                case 6:
                    ShowRoot();
                    return;
                case 7:
                    return;                                 // title, inert
            }
        }

        void CommitSettings()
        {
            _settings.Save(string.IsNullOrEmpty(_savePath) ? null : _savePath);
            RefreshValues();
            ConfigurationSettings.NotifyChanged();
        }

        void ShowGeneral()
        {
            _panel = Panel.General;
            _hoveredRow = 0;
            _listIndex = 0;
            ApplyStrings();
            RefreshVisibility();
            RefreshHover();
        }

        void ShowDetail()
        {
            _panel = Panel.Detail;
            _hoveredRow = 0;
            _listIndex = 0;
            ApplyStrings();
            RefreshVisibility();
            RefreshHover();
        }

        void ShowRoot()
        {
            _panel = Panel.Root;
            _hoveredRow = 0;
            _listIndex = 0;
            ApplyStrings();
            RefreshVisibility();
            RefreshHover();
        }

        // ---------------------------------------------------------------- original tables

        /// <summary>One hit test over a count-prefixed rectangle table, 1-based row or 0.</summary>
        public static int RowAt(int[][] rects, float x, float y)
        {
            if (rects == null) return 0;
            for (int i = 0; i < rects.Length; i++)
            {
                var r = rects[i];
                if (x >= r[0] && x <= r[2] && y >= r[1] && y <= r[3]) return i + 1;
            }
            return 0;
        }

        public static int RootRowAt(float x, float y) => RowAt(RootRects, x, y);

        public static int GeneralRowAt(float x, float y) => RowAt(GeneralRects, x, y);

        public static int DetailRowAt(float x, float y) => RowAt(DetailRects, x, y);

        /// <summary>Which option-list item a hit row is: root row 2..7 -> item 0..5, General row 1..6 -> 0..5,
        /// Detail row 1..2 -> item 0..1.</summary>
        public static int ItemForRow(Panel panel, int hitRow)
        {
            if (panel == Panel.Root) return hitRow >= 2 && hitRow <= 7 ? hitRow - 2 : -1;
            if (panel == Panel.Detail) return hitRow >= 1 && hitRow <= 2 ? hitRow - 1 : -1;
            return hitRow >= 1 && hitRow <= 6 ? hitRow - 1 : -1;
        }

        /// <summary>The hit row an option-list item points at.</summary>
        public static int RowForItem(Panel panel, int item) =>
            panel == Panel.Root ? item + 2 : item + 1;

        /// <summary>Applies one arrow move to the option list: the four direction arrays, -1 = no move.</summary>
        public static int NextItem(Panel panel, int item, int dx, int dy)
        {
            int[] table;
            if (panel == Panel.Root)
                table = dy < 0 ? RootUp : dy > 0 ? RootDown : dx < 0 ? RootLeft : dx > 0 ? RootRight : null;
            else if (panel == Panel.Detail)
                table = dy < 0 ? DetailUp : dy > 0 ? DetailDown : dx < 0 ? DetailLeft : dx > 0 ? DetailRight : null;
            else
                table = dy < 0 ? GeneralUp : dy > 0 ? GeneralDown
                      : dx < 0 ? GeneralLeft : dx > 0 ? GeneralRight : null;

            if (table == null || item < 0 || item >= table.Length) return -1;
            return table[item];
        }
    }

    /// <summary>
    /// Loads and unloads the Configuration scene additively.  Both hosts use it: MenuController from
    /// the start menu (where the scene covers the front end and unload restores it) and RaceSession
    /// from the race (where the simulation runner is frozen while the scene is up).
    /// </summary>
    public static class ConfigurationScene
    {
        public const string Name = ConfigurationScreen.SceneName;

        public static bool IsLoaded
        {
            get
            {
                var scene = UnityEngine.SceneManagement.SceneManager.GetSceneByName(Name);
                return scene.IsValid() && scene.isLoaded;
            }
        }

        /// <summary>
        /// Loads the scene additively and yields until it is done, then installs the context and
        /// passes the screen to <paramref name="onLoaded"/> (null when the scene could not load).
        /// </summary>
        public static IEnumerator Load(bool fromRace, Action<ConfigurationScreen> onLoaded)
        {
            if (IsLoaded)
            {
                var existing = Find();
                if (existing != null) existing.SetFromRace(fromRace);
                onLoaded?.Invoke(existing);
                yield break;
            }

            var operation = UnityEngine.SceneManagement.SceneManager.LoadSceneAsync(Name,
                UnityEngine.SceneManagement.LoadSceneMode.Additive);
            if (operation == null)
            {
                Debug.LogError("ConfigurationScene: could not load " + Name +
                               " - is it in the build settings?");
                onLoaded?.Invoke(null);
                yield break;
            }

            while (!operation.isDone) yield return null;

            var screen = Find();
            if (screen == null)
            {
                Debug.LogError("ConfigurationScene: " + Name + " has no ConfigurationScreen component");
                onLoaded?.Invoke(null);
                yield break;
            }

            screen.SetFromRace(fromRace);
            onLoaded?.Invoke(screen);
        }

        public static IEnumerator Unload()
        {
            if (!IsLoaded) yield break;
            var operation = UnityEngine.SceneManagement.SceneManager.UnloadSceneAsync(Name);
            if (operation == null) yield break;
            while (!operation.isDone) yield return null;
        }

        static ConfigurationScreen Find()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetSceneByName(Name);
            if (!scene.IsValid() || !scene.isLoaded) return null;
            foreach (var root in scene.GetRootGameObjects())
            {
                var screen = root.GetComponentInChildren<ConfigurationScreen>(true);
                if (screen != null) return screen;
            }
            return null;
        }
    }
}
