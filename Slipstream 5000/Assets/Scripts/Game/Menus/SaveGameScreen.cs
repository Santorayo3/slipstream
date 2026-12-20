// The Saved Game screen (FUN_00053318 load / FUN_00053536 save) and its name entry
// (FUN_000536e2), transcribed from the original's disassembly and p-code
// (docs/formats/save-game.md).
//
// The screen is the same in both modes: RES_GAME.SPR fills 320x200, six slot numbers are
// slices of RES_G<group><slot>.SPR (groups 0..7, the animation timer stepping them one frame
// at a time), six RES_GL<slot>.SPR highlights, SMALL.FNT ink 0xF0 for CHSE/CHS1/ENTR/LOAD/
// NOGA/CANC and ink 0xFF for the typed name and its caret.  RESGAMEZ.ZON answers the hovered
// zone: 1..6 the slots, 7 Cancel, 129..134 the six small towers (the no-file load screen uses
// them only to toggle the slot numbers' animation).
//
// All objects are scene-authored in 11_Menus.unity; this component only loads the pictures,
// places the lines at the original's coordinates and runs the hover, name-entry and animation
// state.
using System;
using System.Collections.Generic;
using System.Text;
using Slipstream.Content;
using Slipstream.Sim;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Saved Game screen")]
    public sealed class SaveGameScreen : MonoBehaviour
    {
        public const string TableStem = "saved";
        public const string BackdropId = "res_game.spr";
        public const string ZoneMapId = "resgamez.zon";
        public const string FontId = "small.fnt";

        public const int PictureWidth = 320;
        public const int PictureHeight = 200;
        public const int SlotCount = 6;
        public const int FrameCount = 8;
        public const int StartFrame = 8;
        public const int AnimationMs = 0x3C;
        public const int BlinkMs = 1000;
        public const int PromptMaxLines = 2;

        public const int PromptTop = 0x36;
        public const int PromptBottom = 0x4F;
        public const int SlotNameTop = 0x40;
        public const int CancelTop = 0x5F;
        public const int EntryPromptTop = 0x39;
        public const int EntryTextLeft = 0x6A;
        public const int EntryTextTop = 0x44;
        public const int EntryBoxLeft = 0x63;
        public const int EntryBoxRight = 0xD8;
        public const int EntryMaxWidth = 0x64;
        public const int EntryMaxChars = 0x1F;
        public const int CaretHeight = 9;

        public const int InkIndex = 0xF0;
        public const int EntryInkIndex = 0xFF;

        public const int CancelZone = 7;
        public const int TowerZoneFirst = 0x81;
        public const int TowerZoneLast = 0x86;

        public const string LoadPromptTag = "CHSE";
        public const string SavePromptTag = "CHS1";
        public const string EntryPromptTag = "ENTR";
        public const string LoadingTag = "LOAD";
        public const string NoGamesTag = "NOGA";
        public const string CancelTag = "CANC";

        public const string LoadPromptFallback = "Select A Saved Game";
        public const string SavePromptFallback = "Select Slot To Save To";
        public const string EntryPromptFallback = "Enter Name For Game";
        public const string LoadingFallback = "Loading...";
        public const string NoGamesFallback = "You Haven't Saved\rAny Games Yet";
        public const string CancelFallback = "Cancel";

        /// <summary>The six RES_G&lt;group&gt;&lt;slot&gt;.SPR placement rectangles {x, y, w, h}.</summary>
        public static readonly int[][] SlotRects =
        {
            new[] { 230, 110, 19, 45 },
            new[] { 67, 110, 21, 46 },
            new[] { 255, 106, 25, 54 },
            new[] { 37, 106, 24, 54 },
            new[] { 290, 100, 30, 68 },
            new[] { 0, 101, 27, 67 },
        };

        /// <summary>The six RES_GL&lt;slot&gt;.SPR highlight rectangles {x, y, w, h}.</summary>
        public static readonly int[][] HighlightRects =
        {
            new[] { 236, 100, 3, 10 },
            new[] { 73, 99, 5, 11 },
            new[] { 263, 90, 7, 14 },
            new[] { 44, 90, 8, 14 },
            new[] { 303, 73, 13, 22 },
            new[] { 2, 75, 11, 20 },
        };

        public enum Mode
        {
            Load,
            Save,
        }

        public enum Phase
        {
            Idle,
            NameEntry,
            Loading,
        }

        /// <summary>
        /// The name a slot's entry opens with: "Save" + the slot number (1..6).  The original's
        /// entry starts empty; this default lets the gamepad save with one select press.
        /// </summary>
        public const string DefaultNamePrefix = "Save";

        [SerializeField] RectTransform screen;
        [SerializeField] Canvas canvas;
        [SerializeField] Image background;
        [SerializeField] Image[] slotNumbers = new Image[SlotCount];
        [SerializeField] Image[] highlights = new Image[SlotCount];
        [SerializeField] TMP_Text[] promptLines = new TMP_Text[PromptMaxLines];
        [SerializeField] TMP_Text slotName;
        [SerializeField] TMP_Text cancelLabel;
        [SerializeField] TMP_Text[] entryPromptLines = new TMP_Text[PromptMaxLines];
        [SerializeField] TMP_Text entryName;
        [SerializeField] Image caret;
        [SerializeField] bool pollInput = true;

        public event Action<SaveGamePayload> Loaded;
        public event Action Saved;
        public event Action Cancelled;

        public bool Ready { get; private set; }
        public string Problem { get; private set; }
        public bool IsOpen { get; private set; }
        public bool HasSaveFile { get; private set; }
        public Mode ScreenMode => _mode;
        public Phase CurrentPhase => _phase;
        public int HoveredZone => _hoveredZone;
        public ChampionshipSeries Series => _series;
        public SaveGameFile File => _file;
        public string NameText => _typedName;
        public int Cursor => _cursor;
        public bool CaretOn => _caretOn;
        public bool LastSaveOk { get; private set; }

        public bool PollInput
        {
            get => pollInput;
            set => pollInput = value;
        }

        /// <summary>The amber box over the hovered slot or Cancel (built on demand).</summary>
        public UiHighlightBox Highlight => _highlight;

        public string SlotNameText(int slot) =>
            slot >= 0 && slot < SlotCount && _slotNames != null && slot < _slotNames.Length
                ? _slotNames[slot] : SaveGameFile.UnusedSlotText;

        public int SlotFrame(int slot) => slot >= 0 && slot < SlotCount ? _current[slot] : 0;
        public int SlotTarget(int slot) => slot >= 0 && slot < SlotCount ? _target[slot] : 0;
        public int TimerMs => _timerMs;

        Mode _mode = Mode.Load;
        Phase _phase = Phase.Idle;
        PaletteFile _palette;
        ZoneMap _zoneMap;
        FontFile _font;
        TMP_FontAsset _fontAsset;
        StringTableFile _strings;
        Color32 _ink, _entryInk;

        Texture2D _backgroundTexture;
        readonly Texture2D[] _highlightTextures = new Texture2D[SlotCount];
        readonly Texture2D[][] _frameTextures = new Texture2D[FrameCount][];
        readonly Sprite[] _highlightSprites = new Sprite[SlotCount];
        readonly Sprite[][] _frameSprites = new Sprite[FrameCount][];

        readonly int[] _current = new int[SlotCount];
        readonly int[] _target = new int[SlotCount];
        int _timerMs = AnimationMs;
        double _clockMs;
        int _blinkTimerMs = BlinkMs;
        int _slotIndex;
        int _cursor;
        bool _caretOn;
        string _typedName = "";
        int _hoveredZone;
        int _openedFrame = -1;
        UiHighlightBox _highlight;
        bool _hasMouse;
        Vector2 _lastMouse;

        SaveGameFile _file;
        string[] _slotNames = new string[SlotCount];
        ChampionshipSeries _series;
        SaveGamePayload _pendingPayload;

        public void Configure(RectTransform screenRect, Image backdrop, Image[] slotImages, Image[] highlightImages,
                              TMP_Text[] promptLabels, TMP_Text slotLabel, TMP_Text cancelText,
                              TMP_Text[] entryPromptLabels, TMP_Text entryNameLabel, Image caretImage)
        {
            screen = screenRect;
            background = backdrop;
            slotNumbers = slotImages ?? new Image[SlotCount];
            highlights = highlightImages ?? new Image[SlotCount];
            promptLines = promptLabels ?? new TMP_Text[PromptMaxLines];
            slotName = slotLabel;
            cancelLabel = cancelText;
            entryPromptLines = entryPromptLabels ?? new TMP_Text[PromptMaxLines];
            entryName = entryNameLabel;
            caret = caretImage;
            if (canvas == null) canvas = GetComponent<Canvas>();
        }

        void Awake()
        {
            if (canvas == null) canvas = GetComponent<Canvas>();
            if (!Ready) SetUp();
            if (!IsOpen) SetCanvasVisible(false);
        }

        void OnEnable()
        {
            ConfigurationSettings.Changed -= RefreshStrings;
            ConfigurationSettings.Changed += RefreshStrings;
        }

        void OnDisable()
        {
            UnhookText();
            ConfigurationSettings.Changed -= RefreshStrings;
            SetCanvasVisible(false);
        }

        void OnDestroy()
        {
            UnhookText();
            ConfigurationSettings.Changed -= RefreshStrings;
            if (_backgroundTexture != null) Destroy(_backgroundTexture);
            for (int i = 0; i < SlotCount; i++)
                if (_highlightTextures[i] != null) Destroy(_highlightTextures[i]);
            for (int g = 0; g < FrameCount; g++)
            {
                if (_frameTextures[g] == null) continue;
                for (int s = 0; s < SlotCount; s++)
                    if (_frameTextures[g][s] != null) Destroy(_frameTextures[g][s]);
            }
        }

        public bool SetUp()
        {
            Ready = false;
            Problem = null;
            if (canvas == null) canvas = GetComponent<Canvas>();
            if (screen == null || background == null || slotNumbers == null || slotNumbers.Length < SlotCount ||
                highlights == null || highlights.Length < SlotCount ||
                promptLines == null || promptLines.Length < PromptMaxLines ||
                slotName == null || cancelLabel == null ||
                entryPromptLines == null || entryPromptLines.Length < PromptMaxLines ||
                entryName == null || caret == null)
            {
                Problem = "the saved-game screen's screen, backdrop, six slots, six highlights, prompt, " +
                          "slot name, cancel, name-entry labels and caret have to be assigned";
                Debug.LogError("SaveGameScreen: " + Problem, this);
                return false;
            }

            if (!LoadPictures()) return false;
            _ink = HudContent.Colour(_palette, InkIndex, new Color32(36, 105, 28, 255));
            _entryInk = HudContent.Colour(_palette, EntryInkIndex, new Color32(255, 255, 255, 255));
            _fontAsset = ScreenFonts.Build(FontId, null);
            if (_fontAsset == null)
            {
                Problem = FontId + " could not be built for the saved-game screen";
                Debug.LogError("SaveGameScreen: " + Problem, this);
                return false;
            }

            Dress();
            ResetAnimation();
            Ready = true;
            RefreshStrings();
            return true;
        }

        bool LoadPictures()
        {
            if (!ContentRuntime.Ready && !ContentPreview.EnsureStarted(null)) return false;

            if (!TryPicture(BackdropId, out var game) || game.Palette == null)
            {
                Problem = "the saved-game backdrop " + BackdropId + " (with its palette) is not in the archive";
                Debug.LogError("SaveGameScreen: " + Problem, this);
                return false;
            }
            _palette = game.Palette;
            _backgroundTexture = SpriteTexture.Build(game, _palette, BackdropId);
            background.sprite = SpriteTexture.ToSprite(_backgroundTexture, BackdropId);

            for (int s = 0; s < SlotCount; s++)
            {
                string id = "res_gl" + (s + 1) + ".spr";
                if (!TryPicture(id, out var highlight))
                {
                    Problem = id + " is not in the archive";
                    Debug.LogError("SaveGameScreen: " + Problem, this);
                    return false;
                }
                _highlightTextures[s] = SpriteTexture.Build(highlight, _palette, id);
                _highlightSprites[s] = SpriteTexture.ToSprite(_highlightTextures[s], id);
                highlights[s].sprite = _highlightSprites[s];
                PlaceImage(highlights[s], HighlightRects[s]);
                highlights[s].enabled = false;
            }

            for (int g = 0; g < FrameCount; g++)
            {
                _frameTextures[g] = new Texture2D[SlotCount];
                _frameSprites[g] = new Sprite[SlotCount];
                for (int s = 0; s < SlotCount; s++)
                {
                    string id = "res_g" + g + (s + 1) + ".spr";
                    if (!TryPicture(id, out var frame))
                    {
                        Problem = id + " is not in the archive";
                        Debug.LogError("SaveGameScreen: " + Problem, this);
                        return false;
                    }
                    _frameTextures[g][s] = SpriteTexture.Build(frame, _palette, id);
                    _frameSprites[g][s] = SpriteTexture.ToSprite(_frameTextures[g][s], id);
                    if (g == 0)
                    {
                        slotNumbers[s].sprite = _frameSprites[0][s];
                        PlaceImage(slotNumbers[s], new[] { frame.DefaultX, frame.DefaultY, frame.Width, frame.Height });
                    }
                }
            }

            if (!MenuArt.TryRead(ZoneMapId, out byte[] zoneBytes, out _))
            {
                Problem = ZoneMapId + " is not in the archive";
                Debug.LogError("SaveGameScreen: " + Problem, this);
                return false;
            }
            var zones = ZoneMap.Parse(zoneBytes, ZoneMapId);
            if (!zones.Ok)
            {
                Problem = ZoneMapId + " could not be decoded: " + zones.Problem;
                Debug.LogError("SaveGameScreen: " + Problem, this);
                return false;
            }
            _zoneMap = zones.Value;

            _font = ScreenText.FontOf(FontId);
            if (_font == null)
            {
                Problem = FontId + " is not in the archive";
                Debug.LogError("SaveGameScreen: " + Problem, this);
                return false;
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

        static void PlaceImage(Image image, int[] rect)
        {
            if (image == null || rect == null || rect.Length < 4) return;
            var rt = image.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(rect[0], -rect[1]);
            rt.sizeDelta = new Vector2(rect[2], rect[3]);
            image.raycastTarget = false;
        }

        void Dress()
        {
            for (int i = 0; i < promptLines.Length; i++) DressLabel(promptLines[i], _ink);
            DressLabel(slotName, _ink);
            DressLabel(cancelLabel, _ink);
            for (int i = 0; i < entryPromptLines.Length; i++) DressLabel(entryPromptLines[i], _ink);
            DressLabel(entryName, _entryInk);
            if (caret != null) caret.color = _entryInk;
        }

        void DressLabel(TMP_Text label, Color32 colour)
        {
            if (label == null) return;
            label.font = _fontAsset;
            label.color = colour;
            label.raycastTarget = false;
        }

        void SetCanvasVisible(bool visible)
        {
            if (canvas == null) canvas = GetComponent<Canvas>();
            if (canvas != null) canvas.enabled = visible;
        }

        // ---------------------------------------------------------------- showing

        void ReloadFiles()
        {
            _file = SaveGameFile.Load();
            HasSaveFile = _file != null && _file.Valid;
            _slotNames = new string[SlotCount];
            for (int i = 0; i < SlotCount; i++)
                _slotNames[i] = HasSaveFile ? SaveGameFile.SlotDisplayName(_file.Slots[i])
                                            : SaveGameFile.UnusedSlotText;
        }

        void ResetAnimation()
        {
            for (int i = 0; i < SlotCount; i++)
            {
                _current[i] = StartFrame;
                _target[i] = StartFrame;
            }
            _timerMs = AnimationMs;
            _clockMs = 0;
            if (Ready) RefreshSlots();
        }

        /// <summary>FUN_00053318: the six-slot load screen.</summary>
        public bool ShowLoad()
        {
            if (!Ready && !SetUp()) return false;
            _mode = Mode.Load;
            _series = null;
            ReloadFiles();
            return ShowCommon();
        }

        /// <summary>FUN_00053536: the six-slot save screen, writing the series on confirm.</summary>
        public bool ShowSave(ChampionshipSeries series)
        {
            if (!Ready && !SetUp()) return false;
            _mode = Mode.Save;
            _series = series;
            ReloadFiles();
            return ShowCommon();
        }

        bool ShowCommon()
        {
            _phase = Phase.Idle;
            _typedName = "";
            _cursor = 0;
            _caretOn = false;
            _blinkTimerMs = BlinkMs;
            _hoveredZone = 0;
            _pendingPayload = null;
            UnhookText();
            ResetAnimation();
            _openedFrame = Time.frameCount;
            _hasMouse = false;
            IsOpen = true;
            SetCanvasVisible(true);
            RefreshStrings();
            return true;
        }

        public void Close()
        {
            UnhookText();
            IsOpen = false;
            _phase = Phase.Idle;
            _typedName = "";
            _cursor = 0;
            _caretOn = false;
            _pendingPayload = null;
            if (caret != null) caret.enabled = false;
            if (_highlight != null) _highlight.Hide();
            SetCanvasVisible(false);
        }

        // ---------------------------------------------------------------- strings and drawing

        public void RefreshStrings()
        {
            if (!Ready) return;
            Localisation.TryReadTable(TableStem, out _strings, out _);
            Refresh();
        }

        string Resolve(string tag, string fallback)
        {
            string text = _strings != null ? _strings.Get(tag) : null;
            return string.IsNullOrEmpty(text) ? fallback : text;
        }

        static List<string> SplitLines(string text)
        {
            var lines = new List<string>();
            var line = new StringBuilder();
            if (text != null)
            {
                foreach (char c in text)
                {
                    if (c == '\r')
                    {
                        lines.Add(line.ToString());
                        line.Length = 0;
                    }
                    else if (c != '\n')
                    {
                        line.Append(c);
                    }
                }
            }
            lines.Add(line.ToString());
            return lines;
        }

        void ShowBlockLines(TMP_Text[] labels, List<string> lines, int top, int bottom)
        {
            HideLines(labels);
            if (labels == null || lines == null || lines.Count == 0) return;
            int glyph = _font.Height;
            int pitch = _font.Height + 1;
            int start = VehicleView.BlockTop(_font, lines.Count, top, bottom);
            int count = Mathf.Min(lines.Count, labels.Length);
            for (int i = 0; i < count; i++)
            {
                var label = labels[i];
                if (label == null) continue;
                label.gameObject.SetActive(true);
                label.text = lines[i];
                ScreenText.Place(label, 0f, start + i * pitch, PictureWidth - 1, glyph, ScreenText.AlignCentre);
            }
        }

        void ShowEntryPrompt(List<string> lines)
        {
            HideLines(entryPromptLines);
            if (entryPromptLines == null || lines == null) return;
            int glyph = _font.Height;
            int pitch = _font.Height + 1;
            int count = Mathf.Min(lines.Count, entryPromptLines.Length);
            for (int i = 0; i < count; i++)
            {
                var label = entryPromptLines[i];
                if (label == null) continue;
                label.gameObject.SetActive(true);
                label.text = lines[i];
                ScreenText.Place(label, 0f, EntryPromptTop + i * pitch, PictureWidth - 1, glyph,
                    ScreenText.AlignCentre);
            }
        }

        static void HideLines(TMP_Text[] labels)
        {
            if (labels == null) return;
            for (int i = 0; i < labels.Length; i++)
                if (labels[i] != null) labels[i].gameObject.SetActive(false);
        }

        /// <summary>Redraws the screen from the current phase, hover and strings.</summary>
        public void Refresh()
        {
            if (!Ready) return;

            HideLines(promptLines);
            HideLines(entryPromptLines);
            if (slotName != null) slotName.gameObject.SetActive(false);
            if (entryName != null) entryName.gameObject.SetActive(false);
            if (caret != null) caret.enabled = false;
            for (int i = 0; i < highlights.Length; i++)
                if (highlights[i] != null) highlights[i].enabled = false;

            if (cancelLabel != null)
            {
                cancelLabel.gameObject.SetActive(true);
                cancelLabel.text = Resolve(CancelTag, CancelFallback);
                ScreenText.Place(cancelLabel, 0f, CancelTop, PictureWidth - 1, _font.Height,
                    ScreenText.AlignCentre);
            }

            int highlightSlot = 0;
            switch (_phase)
            {
                case Phase.Idle:
                    if (_mode == Mode.Load)
                    {
                        if (!HasSaveFile)
                        {
                            ShowBlockLines(promptLines, SplitLines(Resolve(NoGamesTag, NoGamesFallback)),
                                PromptTop, PromptBottom);
                        }
                        else if (_hoveredZone >= 1 && _hoveredZone <= SlotCount)
                        {
                            ShowSlotName(_hoveredZone - 1);
                            highlightSlot = _hoveredZone;
                        }
                        else
                        {
                            ShowBlockLines(promptLines, SplitLines(Resolve(LoadPromptTag, LoadPromptFallback)),
                                PromptTop, PromptBottom);
                        }
                    }
                    else if (_hoveredZone >= 1 && _hoveredZone <= SlotCount)
                    {
                        ShowSlotName(_hoveredZone - 1);
                        highlightSlot = _hoveredZone;
                    }
                    else
                    {
                        ShowBlockLines(promptLines, SplitLines(Resolve(SavePromptTag, SavePromptFallback)),
                            PromptTop, PromptBottom);
                    }
                    break;

                case Phase.NameEntry:
                    ShowEntryPrompt(SplitLines(Resolve(EntryPromptTag, EntryPromptFallback)));
                    if (entryName != null)
                    {
                        entryName.gameObject.SetActive(true);
                        entryName.text = _typedName ?? "";
                        ScreenText.Place(entryName, EntryTextLeft, EntryTextTop, EntryBoxRight, _font.Height,
                            ScreenText.AlignLeft);
                    }
                    highlightSlot = _slotIndex + 1;
                    break;

                case Phase.Loading:
                    ShowBlockLines(promptLines, SplitLines(Resolve(LoadingTag, LoadingFallback)),
                        PromptTop, PromptBottom);
                    break;
            }

            if (highlightSlot >= 1 && highlightSlot <= highlights.Length && highlights[highlightSlot - 1] != null)
                highlights[highlightSlot - 1].enabled = true;

            RefreshCaretState();
            RefreshSlots();
            RefreshHighlight();
        }

        /// <summary>
        /// The amber box over the hovered slot's picture, or centred under the Cancel line.
        /// </summary>
        void RefreshHighlight()
        {
            if (_highlight == null) _highlight = new UiHighlightBox();
            if (!Ready || !IsOpen || screen == null || _phase != Phase.Idle)
            {
                _highlight.Hide();
                return;
            }

            var before = promptLines != null && promptLines.Length > 0 && promptLines[0] != null
                ? promptLines[0].transform : null;

            if (_hoveredZone >= 1 && _hoveredZone <= SlotCount)
            {
                var rect = SlotRects[_hoveredZone - 1];
                _highlight.Show(screen, rect[0], rect[1], rect[2], rect[3], before);
                return;
            }

            if (_hoveredZone == CancelZone && cancelLabel != null)
            {
                int textWidth = Mathf.Max(1, MeasureName(cancelLabel.text));
                int glyph = _font != null ? _font.Height : 8;
                _highlight.Show(screen, (PictureWidth - textWidth) / 2, CancelTop, textWidth, glyph, before);
                return;
            }

            _highlight.Hide();
        }

        void ShowSlotName(int slot)
        {
            if (slotName == null) return;
            slotName.gameObject.SetActive(true);
            slotName.text = SlotNameText(slot);
            ScreenText.Place(slotName, 0f, SlotNameTop, PictureWidth - 1, _font.Height,
                ScreenText.AlignCentre);
        }

        void RefreshSlots()
        {
            if (slotNumbers == null) return;
            for (int s = 0; s < SlotCount && s < slotNumbers.Length; s++)
            {
                var image = slotNumbers[s];
                if (image == null) continue;
                int frame = _current[s];
                if (frame <= 0 || frame > FrameCount || _frameSprites[frame - 1] == null)
                {
                    image.enabled = false;
                    continue;
                }
                var sprite = _frameSprites[frame - 1][s];
                if (sprite == null)
                {
                    image.enabled = false;
                    continue;
                }
                image.sprite = sprite;
                image.enabled = true;
            }
        }

        void RefreshCaretState()
        {
            if (caret == null) return;
            bool show = _phase == Phase.NameEntry && _caretOn;
            caret.enabled = show;
            if (!show) return;
            int cursor = Mathf.Clamp(_cursor, 0, _typedName.Length);
            int width = MeasureName(_typedName.Substring(0, cursor));
            var rt = caret.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(EntryTextLeft + width, -EntryTextTop);
            rt.sizeDelta = new Vector2(1f, CaretHeight);
            caret.color = _entryInk;
            caret.raycastTarget = false;
        }

        // ---------------------------------------------------------------- name entry

        public int MeasureName(string text)
        {
            if (_font == null || string.IsNullOrEmpty(text)) return 0;
            int width = 0;
            foreach (char c in text)
            {
                byte code = Cp437.TryEncode(c, out byte b) ? b : (byte)'?';
                if (_font.Contains(code)) width += _font.Advance(code);
            }
            return width;
        }

        bool CanEdit => _font == null || MeasureName(_typedName) <= EntryMaxWidth;

        /// <summary>The entered name's text: 0x2035a -> 0x283f4's insertion path.</summary>
        public void Type(char character)
        {
            if (!IsOpen || _phase != Phase.NameEntry) return;
            if (character < 0x20 || character == 0x7F) return;
            if (!CanEdit || _typedName.Length >= EntryMaxChars) return;
            int cursor = Mathf.Clamp(_cursor, 0, _typedName.Length);
            _typedName = _typedName.Insert(cursor, character.ToString());
            _cursor = cursor + 1;
            Refresh();
        }

        /// <summary>0x283f4 AL = 8: erase the character before the cursor.</summary>
        public void Backspace()
        {
            if (!IsOpen || _phase != Phase.NameEntry || !CanEdit) return;
            int cursor = Mathf.Clamp(_cursor, 0, _typedName.Length);
            if (cursor <= 0) return;
            _typedName = _typedName.Remove(cursor - 1, 1);
            _cursor = cursor - 1;
            Refresh();
        }

        /// <summary>0x283f4 AL = 3 / 4: move the caret one character left or right.</summary>
        public void MoveCursor(int delta)
        {
            if (!IsOpen || _phase != Phase.NameEntry || !CanEdit) return;
            _cursor = Mathf.Clamp(_cursor + delta, 0, _typedName.Length);
            Refresh();
        }

        void HookText()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null) return;
            keyboard.onTextInput -= OnTextInput;
            keyboard.onTextInput += OnTextInput;
        }

        void UnhookText()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null) keyboard.onTextInput -= OnTextInput;
        }

        void OnTextInput(char character)
        {
            if (!pollInput || !IsOpen || _phase != Phase.NameEntry) return;
            Type(character);
        }

        void BeginNameEntry(int slot)
        {
            _slotIndex = slot;
            _target[slot] ^= 8;
            // The port opens the entry with "Save" + the slot number (1..6) instead of the
            // original's empty field, so a gamepad save needs no typing: South confirms it.
            _typedName = DefaultNamePrefix + (slot + 1);
            _cursor = _typedName.Length;
            _caretOn = true;
            _blinkTimerMs = BlinkMs;
            _phase = Phase.NameEntry;
            HookText();
            Refresh();
        }

        void CancelNameEntry()
        {
            _target[_slotIndex] ^= 8;
            UnhookText();
            _phase = Phase.Idle;
            _caretOn = false;
            _typedName = "";
            _cursor = 0;
            Refresh();
        }

        void ConfirmNameEntry()
        {
            int slot = _slotIndex;
            string name = _typedName ?? "";
            LastSaveOk = false;
            if (_series != null)
            {
                var payload = SaveGameBridge.ToPayload(_series);
                LastSaveOk = SaveGameFile.TrySaveSlot(slot, name, payload, out string problem);
                if (!LastSaveOk)
                    Debug.LogWarning("SaveGameScreen: the save to slot " + (slot + 1) + " failed: " + problem, this);
            }
            else
            {
                Debug.LogError("SaveGameScreen: Save was confirmed without a Championship series", this);
            }

            // 0x536b8..0x536bd: the original ignores 0x53c1e's carry and returns AX = 0.
            Close();
            Saved?.Invoke();
        }

        // ---------------------------------------------------------------- animation and input

        int FrameMilliseconds(float deltaTime)
        {
            if (deltaTime > 0f) _clockMs += deltaTime * 1000.0;
            int ms = (int)_clockMs;
            if (ms > 0) _clockMs -= ms;
            return ms;
        }

        bool AdvanceAnimation(int deltaMs)
        {
            if (deltaMs <= 0) return false;

            bool ticked = false;
            bool changed = false;
            if (_timerMs < deltaMs)
            {
                ticked = true;
                _timerMs -= deltaMs;
                _timerMs += AnimationMs;
                if (_timerMs < 0) _timerMs = 0;

                for (int i = 0; i < SlotCount; i++)
                {
                    if (_current[i] == _target[i]) continue;
                    if (_current[i] < _target[i]) _current[i]++;
                    else _current[i]--;
                    changed = true;
                }
            }
            else
            {
                _timerMs -= deltaMs;
            }

            if (ticked) RefreshSlots();
            // 0x53a1e returns ZF = 1 when a tick happened and no slot moved (EBP == 0).
            return ticked && !changed;
        }

        void AdvanceBlink(int deltaMs)
        {
            if (_phase != Phase.NameEntry || deltaMs <= 0) return;
            bool borrow = _blinkTimerMs < deltaMs;
            _blinkTimerMs -= deltaMs;
            if (borrow)
            {
                _blinkTimerMs += BlinkMs;
                _caretOn = !_caretOn;
                RefreshCaretState();
            }
        }

        /// <summary>
        /// One frame of the screen's loop.  <paramref name="confirm"/> is Enter, the left mouse
        /// button or a gamepad select button; <paramref name="cancel"/> is Escape or the gamepad's
        /// East button (key 1 at 0x5340d; the save main loop does not test it, only name entry's
        /// loop checks it at 0x53849).
        /// </summary>
        public void Tick(float deltaTime, bool confirm = false, bool cancel = false)
        {
            if (!Ready || !IsOpen) return;

            int deltaMs = FrameMilliseconds(deltaTime);
            bool settled = AdvanceAnimation(deltaMs);

            if (_phase == Phase.Loading)
            {
                if (settled) FinishLoading();
                return;
            }

            if (_phase == Phase.NameEntry)
            {
                AdvanceBlink(deltaMs);
                if (cancel)
                {
                    CancelNameEntry();
                    return;
                }
                if (confirm) ConfirmNameEntry();
                return;
            }

            if (cancel)
            {
                if (_mode == Mode.Load) CancelScreen();
                return;
            }
            if (confirm) ConfirmMain();
        }

        public void ConfirmHovered()
        {
            if (!Ready || !IsOpen) return;
            if (_phase == Phase.NameEntry) ConfirmNameEntry();
            else if (_phase == Phase.Idle) ConfirmMain();
        }

        void ConfirmMain()
        {
            int zone = _hoveredZone;
            if (_mode == Mode.Load)
            {
                if (!HasSaveFile)
                {
                    // 0x53454..0x5346c: only the six tower zones 129..134 toggle an animation
                    // target; every other confirm leaves through 0x5341b (Cancel).
                    if (zone >= TowerZoneFirst && zone <= TowerZoneLast)
                    {
                        _target[zone - TowerZoneFirst] ^= 8;
                        return;
                    }
                    CancelScreen();
                    return;
                }

                // 0x53475..0x5348f: zone 0 and >= 8 loop; 7 cancels; 1..6 load.
                if (zone < 1 || zone > CancelZone) return;
                if (zone == CancelZone)
                {
                    CancelScreen();
                    return;
                }

                int slot = zone - 1;
                if (!_file.TryReadPayload(slot, out var payload)) return;
                _target[slot] = 0;
                _pendingPayload = payload;
                _phase = Phase.Loading;
                Refresh();
                return;
            }

            // 0x53686..0x536bd: Save ignores zone 0 and >= 0x80, 7 cancels, 1..6 names a slot.
            if (zone < 1 || zone > CancelZone) return;
            if (zone == CancelZone)
            {
                CancelScreen();
                return;
            }
            BeginNameEntry(zone - 1);
        }

        void FinishLoading()
        {
            var payload = _pendingPayload;
            Close();
            Loaded?.Invoke(payload);
        }

        void CancelScreen()
        {
            Close();
            Cancelled?.Invoke();
        }

        // ---------------------------------------------------------------- pointer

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

        int ZoneAt(float x, float y)
        {
            if (_zoneMap == null) return 0;
            int ix = Mathf.FloorToInt(x);
            int iy = Mathf.FloorToInt(y);
            if (ix < 0 || ix >= PictureWidth || iy < 0 || iy >= PictureHeight) return 0;
            return _zoneMap.ZoneAt(ix, iy);
        }

        /// <summary>The pointer moved to (x, y): update the hovered zone and the picture.</summary>
        public void Point(float x, float y)
        {
            if (!Ready || !IsOpen || _phase != Phase.Idle) return;
            SetHoveredZone(ZoneAt(x, y));
        }

        /// <summary>
        /// Gamepad navigation: the six slots followed by Cancel, wrapping round.  With no save file
        /// to load, Cancel is the only option.
        /// </summary>
        public void Navigate(int dx, int dy)
        {
            if (!Ready || !IsOpen || _phase != Phase.Idle) return;
            bool forward = dy > 0 || (dy == 0 && dx > 0);
            bool backward = dy < 0 || (dy == 0 && dx < 0);
            if (!forward && !backward) return;

            if (_mode == Mode.Load && !HasSaveFile)
            {
                SetHoveredZone(CancelZone);
                return;
            }

            int zone = _hoveredZone;
            int next;
            if (zone < 1 || zone > CancelZone) next = backward ? CancelZone : 1;
            else if (forward) next = zone == CancelZone ? 1 : zone + 1;
            else next = zone == 1 ? CancelZone : zone - 1;
            SetHoveredZone(next);
        }

        void SetHoveredZone(int zone)
        {
            if (zone == _hoveredZone) return;
            _hoveredZone = zone;
            Refresh();
        }

        /// <summary>
        /// With a gamepad connected the screen starts on slot 1 - or on Cancel when there is no save
        /// file to load - so the highlight is visible before any button is pressed.  True when it
        /// selected an option.
        /// </summary>
        public bool PreselectForGamepad()
        {
            if (!Ready || !IsOpen || _phase != Phase.Idle || _hoveredZone != 0) return false;
            SetHoveredZone(_mode == Mode.Load && !HasSaveFile ? CancelZone : 1);
            return true;
        }

        void Update()
        {
            if (!pollInput || !IsOpen || !Ready) return;
            if (Time.frameCount <= _openedFrame) return;

            float deltaTime = Time.unscaledDeltaTime;
            if (_phase == Phase.Loading)
            {
                Tick(deltaTime, false, false);
                return;
            }

            var mouse = Mouse.current;
            bool click = false;
            if (_phase == Phase.Idle && mouse != null)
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

            if (_phase == Phase.Idle)
            {
                Vector2Int step = GamepadUi.Navigate();
                if (step != Vector2Int.zero) Navigate(step.x, step.y);
                if (GamepadUi.Connected) PreselectForGamepad();
            }

            var keyboard = Keyboard.current;
            bool confirm = click || GamepadUi.ConfirmButtonPressed() ||
                (keyboard != null &&
                 (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame));
            // East is Escape in the screen's own loop: it cancels the name entry and the load
            // screen (the save main loop does not test key 1).
            bool cancel = GamepadUi.BackButtonPressed() ||
                (keyboard != null && keyboard.escapeKey.wasPressedThisFrame);

            Tick(deltaTime, confirm, cancel);

            if (!IsOpen || _phase != Phase.NameEntry || keyboard == null) return;
            if (keyboard.backspaceKey.wasPressedThisFrame) Backspace();
            if (keyboard.leftArrowKey.wasPressedThisFrame) MoveCursor(-1);
            if (keyboard.rightArrowKey.wasPressedThisFrame) MoveCursor(1);
        }
    }
}