// One front-end menu screen: a Canvas of its own holding MAINMENU.SPR and one MenuRow per entry
// (docs/formats/mainmenu.md).  The original's screens are the calls to FUN_0004cf09: the same
// background and the same MAINBT_<n> bitmaps, differing only in which .ST0 tags the widget was told
// to draw - "OPT1" with 5 rows for the main menu (the port adds the sixth QUIT Quit Game row),
// "OP11" with 3 for Practice / Single Race / Championship.  That is exactly a screen here: one canvas per menu, its rows named by tags.
using Slipstream.Content;
using TMPro;
using UnityEngine;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Menu screen")]
    public sealed class MenuScreen : MonoBehaviour
    {
        /// <summary>The original frame: mode 13h, 320 columns by 200 rows.</summary>
        public const float ScreenWidth = 320f;
        public const float ScreenHeight = 200f;

        /// <summary>
        /// 320x200 was shown on a 4:3 CRT, so one column is 5/6 of a row (the same rule
        /// <see cref="RaceHud.PixelAspect"/> states).  The rows and every coordinate keep the
        /// original's own pixel numbers; the screen rect is stretched vertically by 1/PixelAspect,
        /// which is what makes the frame 4:3 instead of 8:5.
        /// </summary>
        public const float PixelAspect = 5f / 6f;

        /// <summary>The 4:3 frame in design units: 320 wide, 200 / (5/6) = 240 tall.</summary>
        public const float FrameWidth = ScreenWidth;
        public const float FrameHeight = ScreenHeight / PixelAspect;

        [Tooltip("The 320x200 rect the background and rows live in.")]
        [SerializeField] RectTransform screen;

        [Tooltip("The .ST0 tags of the rows, in order - OPT1..OPT5 plus the port's QUIT for the main menu, OP11..OP13 for the race type.")]
        [SerializeField] string[] tags = new string[0];

        [Tooltip("The REFINERY cheat confirmation line (FUN_0004D2C5's 0x4D463 string; shown while [0x53FC8] is set).")]
        [SerializeField] TMP_Text cheatMessage;

        MenuRow[] _rows;
        UiHighlightBox _highlight;
        int _hovered = -1;
        Canvas _canvas;
        int _language;

        public int RowCount => _rows != null ? _rows.Length : 0;
        public RectTransform Screen => screen;
        public int Hovered => _hovered;
        public int Language => _language;

        /// <summary>The amber box behind the hovered row's label (built on demand).</summary>
        public UiHighlightBox Highlight => _highlight;

        /// <summary>The text a row's TMP label currently shows, for tests and probes.</summary>
        public string RowLabelText(int index) =>
            _rows != null && index >= 0 && index < _rows.Length && _rows[index] != null
                ? _rows[index].LabelText : null;

        /// <summary>True while the cheat confirmation line is drawn (the original's [0x53FC8] set).</summary>
        public bool CheatMessageVisible => cheatMessage != null && cheatMessage.enabled;

        /// <summary>The cheat confirmation line, for tests and probes.</summary>
        public string CheatMessageText => cheatMessage != null ? cheatMessage.text : null;

        /// <summary>
        /// The last dissolve level handed to the rows (the widget's [0x4D434]).
        /// </summary>
        public ushort Level { get; private set; }

        /// <summary>
        /// Shows or hides the whole canvas.  Only one menu is up at a time - the original has one
        /// screen, and both menus draw the same opaque MAINMENU.SPR, so a second visible canvas would
        /// simply cover the first.  Hiding it also keeps a row the archive could not supply from
        /// showing through.
        /// </summary>
        public void SetVisible(bool visible)
        {
            if (_canvas == null) _canvas = GetComponent<Canvas>();
            RefreshCheatMessage();
            if (_canvas != null) _canvas.enabled = visible;
            Visible = visible;
            RefreshHighlight();
        }

        /// <summary>For the scene builder and the tests.</summary>
        public void SetCheatMessage(TMP_Text label) => cheatMessage = label;

        /// <summary>
        /// FUN_0004D2C5's 0x4D2DF..0x4D31E: while the global cheat switch is set, draw 0x4D463 in
        /// SMALL.FNT, solid ink 0xFF, centred across 0..0x13F at pen row 0xBE (190).
        /// </summary>
        public void RefreshCheatMessage()
        {
            if (cheatMessage == null) return;
            var font = ScreenText.FontOf(CheatState.MessageFontId);
            int glyph = font != null && font.Height > 0 ? font.Height : 8;
            ScreenText.Place(cheatMessage, CheatState.MessageLeft, CheatState.MessageRow,
                             CheatState.MessageRight, glyph, ScreenText.AlignCentre);
            cheatMessage.text = CheatState.Message;
            cheatMessage.color = Color.white;
            cheatMessage.enabled = CheatState.Enabled;
        }

        /// <summary>True while this menu's canvas is the one being drawn.</summary>
        public bool Visible { get; private set; }

        /// <summary>True when every row's bitmap came out of the content source.</summary>
        public bool Ready { get; private set; }

        /// <summary>For the scene builder and the tests.</summary>
        public void Configure(RectTransform screenRect, string[] rowTags)
        {
            screen = screenRect;
            tags = rowTags ?? new string[0];
        }

        public void SetUp()
        {
            if (screen == null) screen = transform as RectTransform;
            _rows = GetComponentsInChildren<MenuRow>(true);
            System.Array.Sort(_rows, (a, b) => a.Number.CompareTo(b.Number));
            _language = Localisation.Language;

            Ready = _rows.Length > 0;
            for (int i = 0; i < _rows.Length; i++)
            {
                var row = _rows[i];
                // the screen's own tag list is authoritative about *which* rows exist; a row that
                // lost its serialized tag (an older scene) takes the one from here
                if (string.IsNullOrEmpty(row.Tag) && i < tags.Length) row.Configure(row.Number, tags[i], null);

                if (!row.Build(out ContentProblem problem))
                {
                    Ready = false;
                    Debug.LogError("MenuScreen: row " + row.Number + " (" + row.Tag + ") could not be built: " +
                                   problem, row);
                }
                row.SetLevel(0);
            }

            ConfigurationSettings.Changed -= OnConfigurationChanged;
            ConfigurationSettings.Changed += OnConfigurationChanged;
            RefreshCheatMessage();
            RefreshHighlight();
        }

        void OnDestroy()
        {
            ConfigurationSettings.Changed -= OnConfigurationChanged;
        }

        void OnConfigurationChanged()
        {
            RefreshLanguage();
        }

        /// <summary>Re-reads every row's label in the current language (after General's Language row).</summary>
        public bool RefreshLanguage()
        {
            int language = Localisation.Language;
            if (language == _language) return true;

            bool ok = true;
            if (_rows != null)
            {
                for (int i = 0; i < _rows.Length; i++)
                {
                    if (_rows[i] == null || _rows[i].ReloadLabel(out ContentProblem problem)) continue;
                    ok = false;
                    Debug.LogError("MenuScreen: row " + (i + 1) + " could not be relabelled: " + problem, this);
                }
            }

            _language = language;
            return ok;
        }

        /// <summary>The row under (x, y) measured from the screen's top-left, or -1.</summary>
        public int IndexAt(float x, float y)
        {
            if (_rows == null) return -1;
            for (int i = 0; i < _rows.Length; i++)
                if (_rows[i].Contains(x, y)) return i;
            return -1;
        }

        public void SetHover(int index)
        {
            _hovered = index;
            if (_rows != null)
                for (int i = 0; i < _rows.Length; i++) _rows[i].SetHovered(i == index);
            RefreshHighlight();
        }

        /// <summary>
        /// Shows the amber box over the hovered row's bitmap and under its label, or hides it when
        /// no row is hovered or the canvas is off.
        /// </summary>
        void RefreshHighlight()
        {
            if (_highlight == null) _highlight = new UiHighlightBox();
            if (!Visible || _rows == null || _hovered < 0 || _hovered >= _rows.Length || _rows[_hovered] == null)
            {
                _highlight.Hide();
                return;
            }

            var row = _rows[_hovered];
            var label = row.Label;
            _highlight.Show((RectTransform)row.transform, 0, 0, row.Width, row.Height,
                            label != null ? label.transform : null);
        }

        /// <summary>
        /// The dissolve level every row shares (the widget's [0x4D434]).  <paramref name="pinnedRow"/>
        /// is drawn solid while the rest dissolve out - FUN_0004d2c5's "selected row keeps 0xFFFF".
        /// </summary>
        public void SetLevel(ushort level, int pinnedRow = -1)
        {
            Level = level;
            if (_rows == null) return;
            for (int i = 0; i < _rows.Length; i++)
                _rows[i].SetLevel(i == pinnedRow ? (ushort)0xFFFF : level);
        }

        /// <summary>
        /// Maps a screen point into the 320x200 rect's top-left coordinates.  The rect's vertical
        /// stretch (the CRT pixel aspect) is inverted by the transform, so the result is in the
        /// original's own pixel numbers and the row rectangles compare directly.
        /// </summary>
        public bool TryPoint(Vector2 screenPosition, out float x, out float y)
        {
            x = y = 0f;
            if (screen == null) return false;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(screen, screenPosition, null, out var local))
                return false;

            var rect = screen.rect;
            float fromLeft = local.x + rect.width * screen.pivot.x;
            float fromBottom = local.y + rect.height * screen.pivot.y;
            x = fromLeft;
            y = rect.height - fromBottom;
            return true;
        }
    }
}
