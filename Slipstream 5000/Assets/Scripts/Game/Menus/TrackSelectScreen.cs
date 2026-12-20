// The Choose Track screen (docs/formats/track-select.md) - FUN_0005ad44.
//
// One canvas, the original's three states:
//
//   Appearing   the rows and the title dissolve in: FUN_00029ba8 tweens [0x5b35a] from 0 to 0xffff
//               over 0x46 = 70 frames (0x5b08e..0x5b0b0).  The starfield and the globe are drawn
//               solid throughout - FUN_0005b29d blits STARS.SPR with CX/DX 0 and only the ten rows go
//               through the dissolve.
//   Choosing    the frame loop (0x5b0b5): ramp [0x5b4d0] to 0x4000, hit-test the pointer against the
//               ten rectangles, reset the level when the hovered row changes, draw.
//   Leaving     a row was confirmed: it stays solid ([0x5b358]) while the rest dissolve out, and the
//               screen answers with the row's track id, byte[0x54e10 + row].
//
// The pointer answers rows, not a selection list: FUN_0005b84e takes the pointer from FUN_0002011e and
// walks the ten records the loader filled into 0x5b362, which are exactly TRKBT_<n>.SPR's own
// rectangles (182, 25 + 17n) 132x15.
using Slipstream.Content;
using UnityEngine;
using TMPro;
using UnityEngine.UI;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Track select screen")]
    public sealed class TrackSelectScreen : MonoBehaviour
    {
        /// <summary>The screen's frame loop waits on the 70 Hz retrace, as the menus do.</summary>
        public const float ScreenHz = 70f;

        public enum Stage
        {
            Appearing,
            Choosing,
            Leaving,
            Finished,
        }

        public enum Result
        {
            None,
            Confirmed,
            Cancelled,
        }

        [Tooltip("The 320x200 rect the screen lives in.")]
        [SerializeField] RectTransform screen;

        [Tooltip("The starfield Image (STARS.SPR at 0,0).")]
        [SerializeField] Image _backdrop;

        [Tooltip("The CH_TRACK title bar Image.")]
        [SerializeField] Image _title;

        [Tooltip("The RawImage the 3D globe renders into (over the starfield, under the title and rows).")]
        [SerializeField] RawImage _globeImage;

        [Tooltip("The globe's 3D pass (GLOBE.SHP, GLOBE.MAT, FLAG.SHP).")]
        [SerializeField] TrackGlobeView _globe;

        [Tooltip("The ten row Images, in row order TRKBT_0..9 / TRKBTH0..9.")]
        [SerializeField] Image[] _rows = new Image[TrackSelect.RowCount];

        [Tooltip("The title's TMP line (a child of the Title image).")]
        [SerializeField] TMP_Text titleText;

        [Tooltip("One TMP line per row, children of the row images.")]
        [SerializeField] TMP_Text[] rowTexts = new TMP_Text[TrackSelect.RowCount];

        Canvas _canvas;
        TrackSelectArt _art;
        Material[] _rowMaterials;
        Texture2D _pattern;
        UiHighlightBox _highlight;

        float _dissolveClock;
        int _dissolveStep;

        /// <summary>The ten rows' dissolve level - the original's [0x5b35a], 0..0xffff.</summary>
        public int DissolveLevel { get; private set; }

        /// <summary>The globe's level - the original's [0x5b4d0], 0..0x4000.</summary>
        public int Level { get; private set; }

        /// <summary>The row under the pointer - the original's [0x5b35e].</summary>
        public int HoveredRow { get; private set; }

        /// <summary>The row that was confirmed - the original's [0x5b358]; 0 while none is.</summary>
        public int ChosenRow { get; private set; }

        public Stage Phase { get; private set; }
        public Result Outcome { get; private set; }

        /// <summary>
        /// The track id the screen answers with: byte[0x54e10 + row] (0 while nothing is chosen).  This
        /// is what the race set-up receives as the track to load.
        /// </summary>
        public int TrackId => TrackSelect.TrackOf(ChosenRow);

        int _allowedRow;

        /// <summary>
        /// The largest 1-based row the confirm gate accepts: 0 means "no gate" (probes or tests),
        /// positive values are the allowed-track count <c>FUN_0005b339</c> answers.  The original
        /// setup at 0x5af4c stamps CHTRACKB.SPR over every row above this count.
        /// </summary>
        public int AllowedRow
        {
            get => _allowedRow;
            set
            {
                _allowedRow = value;
                if (Ready && _art != null) SetHoverPictures();
            }
        }

        /// <summary>
        /// True when the gate at 0x5b1b6 would accept <paramref name="row"/>.  The original's
        /// 0x5b1a4 skips the gate entirely while [0x53fc8] (the REFINERY cheat) is set; the locked
        /// rows still carry the CHTRACKB overlay because that setup pass reads only the count.
        /// </summary>
        public bool IsRowAllowed(int row) =>
            CheatState.Enabled || TrackSelect.IsRowAllowed(row, AllowedRow);

        /// <summary>True when the row carries the CHTRACKB.SPR lock overlay.</summary>
        public bool IsRowLocked(int row) => TrackSelect.IsRowLocked(row, AllowedRow);

        /// <summary>The amber box behind the hovered row's label (built on demand).</summary>
        public UiHighlightBox Highlight => _highlight;

        public bool Ready { get; private set; }
        public bool Visible { get; private set; }
        public RectTransform Screen => screen;
        public TrackSelectArt Art => _art;
        public TrackGlobeView Globe => _globe;

        /// <summary>The title line's current text, for tests and probes.</summary>
        public string TitleText => titleText != null ? titleText.text : null;

        /// <summary>One row name's current text, for tests and probes.</summary>
        public string RowText(int index) =>
            rowTexts != null && index >= 0 && index < rowTexts.Length && rowTexts[index] != null
                ? rowTexts[index].text : null;

        /// <summary>One row's current picture (normal/highlight, stamped when locked), for probes.</summary>
        public Sprite RowPicture(int row) =>
            _rows != null && row >= 1 && row <= _rows.Length && _rows[row - 1] != null
                ? _rows[row - 1].sprite : null;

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
            if (_pattern != null) Destroy(_pattern);
            if (_rowMaterials != null)
                for (int i = 0; i < _rowMaterials.Length; i++)
                    if (_rowMaterials[i] != null) Destroy(_rowMaterials[i]);
            _art?.Release();
        }

        void OnConfigurationChanged()
        {
            RefreshLanguage();
        }

        /// <summary>Re-reads CHTRACK.ST&lt;language&gt;'s title after the configuration language changed.</summary>
        public bool RefreshLanguage()
        {
            if (_art == null || !Ready) return false;
            int language = Localisation.Language;
            if (language == _art.Language) return true;
            if (!_art.ReloadTitle(language, out ContentProblem problem))
            {
                Debug.LogError("TrackSelectScreen: the title table failed: " + problem, this);
                return false;
            }

            if (titleText != null) titleText.text = _art.TitleText ?? string.Empty;
            return true;
        }

        /// <summary>Builds the screen from the user's archive.  Safe to call once per scene.</summary>
        public bool SetUp(out ContentProblem problem)
        {
            Ready = false;
            if (screen == null) screen = transform as RectTransform;
            if (screen == null)
            {
                problem = new ContentProblem(ContentError.NotFound, "the track screen has no 320x200 rect");
                return false;
            }

            if (_backdrop == null || _title == null || _globeImage == null || _globe == null ||
                _rows == null || _rows.Length < TrackSelect.RowCount || titleText == null ||
                rowTexts == null || rowTexts.Length < TrackSelect.RowCount)
            {
                problem = new ContentProblem(ContentError.MissingEntry,
                    "the track screen's layers are not all assigned in the scene");
                return false;
            }

            for (int i = 0; i < TrackSelect.RowCount; i++)
            {
                if (_rows[i] != null && rowTexts[i] != null) continue;
                problem = new ContentProblem(ContentError.MissingEntry,
                    "the track screen's row " + (i + 1) + " is not assigned in the scene");
                return false;
            }

            _art = new TrackSelectArt();
            if (!_art.TryBuild(out problem)) return false;

            _backdrop.raycastTarget = false;
            _backdrop.preserveAspect = false;
            _backdrop.sprite = _art.Backdrop;
            Place(_backdrop, 0, 0, TrackSelect.ScreenWidth, TrackSelect.ScreenHeight);

            _title.raycastTarget = false;
            _title.preserveAspect = false;
            _title.sprite = _art.Title;
            Place(_title, TrackSelect.TitleX, TrackSelect.TitleY,
                  TrackSelect.TitleWidth, TrackSelect.TitleHeight);

            _globeImage.raycastTarget = false;
            _globeImage.texture = null;
            if (!_globe.SetUp(_art.Palette))
            {
                problem = new ContentProblem(ContentError.MissingEntry,
                    "the globe did not assemble: " + (_globe.Problem ?? "unknown"));
                return false;
            }

            _globeImage.texture = _globe.Texture;

            _pattern = MenuArt.Pattern(TrackSelect.RowWidth, TrackSelect.RowHeight);
            _rowMaterials = new Material[TrackSelect.RowCount];
            var shader = Shader.Find("Slipstream/Menu Dissolve");
            for (int i = 0; i < TrackSelect.RowCount; i++)
            {
                var row = _art.Rows[i];
                _rows[i].raycastTarget = false;
                _rows[i].preserveAspect = false;
                Place(_rows[i], row.X, row.Y, row.Width, row.Height);
                _rows[i].sprite = row.Normal;

                if (shader == null) continue;
                var material = new Material(shader)
                {
                    name = "track row " + (i + 1) + " (dissolve)",
                    hideFlags = HideFlags.DontSave,
                };
                material.SetTexture("_Pattern", _pattern);
                material.SetFloat("_Level", TrackSelect.DissolveOpaque);
                _rows[i].material = material;
                _rowMaterials[i] = material;
            }

            SetHoverPictures();
            PlaceLabels();

            Ready = true;
            Reset();
            problem = null;
            return true;
        }

        /// <summary>
        /// The title and the ten row names as TMP lines, in the boxes the original's stamping used: the
        /// label is centred in the bitmap at row <see cref="TrackSelect.LabelTop"/> (FUN_0005b9a4).
        /// </summary>
        void PlaceLabels()
        {
            var font = ScreenText.FontOf(TrackSelect.FontId);
            int glyph = font != null && font.Height > 0 ? font.Height : TrackSelect.TitleHeight;

            titleText.text = _art.TitleText ?? string.Empty;
            ScreenText.Place(titleText, 0f, TrackSelect.LabelTop, TrackSelect.TitleWidth - 1, glyph,
                             ScreenText.AlignCentre);

            for (int i = 0; i < rowTexts.Length && i < _art.Rows.Length; i++)
            {
                rowTexts[i].text = i < _art.RowLabels.Length ? _art.RowLabels[i] : string.Empty;
                ScreenText.Place(rowTexts[i], 0f, TrackSelect.LabelTop, _art.Rows[i].Width - 1, glyph,
                                 ScreenText.AlignCentre);
            }
        }

        static void Place(Image image, int x, int y, int width, int height) =>
            Place((RectTransform)image.transform, x, y, width, height);

        static void Place(RectTransform rect, int x, int y, int width, int height)
        {
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }

        /// <summary>Back to the first frame: nothing hovered, nothing chosen, the rows dark.</summary>
        public void Reset()
        {
            Phase = Stage.Appearing;
            Outcome = Result.None;
            ChosenRow = 0;
            HoveredRow = 0;
            Level = 0;
            DissolveLevel = 0;
            _dissolveClock = 0f;
            _dissolveStep = 0;

            SetHoverPictures();
            ApplyDissolve();
            if (_globe != null)
            {
                // 0x5b2c9: with no row hovered the pass draws the globe with the angles the globals still
                // hold - and the object turns by itself until a row is hovered
                _globe.Reset();
                _globe.Show(0, Level, 0f);
            }
        }

        public void SetVisible(bool visible)
        {
            if (_canvas == null) _canvas = GetComponent<Canvas>();
            if (_canvas != null) _canvas.enabled = visible;
            if (_globe != null) _globe.SetVisible(visible);
            Visible = visible;
            if (_highlight != null)
            {
                if (visible) RefreshHighlight();
                else _highlight.Hide();
            }
        }

        /// <summary>The pointer, mapped into the screen rect's own 320x200 pixels.</summary>
        public void Point(float x, float y)
        {
            if (Phase != Stage.Choosing) return;
            if (ChosenRow != 0) return;                     // 0x5b100: the list stops once a row is taken

            SetHoveredRow(TrackSelect.RowAt((int)x, (int)y));
        }

        /// <summary>
        /// Gamepad navigation: the ten rows in order, wrapping round.  Right/down moves on,
        /// left/up moves back; a locked row can be highlighted, the confirm gate still refuses it.
        /// </summary>
        public void Navigate(int dx, int dy)
        {
            if (!Ready || Phase != Stage.Choosing || ChosenRow != 0) return;
            bool forward = dy > 0 || (dy == 0 && dx > 0);
            bool backward = dy < 0 || (dy == 0 && dx < 0);
            if (!forward && !backward) return;

            int count = TrackSelect.RowCount;
            int current = HoveredRow;
            int next;
            if (current < 1 || current > count) next = backward ? count : 1;
            else next = forward ? (current % count) + 1 : ((current - 2 + count) % count) + 1;
            SetHoveredRow(next);
        }

        void SetHoveredRow(int row)
        {
            if (row == HoveredRow) return;

            HoveredRow = row;
            Level = 0;                                      // 0x5b128
            _globe?.BeginTurn();
            SetHoverPictures();
        }

        /// <summary>
        /// With a gamepad connected the list starts on row 1 once the rows are choosing, so the
        /// highlight is visible before any button is pressed.  True when it selected a row.
        /// </summary>
        public bool PreselectForGamepad()
        {
            if (!Ready || Phase != Stage.Choosing || ChosenRow != 0) return false;
            if (HoveredRow >= 1 && HoveredRow <= TrackSelect.RowCount) return false;
            SetHoveredRow(1);
            return true;
        }

        /// <summary>
        /// One frame of the screen's clock.  <paramref name="confirm"/> is the mouse button or Enter,
        /// <paramref name="cancel"/> is Escape (0x204f5(1) at 0x5b1xx sends a cancel).
        /// </summary>
        public void Tick(float deltaTime, bool confirm, bool cancel)
        {
            if (!Ready) return;

            switch (Phase)
            {
                case Stage.Appearing:
                    AdvanceDissolve(deltaTime);
                    _globe?.Show(0, Level, deltaTime);
                    break;

                case Stage.Choosing:
                    AdvanceLevel(deltaTime);

                    if (cancel)
                    {
                        Phase = Stage.Leaving;
                        _dissolveStep = 0;
                        _dissolveClock = 0f;
                        Outcome = Result.Cancelled;
                        return;
                    }

                    if (confirm && HoveredRow > 0 && IsRowAllowed(HoveredRow))
                    {
                        ChosenRow = HoveredRow;                 // 0x5b1bb
                        Outcome = Result.Confirmed;
                        Phase = Stage.Leaving;
                        _dissolveStep = 0;
                        _dissolveClock = 0f;
                        Level = TrackSelect.LevelTarget;
                        ApplyDissolve();
                        _globe?.Show(TrackSelect.TrackOf(ChosenRow), Level, deltaTime);
                        return;
                    }

                    _globe?.Show(TrackSelect.TrackOf(HoveredRow), Level, deltaTime);
                    break;

                case Stage.Leaving:
                    AdvanceDissolveOut(deltaTime);
                    break;
            }
        }

        void AdvanceLevel(float deltaTime)
        {
            Level = TrackSelect.AdvanceLevel(Level, deltaTime * 1000f);
        }

        void AdvanceDissolve(float deltaTime)
        {
            float seconds = 1f / ScreenHz;
            _dissolveClock += deltaTime;
            int steps = Mathf.FloorToInt(_dissolveClock / seconds);
            if (steps <= 0) return;

            _dissolveClock -= steps * seconds;
            _dissolveStep = Mathf.Min(_dissolveStep + steps, TrackSelect.DissolveFrames);
            DissolveLevel = TrackSelect.DissolveOpaque * _dissolveStep / TrackSelect.DissolveFrames;
            ApplyDissolve();

            if (_dissolveStep >= TrackSelect.DissolveFrames)
            {
                DissolveLevel = TrackSelect.DissolveOpaque;
                Phase = Stage.Choosing;
            }
        }

        void AdvanceDissolveOut(float deltaTime)
        {
            float seconds = 1f / ScreenHz;
            _dissolveClock += deltaTime;
            int steps = Mathf.FloorToInt(_dissolveClock / seconds);
            if (steps <= 0) return;

            _dissolveClock -= steps * seconds;
            _dissolveStep = Mathf.Min(_dissolveStep + steps, TrackSelect.DissolveFrames);
            DissolveLevel = TrackSelect.DissolveOpaque * (TrackSelect.DissolveFrames - _dissolveStep) /
                            TrackSelect.DissolveFrames;
            ApplyDissolve();

            if (_dissolveStep >= TrackSelect.DissolveFrames)
            {
                DissolveLevel = 0;
                ApplyDissolve();
                Phase = Stage.Finished;
            }
        }

        void ApplyDissolve()
        {
            ApplyDissolveToLabels();
            if (_rowMaterials == null) return;
            for (int i = 0; i < _rowMaterials.Length; i++)
            {
                if (_rowMaterials[i] == null) continue;
                // 0x5b313: the chosen row is drawn solid, the rest through the level
                _rowMaterials[i].SetFloat("_Level", i + 1 == ChosenRow
                    ? TrackSelect.DissolveOpaque
                    : DissolveLevel);
            }
        }

        /// <summary>
        /// The rows' text keeps pace with the chrome: the original stamps each name into the row's own
        /// bitmap (FUN_0005b9a4 at 0x5aeef), so the 16-bit dissolve takes text and button together.  A
        /// TMP line cannot go through that pattern blit, so it follows the same level as alpha - the
        /// chosen row stays solid (0x5b358), the rest fade with [0x5b35a].
        /// </summary>
        void ApplyDissolveToLabels()
        {
            if (titleText != null) titleText.color = new Color(1f, 1f, 1f, DissolveAlpha(DissolveLevel));
            if (rowTexts == null) return;
            for (int i = 0; i < rowTexts.Length; i++)
            {
                if (rowTexts[i] == null) continue;
                int level = i + 1 == ChosenRow ? TrackSelect.DissolveOpaque : DissolveLevel;
                rowTexts[i].color = new Color(1f, 1f, 1f, DissolveAlpha(level));
            }
        }

        static float DissolveAlpha(int level) =>
            TrackSelect.DissolveOpaque == 0 ? 1f : Mathf.Clamp01(level / (float)TrackSelect.DissolveOpaque);

        void SetHoverPictures()
        {
            if (_art == null || _art.Rows == null || _rows == null) return;
            for (int i = 0; i < _rows.Length && i < _art.Rows.Length; i++)
            {
                if (_rows[i] == null) continue;
                var row = _art.Rows[i];
                bool locked = IsRowLocked(i + 1);
                _rows[i].sprite = i + 1 == HoveredRow
                    ? (locked ? row.LockedHighlight : row.Highlight)
                    : (locked ? row.LockedNormal : row.Normal);
            }
            RefreshHighlight();
        }

        /// <summary>The amber box over the hovered row's bitmap, under the row's text.</summary>
        void RefreshHighlight()
        {
            if (_highlight == null) _highlight = new UiHighlightBox();
            if (!Ready || _art == null || _rows == null || HoveredRow < 1 ||
                HoveredRow > TrackSelect.RowCount || _rows[HoveredRow - 1] == null)
            {
                _highlight.Hide();
                return;
            }

            int index = HoveredRow - 1;
            var row = _art.Rows[index];
            var text = rowTexts != null && index < rowTexts.Length ? rowTexts[index] : null;
            _highlight.Show((RectTransform)_rows[index].transform, 0, 0, row.Width, row.Height,
                            text != null ? text.transform : null);
        }

        /// <summary>Maps a screen point into the 320x200 rect's top-left coordinates.</summary>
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
    }
}
