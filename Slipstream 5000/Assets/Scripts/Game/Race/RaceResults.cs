// The results screen the race ends on, transcribed from FUN_0005A820 (docs/formats/results.md).
//
// The original blits RACERES.SPR over the whole 320x200 screen, frames its title and its two
// buttons with FUN_00056137 - four one-pixel border lines in palette indices 0x25 (left), 0x2B
// (top) and 0x0A (bottom and right), the interior being the same picture's pixels clipped to the
// box (RACERES.SPR when hovered, RACERESD.SPR when not), the text centred inside in the current
// font with colour 0xFFFF, i.e. each glyph's own palette indices - and then prints one row per
// finishing place: the place "n." at x = 20, the racer's name at x = 40 and the clock at x = 240,
// one row every 13 pixels from y = 40, in RESULTSA.FNT for an AI driver (record +0x02 == 2) and
// RESULTSB.FNT for a human player.  The clock is MM'SS"hh (FUN_00017DB4's buffer with its two
// separators replaced).
//
// Input is the original's: the pointer (FUN_0005B84E over 0x5AD16) picks the hovered button, Enter
// (0x1C) or the left button (0x80) confirms it - row 1 is Replay, row 2 is Continue - and Escape
// (key 1) always means Continue.  Replay loops back into the race inside this screen; the port
// reloads the race scene instead, which is the same race from the same words.
//
// The screen is scene-authored: the Canvas, its 320x200 Screen, the two buttons with their frames
// and labels, the title and the ten rows of three labels are all in 20_Race.unity.  This component
// fills in the palette, the pictures' cropped interiors, the fonts, the strings and the hover
// state - nothing here creates a UI element.
using System;
using System.Collections.Generic;
using Slipstream.Content;
using Slipstream.Sim;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using DriverRecordTable = Slipstream.Sim.DriverRecordTable;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Race results")]
    public sealed class RaceResults : MonoBehaviour
    {
        public const string BackdropId = "raceres.spr";
        public const string DarkBackdropId = "raceresd.spr";
        public const string FontA = "resultsa.fnt";
        public const string FontB = "resultsb.fnt";

        /// <summary>The four border lines' palette indices (0x2CDBE from FUN_00056137).</summary>
        public const int EdgeLeftIndex = 0x25;
        public const int EdgeTopIndex = 0x2B;
        public const int EdgeDarkIndex = 0x0A;

        /// <summary>RESULTSA/B are 12x11 glyph cells.</summary>
        public const int GlyphHeight = 11;

        /// <summary>FUN_00056137 puts the text's first row four pixels below the box's top (0x561AF).</summary>
        public const int LabelTop = 4;

        public const int PictureWidth = 320;
        public const int PictureHeight = 200;

        /// <summary>One framed box: the title or a button (a Button when the box is clickable).</summary>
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

        /// <summary>One finishing place's three labels.</summary>
        [Serializable]
        public sealed class Row
        {
            public GameObject root;
            public TMP_Text rank;
            public TMP_Text name;
            public TMP_Text time;
        }

        [Tooltip("The 320x200 RectTransform the screen is measured in.")]
        [SerializeField] RectTransform screen;

        [Tooltip("The Canvas switched on while the race is over.")]
        [SerializeField] Canvas canvas;

        [Tooltip("The RACERES.SPR picture behind everything.")]
        [SerializeField] Image background;

        [Tooltip("The title box: (59,10)-(258,26) with TIT<n>.")]
        [SerializeField] Frame title;

        [Tooltip("Replay and Continue, in the hit table's order.")]
        [SerializeField] Frame[] buttons = new Frame[2];

        [Tooltip("One row per finishing place, in the original's 13-pixel steps from y = 40.")]
        [SerializeField] Row[] rows = new Row[10];

        [Tooltip("The audio source the announcement is played through (optional).")]
        [SerializeField] AudioSource voice;

        [Tooltip("Poll the pointer and keyboard while the screen is up (off in probe tests).")]
        [SerializeField] bool pollInput = true;

        /// <summary>FUN_0005A820's row 1: race again on the same track.</summary>
        public event Action ReplayRequested;

        /// <summary>FUN_0005A820's row 2 (or Escape): on to the best-lap update and the menu.</summary>
        public event Action ContinueRequested;

        public bool Ready { get; private set; }
        public string Problem { get; private set; }
        public bool IsOpen { get; private set; }

        /// <summary>The 1-based hovered button (1 Replay, 2 Continue), or 0 when none is hit.</summary>
        public int HoveredButton { get; private set; }

        /// <summary>The amber box over the hovered button's frame and under its label.</summary>
        public UiHighlightBox Highlight => _highlight;

        /// <summary>The rows currently shown, in finishing order.</summary>
        public IReadOnlyList<RaceResultsModel.Row> Rows { get; private set; } = new List<RaceResultsModel.Row>();

        /// <summary>The track the table belongs to (its title's tag).</summary>
        public int TrackId { get; private set; }

        /// <summary>The line the screen announces, as the original chooses it (0 EM28a ... 11 EM37).</summary>
        public int AnnouncementId { get; private set; } = -1;

        /// <summary>The sample played for the announcement, or null.</summary>
        public string AnnouncementSample { get; private set; }

        /// <summary>Poll the pointer and keyboard while the screen is up (off in probe tests).</summary>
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
        AudioClip _clip;
        UiHighlightBox _highlight;

        // ---------------------------------------------------------------- set-up

        /// <summary>For the scene builder and the tests.</summary>
        public void Configure(RectTransform screenRect, Image backdrop, Frame titleFrame, Frame[] buttonFrames,
                              Row[] rowList, AudioSource audio = null)
        {
            screen = screenRect;
            background = backdrop;
            title = titleFrame;
            buttons = buttonFrames ?? new Frame[2];
            rows = rowList ?? new Row[10];
            if (audio != null) voice = audio;
            if (canvas == null) canvas = GetComponent<Canvas>();
        }

        void Awake()
        {
            if (canvas == null) canvas = GetComponent<Canvas>();
            EnsureVoice();
            if (!Ready) SetUp();
            if (!IsOpen) SetCanvasVisible(false);
        }

        /// <summary>One 2D voice for the announcement: the scene's AudioSource, or one added here.</summary>
        AudioSource EnsureVoice()
        {
            if (voice == null) voice = GetComponent<AudioSource>();
            if (voice == null) voice = gameObject.AddComponent<AudioSource>();
            voice.playOnAwake = false;
            voice.spatialBlend = 0f;
            voice.dopplerLevel = 0f;
            voice.bypassReverbZones = true;
            voice.loop = false;
            return voice;
        }

        void OnDisable() => SetCanvasVisible(false);

        void OnDestroy()
        {
            if (_clip != null) Destroy(_clip);
            if (_bright != null) Destroy(_bright);
            if (_dim != null) Destroy(_dim);
        }

        /// <summary>Loads the pictures and the palette, dresses the frames and validates the scene.</summary>
        public bool SetUp()
        {
            Ready = false;
            Problem = null;
            if (canvas == null) canvas = GetComponent<Canvas>();
            if (screen == null || background == null || title == null || buttons == null ||
                buttons.Length < 2 || rows == null || rows.Length < 1)
            {
                Problem = "the results screen's screen, backdrop, title, two buttons and rows have to be assigned";
                Debug.LogError("RaceResults: " + Problem, this);
                return false;
            }

            if (!LoadPictures()) return false;
            ResolveColours();
            Dress();

            // 0x5A92B selects RESULTSA.FNT before the framed boxes, so the title and button
            // labels use the same font as the AI rows (0x5AD12).
            TMP_FontAsset uiFont = ScreenFonts.Build(FontA, BackdropId);
            if (title.label != null)
            {
                if (uiFont != null) title.label.font = uiFont;
                ScreenText.Place(title.label, 0f, LabelTop,
                    RaceResultsModel.TitleRect[2] - RaceResultsModel.TitleRect[0], GlyphHeight,
                    ScreenText.AlignCentre);
            }

            for (int i = 0; i < 2; i++)
            {
                var frame = buttons[i];
                if (frame == null || frame.label == null)
                {
                    Problem = "results button " + (i + 1) + " has no label";
                    Debug.LogError("RaceResults: " + Problem, this);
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

                int[] rect = RaceResultsModel.ButtonRects[i];
                if (uiFont != null) frame.label.font = uiFont;
                ScreenText.Place(frame.label, 0f, LabelTop, rect[2] - rect[0], GlyphHeight,
                                 ScreenText.AlignCentre);
            }

            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                if (row == null) continue;
                if (row.rank != null)
                    ScreenText.Place(row.rank, RaceResultsModel.RankColumn, 0f, RaceResultsModel.TimeColumn - 1,
                                     GlyphHeight, ScreenText.AlignLeft);
                if (row.name != null)
                    ScreenText.Place(row.name, RaceResultsModel.NameColumn, 0f, RaceResultsModel.TimeColumn - 1,
                                     GlyphHeight, ScreenText.AlignLeft);
                if (row.time != null)
                    ScreenText.Place(row.time, RaceResultsModel.TimeColumn, 0f, PictureWidth - 1,
                                     GlyphHeight, ScreenText.AlignLeft);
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
                Problem = "the results backdrop " + BackdropId + " is not in the archive";
                Debug.LogError("RaceResults: " + Problem, this);
                return false;
            }
            _palette = bright.Palette;
            if (_palette == null)
            {
                Problem = BackdropId + " carries no palette";
                Debug.LogError("RaceResults: " + Problem, this);
                return false;
            }

            _bright = SpriteTexture.Build(bright, _palette, BackdropId);
            background.sprite = SpriteTexture.ToSprite(_bright, BackdropId);

            Texture2D dim = _bright;
            if (TryPicture(DarkBackdropId, out SpriteFile dark))
                dim = SpriteTexture.Build(dark, _palette, DarkBackdropId);
            else
                Debug.LogWarning("RaceResults: " + DarkBackdropId + " is not in the archive - the frames " +
                                 "keep the bright interior", this);
            _dim = dim;

            // the frame interiors are the picture's own pixels, clipped to the box: FUN_00056137 blits
            // RACERES (hovered) or RACERESD (not) at (0,0) inside the clip
            _titleBody = Crop(_dim, RaceResultsModel.TitleRect, "results title");
            _bodyBright = new Sprite[2];
            _bodyDim = new Sprite[2];
            for (int i = 0; i < 2; i++)
            {
                _bodyBright[i] = Crop(_bright, RaceResultsModel.ButtonRects[i], "results button " + (i + 1));
                _bodyDim[i] = Crop(_dim, RaceResultsModel.ButtonRects[i], "results button " + (i + 1) + " dim");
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

        /// <summary>
        /// The interior of a frame box as the sprite FUN_00056137's clipped blit shows: the picture's
        /// pixels at the same screen coordinates, one pixel in from each border line.
        /// </summary>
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
            for (int i = 0; i < buttons.Length && i < 2; i++) Dress(buttons[i]);
        }

        void Dress(Frame frame)
        {
            if (frame == null) return;
            if (frame.edgeLeft != null) frame.edgeLeft.color = _edgeLeft;
            if (frame.edgeTop != null) frame.edgeTop.color = _edgeTop;
            if (frame.edgeBottom != null) frame.edgeBottom.color = _edgeDark;
            if (frame.edgeRight != null) frame.edgeRight.color = _edgeDark;
            if (frame.label != null) frame.label.color = Color.white;   // colour 0xFFFF: the glyph's own ink
        }

        // ---------------------------------------------------------------- showing

        /// <summary>
        /// Fills the screen with the race's standings and shows it (FUN_0005A820 from 0x5A888 on).
        /// <paramref name="announce"/> is the one-player flag: a split-screen race ([0x543F4] == 1)
        /// announces nothing.
        /// </summary>
        public void Show(int trackId, DriverRecordTable drivers, bool announce = true)
        {
            if (!Ready && !SetUp()) return;

            TrackId = trackId;
            var list = RaceResultsModel.Rows(drivers);
            Rows = list;

            RefreshStrings();
            Dress();
            FillRows(list);
            Announce(list, drivers, announce);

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
            if (voice != null) voice.Stop();
        }

        void SetCanvasVisible(bool visible)
        {
            if (canvas == null) canvas = GetComponent<Canvas>();
            if (canvas != null) canvas.enabled = visible;
        }

        /// <summary>The title and the two button labels, from RACERES.ST&lt;lang&gt;.</summary>
        public void RefreshStrings()
        {
            StringTableFile table = null;
            Localisation.TryReadTable(RaceResultsModel.TableStem, out table, out _);

            if (title != null && title.label != null)
            {
                string text = table != null ? table.Get(RaceResultsModel.TitleTag(TrackId)) : null;
                title.label.text = string.IsNullOrEmpty(text)
                    ? RaceResultsModel.TitleFallback(TrackId) : text;
            }

            for (int i = 0; i < 2 && buttons != null && i < buttons.Length; i++)
            {
                var label = buttons[i]?.label;
                if (label == null) continue;
                string text = table != null ? table.Get(RaceResultsModel.ButtonTags[i]) : null;
                label.text = string.IsNullOrEmpty(text) ? RaceResultsModel.FallbackButtons[i] : text;
            }
        }

        /// <summary>Puts the rows' three strings in place and picks each row's font.</summary>
        void FillRows(List<RaceResultsModel.Row> list)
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
                // 0x5aaea: slot +0x02 == 2 (an AI driver) keeps RESULTSA; the human players
                // (slots 0 and 1) switch to RESULTSB.
                var font = !entry.Ai && fontB != null ? fontB : fontA;
                SetLabel(row.rank, RaceResultsModel.RankLabel(entry.Rank), font);
                SetLabel(row.name, entry.Name, font);
                SetLabel(row.time, entry.Time, font);
            }
        }

        static void SetLabel(TMP_Text label, string text, TMP_FontAsset font)
        {
            if (label == null) return;
            if (font != null) label.font = font;
            label.color = Color.white;
            label.text = text ?? "";
        }

        /// <summary>
        /// The announcement (0x5A891..0x5A8FF): comment bank 1's line for the player's finishing
        /// place, and WIN.HMP / LOSE.HMP by whether that place is on the podium.
        /// </summary>
        void Announce(List<RaceResultsModel.Row> list, DriverRecordTable drivers, bool announce)
        {
            AnnouncementId = -1;
            AnnouncementSample = null;

            int rank = RaceResultsModel.PlayerRank(drivers);
            if (rank <= 0 && list.Count > 0)
            {
                // no record carries the player's slot: fall back to the top row's place so the
                // screen still says something true about the table it is showing
                rank = list[0].Rank;
            }

            if (announce)
            {
                int random = UnityEngine.Random.Range(0, 2);      // FUN_000242C0(2)
                AnnouncementId = RaceResultsModel.AnnounceId(rank, random);
                AnnouncementSample = RaceResultsModel.AnnounceSample(AnnouncementId);
                PlaySample(AnnouncementSample);
            }

            var bootstrap = GameBootstrap.Instance != null ? GameBootstrap.Instance
                                                           : FindFirstObjectByType<GameBootstrap>();
            if (bootstrap != null && bootstrap.Music != null)
                bootstrap.Music.Play(RaceResultsModel.MusicFor(rank >= 1 && rank <= 3));
        }

        /// <summary>Plays an archive .SMP once at full volume, the way FUN_000530B8's voice does.</summary>
        void PlaySample(string sampleId)
        {
            if (string.IsNullOrEmpty(sampleId)) return;
            if (!ConfigurationSettings.EnsureLoaded().speech) return;   // FUN_00011184's Speech gate
            if (!ContentRuntime.Ready && !ContentPreview.EnsureStarted(null)) return;
            var audio = EnsureVoice();

            ContentId id;
            if (!ContentId.TryParse(sampleId, out id)) return;
            byte[] bytes;
            ContentProblem problem;
            if (!ContentRuntime.Store.TryRead(id, out bytes, out problem))
            {
                Debug.LogWarning("RaceResults: " + problem + " on " + id.FileName, this);
                return;
            }
            var parsed = SoundSample.Parse(bytes, id.FileName);
            if (!parsed.Ok)
            {
                Debug.LogWarning("RaceResults: " + parsed.Problem + " on " + id.FileName, this);
                return;
            }

            if (_clip != null) Destroy(_clip);
            _clip = SoundClip.Build(parsed.Value, id.FileName);
            if (_clip == null) return;
            audio.Stop();
            audio.clip = _clip;
            audio.loop = false;
            audio.pitch = 1f;
            audio.volume = 1f;
            audio.Play();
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

            // key 1 (Escape) is consumed first and always means Continue (0x5AB28); East is that key
            if (GamepadUi.BackButtonPressed() ||
                (keyboard != null && keyboard.escapeKey.wasPressedThisFrame))
            {
                ConfirmButton(2);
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

        /// <summary>The pointer at (x, y): FUN_0005B84E's inclusive hit test over 0x5AD16.</summary>
        public void Point(float x, float y)
        {
            if (!Ready) return;
            int found = RacePauseMenu.RowAt(RaceResultsModel.ButtonRects, x, y);
            if (found == HoveredButton) return;
            HoveredButton = found;
            RefreshHover();
        }

        /// <summary>Swaps the button interiors: RACERES when hovered, RACERESD when not.</summary>
        public void RefreshHover()
        {
            if (title != null && title.body != null && _titleBody != null) title.body.sprite = _titleBody;
            for (int i = 0; i < 2 && buttons != null && i < buttons.Length; i++)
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
        /// Gamepad navigation of Replay and Continue, wrapping round.  Right/down moves on, left/up
        /// moves back.
        /// </summary>
        public void Navigate(int dx, int dy)
        {
            if (!Ready) return;
            bool forward = dy > 0 || (dy == 0 && dx > 0);
            bool backward = dy < 0 || (dy == 0 && dx < 0);
            if (!forward && !backward) return;

            int count = 2;
            int current = HoveredButton;
            int next;
            if (current < 1 || current > count) next = backward ? count : 1;
            else next = forward ? (current % count) + 1 : ((current - 2 + count) % count) + 1;
            if (next == HoveredButton) return;
            HoveredButton = next;
            RefreshHover();
        }

        /// <summary>
        /// With a gamepad connected the screen starts on Replay, so the highlight is visible before
        /// any button is pressed.  True when it selected a button.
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
            if (!Ready || !IsOpen || HoveredButton < 1 || HoveredButton > 2 || buttons == null ||
                HoveredButton > buttons.Length)
            {
                _highlight.Hide();
                return;
            }

            int index = HoveredButton - 1;
            var frame = buttons[index];
            var parent = FrameRoot(frame);
            if (parent == null)
            {
                _highlight.Hide();
                return;
            }

            int[] rect = RaceResultsModel.ButtonRects[index];
            _highlight.Show((RectTransform)parent, 0, 0, rect[2] - rect[0] + 1, rect[3] - rect[1] + 1,
                            frame.label != null ? frame.label.transform : null);
        }

        static Transform FrameRoot(Frame frame) =>
            frame == null ? null :
            frame.button != null ? frame.button.transform :
            frame.body != null ? frame.body.transform.parent : null;

        /// <summary>
        /// Enter or the left button with a hovered row (0x5AB41..0x5AB61): the row is confirmed and
        /// row 1 is Replay while row 2 is Continue - EAX = (hovered - 1) XOR 1, so a hit on nothing
        /// stays on the screen.
        /// </summary>
        public void ConfirmHovered()
        {
            if (!Ready || HoveredButton <= 0) return;
            int index = HoveredButton - 1;
            var button = buttons != null && index < buttons.Length ? buttons[index]?.button : null;
            if (button != null) button.onClick.Invoke();
            else ConfirmButton(HoveredButton);
        }

        /// <summary>Confirms a 1-based button (a Button click or a probe): 1 Replay, 2 Continue.</summary>
        public void ConfirmButton(int hit)
        {
            if (!Ready) return;
            switch (hit)
            {
                case 1: ReplayRequested?.Invoke(); return;
                case 2: ContinueRequested?.Invoke(); return;
            }
        }
    }
}

