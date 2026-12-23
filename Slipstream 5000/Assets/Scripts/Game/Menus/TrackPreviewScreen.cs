//
// The track preview after the Championship introduction (FUN_00057a79): the track is flown by one
// RACER0 craft under the TV camera while the track's *PREV.ANN script swaps the SHADE.FNT caption
// at the bottom and plays each caption's voice sample.
//
// The flight is the original's own: MachineHost.StartPreview opens the captured preview state
// (the fixture frozen at FUN_00057a79's first entry) and TrackPreviewView steps the machine with
// the frame time and reads the craft's position, attitude and FUN_0003BD0D progress from it.
// This screen keeps the script's captions, voice and the minimap in UGUI; the kind-6 waits test
// the progress the machine reports.
//
// The script's records are the runtime dispatcher's kinds (docs/formats/ann.md):
//   kind 1 wait ms; kind 2 caption + voice (wait for the previous voice, switch, start the next
//   sample, continue); kind 3 wait for the voice then leave; kind 5 caption only; kind 6 wait
//   while the craft's progress is greater than the threshold; kind 4 skips its payload.
// Enter, Space (via the caller's confirm), Escape or the mouse button leaves at any time
// (0x57f4b checks scan codes 0x1c, 0x1 and 0x80).
using System;
using System.Collections.Generic;
using System.IO;
using Slipstream.Content;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Track preview screen")]
    public sealed class TrackPreviewScreen : MonoBehaviour
    {
        public enum Result
        {
            None,
            Completed,
            Skipped,
        }

        [Tooltip("The 320x200 rect the screen lives in.")]
        [SerializeField] RectTransform screen;

        [Tooltip("The RawImage showing the preview RenderTexture.")]
        [SerializeField] RawImage _viewImage;

        [Tooltip("The RawImage the track map is drawn into when the General Track map setting is on (0x49e78).")]
        [SerializeField] RawImage _mapImage;

        [Tooltip("The 3D pass (track, craft, TV camera).")]
        [SerializeField] TrackPreviewView _view;

        [Tooltip("The SHADE.FNT caption lines laid out in the band y 170..197.")]
        [SerializeField] TMP_Text[] _captionLines = new TMP_Text[TrackPreview.CaptionMaxLines];

        [Tooltip("The caption's voice sample source.")]
        [SerializeField] AudioSource _voice;

        Canvas _canvas;
        AnnotationFile _script;
        StringTableFile _table;
        readonly int[] _countdown = new int[2];

        int _stepIndex;
        int _waitMs;
        int _trackId;
        bool _voiceWaiting;
        bool _kindZeroLogged;
        string _captionTag;
        string _captionText;
        int _consoleFrames;
        RawImage _frameImage;
        Texture2D _frameTexture;
        Color32[] _framePixels;
        RaceAudio _audio;
        Texture2D _mapTexture;
        Color32[] _mapPixels;
        Color32[] _mapUpload;
        Color32 _mapOutline = new Color32(0, 255, 0, 255);
        Color32 _mapFinish = new Color32(255, 255, 255, 255);
        Color32 _mapPlayer = new Color32(255, 255, 0, 255);
        bool _mapColours;
        float _screenWidth = TrackPreview.ScreenWidth;
        float _layoutRootWidth = float.NaN;
        float _layoutRootHeight = float.NaN;
        bool _layoutFourThree;
        bool _layoutApplied;

        public bool Ready { get; private set; }
        public bool Visible { get; private set; }
        public string Problem { get; private set; }
        public int TrackId => _trackId;
        public AnnotationFile Script => _script;
        public Result Outcome { get; private set; }
        public bool Finished => Outcome != Result.None;
        public string CaptionTag => _captionTag;
        public string CaptionText => _captionText;
        public int WaitMs => _waitMs;
        public int CaptionLineCount { get; private set; }
        public TrackPreviewView View => _view;
        public RectTransform ScreenRect => screen;
        public bool MapVisible => _mapImage != null && _mapImage.enabled;
        public Texture MapTexture => _mapTexture;
        public int CountdownNumber => _countdown[0];
        public int CountdownMs => _countdown[1];

        /// <summary>The console frame's timer ([0x4322F]): the frames the black border is still up for.</summary>
        public int ConsoleFrames => _consoleFrames;

        /// <summary>True while the console pass's frame is painted over the preview.</summary>
        public bool ConsoleFrameVisible => _frameImage != null && _frameImage.gameObject.activeSelf;

        public string CaptionLine(int index) =>
            index >= 0 && index < TrackPreview.CaptionMaxLines && _captionLines != null &&
            index < _captionLines.Length && _captionLines[index] != null
                ? _captionLines[index].text : null;

        public void Configure(RectTransform screenRect) => screen = screenRect;

        /// <summary>
        /// The 320x200 screen rect's size for the canvas's logical size: in Wide the frame uses
        /// the whole canvas (Hor+, extra width beside the original columns); in 4:3 it is the
        /// original 320x200 frame, centred by the canvas scaler's fitted reference area.
        /// </summary>
        public static Vector2 FrameSize(Vector2 canvasSize, Vector2 localScale, int aspectRatio)
        {
            if (aspectRatio == ConfigurationSettings.AspectFourThree)
                return new Vector2(TrackPreview.ScreenWidth, TrackPreview.ScreenHeight);
            return new Vector2(canvasSize.x / Mathf.Max(0.0001f, localScale.x),
                               canvasSize.y / Mathf.Max(0.0001f, localScale.y));
        }

        /// <summary>The x offset that centres the original 320-column caption box in the frame.</summary>
        public static float CaptionOffset(float frameWidth) =>
            (frameWidth - TrackPreview.ScreenWidth) * 0.5f;

        void Awake()
        {
            _canvas = GetComponent<Canvas>();
            if (screen == null) screen = transform as RectTransform;
        }

        void OnEnable()
        {
            ConfigurationSettings.Changed += OnConfigurationChanged;
        }

        void LateUpdate()
        {
            ApplyAspectLayout(false);
        }

        void ApplyAspectLayout(bool force)
        {
            if (screen == null) screen = transform as RectTransform;
            if (screen == null) return;
            if (_canvas == null) _canvas = GetComponent<Canvas>();

            float rootWidth, rootHeight;
            RectTransform root = _canvas != null ? _canvas.transform as RectTransform : null;
            if (root != null && root.rect.width > 0f && root.rect.height > 0f)
            {
                rootWidth = root.rect.width;
                rootHeight = root.rect.height;
            }
            else if (_canvas == null || !RaceResolutionRenderer.TryScaledCanvasSize(_canvas, out rootWidth, out rootHeight))
            {
                RectTransform parent = screen.parent as RectTransform;
                if (parent != null && parent.rect.width > 0f && parent.rect.height > 0f)
                {
                    rootWidth = parent.rect.width;
                    rootHeight = parent.rect.height;
                }
                else
                {
                    rootWidth = Mathf.Max(1, Screen.width);
                    rootHeight = Mathf.Max(1, Screen.height);
                }
            }

            int aspect = ConfigurationSettings.EnsureLoaded().aspectRatio;
            bool fourThree = aspect == ConfigurationSettings.AspectFourThree;
            Vector2 size = FrameSize(new Vector2(rootWidth, rootHeight), screen.localScale, aspect);
            if (!force && _layoutApplied &&
                Mathf.Abs(rootWidth - _layoutRootWidth) < 0.001f &&
                Mathf.Abs(rootHeight - _layoutRootHeight) < 0.001f &&
                fourThree == _layoutFourThree)
                return;

            _layoutApplied = true;
            _layoutRootWidth = rootWidth;
            _layoutRootHeight = rootHeight;
            _layoutFourThree = fourThree;
            _screenWidth = size.x;
            screen.sizeDelta = size;

            if (_viewImage != null)
            {
                RectTransform viewRect = _viewImage.rectTransform;
                viewRect.anchorMin = Vector2.zero;
                viewRect.anchorMax = Vector2.one;
                viewRect.offsetMin = Vector2.zero;
                viewRect.offsetMax = Vector2.zero;
            }

            if (_view != null && _view.Ready)
            {
                _view.RefreshRenderTarget();
                if (_viewImage != null && _view.Texture != null) _viewImage.texture = _view.Texture;
            }

            if (!string.IsNullOrEmpty(_captionText)) ApplyCaption();
        }

        void OnDisable()
        {
            ConfigurationSettings.Changed -= OnConfigurationChanged;
        }

        void OnDestroy()
        {
            ConfigurationSettings.Changed -= OnConfigurationChanged;
            if (_voice != null && _voice.clip != null) Destroy(_voice.clip);
            if (_mapTexture != null) Destroy(_mapTexture);
            if (_frameTexture != null) Destroy(_frameTexture);
            if (_audio != null) _audio.Preview = null;
            _view?.Teardown();
            if (_trackId > 0 && MachineHost.PreviewTrack == _trackId) MachineHost.StopPreview();
        }

        void OnConfigurationChanged()
        {
            ApplyAspectLayout(false);
            if (!ConfigurationSettings.EnsureLoaded().speech)
            {
                _voiceWaiting = false;
                if (_voice != null && _voice.isPlaying) _voice.Stop();
            }
            if (Ready) RefreshLanguage();
        }

        /// <summary>Re-reads the current caption in the selected language.</summary>
        public bool RefreshLanguage()
        {
            if (_script == null) return false;
            int language = Localisation.Language;
            if (!Localisation.TryReadTable(_script.Screen, language, out var table, out var problem))
            {
                Debug.LogWarning("TrackPreviewScreen: " + problem, this);
                return false;
            }
            _table = table;
            if (_captionTag != null) SetCaption(_captionTag);
            return true;
        }

        public bool SetUp(out ContentProblem problem)
        {
            Ready = false;
            if (screen == null) screen = transform as RectTransform;
            if (screen == null)
            {
                problem = new ContentProblem(ContentError.NotFound, "the track preview has no 320x200 rect");
                return false;
            }
            if (_viewImage == null || _view == null || _voice == null)
            {
                problem = new ContentProblem(ContentError.MissingEntry,
                    "the track preview's view or voice source is not assigned in the scene");
                return false;
            }
            if (_captionLines == null || _captionLines.Length < TrackPreview.CaptionMaxLines)
            {
                problem = new ContentProblem(ContentError.MissingEntry,
                    "the track preview needs " + TrackPreview.CaptionMaxLines + " caption lines");
                return false;
            }
            for (int i = 0; i < TrackPreview.CaptionMaxLines; i++)
            {
                if (_captionLines[i] != null) continue;
                problem = new ContentProblem(ContentError.MissingEntry,
                    "the track preview's caption line " + (i + 1) + " is not assigned in the scene");
                return false;
            }

            _viewImage.raycastTarget = false;
            ClearCaption();

            // the preview's effect sounds are the original's own sound module, driven by the preview
            // machine (0x57F41: FUN_0004B4DB with the preview craft as the listener's object, then
            // FUN_0004B498); RaceAudio reads the machine's tables and plays them
            _audio = GetComponent<RaceAudio>();
            if (_audio == null) _audio = gameObject.AddComponent<RaceAudio>();
            _audio.Preview = _view;

            Ready = true;
            Problem = null;
            problem = null;
            return true;
        }

        public bool Open(int trackId, out ContentProblem problem)
        {
            Outcome = Result.None;
            if (!Ready && !SetUp(out problem)) return false;
            if (trackId < 1 || trackId > 10)
            {
                problem = new ContentProblem(ContentError.NotFound, "there is no track id " + trackId);
                return false;
            }

            string id = TrackPreview.ScriptId(trackId);
            if (!MenuArt.TryRead(id, out byte[] bytes, out problem))
            {
                Debug.LogWarning("TrackPreviewScreen: no script " + id + ": " + problem, this);
                return false;
            }
            var parsed = AnnotationFile.Parse(bytes, id);
            if (!parsed.Ok)
            {
                problem = parsed.Problem;
                Debug.LogWarning("TrackPreviewScreen: " + problem, this);
                return false;
            }

            _script = parsed.Value;
            _trackId = trackId;
            _stepIndex = 0;
            _waitMs = 0;
            _captionTag = null;
            _captionText = null;
            _voiceWaiting = false;
            _kindZeroLogged = false;
            _mapColours = false;
            _consoleFrames = 0;
            if (_frameImage != null) _frameImage.gameObject.SetActive(false);
            if (_voice != null) _voice.Stop();
            _countdown[0] = 1;
            _countdown[1] = _script.Unknown0C;

            if (!Localisation.TryReadTable(_script.Screen, Localisation.Language, out _table, out problem))
            {
                Debug.LogWarning("TrackPreviewScreen: " + problem, this);
                return false;
            }

            ClearCaption();
            ConfigureCaptionFonts(trackId);
            if (!_view.SetUp(trackId, out problem)) return false;
            ApplyAspectLayout(true);
            _viewImage.texture = _view.Texture;
            _viewImage.color = Color.white;
            EnsurePreviewMachine(trackId);
            if (MachineHost.PreviewReady && MachineHost.PreviewTrack == trackId)
                _view.AttachMachine(MachineHost.CurrentPreview);
            problem = null;
            return true;
        }

        /// <summary>
        /// Makes sure the original preview state is being loaded for this track (the intro usually
        /// starts it with MachineHost.StartPreview so the several seconds of FUN_00057a79's setup
        /// overlap the reporter; this covers a preview opened directly, as in a test).
        /// </summary>
        static void EnsurePreviewMachine(int trackId)
        {
            if (MachineHost.PreviewReady && MachineHost.PreviewTrack == trackId) return;
            if (MachineHost.PreviewBooting && MachineHost.PreviewTrack == trackId) return;
            string source = ContentPreview.ResolveSourcePath();
            string exe = string.IsNullOrEmpty(source) ? "" : Path.Combine(source, "SLIPSTRM.EXE");
            if (!MachineHost.StartPreview(exe, MachineRoot.Prepare(source) ?? source, trackId))
                Debug.LogWarning("TrackPreviewScreen: the original preview machine did not start: " +
                                 MachineHost.PreviewError, null);
        }

        public void SetVisible(bool visible)
        {
            if (_canvas == null) _canvas = GetComponent<Canvas>();
            if (_canvas != null) _canvas.enabled = visible;
            if (visible)
            {
                // the CanvasScaler updates the root rect when the canvas enables; do it before
                // laying out the frame so the first rendered preview frame is not a frame behind
                Canvas.ForceUpdateCanvases();
                ApplyAspectLayout(true);
            }
            if (_view != null) _view.SetVisible(visible);
            Visible = visible;
        }

        /// <summary>
        /// One frame, in the original's order (0x57c9e..0x57f90).  <paramref name="skip"/> is the
        /// player's confirm or cancel.
        /// </summary>
        public void Tick(float deltaTime, bool skip) => Tick(deltaTime, skip ? ExitEnter : 0);

        /// <summary>The scan codes 0x57F4B tests: 0x01 Escape, 0x1C Enter, 0x80 the posted mouse button.</summary>
        public const int ExitEscape = 0x01;
        public const int ExitEnter = 0x1C;
        public const int ExitMouse = 0x80;

        /// <summary>
        /// One frame, in the original's order (0x57C9E..0x57F90), with the scan code the player
        /// pressed (<see cref="ExitEscape"/>, <see cref="ExitEnter"/>, <see cref="ExitMouse"/> or 0).
        /// The code is tapped into the machine's own key table so the guest's preview loop takes its
        /// own 0x57F4B test and leaves at 0x57F79 - the port's captions and voice stay its own, but
        /// the exit is the original's.
        /// </summary>
        public void Tick(float deltaTime, int exitScan)
        {
            if (!Ready || Outcome != Result.None) return;

            float dt = Mathf.Clamp(deltaTime, 0f, 1f);
            int deltaMs = Mathf.Min(1000, Mathf.RoundToInt(dt * 1000f));

            if (_view != null && !_view.HasMachine && MachineHost.PreviewReady && MachineHost.PreviewTrack == _trackId)
                _view.AttachMachine(MachineHost.CurrentPreview);

            // 0x57F4B's tests read the machine's key table (FUN_000204F5 tests and clears it), so the
            // key goes in before the frame that will read it
            if (exitScan != 0 && _view != null && _view.Machine != null) _view.Machine.TapKey(exitScan);

            // The caption/voice clock starts with the original preview's first frame, not with
            // this screen opening: FUN_00057a79's setup takes seconds to run, and starting the
            // speech before the machine is stepping puts the reporter ahead of the craft.
            if (_view != null && !_view.HasMachine && MachineHost.PreviewBooting &&
                MachineHost.PreviewTrack == _trackId)
            {
                _view.Advance(0f);
                DrawMap();
                TickConsoleFrame();
                if (exitScan != 0) Finish(Result.Skipped);
                return;
            }

            // 0x57ca3 view pass, then the map when the General Track map setting is on, then the
            // countdown timer the no-HUD flag never draws
            _view?.Advance(dt);
            DrawMap();
            TickConsoleFrame();
            if (_countdown[0] != 0)
            {
                _countdown[1] -= deltaMs;
                if (_countdown[1] < 0)
                {
                    _countdown[1] += 1000;
                    _countdown[0]--;
                }
            }

            if (_voiceWaiting && !IsVoicePlaying()) _voiceWaiting = false;

            if (_waitMs > 0) _waitMs = Mathf.Max(0, _waitMs - deltaMs);
            else RunScript();

            if (Outcome != Result.None) return;

            // 0x57f4b: scan code 1 (Escape), 0x1c (Enter), 0x80 (mouse button)
            if (exitScan != 0) Finish(Result.Skipped);
        }

        void RunScript()
        {
            if (_script == null)
            {
                Finish(Result.Completed);
                return;
            }

            while (true)
            {
                if (_stepIndex >= _script.Steps.Count)
                {
                    Finish(Result.Completed);
                    return;
                }

                var step = _script.Steps[_stepIndex];
                switch (step.Kind)
                {
                    case 0:
                        // 0x57F0A..0x57F2C: wait until FUN_00035372's pair - the two dwords of the
                        // craft's current cell's box name in the .TRC - equals the record's
                        if (_view != null && _view.TryReadBoxName(out uint first, out uint second) &&
                            first == unchecked((uint)step.Value) && second == unchecked((uint)step.Value2))
                        {
                            _stepIndex++;
                            return;      // the record is consumed and the frame ends (0x57F2C)
                        }
                        if (!_kindZeroLogged)
                        {
                            _kindZeroLogged = true;
                            Debug.Log("TrackPreviewScreen: kind-0 wait holds the script until the craft " +
                                      "reaches box \"" + BoxName(step.Value, step.Value2) + "\"", this);
                        }
                        return;

                    case 1: // 0x57eaa: wait ms, pointer advances and the frame ends
                        _waitMs = step.Value;
                        _stepIndex++;
                        return;

                    case 2: // 0x57e48: wait for the current voice, then caption and start the next
                        if (_voiceWaiting)
                        {
                            if (IsVoicePlaying()) return;
                            _voiceWaiting = false;
                        }
                        _stepIndex++;
                        SetCaption(step.Tag);
                        StartVoice(step.Tag);
                        continue;

                    case 3: // 0x57dfc: wait for the voice, then leave the preview
                        if (_voiceWaiting)
                        {
                            if (IsVoicePlaying()) return;
                            _voiceWaiting = false;
                        }
                        Finish(Result.Completed);
                        return;

                    case 4: // 0x57e21: skip the payload
                        _stepIndex++;
                        continue;

                    case 5: // 0x57e2c: caption only, then the next record in the same frame
                        _stepIndex++;
                        SetCaption(step.Tag);
                        continue;

                    case 6: // 0x57eb9: wait while progress > threshold
                        if (_view != null && _view.ProgressRaw > step.Value) return;
                        _stepIndex++;
                        return;

                    default:
                        Finish(Result.Completed);
                        return;
                }
            }
        }

        void Finish(Result result)
        {
            Outcome = result;
            _voiceWaiting = false;
            if (_voice != null) _voice.Stop();
            _view?.AttachMachine(null);
            MachineHost.StopPreview();
            Debug.Log("TrackPreviewScreen: track " + _trackId +
                      (result == Result.Skipped ? " skipped" : " finished"));
        }

        void SetCaption(string tag)
        {
            _captionTag = tag;
            string text = null;
            if (_table != null && tag != null) _table.TryGet(tag, out text);
            _captionText = text;
            ApplyCaption();

            // 0x4426A: a caption change resets the console and arms the frame paint for two frames
            _consoleFrames = TrackPreview.ConsoleFrames;
        }

        /// <summary>A kind-0 record's pair as the 8-character box name it is (for the log).</summary>
        static string BoxName(int first, int second)
        {
            var chars = new char[8];
            for (int i = 0; i < 4; i++)
            {
                chars[i] = (char)((first >> (i * 8)) & 0xFF);
                chars[i + 4] = (char)((second >> (i * 8)) & 0xFF);
            }
            return new string(chars).TrimEnd('\0', ' ');
        }

        void ClearCaption()
        {
            CaptionLineCount = 0;
            if (_captionLines == null) return;
            foreach (var label in _captionLines)
                if (label != null) label.gameObject.SetActive(false);
        }

        void ApplyCaption()
        {
            if (_captionLines == null) return;

            string text = _captionText;
            if (string.IsNullOrEmpty(text))
            {
                ClearCaption();
                return;
            }

            var font = ScreenText.FontOf(TrackPreview.CaptionFontId);
            if (font == null)
            {
                ClearCaption();
                return;
            }

            string[] lines = TrackPreview.WrapCaption(font, text);
            int pitch = font.Height + 1;
            int top = TrackPreview.CaptionTop(font, lines.Length);
            int glyph = font.Height;

            CaptionLineCount = Mathf.Min(lines.Length, TrackPreview.CaptionMaxLines);
            float offset = CaptionOffset(_screenWidth);
            for (int i = 0; i < TrackPreview.CaptionMaxLines; i++)
            {
                var label = _captionLines[i];
                if (label == null) continue;
                bool used = i < lines.Length;
                label.gameObject.SetActive(used);
                label.text = used ? lines[i] : string.Empty;
                if (!used) continue;
                label.color = Color.white;
                ScreenText.Place(label, TrackPreview.CaptionLeft + offset, top + i * pitch,
                                 TrackPreview.CaptionRight + offset, glyph, ScreenText.AlignCentre);
            }
        }

        /// <summary>
        /// 0x57cbb..0x57cf4: when the General Track map setting is on, FUN_0003af50 draws the
        /// minimap around the preview craft with the race inks (0xFC outline, 0xFF finish,
        /// 0xFE player); the preview passes the single craft as player 1 (SI = [0x543dd]).
        /// </summary>
        void DrawMap()
        {
            if (_mapImage == null || _view == null || _view.Graph == null) return;
            if (!RaceMinimap.TrackMapEnabled(ConfigurationSettings.EnsureLoaded()))
            {
                _mapImage.enabled = false;
                return;
            }

            EnsureMap();
            if (_mapTexture == null) return;
            _mapImage.enabled = true;

            for (int i = 0; i < _mapPixels.Length; i++) _mapPixels[i] = default;

            Vector3 craft = _view.CraftPosition;
            Vector3 forward = _view.CraftRotation * Vector3.forward;
            var projection = new RaceMinimap.MapProjection(_trackId, craft.x, craft.y, craft.z,
                                                           forward.x, forward.z);
            TrackSlotGraph graph = _view.Graph;
            var cells = graph.Cells;
            for (int i = 0; i < cells.Count; i++)
            {
                TrackCell cell = cells[i];
                if (!projection.TryProject(cell.Origin.X, cell.Origin.Y, cell.Origin.Z, out int sx0, out int sy0))
                    continue;
                ConnectMap(cells, graph, projection, cell.Next, sx0, sy0);
                ConnectMap(cells, graph, projection, cell.Branch, sx0, sy0);
            }

            if (graph.TryGet(graph.Last, out TrackSlot last) &&
                graph.TryGetCell(last.TrailingOffset, out TrackCell finish) &&
                projection.TryProject(finish.Origin.X, finish.Origin.Y, finish.Origin.Z, out int fx, out int fy))
                RaceMinimap.Square(_mapPixels, fx, fy, _mapFinish);

            RaceMinimap.Marker(_mapPixels, projection.PixelX, projection.PixelY, _mapPlayer);
            UploadMap();
        }

        void ConnectMap(IReadOnlyList<TrackCell> cells, TrackSlotGraph graph,
                        RaceMinimap.MapProjection projection, int to, int sx0, int sy0)
        {
            if (to == 0 || !graph.TryGetCell(to, out TrackCell other)) return;
            if (!projection.TryProject(other.Origin.X, other.Origin.Y, other.Origin.Z, out int sx1, out int sy1)) return;
            RaceMinimap.Line(_mapPixels, sx0, sy0, sx1, sy1, _mapOutline);
        }

        void EnsureMap()
        {
            if (!_mapColours)
            {
                _mapColours = true;
                string id = ContentRequirements.TrackName(_trackId).ToLowerInvariant() + ".pal";
                PaletteFile palette = HudContent.Palette(id);
                if (palette != null)
                {
                    _mapOutline = HudContent.Colour(palette, RaceMinimap.OutlineInk, _mapOutline);
                    _mapFinish = HudContent.Colour(palette, RaceMinimap.FinishInk, _mapFinish);
                    _mapPlayer = HudContent.Colour(palette, RaceMinimap.Player1Ink, _mapPlayer);
                }
            }
            if (_mapTexture != null) return;
            _mapTexture = new Texture2D(TrackPreview.ScreenWidth, TrackPreview.ScreenHeight,
                                        TextureFormat.RGBA32, false)
            {
                name = "Track preview map",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            _mapPixels = new Color32[TrackPreview.ScreenWidth * TrackPreview.ScreenHeight];
            _mapUpload = new Color32[_mapPixels.Length];
            _mapImage.texture = _mapTexture;
            _mapImage.color = Color.white;
            _mapImage.raycastTarget = false;
        }

        void UploadMap()
        {
            if (_mapTexture == null) return;
            int w = TrackPreview.ScreenWidth, h = TrackPreview.ScreenHeight;
            for (int y = 0; y < h; y++)
                Array.Copy(_mapPixels, y * w, _mapUpload, (h - 1 - y) * w, w);
            _mapTexture.SetPixels32(_mapUpload);
            _mapTexture.Apply(false);
        }

        /// <summary>
        /// 0x4429D(0)'s console pass after the caption: FUN_0004426A armed [0x4322F] = 2, and each of
        /// those frames paints the screen's frame black over the world - rows 0..7 the full width
        /// (0x4448B: (0,0)-(0x13F,7)), then columns 0..3 and 0x13C..0x13F from row 8 to row 0xC0
        /// (0x444B7..0x444D5).  The preview runs with the no-HUD flag ([0x43233] bit 0), so the
        /// (0,0xC1)-(0x13F,0xC7) bottom bar is not painted, and neither is the 31-row top bar the
        /// cockpit overlay [0x492FC] selects (0, off in the preview).
        /// </summary>
        void TickConsoleFrame()
        {
            if (_consoleFrames <= 0)
            {
                if (_frameImage != null && _frameImage.gameObject.activeSelf) _frameImage.gameObject.SetActive(false);
                return;
            }

            _consoleFrames--;
            EnsureFrame();
            if (_frameImage == null) return;
            _frameImage.gameObject.SetActive(true);
        }

        void EnsureFrame()
        {
            int columns = Mathf.Max(1, Mathf.RoundToInt(_screenWidth));
            if (_frameImage != null)
            {
                if (_frameTexture != null && _frameTexture.width == columns) return;
                if (_frameTexture != null)
                {
                    if (Application.isPlaying) Destroy(_frameTexture);
                    else DestroyImmediate(_frameTexture);
                    _frameTexture = null;
                }
                BuildFrameTexture(columns);
                _frameImage.texture = _frameTexture;
                return;
            }

            var go = new GameObject("Console Frame", typeof(RectTransform));
            go.transform.SetParent(screen, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            rect.localScale = Vector3.one;

            // over the 3D pass and the map, under the caption lines
            Transform under = _mapImage != null && _mapImage.transform.parent == screen ? _mapImage.transform
                            : _viewImage != null && _viewImage.transform.parent == screen ? _viewImage.transform
                            : null;
            if (under != null) go.transform.SetSiblingIndex(under.GetSiblingIndex() + 1);

            var image = go.AddComponent<RawImage>();
            image.raycastTarget = false;
            image.color = Color.white;
            _frameImage = image;

            BuildFrameTexture(columns);
            image.texture = _frameTexture;
            go.SetActive(false);
        }

        void BuildFrameTexture(int columns)
        {
            int w = columns, h = TrackPreview.ScreenHeight;
            _frameTexture = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                name = "Track preview console frame",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            _framePixels = new Color32[w * h];
            var ink = new Color32(0, 0, 0, 255);
            FillFrame(0, 0, w - 1, TrackPreview.ConsoleTopRow, ink);
            FillFrame(0, TrackPreview.ConsoleSideTop, TrackPreview.ConsoleSideLeft,
                      TrackPreview.ConsoleSideBottom, ink);
            FillFrame(w - 1 - TrackPreview.ConsoleSideLeft, TrackPreview.ConsoleSideTop, w - 1,
                      TrackPreview.ConsoleSideBottom, ink);
            _frameTexture.SetPixels32(_framePixels);      // rows are built bottom-up below
            _frameTexture.Apply(false);
        }

        void FillFrame(int x1, int y1, int x2, int y2, Color32 ink)
        {
            int w = _frameTexture.width, h = _frameTexture.height;
            for (int y = y1; y <= y2; y++)
            {
                int row = (h - 1 - y) * w;
                for (int x = x1; x <= x2; x++) _framePixels[row + x] = ink;
            }
        }

        void ConfigureCaptionFonts(int trackId)
        {
            string palette = ContentRequirements.TrackName(trackId).ToLowerInvariant() + ".pal";
            foreach (var label in _captionLines)
            {
                if (label == null) continue;
                var hydrator = label.GetComponent<TmpFontHydrator>();
                if (hydrator == null) continue;
                hydrator.ForceRuntimePath = true;
                hydrator.SolidInk = false;
                hydrator.ConfigurePalette(palette);
                if (label.gameObject.activeInHierarchy) hydrator.Reload();
            }
        }

        void StartVoice(string tag)
        {
            if (!ConfigurationSettings.EnsureLoaded().speech)
            {
                _voiceWaiting = false;
                return;
            }
            string id = TrackIntro.VoiceSampleId(tag, Localisation.Language);
            if (id == null)
            {
                _voiceWaiting = false;
                return;
            }

            if (!MenuArt.TryRead(id, out byte[] bytes, out var problem))
            {
                // The original's InitScript leaves the trailing word zero when the sample is
                // absent, and the kind-2 record then switches without blocking.
                _voiceWaiting = false;
                return;
            }

            var sample = SoundSample.Parse(bytes, id);
            if (!sample.Ok)
            {
                _voiceWaiting = false;
                return;
            }

            var clip = SoundClip.Build(sample.Value, id);
            if (clip == null)
            {
                _voiceWaiting = false;
                return;
            }

            if (_voice.clip != null) Destroy(_voice.clip);
            _voice.clip = clip;
            _voice.Play();
            _voiceWaiting = true;
        }

        bool IsVoicePlaying()
        {
            return _voice != null && _voice.clip != null && _voice.isPlaying;
        }
    }
}
