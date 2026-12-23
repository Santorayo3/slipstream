// The Configuration screen - the original's FUN_000472fb (root) and FUN_0004796a (General panel),
// drawn by FUN_0004746a and FUN_00047a67 (docs/formats/configuration.md).
//
// It is its own scene (12_Configuration) on purpose: the original opens the same screen from the
// front end and from inside the race (FUN_00055fea is called from the race setup at 0x586f2), and
// the port loads this scene additively so the race scene can stay loaded and its simulation paused
// underneath it.  The scene is pure uGUI: the 320x200 pictures are Images, every boxed item is a
// Button with its interior and four one-pixel border Images, and every line is TextMeshPro text on
// the baked CNFFONT asset - except the Controls dialogs, whose Player Controls lines and message
// bodies are SMALL.FNT solid ink (with the same TmpFontHydrator for the player's own .FNT).
//
// Coordinates are the original's own 320x200 pixels measured from the screen's top-left:
//
//   root    (FUN_0004746a, hit table 0x4754c)
//     title    (100,10)-(220,28)  TITL       (inert; the hit test's row 1 is skipped)
//     General  (25,43)-(157,61)   BUT1       -> General panel (FUN_0004796a)
//     Controls (163,43)-(281,61)  BUT2       -> Controls panel (FUN_0004827e / FUN_000483b3)
//     Detail   (25,65)-(157,83)   BUT3       -> Detail panel (FUN_000475d2's layout)
//     Continue (113,171)-(207,189) BUT4      closes (same exit as Escape)
//     Difficulty (163,65)-(281,83) BUT5      -> Difficulty panel when [0x47230] != 0; CNFBLOCK covers it when 0
//     Sound    (25,87)-(157,105)  BUT6       -> Sound panel (FUN_00047cca)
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
//   Detail (FUN_000475d2's layout, with the port's three setting rows)
//     row 1 Resolution        label at (31, 46)   value centred 190..281 at y 47
//     row 2 Reflections       label at (31, 66)   value centred 190..281 at y 67
//     row 3 Aspect Ratio      label at (31, 86)   value centred 190..281 at y 87
//     Ok      (100,169)-(195,187)  BUT1
//     title   (100,10)-(220,28)    TITL
//
//   Difficulty (FUN_00047fee / FUN_000480c7)
//     row 1 Level             label at (31, 46)   value centred 204..281 at y 47
//     row 2 Damage            label at (31, 66)   value centred 204..281 at y 67
//     Ok      (100,169)-(195,187)  BUT1
//     title   (100,10)-(220,28)    TITL
//
//   Sound (FUN_00047cca / FUN_00047dae)
//     row 1 Sound Effects     label at (31, 46)   value centred 204..281 at y 47
//     row 2 Engine Sounds     label at (31, 66)   value centred 204..281 at y 67
//     row 3 Speech            label at (31, 86)   value centred 204..281 at y 87
//     row 4 Music             label at (31, 106)  value centred 204..281 at y 107
//     Ok      (100,169)-(195,187)  BUT1
//     title   (100,10)-(220,28)    TITL
//
//   Controls (FUN_0004827e / FUN_000483b3): the port omits the original Calibrate Joystick 1/2
//   rows and moves Reverse Accelerator up into the third slot; hit rows are 1 Player 1 Controls,
//   2 Player 2 Controls, 3 Reverse Accelerator, 4 Ok and 5 title.  Player 1/2 and Ok/title are
//   FUN_0005609f buttons (CNFFONT 13 centered at row top + 5); Reverse Accelerator is the manual
//   REVA label at (31,91) with OFF0/OFF1 centered in 204..281 at y 91.
//   Player Controls (FUN_00048b22 / FUN_00048cdb): CONTROLS.SPR at (39,53), ten 1-based hit
//   rects from 0x490e0, every line SMALL.FNT 8 px solid 0x18 (121,121,121); the hovered rect
//   is filled with 0x37 (101,0,0) first, and CONBLOCK.SPR 133x35 is drawn last at (54,86) when
//   the selected scheme is not Keyboard.
//   Calibration / Conflict (FUN_000489b3 / FUN_000486a3): JOYCAL.SPR at (39,53); CNFFONT 13
//   colored title centered in 39..271 at y 63; SMALL.FNT 8 solid white justified message in
//   x 54..256 at y 88 (9 px line pitch); Ok button local (83,75)-(141,90) -> screen
//   (122,128)-(180,143) with FUN_000491ae border colours left 0xA4, top 0xA5, right 0x8C,
//   bottom 0x8B, a 57x14 JOYCALD (normal) or JOYCAL (hovered) interior slice and CNFFONT 13
//   label centered in 122..180 at y 131 (top + 3).
//
// The main button routine FUN_0005609f draws the four border lines in palette indices 0x25 (top), 0x2b
// (left) and 0x0a (bottom, right), then blits GARAGEB - or GARAGEA for the hovered row - at (0,0)
// clipped to the inside.  The labels are centred at row top + 5; the General panel's labels and
// values are the two separate text calls above.  All CNFFONT text uses ink 0xffff, i.e. the glyph
// atlas's own palette-coloured pixels; SMALL.FNT text uses the solid palette ink described above.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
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
            Difficulty,
            Sound,
            Controls,
            PlayerControls,
            JoystickCalibration,
            ControlConflict,
            Calibration = JoystickCalibration,
            Conflict = ControlConflict,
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
        public const int DetailTitleRow = 5;

        /// <summary>The row the button routine skips in the Difficulty hit table (the title).</summary>
        public const int DifficultyTitleRow = 4;

        /// <summary>The row the button routine skips in the Sound hit table (the title).</summary>
        public const int SoundTitleRow = 6;

        /// <summary>The Controls hit table's Ok row after the Calibrate rows are omitted.</summary>
        public const int ControlsTitleRow = 5;

        /// <summary>The Player Controls/Calibration/Conflict dialogs have no inert title row.</summary>
        public const int PlayerControlsTitleRow = 0;
        public const int JoystickCalibrationTitleRow = 0;
        public const int ControlConflictTitleRow = 0;

        /// <summary>Dialog origin for CONTROLS.SPR / JOYCAL.SPR (0x48AE7 / 0x4874A).</summary>
        public const int DialogOriginX = ConfigurationArt.DialogOriginX;
        public const int DialogOriginY = ConfigurationArt.DialogOriginY;

        public const int GlyphHeight = 13;

        /// <summary>SMALL.FNT is 7x8 and both dialogs draw their body text at that pitch.</summary>
        public const int SmallGlyphHeight = 8;

        /// <summary>FUN_0002a66a returns the font height plus one, so wrapped/dialog lines advance 9 px.</summary>
        public const int DialogLinePitch = 9;

        /// <summary>TMP's lineSpacing is a percentage of the font size; 12.5% of 8 px adds the 9th row.</summary>
        public const float DialogLineSpacing = 100f * (DialogLinePitch - SmallGlyphHeight) / SmallGlyphHeight;

        /// <summary>FUN_000491ae draws the dialog Ok label at the button top + 3 (0x49226).</summary>
        public const int DialogButtonLabelOffset = 3;

        /// <summary>FUN_0005609f adds 5 to the button's top edge before drawing its label (0x56117).</summary>
        public const int ButtonLabelOffset = 5;

        /// <summary>
        /// The calibration/conflict dialog text boxes, converted from the dialog's local pixels to
        /// the 320x200 screen (origin 39,53): title mode 2 across 0..232 at y10, body mode 1 across
        /// x15..217 at y35.  The CONBLOCK mask is drawn at local (15,33).
        /// </summary>
        public const int DialogTitleLeft = DialogOriginX;

        public const int DialogTitleTop = DialogOriginY + 10;

        public const int DialogTitleRight = DialogOriginX + 232;

        public const int DialogMessageLeft = DialogOriginX + 15;

        public const int DialogMessageTop = DialogOriginY + 35;

        public const int DialogMessageRight = DialogOriginX + 217;

        public const int DialogMessageHeight = 36;

        public const int PlayerControlsBlockLeft = DialogOriginX + 15;

        public const int PlayerControlsBlockTop = DialogOriginY + 33;

        public const int PlayerControlsBlockWidth = 133;

        public const int PlayerControlsBlockHeight = 35;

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

        /// <summary>The Difficulty panel's text geometry (FUN_000480c7: mode 2 value box 204..281,
        /// labels x 31 in the 25..200 box, rows 20 apart).</summary>
        public const int DifficultyLabelX = 31;

        public const int DifficultyLabelRight = 200;

        public const int DifficultyLabelOffset = 3;

        public const int DifficultyValueLeft = 204;

        public const int DifficultyValueRight = 281;

        public const int DifficultyValueOffset = 4;

        public const int DifficultyRowStep = 20;

        /// <summary>Sound panel's text geometry (FUN_00047dae: mode 2 value box 204..281,
        /// labels x 31 in the 25..200 box, rows 20 apart from y 43).</summary>
        public const int SoundLabelX = 31;

        public const int SoundLabelRight = 200;

        public const int SoundLabelOffset = 3;

        public const int SoundValueLeft = 204;

        public const int SoundValueRight = 281;

        public const int SoundValueOffset = 4;

        public const int SoundRowStep = 20;

        /// <summary>Controls panel's text geometry (FUN_000483b3: REVA label x31 y135, value
        /// mode 2 box 204..281 at y135; the other rows use the button's centred +5 label).</summary>
        public const int ControlsLabelX = 31;

        public const int ControlsLabelRight = 200;

        public const int ControlsLabelOffset = 4;

        public const int ControlsValueLeft = 204;

        public const int ControlsValueRight = 281;

        public const int ControlsValueOffset = 4;

        public const int ControlsRowStep = 22;

        /// <summary>Player Controls dialog text boxes (local coordinates + DialogOrigin).</summary>
        public static readonly int[][] PlayerControlRects =
        {
            new[] { 55, 69, 187, 77 },
            new[] { 193, 69, 256, 77 },
            new[] { 87, 87, 150, 95 },
            new[] { 55, 99, 118, 107 },
            new[] { 122, 99, 185, 107 },
            new[] { 87, 111, 150, 119 },
            new[] { 193, 87, 256, 95 },
            new[] { 193, 99, 256, 107 },
            new[] { 193, 111, 256, 119 },
            new[] { 122, 131, 185, 139 },
        };

        public static readonly int[][] PlayerControlsRects = PlayerControlRects;

        // Player Controls option list at 0x49132 (count 10, current 0).
        public static readonly int[] PlayerControlUp = { -1, -1, 0, 2, 2, 3, 1, 6, 7, 8 };
        public static readonly int[] PlayerControlDown = { 2, 6, 3, 5, 5, 9, 7, 8, 9, -1 };
        public static readonly int[] PlayerControlLeft = { -1, 0, -1, -1, 3, -1, 2, 4, 5, -1 };
        public static readonly int[] PlayerControlRight = { 1, -1, 6, 4, 7, 8, -1, -1, -1, -1 };

        /// <summary>Calibration/conflict dialogs' Ok button: local (83,75)-(141,90) at origin (39,53).</summary>
        public static readonly int[][] CalibrationRects =
        {
            new[] { 122, 128, 180, 143 },
        };

        public static readonly int[][] ControlConflictRects =
        {
            new[] { 122, 128, 180, 143 },
        };

        public static readonly int[][] ControlConflictLocalRects =
        {
            new[] { 83, 75, 141, 90 },
        };

        public static readonly int[][] CalibrationLocalRects =
        {
            new[] { 83, 75, 141, 90 },
        };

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

        /// <summary>Detail hit table: the Resolution, Reflections and Aspect Ratio rows, Ok, then
        /// the title.  The original FUN_000475d2's eight-row table is reduced to these five boxes.</summary>
        public static readonly int[][] DetailRects =
        {
            new[] { 25, 43, 281, 59 },
            new[] { 25, 63, 281, 79 },
            new[] { 25, 83, 281, 99 },
            new[] { 100, 169, 195, 187 },
            new[] { 100, 10, 220, 28 },
        };

        // Detail option list: Resolution, Reflections, Aspect Ratio, then Ok (a single column).
        public static readonly int[] DetailUp = { -1, 0, 1, 2 };
        public static readonly int[] DetailDown = { 1, 2, 3, -1 };
        public static readonly int[] DetailLeft = { -1, -1, -1, -1 };
        public static readonly int[] DetailRight = { -1, -1, -1, -1 };

        /// <summary>Difficulty hit table 0x48234: Level, Damage, Ok, then the title.</summary>
        public static readonly int[][] DifficultyRects =
        {
            new[] { 25, 43, 281, 59 },
            new[] { 25, 63, 281, 79 },
            new[] { 100, 169, 195, 187 },
            new[] { 100, 10, 220, 28 },
        };

        // Difficulty option list 0x48256 (items Level, Damage, Ok).
        public static readonly int[] DifficultyUp = { -1, 0, 1 };
        public static readonly int[] DifficultyDown = { 1, 2, -1 };
        public static readonly int[] DifficultyLeft = { -1, -1, -1 };
        public static readonly int[] DifficultyRight = { -1, -1, -1 };

        /// <summary>Sound hit table 0x47f7c: four setting rows, Ok, then the title.</summary>
        public static readonly int[][] SoundRects =
        {
            new[] { 25, 43, 281, 59 },
            new[] { 25, 63, 281, 79 },
            new[] { 25, 83, 281, 99 },
            new[] { 25, 103, 281, 119 },
            new[] { 100, 169, 195, 187 },
            new[] { 100, 10, 220, 28 },
        };

        // Sound option list 0x47fae (items Sound Effects, Engine Sounds, Speech, Music, Ok).
        public static readonly int[] SoundUp = { -1, 0, 1, 2, 3 };
        public static readonly int[] SoundDown = { 1, 2, 3, 4, -1 };
        public static readonly int[] SoundLeft = { -1, -1, -1, -1, -1 };
        public static readonly int[] SoundRight = { -1, -1, -1, -1, -1 };

        /// <summary>Controls hit table: three option rows (the two Calibrate rows removed), Ok, then the title.</summary>
        public static readonly int[][] ControlsRects =
        {
            new[] { 25, 43, 281, 61 },
            new[] { 25, 65, 281, 83 },
            new[] { 25, 87, 281, 105 },
            new[] { 100, 169, 195, 187 },
            new[] { 100, 10, 220, 28 },
        };

        // Controls option list: Player 1, Player 2, Reverse Accelerator, Ok.
        public static readonly int[] ControlsUp = { -1, 0, 1, 2 };
        public static readonly int[] ControlsDown = { 1, 2, 3, -1 };
        public static readonly int[] ControlsLeft = { -1, -1, -1, -1 };
        public static readonly int[] ControlsRight = { -1, -1, -1, -1 };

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

        [Tooltip("The Detail panel's five Buttons: Resolution, Reflections, Aspect Ratio, Ok, title.")]
        [SerializeField] Row[] detailRows = new Row[5];

        [Tooltip("The Difficulty panel's four Buttons: Level, Damage, Ok, title.")]
        [SerializeField] Row[] difficultyRows = new Row[4];

        [Tooltip("The Sound panel's six Buttons: Sound Effects, Engine Sounds, Speech, Music, Ok, title.")]
        [SerializeField] Row[] soundRows = new Row[6];

        [Tooltip("The Controls panel's five Buttons: Player 1, Player 2, Reverse Accelerator, Ok, title.")]
        [SerializeField] Row[] controlsRows = new Row[5];

        [Tooltip("The Player Controls dialog's ten hit rows: Movement Control, scheme, seven bindings, Ok.")]
        [SerializeField] Row[] playerControlRows = new Row[10];

        [Tooltip("The Calibration dialog's single Ok row.")]
        [SerializeField] Row[] calibrationRows = new Row[1];

        [Tooltip("The Controls Conflict dialog's single Ok row.")]
        [SerializeField] Row[] conflictRows = new Row[1];

        [SerializeField] GameObject rootPanel;
        [SerializeField] GameObject generalPanel;
        [SerializeField] GameObject detailPanel;
        [SerializeField] GameObject difficultyPanel;
        [SerializeField] GameObject soundPanel;
        [SerializeField] GameObject controlsPanel;
        [SerializeField] GameObject playerControlsPanel;
        [SerializeField] GameObject joystickCalibrationPanel;
        [SerializeField] GameObject controlConflictPanel;

        [SerializeField] Image playerControlsBackdrop;
        [SerializeField] Image calibrationBackdrop;
        [SerializeField] Image conflictBackdrop;
        [SerializeField] TMP_Text calibrationTitle;
        [SerializeField] TMP_Text calibrationMessage;
        [SerializeField] TMP_Text conflictTitle;
        [SerializeField] TMP_Text conflictMessage;

        [Tooltip("The ten 0x37-filled hover rectangles of the Player Controls dialog.")]
        [SerializeField] Image[] playerControlHighlights = new Image[PlayerControlRects.Length];

        [Tooltip("CONBLOCK.SPR, drawn over the direction bindings for non-keyboard schemes.")]
        [SerializeField] Image playerControlsBlock;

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
        Sprite[] _rootNormal, _rootHover, _generalNormal, _generalHover, _detailNormal, _detailHover,
                 _difficultyNormal, _difficultyHover, _soundNormal, _soundHover,
                 _controlsNormal, _controlsHover, _calibrationNormal, _calibrationHover,
                 _conflictNormal, _conflictHover;
        int _playerControlPlayer = 1;
        int _captureOffset = -1;
        UiHighlightBox _highlight;
        int _calibrationJoystick;
        bool _calibrationPresent;
        bool _calibrationTracking;
        string _calibrationMessageRaw;
        string _conflictMessageRaw;
        float _calibrationMinX, _calibrationMaxX, _calibrationMinY, _calibrationMaxY;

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
        public bool DifficultyPanelShowing => difficultyPanel != null && difficultyPanel.activeSelf;
        public bool SoundPanelShowing => soundPanel != null && soundPanel.activeSelf;
        public bool ControlsPanelShowing => controlsPanel != null && controlsPanel.activeSelf;
        public bool PlayerControlsPanelShowing => playerControlsPanel != null && playerControlsPanel.activeSelf;
        public bool JoystickCalibrationPanelShowing =>
            joystickCalibrationPanel != null && joystickCalibrationPanel.activeSelf;
        public bool ControlConflictPanelShowing =>
            controlConflictPanel != null && controlConflictPanel.activeSelf;
        public bool DifficultyBlockShowing => difficultyBlock != null && difficultyBlock.gameObject.activeSelf;

        public bool CapturingControl => _captureOffset >= 0;
        public int CaptureOffset => _captureOffset;

        /// <summary>The amber box behind the hovered row's label (built on demand).</summary>
        public UiHighlightBox Highlight => _highlight;
        public int PlayerControlPlayer => _playerControlPlayer;
        public int CalibrationJoystick => _calibrationJoystick;
        public bool CalibrationPresent => _calibrationPresent;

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

        public string DifficultyLabelText(int index) =>
            difficultyRows != null && index >= 0 && index < difficultyRows.Length && difficultyRows[index]?.label != null
                ? difficultyRows[index].label.text : null;

        public string DifficultyValueText(int index) =>
            difficultyRows != null && index >= 0 && index < difficultyRows.Length && difficultyRows[index]?.value != null
                ? difficultyRows[index].value.text : null;

        public string SoundLabelText(int index) =>
            soundRows != null && index >= 0 && index < soundRows.Length && soundRows[index]?.label != null
                ? soundRows[index].label.text : null;

        public string SoundValueText(int index) =>
            soundRows != null && index >= 0 && index < soundRows.Length && soundRows[index]?.value != null
                ? soundRows[index].value.text : null;

        public string ControlsLabelText(int index) =>
            controlsRows != null && index >= 0 && index < controlsRows.Length && controlsRows[index]?.label != null
                ? controlsRows[index].label.text : null;

        public string ControlsValueText(int index) =>
            controlsRows != null && index >= 0 && index < controlsRows.Length && controlsRows[index]?.value != null
                ? controlsRows[index].value.text : null;

        public string PlayerControlLabelText(int index) =>
            playerControlRows != null && index >= 0 && index < playerControlRows.Length &&
            playerControlRows[index]?.label != null
                ? playerControlRows[index].label.text : null;

        public string PlayerControlValueText(int index)
        {
            if (playerControlRows == null || index < 0 || index >= playerControlRows.Length) return null;
            var row = playerControlRows[index];
            if (row?.value != null) return row.value.text;
            return row?.label != null ? row.label.text : null;
        }

        public string CalibrationTitleText =>
            calibrationTitle != null ? calibrationTitle.text : null;

        public string CalibrationMessageText =>
            _calibrationMessageRaw ?? (calibrationMessage != null ? calibrationMessage.text : null);

        public string ConflictTitleText => conflictTitle != null ? conflictTitle.text : null;
        public string ConflictMessageText =>
            _conflictMessageRaw ?? (conflictMessage != null ? conflictMessage.text : null);

        public TMP_Text CalibrationTitleLabel => calibrationTitle;
        public TMP_Text CalibrationMessageLabel => calibrationMessage;
        public TMP_Text ConflictTitleLabel => conflictTitle;
        public TMP_Text ConflictMessageLabel => conflictMessage;
        public Image PlayerControlsBlockImage => playerControlsBlock;

        public Image PlayerControlHighlight(int index) =>
            playerControlHighlights != null && index >= 0 && index < playerControlHighlights.Length
                ? playerControlHighlights[index] : null;

        public bool PlayerControlHighlightShowing(int index) =>
            playerControlHighlights != null && index >= 0 && index < playerControlHighlights.Length &&
            playerControlHighlights[index] != null && playerControlHighlights[index].gameObject.activeSelf;

        public bool PlayerControlsBlockShowing =>
            playerControlsBlock != null && playerControlsBlock.gameObject.activeSelf;

        public Row CalibrationRow(int index) =>
            calibrationRows != null && index >= 0 && index < calibrationRows.Length
                ? calibrationRows[index] : null;

        public Row ConflictRow(int index) =>
            conflictRows != null && index >= 0 && index < conflictRows.Length ? conflictRows[index] : null;

        public TMP_Text PlayerControlLabel(int index) =>
            playerControlRows != null && index >= 0 && index < playerControlRows.Length
                ? playerControlRows[index]?.label : null;

        public string ConflictOkText(int index) =>
            conflictRows != null && index >= 0 && index < conflictRows.Length &&
            conflictRows[index]?.label != null
                ? conflictRows[index].label.text : null;

        public string CalibrationOkText(int index) =>
            calibrationRows != null && index >= 0 && index < calibrationRows.Length &&
            calibrationRows[index]?.label != null
                ? calibrationRows[index].label.text : null;

        /// <summary>True when the screen was opened from the race: Difficulty is locked and CNFBLOCK covers it.</summary>
        public bool FromRace => _fromRace;

        /// <summary>The scene builder and tests assign the authored UGUI objects here.</summary>
        public void Configure(RectTransform screenRect, Image backdropImage, GameObject root,
                              GameObject general, GameObject detail, GameObject difficulty, GameObject sound,
                              Row[] rootRowList, Row[] generalRowList, Row[] detailRowList,
                              Row[] difficultyRowList, Row[] soundRowList, Image difficultyBlockImage)
        {
            screen = screenRect;
            backdrop = backdropImage;
            rootPanel = root;
            generalPanel = general;
            detailPanel = detail;
            difficultyPanel = difficulty;
            soundPanel = sound;
            rootRows = rootRowList;
            generalRows = generalRowList;
            detailRows = detailRowList;
            difficultyRows = difficultyRowList;
            soundRows = soundRowList;
            difficultyBlock = difficultyBlockImage;
        }

        /// <summary>Assigns the Controls panels and dialog layers authored in the scene.</summary>
        public void ConfigureControls(GameObject controls, GameObject playerControls, GameObject calibration,
                                      GameObject conflict, Row[] controlsRowList, Row[] playerRowList,
                                      Row[] calibrationRowList, Row[] conflictRowList,
                                      Image playerControlsImage, Image calibrationImage, Image conflictImage,
                                      TMP_Text calibrationLabel, TMP_Text conflictTitleLabel,
                                      TMP_Text conflictMessageLabel, TMP_Text calibrationTitleLabel = null,
                                      Image[] playerControlHighlightImages = null,
                                      Image playerControlsBlockImage = null)
        {
            controlsPanel = controls;
            playerControlsPanel = playerControls;
            joystickCalibrationPanel = calibration;
            controlConflictPanel = conflict;
            controlsRows = controlsRowList;
            playerControlRows = playerRowList;
            calibrationRows = calibrationRowList;
            conflictRows = conflictRowList;
            playerControlsBackdrop = playerControlsImage;
            calibrationBackdrop = calibrationImage;
            conflictBackdrop = conflictImage;
            calibrationMessage = calibrationLabel;
            conflictTitle = conflictTitleLabel;
            conflictMessage = conflictMessageLabel;
            calibrationTitle = calibrationTitleLabel;
            playerControlHighlights = playerControlHighlightImages ?? playerControlHighlights;
            playerControlsBlock = playerControlsBlockImage;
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
            _settings.ApplyDeviceFallback(InputRouter.JoystickPresent(0),
                                          InputRouter.JoystickPresent(1), Mouse.current != null);

            if (screen == null || backdrop == null || rootPanel == null || generalPanel == null ||
                detailPanel == null || difficultyPanel == null || soundPanel == null ||
                controlsPanel == null || playerControlsPanel == null || joystickCalibrationPanel == null ||
                controlConflictPanel == null || rootRows == null ||
                rootRows.Length < RootRects.Length || generalRows == null ||
                generalRows.Length < GeneralRects.Length || detailRows == null ||
                detailRows.Length < DetailRects.Length || difficultyRows == null ||
                difficultyRows.Length < DifficultyRects.Length || soundRows == null ||
                soundRows.Length < SoundRects.Length || controlsRows == null ||
                controlsRows.Length < ControlsRects.Length || playerControlRows == null ||
                playerControlRows.Length < PlayerControlRects.Length || calibrationRows == null ||
                calibrationRows.Length < CalibrationRects.Length || conflictRows == null ||
                conflictRows.Length < ControlConflictRects.Length || calibrationTitle == null ||
                playerControlsBlock == null || playerControlHighlights == null ||
                playerControlHighlights.Length < PlayerControlRects.Length)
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
            _difficultyNormal = new Sprite[DifficultyRects.Length];
            _difficultyHover = new Sprite[DifficultyRects.Length];
            _soundNormal = new Sprite[SoundRects.Length];
            _soundHover = new Sprite[SoundRects.Length];
            _controlsNormal = new Sprite[ControlsRects.Length];
            _controlsHover = new Sprite[ControlsRects.Length];
            _calibrationNormal = new Sprite[CalibrationRects.Length];
            _calibrationHover = new Sprite[CalibrationRects.Length];
            _conflictNormal = new Sprite[ControlConflictRects.Length];
            _conflictHover = new Sprite[ControlConflictRects.Length];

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
                if (i < 3) PlaceDetailRow(detailRows[i], DetailRects[i]);
                else PlaceRootLabel(detailRows[i], DetailRects[i]);
            }

            for (int i = 0; i < DifficultyRects.Length; i++)
            {
                _difficultyNormal[i] = _art.BodySprite(false, DifficultyRects[i], "difficulty " + (i + 1) + " body");
                _difficultyHover[i] = _art.BodySprite(true, DifficultyRects[i], "difficulty " + (i + 1) + " hover");
                DressRow(difficultyRows[i], _art, Panel.Difficulty, i + 1);
                if (i < 2) PlaceDifficultyRow(difficultyRows[i], DifficultyRects[i]);
                else PlaceRootLabel(difficultyRows[i], DifficultyRects[i]);
            }

            for (int i = 0; i < SoundRects.Length; i++)
            {
                _soundNormal[i] = _art.BodySprite(false, SoundRects[i], "sound " + (i + 1) + " body");
                _soundHover[i] = _art.BodySprite(true, SoundRects[i], "sound " + (i + 1) + " hover");
                DressRow(soundRows[i], _art, Panel.Sound, i + 1);
                if (i < 4) PlaceSoundRow(soundRows[i], SoundRects[i]);
                else PlaceRootLabel(soundRows[i], SoundRects[i]);
            }

            for (int i = 0; i < ControlsRects.Length; i++)
            {
                _controlsNormal[i] = _art.BodySprite(false, ControlsRects[i], "controls " + (i + 1) + " body");
                _controlsHover[i] = _art.BodySprite(true, ControlsRects[i], "controls " + (i + 1) + " hover");
                DressRow(controlsRows[i], _art, Panel.Controls, i + 1);
                if (i == 2) PlaceControlsRow(controlsRows[i], ControlsRects[i]);
                else PlaceRootLabel(controlsRows[i], ControlsRects[i]);
            }

            for (int i = 0; i < PlayerControlRects.Length; i++)
            {
                DressRow(playerControlRows[i], _art, Panel.PlayerControls, i + 1);
                PlacePlayerControlRow(playerControlRows[i], PlayerControlRects[i]);
                if (playerControlRows[i]?.label != null)
                    playerControlRows[i].label.color = _art.PaletteColour(ConfigurationArt.PlayerControlsInk);
            }

            for (int i = 0; i < CalibrationRects.Length; i++)
            {
                _calibrationNormal[i] = _art.DialogButtonBody(false, CalibrationLocalRects[i],
                                                              "calibration " + (i + 1) + " body");
                _calibrationHover[i] = _art.DialogButtonBody(true, CalibrationLocalRects[i],
                                                             "calibration " + (i + 1) + " hover");
                DressRow(calibrationRows[i], _art, Panel.JoystickCalibration, i + 1);
                PlaceDialogButtonLabel(calibrationRows[i], CalibrationRects[i]);
                if (calibrationRows[i]?.body != null)
                {
                    calibrationRows[i].body.sprite = _calibrationNormal[i];
                    calibrationRows[i].body.color = Color.white;
                }
            }

            for (int i = 0; i < ControlConflictRects.Length; i++)
            {
                _conflictNormal[i] = _art.DialogButtonBody(false, ControlConflictLocalRects[i],
                                                           "conflict " + (i + 1) + " body");
                _conflictHover[i] = _art.DialogButtonBody(true, ControlConflictLocalRects[i],
                                                          "conflict " + (i + 1) + " hover");
                DressRow(conflictRows[i], _art, Panel.ControlConflict, i + 1);
                PlaceDialogButtonLabel(conflictRows[i], ControlConflictRects[i]);
                if (conflictRows[i]?.body != null)
                {
                    conflictRows[i].body.sprite = _conflictNormal[i];
                    conflictRows[i].body.color = Color.white;
                }
            }

            if (playerControlsBackdrop != null) playerControlsBackdrop.sprite = _art.ControlsDialog;
            if (calibrationBackdrop != null) calibrationBackdrop.sprite = _art.JoyCal;
            if (conflictBackdrop != null) conflictBackdrop.sprite = _art.JoyCal;
            ConfigureDialogTitle(calibrationTitle);
            ConfigureDialogTitle(conflictTitle);
            ConfigureDialogMessage(calibrationMessage);
            ConfigureDialogMessage(conflictMessage);

            for (int i = 0; i < PlayerControlRects.Length; i++)
            {
                var highlight = playerControlHighlights[i];
                if (highlight == null) continue;
                var rect = PlayerControlRects[i];
                PlaceHighlight(highlight, rect);
                highlight.sprite = null;
                highlight.color = _art.PaletteColour(ConfigurationArt.PlayerControlsHighlight);
                highlight.raycastTarget = false;
                highlight.gameObject.SetActive(false);
            }

            if (playerControlsBlock != null)
            {
                PlaceImage(playerControlsBlock, PlayerControlsBlockLeft, PlayerControlsBlockTop,
                           PlayerControlsBlockWidth, PlayerControlsBlockHeight);
                playerControlsBlock.sprite = _art.ControlsBlock;
                playerControlsBlock.color = Color.white;
                playerControlsBlock.raycastTarget = false;
                playerControlsBlock.gameObject.SetActive(false);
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

            bool dialogButton = panel == Panel.JoystickCalibration || panel == Panel.ControlConflict;
            int top = dialogButton ? ConfigurationArt.DialogButtonTop : ConfigurationArt.EdgeTop;
            int left = dialogButton ? ConfigurationArt.DialogButtonLeft : ConfigurationArt.EdgeLeft;
            int bottom = dialogButton ? ConfigurationArt.DialogButtonBottom : ConfigurationArt.EdgeDark;
            int right = dialogButton ? ConfigurationArt.DialogButtonRight : ConfigurationArt.EdgeDark;
            if (row.edgeTop != null) row.edgeTop.color = art.PaletteColour(top);
            if (row.edgeLeft != null) row.edgeLeft.color = art.PaletteColour(left);
            if (row.edgeBottom != null) row.edgeBottom.color = art.PaletteColour(bottom);
            if (row.edgeRight != null) row.edgeRight.color = art.PaletteColour(right);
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

        static void PlaceDifficultyRow(Row row, int[] rect)
        {
            if (row == null) return;
            if (row.label != null)
                ScreenText.Place(row.label, DifficultyLabelX, rect[1] + DifficultyLabelOffset,
                                 DifficultyLabelRight, GlyphHeight, ScreenText.AlignLeft);
            if (row.value != null)
                ScreenText.Place(row.value, DifficultyValueLeft, rect[1] + DifficultyValueOffset,
                                 DifficultyValueRight, GlyphHeight, ScreenText.AlignCentre);
        }

        static void PlaceSoundRow(Row row, int[] rect)
        {
            if (row == null) return;
            if (row.label != null)
                ScreenText.Place(row.label, SoundLabelX, rect[1] + SoundLabelOffset,
                                 SoundLabelRight, GlyphHeight, ScreenText.AlignLeft);
            if (row.value != null)
                ScreenText.Place(row.value, SoundValueLeft, rect[1] + SoundValueOffset,
                                 SoundValueRight, GlyphHeight, ScreenText.AlignCentre);
        }

        static void PlaceControlsRow(Row row, int[] rect)
        {
            if (row == null) return;
            if (row.label != null)
                ScreenText.Place(row.label, ControlsLabelX, rect[1] + ControlsLabelOffset,
                                 ControlsLabelRight, GlyphHeight, ScreenText.AlignLeft);
            if (row.value != null)
                ScreenText.Place(row.value, ControlsValueLeft, rect[1] + ControlsValueOffset,
                                 ControlsValueRight, GlyphHeight, ScreenText.AlignCentre);
        }

        static void PlacePlayerControlRow(Row row, int[] rect)
        {
            if (row?.label == null) return;
            ScreenText.Place(row.label, rect[0], rect[1], rect[2], SmallGlyphHeight,
                             ScreenText.AlignCentre);
            row.label.lineSpacing = 0f;
        }

        static void PlaceDialogButtonLabel(Row row, int[] rect)
        {
            if (row?.label == null) return;
            ScreenText.Place(row.label, rect[0], rect[1] + DialogButtonLabelOffset, rect[2],
                             GlyphHeight, ScreenText.AlignCentre);
        }

        static void ConfigureDialogTitle(TMP_Text label)
        {
            if (label == null) return;
            ScreenText.Place(label, DialogTitleLeft, DialogTitleTop, DialogTitleRight, GlyphHeight,
                             ScreenText.AlignCentre);
            label.color = Color.white;
        }

        static void ConfigureDialogMessage(TMP_Text label)
        {
            if (label == null) return;
            var rect = label.rectTransform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(DialogMessageLeft, -DialogMessageTop);
            rect.sizeDelta = new Vector2(DialogMessageRight - DialogMessageLeft + 1f,
                                         DialogMessageHeight);
            label.alignment = ScreenText.Alignment(ScreenText.AlignLeft);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Overflow;
            label.raycastTarget = false;
            label.richText = true;
            label.fontSize = SmallGlyphHeight;
            label.lineSpacing = DialogLineSpacing;
            label.margin = default;
            label.color = Color.white;
        }

        /// <summary>
        /// FUN_00029df4's mode 1 layout: wraps the CP437 text in the dialog-local box 15..217,
        /// trimming the word that crossed the edge on the same loop as FUN_0002a297, and justifies
        /// every wrapped line (not the last) by adding FUN_0002a51b's fixed-point per-space extra.
        /// Returns TMP markup: explicit line breaks plus &lt;space=N&gt; for the justified gaps.
        /// </summary>
        public static string FormatDialogMessage(string text)
        {
            if (string.IsNullOrEmpty(text)) return text ?? "";
            var font = ScreenText.FontOf(ConfigurationArt.SmallFontId);
            if (font == null) return text;

            const int left = 15;
            const int right = 217;
            var lines = new List<List<char>>();
            var line = new List<char>();
            int width = 0;
            foreach (char ch in text)
            {
                int advance = AdvanceOf(font, ch);
                if (left + width + advance < right)
                {
                    line.Add(ch);
                    width += advance;
                    continue;
                }

                int lastSpace = line.LastIndexOf(' ');
                var kept = new List<char>();
                var carry = new List<char>();
                if (lastSpace >= 0)
                {
                    for (int i = 0; i < lastSpace; i++) kept.Add(line[i]);
                    for (int i = lastSpace + 1; i < line.Count; i++) carry.Add(line[i]);
                }
                else
                {
                    carry.AddRange(line);
                }

                if (kept.Count > 0) lines.Add(kept);
                line = carry;
                line.Add(ch);
                width = MeasureOf(font, line);
            }
            if (line.Count > 0) lines.Add(line);

            var output = new StringBuilder();
            int baseSpace = AdvanceOf(font, ' ');
            for (int i = 0; i < lines.Count; i++)
            {
                if (i > 0) output.Append('\n');
                var chars = lines[i];
                bool justify = i < lines.Count - 1;
                int spaces = 0;
                if (justify)
                    for (int c = 0; c < chars.Count; c++)
                        if (chars[c] == ' ') spaces++;

                int lineWidth = MeasureOf(font, chars);
                int slack = right - left - lineWidth;
                int perSpace = justify && spaces > 0 && slack > 0 ? slack * 256 / spaces : 0;
                int accumulator = 0;
                for (int c = 0; c < chars.Count; c++)
                {
                    char ch = chars[c];
                    if (ch != ' ' || !justify || spaces == 0)
                    {
                        output.Append(ch);
                        continue;
                    }

                    accumulator += perSpace;
                    int extra = accumulator >> 8;
                    accumulator &= 0xFF;
                    output.Append("<space=").Append(baseSpace + extra).Append('>');
                }
            }
            return output.ToString();
        }

        static int AdvanceOf(FontFile font, char ch)
        {
            return Cp437.TryEncode(ch, out byte code) && font.Contains(code) ? font.Advance(code) : 0;
        }

        static int MeasureOf(FontFile font, List<char> chars)
        {
            int width = 0;
            for (int i = 0; i < chars.Count; i++) width += AdvanceOf(font, chars[i]);
            return width;
        }

        static void PlaceHighlight(Image image, int[] rect)
        {
            if (image == null || rect == null || rect.Length < 4) return;
            PlaceImage(image, rect[0], rect[1], rect[2] - rect[0] + 1, rect[3] - rect[1] + 1);
        }

        static void PlaceImage(Image image, float left, float top, float width, float height)
        {
            var rect = image.rectTransform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(left, -top);
            rect.sizeDelta = new Vector2(width, height);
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
            if (difficultyPanel != null) difficultyPanel.SetActive(_panel == Panel.Difficulty);
            if (soundPanel != null) soundPanel.SetActive(_panel == Panel.Sound);
            if (controlsPanel != null) controlsPanel.SetActive(_panel == Panel.Controls);
            if (playerControlsPanel != null) playerControlsPanel.SetActive(_panel == Panel.PlayerControls);
            if (joystickCalibrationPanel != null)
                joystickCalibrationPanel.SetActive(_panel == Panel.JoystickCalibration);
            if (controlConflictPanel != null)
                controlConflictPanel.SetActive(_panel == Panel.ControlConflict);
            if (difficultyBlock != null)
                difficultyBlock.gameObject.SetActive(_panel == Panel.Root && _fromRace);
            RefreshPlayerControlsOverlays();
        }

        void RefreshHover()
        {
            if (!Ready) return;
            RefreshHighlight();
            if (_panel == Panel.PlayerControls)
            {
                RefreshPlayerControlsHighlight();
                return;
            }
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
                case Panel.Difficulty:
                    rows = difficultyRows; normal = _difficultyNormal; hover = _difficultyHover;
                    break;
                case Panel.Sound:
                    rows = soundRows; normal = _soundNormal; hover = _soundHover;
                    break;
                case Panel.Controls:
                    rows = controlsRows; normal = _controlsNormal; hover = _controlsHover;
                    break;
                case Panel.JoystickCalibration:
                    rows = calibrationRows; normal = _calibrationNormal; hover = _calibrationHover;
                    break;
                case Panel.ControlConflict:
                    rows = conflictRows; normal = _conflictNormal; hover = _conflictHover;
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

        void RefreshPlayerControlsHighlight()
        {
            if (playerControlHighlights == null) return;
            for (int i = 0; i < playerControlHighlights.Length; i++)
            {
                var highlight = playerControlHighlights[i];
                if (highlight == null) continue;
                highlight.gameObject.SetActive(_panel == Panel.PlayerControls && _hoveredRow == i + 1);
            }
        }

        void RefreshPlayerControlsOverlays()
        {
            RefreshPlayerControlsHighlight();
            if (playerControlsBlock == null) return;
            var binding = CurrentPlayerBinding();
            bool show = _panel == Panel.PlayerControls && binding != null && binding.scheme != 0;
            playerControlsBlock.gameObject.SetActive(show);
        }

        /// <summary>The panels' labels and Off/On strings for the current language.</summary>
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
            SetDetailLabel(detailRows, 0, ConfigurationArt.ResolutionLabelFor(_settings.language));
            SetDetailLabel(detailRows, 1, ConfigurationArt.ReflectionsLabelFor(_settings.language));
            SetDetailLabel(detailRows, 2, ConfigurationArt.AspectLabelFor(_settings.language));
            SetLabel(detailRows, 3, detail, "BUT1", "Ok");
            SetLabel(detailRows, 4, detail, "TITL", "Detail");

            var diff = _art.Table("diff", _settings.language);
            SetLabel(difficultyRows, 0, diff, "CAT1", "Level:");
            SetLabel(difficultyRows, 1, diff, "CAT2", "Damage:");
            SetLabel(difficultyRows, 2, diff, "BUT1", "Ok");
            SetLabel(difficultyRows, 3, diff, "TITL", "Difficulty");

            var sound = _art.Table("sound", _settings.language);
            SetLabel(soundRows, 0, sound, "CAT1", "Sound Effects:");
            SetLabel(soundRows, 1, sound, "CAT2", "Engine Sounds:");
            SetLabel(soundRows, 2, sound, "CAT3", "Speech:");
            SetLabel(soundRows, 3, sound, "CAT4", "Music:");
            SetLabel(soundRows, 4, sound, "BUT1", "Ok");
            SetLabel(soundRows, 5, sound, "TITL", "Sound");

            var controls = _art.Table("controls", _settings.language);
            SetControlsLabels(controls);

            RefreshValues(general, diff, sound, controls);
        }

        void SetControlsLabels(StringTableFile controls)
        {
            SetLabel(controlsRows, 0, controls, "PLY1", "Player 1 Controls");
            SetLabel(controlsRows, 1, controls, "PLY2", "Player 2 Controls");
            SetLabel(controlsRows, 2, controls, "REVA", "Reverse Accelerator:");
            SetLabel(controlsRows, 3, controls, "BUT1", "Ok");
            SetLabel(controlsRows, 4, controls, "TITL", "Controls");

            SetPlayerControlLabels(controls);
            if (conflictTitle != null)
            {
                string title = controls != null ? controls.Get("CNFT") : null;
                conflictTitle.text = string.IsNullOrEmpty(title) ? "Controls Conflict" : title;
            }
            if (conflictMessage != null)
            {
                string text = controls != null ? controls.Get("CONF") : null;
                _conflictMessageRaw = string.IsNullOrEmpty(text)
                    ? "Warning: Player 1 and Player 2 are sharing some controls. Split screen mode will not operate correctly."
                    : text;
                conflictMessage.text = FormatDialogMessage(_conflictMessageRaw);
            }
            SetLabel(conflictRows, 0, controls, "JCB1", "Ok");
            SetLabel(calibrationRows, 0, controls, "JCB1", "Ok");
            ApplyCalibrationTitle(controls);
            ApplyCalibrationMessage(controls);
        }

        void ApplyCalibrationTitle(StringTableFile controls)
        {
            if (calibrationTitle == null) return;
            bool second = _calibrationJoystick == 1;
            string tag = second ? "CAL2" : "CAL1";
            string text = controls != null ? controls.Get(tag) : null;
            calibrationTitle.text = string.IsNullOrEmpty(text)
                ? (second ? "Calibrate Joystick 2" : "Calibrate Joystick 1") : text;
        }

        void ApplyCalibrationMessage(StringTableFile controls)
        {
            if (calibrationMessage == null) return;
            string tag = _calibrationPresent ? "JCT2" : "JCT1";
            string fallback = _calibrationPresent
                ? "Move the joystick to all extremes then return it to the centre. Click 'Ok' when done."
                : "Joystick port not present or joystick not plugged in.";
            string text = controls != null ? controls.Get(tag) : null;
            _calibrationMessageRaw = string.IsNullOrEmpty(text) ? fallback : text;
            calibrationMessage.text = FormatDialogMessage(_calibrationMessageRaw);
        }

        void SetPlayerControlLabels(StringTableFile controls)
        {
            if (playerControlRows == null) return;
            var binding = CurrentPlayerBinding();
            if (binding == null)
                binding = _playerControlPlayer == 2 ? ControlBinding.Player2Default()
                                                   : ControlBinding.Player1Default();
            if (playerControlRows.Length > 0)
                SetPlayerLabel(0, controls, "DEFM", "Movement Control:");
            if (playerControlRows.Length > 1 && playerControlRows[1]?.label != null)
                playerControlRows[1].label.text = ConfigurationArt.ControlSchemeName(binding.scheme);
            if (playerControlRows.Length > 2)
                SetPlayerBindingLabel(2, controls, "DEF0", "Up: %s", binding.up);
            if (playerControlRows.Length > 3)
                SetPlayerBindingLabel(3, controls, "DEF2", "Left: %s", binding.left);
            if (playerControlRows.Length > 4)
                SetPlayerBindingLabel(4, controls, "DEF3", "Right: %s", binding.right);
            if (playerControlRows.Length > 5)
                SetPlayerBindingLabel(5, controls, "DEF1", "Down: %s", binding.down);
            if (playerControlRows.Length > 6)
                SetPlayerBindingLabel(6, controls, "DEF4", "Select: %s", binding.select);
            if (playerControlRows.Length > 7)
                SetPlayerBindingLabel(7, controls, "DEF5", "Fire: %s", binding.fire);
            if (playerControlRows.Length > 8)
                SetPlayerBindingLabel(8, controls, "DEF6", "Accel: %s", binding.accel);
            if (playerControlRows.Length > 9)
                SetPlayerLabel(9, controls, "DEFO", "Ok");
        }

        void SetPlayerLabel(int index, StringTableFile table, string tag, string fallback)
        {
            if (playerControlRows == null || index < 0 || index >= playerControlRows.Length) return;
            var label = playerControlRows[index]?.label;
            if (label == null) return;
            string text = table != null ? table.Get(tag) : null;
            label.text = string.IsNullOrEmpty(text) ? fallback : text;
        }

        void SetPlayerBindingLabel(int index, StringTableFile table, string tag, string fallback,
                                   int code)
        {
            if (playerControlRows == null || index < 0 || index >= playerControlRows.Length) return;
            var label = playerControlRows[index]?.label;
            if (label == null) return;
            string pattern = table != null ? table.Get(tag) : null;
            if (string.IsNullOrEmpty(pattern)) pattern = fallback;
            string name = ControlCodes.Name(code);
            label.text = pattern.Replace("%s", name ?? "");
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

        void RefreshValues()
        {
            var general = _art != null ? _art.Table("general", _settings.language) : null;
            var diff = _art != null ? _art.Table("diff", _settings.language) : null;
            var sound = _art != null ? _art.Table("sound", _settings.language) : null;
            var controls = _art != null ? _art.Table("controls", _settings.language) : null;
            RefreshValues(general, diff, sound, controls);
        }

        void RefreshValues(StringTableFile general, StringTableFile diff, StringTableFile sound,
                           StringTableFile controls)
        {
            if (generalRows != null)
            {
                SetValue(generalRows, 0, OffOn(general, _settings.rearMonitor));
                SetValue(generalRows, 1, OffOn(general, _settings.weaponsMonitor));
                SetValue(generalRows, 2, ConfigurationArt.LanguageName(_settings.language));
                SetValue(generalRows, 3, OffOn(general, _settings.trackMap));
                SetValue(generalRows, 4, ConfigurationArt.SpeedLabel(_settings.speedDisplay));
            }
            SetValue(detailRows, 0, ConfigurationArt.ResolutionName(_settings.resolution, _settings.language));
            SetValue(detailRows, 1, ConfigurationArt.ReflectionName(_settings.reflections, _settings.language));
            SetValue(detailRows, 2, ConfigurationArt.AspectName(_settings.aspectRatio, _settings.language));
            SetValue(difficultyRows, 0, LevelName(diff, _settings.difficulty));
            SetValue(difficultyRows, 1, OffOn(diff, _settings.damage));
            SetValue(soundRows, 0, OffOn(sound, _settings.soundEffects));
            SetValue(soundRows, 1, SoundLevelName(sound, _settings.engineSounds));
            SetValue(soundRows, 2, OffOn(sound, _settings.speech));
            SetValue(soundRows, 3, SoundLevelName(sound, _settings.music));
            SetValue(controlsRows, 2, OffOn(controls, _settings.reverseAccelerator));
            SetPlayerControlLabels(controls);
            SetLabel(conflictRows, 0, controls, "JCB1", "Ok");
            SetLabel(calibrationRows, 0, controls, "JCB1", "Ok");
            ApplyCalibrationTitle(controls);
            ApplyCalibrationMessage(controls);
            RefreshPlayerControlsOverlays();
        }

        static string LevelName(StringTableFile table, int difficulty)
        {
            int clamped = Mathf.Clamp(difficulty, 0, 2);
            string text = table != null ? table.Get("LEV" + clamped) : null;
            return string.IsNullOrEmpty(text) ? ConfigurationArt.LevelName(clamped) : text;
        }

        static string SoundLevelName(StringTableFile table, int level)
        {
            int clamped = Mathf.Clamp(level, 0, 2);
            string text = table != null ? table.Get("ENG" + clamped) : null;
            return string.IsNullOrEmpty(text) ? ConfigurationArt.SoundLevelName(clamped) : text;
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
            if (!Ready) return;

            if (_panel == Panel.JoystickCalibration) UpdateCalibrationTracking();

            if (!pollInput) return;

            var keyboard = Keyboard.current;
            if (_captureOffset >= 0)
            {
                if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
                {
                    _captureOffset = -1;
                    return;
                }
                int captured = InputRouter.CaptureControlCode();
                if (captured >= 0) AssignCapturedControl(captured);
                return;
            }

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

            if (keyboard != null) HandleArrows(keyboard);

            Vector2Int step = GamepadUi.Navigate();
            if (step != Vector2Int.zero) Navigate(step.x, step.y);
            if (GamepadUi.Connected) PreselectForGamepad();

            bool confirm = click || GamepadUi.ConfirmButtonPressed() || (keyboard != null &&
                (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame));
            if (confirm) ConfirmHovered();

            if (GamepadUi.BackButtonPressed() ||
                (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)) Cancel();
        }

        void UpdateCalibrationTracking()
        {
            if (!_calibrationPresent) return;
            if (!InputRouter.TryReadJoystickRaw(_calibrationJoystick, out float x, out float y))
            {
                _calibrationPresent = false;
                _calibrationTracking = false;
                RefreshCalibrationMessage();
                return;
            }

            if (!_calibrationTracking)
            {
                _calibrationMinX = _calibrationMaxX = x;
                _calibrationMinY = _calibrationMaxY = y;
                _calibrationTracking = true;
                return;
            }

            if (x < _calibrationMinX) _calibrationMinX = x;
            if (x > _calibrationMaxX) _calibrationMaxX = x;
            if (y < _calibrationMinY) _calibrationMinY = y;
            if (y > _calibrationMaxY) _calibrationMaxY = y;
        }

        void RefreshCalibrationMessage()
        {
            if (calibrationMessage == null || _art == null) return;
            var controls = _art.Table("controls", _settings != null ? _settings.language : 0);
            ApplyCalibrationTitle(controls);
            ApplyCalibrationMessage(controls);
        }

        /// <summary>Starts waiting for one key/button to assign to a record offset (rows 3..9).</summary>
        public bool BeginControlCapture(int offset)
        {
            if (!Ready || !(offset == 2 || offset == 4 || offset == 6 || offset == 8 ||
                            offset == 0xA || offset == 0xC || offset == 0xE)) return false;
            _captureOffset = offset;
            return true;
        }

        /// <summary>Assigns the captured code to the selected player's record and saves it.</summary>
        public bool AssignCapturedControl(int code)
        {
            if (!Ready || _captureOffset < 0 || !ControlCodes.IsKnown(code)) return false;
            var binding = CurrentPlayerBinding();
            if (binding == null)
            {
                _captureOffset = -1;
                return false;
            }
            binding.Set(_captureOffset, code);
            _captureOffset = -1;
            CommitSettings();
            return true;
        }

        ControlBinding CurrentPlayerBinding() =>
            _settings == null ? null : (_playerControlPlayer == 2 ? _settings.controls2 : _settings.controls1);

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

        /// <summary>
        /// With a gamepad connected every panel starts on its first option (the calibration and
        /// conflict dialogs on Ok), so the highlight is visible before any button is pressed.  True
        /// when it selected an option.
        /// </summary>
        public bool PreselectForGamepad()
        {
            if (!Ready || _captureOffset >= 0 || _hoveredRow > 0) return false;
            if (_panel == Panel.JoystickCalibration || _panel == Panel.ControlConflict)
            {
                _hoveredRow = 1;
                _listIndex = 0;
                RefreshHover();
                return true;
            }

            int count = OptionCount(_panel);
            if (count <= 0) return false;
            _listIndex = 0;
            _hoveredRow = RowForItem(_panel, 0);
            RefreshHover();
            return true;
        }

        /// <summary>
        /// Gamepad navigation of the current panel's option list: right/down moves on, left/up moves
        /// back, and with nothing highlighted yet it picks the first option (right/down) or the last
        /// (left/up).  The calibration and conflict dialogs have a single option, Ok.
        /// </summary>
        public void Navigate(int dx, int dy)
        {
            if (!Ready || _captureOffset >= 0) return;
            if (dx == 0 && dy == 0) return;

            if (_panel == Panel.JoystickCalibration || _panel == Panel.ControlConflict)
            {
                if (_hoveredRow == 1) return;
                _hoveredRow = 1;
                _listIndex = 0;
                RefreshHover();
                return;
            }

            bool forward = dy > 0 || (dy == 0 && dx > 0);
            bool backward = dy < 0 || (dy == 0 && dx < 0);
            if (!forward && !backward) return;

            int next;
            if (_hoveredRow <= 0 || _listIndex < 0)
                next = backward ? OptionCount(_panel) - 1 : 0;
            else
                next = NextItem(_panel, _listIndex, dx, dy);
            if (next < 0) return;

            _listIndex = next;
            _hoveredRow = RowForItem(_panel, next);
            RefreshHover();
        }

        /// <summary>
        /// Shows the amber box over the hovered row's button (child of the row, so above its body
        /// and edges) and under the panel's label for that row.
        /// </summary>
        void RefreshHighlight()
        {
            if (_highlight == null) _highlight = new UiHighlightBox();
            if (!Ready || _hoveredRow <= 0)
            {
                _highlight.Hide();
                return;
            }

            Row[] rows;
            int[][] rects;
            int title;
            switch (_panel)
            {
                case Panel.General:
                    rows = generalRows; rects = GeneralRects; title = GeneralTitleRow; break;
                case Panel.Detail:
                    rows = detailRows; rects = DetailRects; title = DetailTitleRow; break;
                case Panel.Difficulty:
                    rows = difficultyRows; rects = DifficultyRects; title = DifficultyTitleRow; break;
                case Panel.Sound:
                    rows = soundRows; rects = SoundRects; title = SoundTitleRow; break;
                case Panel.Controls:
                    rows = controlsRows; rects = ControlsRects; title = ControlsTitleRow; break;
                case Panel.PlayerControls:
                    rows = playerControlRows; rects = PlayerControlRects; title = PlayerControlsTitleRow; break;
                case Panel.JoystickCalibration:
                    rows = calibrationRows; rects = CalibrationRects; title = JoystickCalibrationTitleRow; break;
                case Panel.ControlConflict:
                    rows = conflictRows; rects = ControlConflictRects; title = ControlConflictTitleRow; break;
                default:
                    rows = rootRows; rects = RootRects; title = RootTitleRow; break;
            }

            int index = _hoveredRow - 1;
            if (rows == null || rects == null || _hoveredRow == title || index < 0 ||
                index >= rows.Length || index >= rects.Length)
            {
                _highlight.Hide();
                return;
            }

            var row = rows[index];
            Transform parent = row != null && row.button != null ? row.button.transform
                             : row != null && row.body != null ? row.body.transform.parent : null;
            var parentRect = parent as RectTransform;
            if (parentRect == null)
            {
                _highlight.Hide();
                return;
            }

            int[] rect = rects[index];
            _highlight.Show(parentRect, 0, 0, rect[2] - rect[0] + 1, rect[3] - rect[1] + 1);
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
            if (!Ready || _captureOffset >= 0) return;
            int[][] rects;
            int title;
            switch (_panel)
            {
                case Panel.General: rects = GeneralRects; title = GeneralTitleRow; break;
                case Panel.Detail: rects = DetailRects; title = DetailTitleRow; break;
                case Panel.Difficulty: rects = DifficultyRects; title = DifficultyTitleRow; break;
                case Panel.Sound: rects = SoundRects; title = SoundTitleRow; break;
                case Panel.Controls: rects = ControlsRects; title = ControlsTitleRow; break;
                case Panel.PlayerControls: rects = PlayerControlRects; title = PlayerControlsTitleRow; break;
                case Panel.JoystickCalibration: rects = CalibrationRects; title = JoystickCalibrationTitleRow; break;
                case Panel.ControlConflict: rects = ControlConflictRects; title = ControlConflictTitleRow; break;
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
            if (!Ready || _captureOffset >= 0 || _hoveredRow <= 0) return;
            Row[] rows;
            switch (_panel)
            {
                case Panel.Root: rows = rootRows; break;
                case Panel.General: rows = generalRows; break;
                case Panel.Detail: rows = detailRows; break;
                case Panel.Difficulty: rows = difficultyRows; break;
                case Panel.Sound: rows = soundRows; break;
                case Panel.Controls: rows = controlsRows; break;
                case Panel.PlayerControls: rows = playerControlRows; break;
                case Panel.JoystickCalibration: rows = calibrationRows; break;
                case Panel.ControlConflict: rows = conflictRows; break;
                default: rows = null; break;
            }
            int index = _hoveredRow - 1;
            if (rows == null || index < 0 || index >= rows.Length) return;
            var button = rows[index]?.button;
            if (button != null) button.onClick.Invoke();
            else ActivateRow(_panel, _hoveredRow);
        }

        /// <summary>Escape (key 1): leaves a sub-panel for the root, or closes the screen from the root.</summary>
        public void Cancel()
        {
            if (!Ready) return;
            switch (_panel)
            {
                case Panel.General:
                case Panel.Detail:
                case Panel.Difficulty:
                case Panel.Sound:
                    ShowRoot();
                    return;
                case Panel.Controls:
                    ExitControlsToRoot();
                    return;
                case Panel.PlayerControls:
                    if (_captureOffset >= 0)
                    {
                        _captureOffset = -1;
                        return;
                    }
                    ShowControls();
                    return;
                case Panel.JoystickCalibration:
                    _calibrationPresent = false;
                    _calibrationTracking = false;
                    ShowControls();
                    return;
                case Panel.ControlConflict:
                    ShowRoot();
                    return;
                case Panel.Root:
                    RequestClose();
                    return;
            }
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
                        ShowDifficulty();
                        return;
                    case 3:
                        ShowControls();                  // Controls (FUN_0004827e)
                        return;
                    case 7:                                 // Sound (FUN_00047cca)
                        ShowSound();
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
                        _settings.reflections = !_settings.reflections;
                        CommitSettings();
                        return;
                    case 3:
                        _settings.aspectRatio = ConfigurationSettings.NextAspectRatio(_settings.aspectRatio);
                        CommitSettings();
                        return;
                    case 4:
                        ShowRoot();
                        return;
                    case 5:
                        return;                             // title, inert
                }
                return;
            }

            if (panel == Panel.Difficulty)
            {
                switch (hitRow)
                {
                    case 1:
                        _settings.difficulty = ConfigurationSettings.NextDifficulty(_settings.difficulty);
                        CommitSettings();
                        return;
                    case 2:
                        _settings.damage = !_settings.damage;
                        CommitSettings();
                        return;
                    case 3:
                        ShowRoot();
                        return;
                    case 4:
                        return;                             // title, inert
                }
                return;
            }

            if (panel == Panel.Sound)
            {
                switch (hitRow)
                {
                    case 1:
                        _settings.soundEffects = !_settings.soundEffects;
                        CommitSettings();
                        return;
                    case 2:
                        _settings.engineSounds = ConfigurationSettings.NextSoundLevel(_settings.engineSounds);
                        CommitSettings();
                        return;
                    case 3:
                        _settings.speech = !_settings.speech;
                        CommitSettings();
                        return;
                    case 4:
                        _settings.music = ConfigurationSettings.NextSoundLevel(_settings.music);
                        CommitSettings();
                        return;
                    case 5:
                        ShowRoot();
                        return;
                    case 6:
                        return;                             // title, inert
                }
                return;
            }

            if (panel == Panel.Controls)
            {
                switch (hitRow)
                {
                    case 1:
                        ShowPlayerControls(1);
                        return;
                    case 2:
                        ShowPlayerControls(2);
                        return;
                    case 3:
                        _settings.reverseAccelerator = !_settings.reverseAccelerator;
                        CommitSettings();
                        return;
                    case 4:
                        ExitControlsToRoot();
                        return;
                    case 5:
                        return;                             // title, inert
                }
                return;
            }

            if (panel == Panel.PlayerControls)
            {
                switch (hitRow)
                {
                    case 1:
                    case 2:
                    {
                        var binding = CurrentPlayerBinding();
                        if (binding == null) return;
                        binding.scheme = ControlBinding.NextScheme(binding.scheme, Mouse.current != null);
                        CommitSettings();
                        return;
                    }
                    case 3: BeginControlCapture(6); return;      // DEF0 Up
                    case 4: BeginControlCapture(2); return;      // DEF2 Left
                    case 5: BeginControlCapture(4); return;      // DEF3 Right
                    case 6: BeginControlCapture(8); return;      // DEF1 Down
                    case 7: BeginControlCapture(0xE); return;    // DEF4 Select
                    case 8: BeginControlCapture(0xC); return;    // DEF5 Fire
                    case 9: BeginControlCapture(0xA); return;    // DEF6 Accel
                    case 10:
                        ShowControls();
                        return;
                }
                return;
            }

            if (panel == Panel.JoystickCalibration)
            {
                if (hitRow != 1) return;
                if (_calibrationPresent)
                {
                    var calibration = _calibrationJoystick == 0 ? _settings.joystick1
                                                               : _settings.joystick2;
                    if (calibration == null)
                    {
                        calibration = new JoystickCalibration();
                        if (_calibrationJoystick == 0) _settings.joystick1 = calibration;
                        else _settings.joystick2 = calibration;
                    }

                    bool hasRange = _calibrationTracking &&
                                    _calibrationMaxX - _calibrationMinX > 0.05f &&
                                    _calibrationMaxY - _calibrationMinY > 0.05f;
                    if (hasRange)
                        calibration.Set(_calibrationMinX, _calibrationMaxX,
                                        _calibrationMinY, _calibrationMaxY);
                    else
                    {
                        calibration.calibrated = true;
                        calibration.axis1Min = -1f;
                        calibration.axis1Max = 1f;
                        calibration.axis2Min = -1f;
                        calibration.axis2Max = 1f;
                    }
                    _settings.Save(string.IsNullOrEmpty(_savePath) ? null : _savePath);
                    ConfigurationSettings.NotifyChanged();
                }
                _calibrationPresent = false;
                _calibrationTracking = false;
                ShowControls();
                return;
            }

            if (panel == Panel.ControlConflict)
            {
                if (hitRow == 1) ShowRoot();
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

        void ShowDifficulty()
        {
            _panel = Panel.Difficulty;
            _hoveredRow = 0;
            _listIndex = 0;
            ApplyStrings();
            RefreshVisibility();
            RefreshHover();
        }

        void ShowSound()
        {
            _panel = Panel.Sound;
            _hoveredRow = 0;
            _listIndex = 0;
            ApplyStrings();
            RefreshVisibility();
            RefreshHover();
        }

        void ShowControls()
        {
            _panel = Panel.Controls;
            _hoveredRow = 0;
            _listIndex = 0;
            _captureOffset = -1;
            ApplyStrings();
            RefreshVisibility();
            RefreshHover();
        }

        void ExitControlsToRoot()
        {
            bool conflict = ControlBinding.HasConflict(_settings.controls1, _settings.controls2);
            ShowRoot();
            if (conflict) ShowControlConflict();
        }

        void ShowControlConflict()
        {
            _panel = Panel.ControlConflict;
            _hoveredRow = 0;
            _listIndex = 0;
            ApplyStrings();
            RefreshVisibility();
            RefreshHover();
        }

        void ShowPlayerControls(int player)
        {
            _playerControlPlayer = player == 2 ? 2 : 1;
            _captureOffset = -1;
            _panel = Panel.PlayerControls;
            _hoveredRow = 0;
            _listIndex = 0;
            ApplyStrings();
            RefreshVisibility();
            RefreshHover();
        }

        void ShowCalibration(int joystickIndex)
        {
            _calibrationJoystick = joystickIndex == 1 ? 1 : 0;
            _calibrationPresent = InputRouter.TryReadJoystickRaw(_calibrationJoystick, out float x, out float y);
            _calibrationTracking = _calibrationPresent;
            if (_calibrationPresent)
            {
                _calibrationMinX = _calibrationMaxX = x;
                _calibrationMinY = _calibrationMaxY = y;
            }
            _captureOffset = -1;
            _panel = Panel.JoystickCalibration;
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
            _captureOffset = -1;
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

        public static int DifficultyRowAt(float x, float y) => RowAt(DifficultyRects, x, y);

        public static int SoundRowAt(float x, float y) => RowAt(SoundRects, x, y);

        public static int ControlsRowAt(float x, float y) => RowAt(ControlsRects, x, y);

        public static int PlayerControlsRowAt(float x, float y) => RowAt(PlayerControlRects, x, y);

        public static int CalibrationRowAt(float x, float y) => RowAt(CalibrationRects, x, y);

        public static int ControlConflictRowAt(float x, float y) => RowAt(ControlConflictRects, x, y);

        /// <summary>Which option-list item a hit row is: root row 2..7 -> item 0..5, General row 1..6 -> 0..5,
        /// Detail row 1..4 -> item 0..3, Difficulty row 1..3 -> item 0..2, Sound row 1..5 -> item 0..4,
        /// Controls row 1..6 -> item 0..5, Player Controls row 1..10 -> item 0..9.</summary>
        public static int ItemForRow(Panel panel, int hitRow)
        {
            if (panel == Panel.Root) return hitRow >= 2 && hitRow <= 7 ? hitRow - 2 : -1;
            if (panel == Panel.Detail) return hitRow >= 1 && hitRow <= 4 ? hitRow - 1 : -1;
            if (panel == Panel.Difficulty) return hitRow >= 1 && hitRow <= 3 ? hitRow - 1 : -1;
            if (panel == Panel.Sound) return hitRow >= 1 && hitRow <= 5 ? hitRow - 1 : -1;
            if (panel == Panel.Controls) return hitRow >= 1 && hitRow <= 4 ? hitRow - 1 : -1;
            if (panel == Panel.PlayerControls) return hitRow >= 1 && hitRow <= 10 ? hitRow - 1 : -1;
            if (panel == Panel.JoystickCalibration || panel == Panel.ControlConflict) return -1;
            return hitRow >= 1 && hitRow <= 6 ? hitRow - 1 : -1;
        }

        /// <summary>The hit row an option-list item points at.</summary>
        public static int RowForItem(Panel panel, int item) =>
            panel == Panel.Root ? item + 2 : item + 1;

        /// <summary>The number of options in a panel's list (the title row is not one).</summary>
        public static int OptionCount(Panel panel)
        {
            switch (panel)
            {
                case Panel.Root: return 6;
                case Panel.Detail: return 4;
                case Panel.Difficulty: return 3;
                case Panel.Sound: return 5;
                case Panel.Controls: return 4;
                case Panel.PlayerControls: return 10;
                case Panel.JoystickCalibration:
                case Panel.ControlConflict: return 1;
                default: return 6;      // General: five settings and Ok
            }
        }

        /// <summary>Applies one arrow move to the option list: the four direction arrays, -1 = no move.</summary>
        public static int NextItem(Panel panel, int item, int dx, int dy)
        {
            int[] table;
            if (panel == Panel.Root)
                table = dy < 0 ? RootUp : dy > 0 ? RootDown : dx < 0 ? RootLeft : dx > 0 ? RootRight : null;
            else if (panel == Panel.Detail)
                table = dy < 0 ? DetailUp : dy > 0 ? DetailDown : dx < 0 ? DetailLeft : dx > 0 ? DetailRight : null;
            else if (panel == Panel.Difficulty)
                table = dy < 0 ? DifficultyUp : dy > 0 ? DifficultyDown
                      : dx < 0 ? DifficultyLeft : dx > 0 ? DifficultyRight : null;
            else if (panel == Panel.Sound)
                table = dy < 0 ? SoundUp : dy > 0 ? SoundDown
                      : dx < 0 ? SoundLeft : dx > 0 ? SoundRight : null;
            else if (panel == Panel.Controls)
                table = dy < 0 ? ControlsUp : dy > 0 ? ControlsDown
                      : dx < 0 ? ControlsLeft : dx > 0 ? ControlsRight : null;
            else if (panel == Panel.PlayerControls)
                table = dy < 0 ? PlayerControlUp : dy > 0 ? PlayerControlDown
                      : dx < 0 ? PlayerControlLeft : dx > 0 ? PlayerControlRight : null;
            else if (panel == Panel.JoystickCalibration || panel == Panel.ControlConflict)
                table = null;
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
