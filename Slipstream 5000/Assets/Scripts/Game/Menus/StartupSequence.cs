// The game's startup flow (docs/formats/mainmenu.md):
//
//   INTRO.GDV -> static GREMLOGO.SPR (FUN_000565FE) -> Software Refinery credits/globe
//   (FUN_00056766, REFINERY.SMP) -> 11_Menus
//
// SLIP.BAT ran LOGO.EXE and PLAYGDV.EXE intro.gdv before SLIPSTRM, then the executable itself
// ran FUN_000565FE and FUN_00056766.  The port keeps the intro cutscene (GdvVideoPlayer), skips
// the .bat's Gremlin cutscene and shows GREMLOGO.SPR statically as the executable does, then
// builds the refinery screen from the same archive entries and credit tables.
using Slipstream.Content;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Startup sequence")]
    [DisallowMultipleComponent]
    public sealed class StartupSequence : MonoBehaviour
    {
        public enum Stage
        {
            Idle,
            Intro,
            GremlinLogo,
            Refinery,
            Completed,
        }

        /// <summary>The 320x240 design box the menus also use (the 320x200 frame is scaled 1.2 in Y).</summary>
        const float ReferenceWidth = 320f;
        const float ReferenceHeight = 240f;
        const float PixelAspectScale = 1.2f;

        static readonly Key[] LetterKeys =
        {
            Key.A, Key.B, Key.C, Key.D, Key.E, Key.F, Key.G, Key.H, Key.I, Key.J, Key.K, Key.L, Key.M,
            Key.N, Key.O, Key.P, Key.Q, Key.R, Key.S, Key.T, Key.U, Key.V, Key.W, Key.X, Key.Y, Key.Z,
        };

        Canvas _canvas;
        RectTransform _screen;

        GameObject _introRoot;
        RawImage _introPicture;
        GdvVideoPlayer _introPlayer;

        GameObject _gremlinRoot;
        Image _gremlinImage;
        TMP_Text _versionLabel;
        Texture2D _gremlinTexture;
        Sprite _gremlinSprite;

        GameObject _refineryRoot;
        Image _refineryBackdrop;
        RawImage _globeImage;
        TMP_Text[] _creditLines;
        RefineryGlobeView _globe;
        RefineryScreen.CreditRun _credits;
        Texture2D _refineryBackdropTexture;
        Sprite _refineryBackdropSprite;
        FrontEndAudio _frontEndAudio;
        int _creditGlyphHeight = 9;

        int _stageOpenedFrame = -1;
        int _patPhelanIndex;
        bool _alternateCredits;

        public Stage CurrentStage { get; private set; } = Stage.Idle;
        public bool AlternateCredits => _alternateCredits;
        public RectTransform Screen => _screen;
        public RectTransform IntroPicture => _introPicture != null ? (RectTransform)_introPicture.transform : null;
        public GdvVideoPlayer IntroPlayer => _introPlayer;

        /// <summary>
        /// Overrides the folder the intro cutscene is read from (null = the content source).  The
        /// startup flow skips the intro stage when the folder holds no `INTRO.GDV`, so a test can
        /// point this at an empty folder to see the skip.
        /// </summary>
        public string IntroDirectory { get; set; }
        public Sprite GremlinSprite => _gremlinSprite;
        public Sprite RefineryBackdrop => _refineryBackdropSprite;
        public RefineryGlobeView Globe => _globe;
        public RefineryScreen.CreditRun Credits => _credits;
        public bool VersionLineVisible => _versionLabel != null && _versionLabel.gameObject.activeSelf;
        public string CreditLine(int line) =>
            _creditLines != null && line >= 0 && line < _creditLines.Length && _creditLines[line] != null
                ? _creditLines[line].text : null;

        /// <summary>Starts the startup flow: the intro cutscene first.</summary>
        public void Begin()
        {
            if (CurrentStage != Stage.Idle) return;
            EnsureListener();
            BuildShell();
            EnterIntro();
        }

        void Update()
        {
            bool accept = Time.frameCount > _stageOpenedFrame;
            switch (CurrentStage)
            {
                case Stage.Intro:
                    TickIntro(Time.unscaledDeltaTime, accept && AnyKeyPressed());
                    break;
                case Stage.GremlinLogo:
                    TickGremlinLogo(Time.unscaledDeltaTime, accept && ConfirmPressed(),
                                    accept && VersionHeld(), accept ? PressedLetter() : '\0');
                    break;
                case Stage.Refinery:
                    TickRefinery(Time.unscaledDeltaTime, accept && ConfirmPressed());
                    break;
            }
        }

        /// <summary>One intro-cutscene frame; <paramref name="skip"/> is any key or click (PLAYGDV's kbhit).</summary>
        public void TickIntro(float deltaTime, bool skip)
        {
            if (CurrentStage != Stage.Intro) return;
            if (skip || (_introPlayer != null && _introPlayer.Finished))
            {
                DestroyIntro();
                EnterGremlin();
            }
        }

        /// <summary>
        /// One static-Gremlin-logo frame (FUN_000565FE): V shows the version line, PAT PHELAN
        /// toggles the alternate credits, and Enter or the mouse button opens the refinery screen.
        /// </summary>
        public void TickGremlinLogo(float deltaTime, bool confirm, bool versionHeld, char letter)
        {
            if (CurrentStage != Stage.GremlinLogo) return;
            if (_versionLabel != null) _versionLabel.gameObject.SetActive(versionHeld);
            if (letter != '\0' && RefineryScreen.AdvancePatPhelan(ref _patPhelanIndex, letter))
            {
                _alternateCredits = !_alternateCredits;
                Debug.Log("StartupSequence: PAT PHELAN typed, alternate credits = " + _alternateCredits);
            }
            if (!confirm) return;
            DestroyGremlin();
            EnterRefinery();
        }

        /// <summary>One Software Refinery frame; Enter or the mouse button skips, the table ends itself.</summary>
        public void TickRefinery(float deltaTime, bool skip)
        {
            if (CurrentStage != Stage.Refinery) return;
            float dt = Mathf.Clamp(deltaTime, 0f, 1f);
            _globe?.Show(dt);
            if (_credits != null)
            {
                _credits.Tick(dt * 1000f);
                RefreshCreditLines();
            }
            if (skip)
            {
                FinishStartup("skipped");
                return;
            }
            if (_credits != null && _credits.Finished) FinishStartup("credits finished");
        }

        void EnterIntro()
        {
            CurrentStage = Stage.Intro;
            _stageOpenedFrame = Time.frameCount;

            // INTRO.GDV is optional: the player supplies SLIPCD.RES, SLIPSTRM.EXE and the two SOS
            // sound drivers, not the cutscene, so a missing INTRO.GDV goes straight on to the
            // executable's own static Gremlin logo (FUN_000565FE), with no intro stage and no
            // error (docs/video.md).
            if (!GdvVideoPlayer.ClipExists(GdvClip.Intro, null, IntroDirectory))
            {
                Debug.Log("StartupSequence: no INTRO.GDV in " + (GdvVideoPlayer.ResolveDirectory(IntroDirectory) ?? "(no content source)") +
                          ", skipping the intro cutscene");
                EnterGremlin();
                return;
            }

            _introRoot = new GameObject("Intro Cutscene", typeof(RectTransform));
            _introRoot.transform.SetParent(_screen, false);
            Stretch((RectTransform)_introRoot.transform);

            var background = CreateImage(_introRoot.transform, "Black");
            Stretch(background.rectTransform);
            background.color = Color.black;

            // INTRO.GDV is 320x180: in the fixed 320x200 4:3 frame it sits at rows 10..189 with the
            // original CRT pixel aspect (no 16:9 AspectRatioFitter, which zoomed it on widescreen).
            _introPicture = CreateRawImage(_introRoot.transform, "Picture", null);
            Place(_introPicture.rectTransform, 0f, 10f, RefineryScreen.ScreenWidth, 180f);
            _introPicture.rectTransform.localScale = Vector3.one;

            var picture = _introPicture.gameObject;
            picture.SetActive(false);
            _introPlayer = picture.AddComponent<GdvVideoPlayer>();
            _introPlayer.SetClip(GdvClip.Intro);
            _introPlayer.SetImage(_introPicture);
            if (!string.IsNullOrEmpty(IntroDirectory)) _introPlayer.DirectoryOverride = IntroDirectory;
            picture.SetActive(true);

            if (_introPlayer.File == null)
            {
                // the file is there but did not decode: still not fatal, the startup flow goes on
                Debug.LogWarning("StartupSequence: the intro cutscene did not open: " + _introPlayer.LastError);
                DestroyIntro();
                EnterGremlin();
            }
        }

        void EnterGremlin()
        {
            DestroyIntro();
            CurrentStage = Stage.GremlinLogo;
            _stageOpenedFrame = Time.frameCount;
            _patPhelanIndex = 0;

            _gremlinRoot = new GameObject("Gremlin Logo", typeof(RectTransform));
            _gremlinRoot.transform.SetParent(_screen, false);
            Stretch((RectTransform)_gremlinRoot.transform);

            _gremlinImage = CreateImage(_gremlinRoot.transform, "GREMLOGO.SPR");
            Place(_gremlinImage.rectTransform, 0f, 0f, RefineryScreen.ScreenWidth, RefineryScreen.ScreenHeight);

            if (TryBuildSprite(RefineryScreen.GremlinSpriteId, out _gremlinTexture, out _gremlinSprite,
                               out _, out ContentProblem problem))
            {
                _gremlinImage.sprite = _gremlinSprite;
            }
            else
            {
                Debug.LogError("StartupSequence: GREMLOGO.SPR: " + problem);
            }

            _versionLabel = CreateLabel(_gremlinRoot.transform, "Version Id",
                                        RefineryScreen.VersionFontId, null);
            var versionFont = ScreenText.FontOf(RefineryScreen.VersionFontId);
            int versionGlyph = versionFont != null && versionFont.Height > 0 ? versionFont.Height : 8;
            ScreenText.Place(_versionLabel, 0f, RefineryScreen.VersionRow,
                             RefineryScreen.ScreenWidth - 1, versionGlyph, ScreenText.AlignCentre);
            _versionLabel.text = RefineryScreen.VersionText;
            _versionLabel.color = Color.white;
            _versionLabel.gameObject.SetActive(false);
        }

        void EnterRefinery()
        {
            DestroyGremlin();
            CurrentStage = Stage.Refinery;
            _stageOpenedFrame = Time.frameCount;

            _refineryRoot = new GameObject("Software Refinery", typeof(RectTransform));
            _refineryRoot.transform.SetParent(_screen, false);
            Stretch((RectTransform)_refineryRoot.transform);

            _refineryBackdrop = CreateImage(_refineryRoot.transform, "SOFTLOGO.SPR");
            Place(_refineryBackdrop.rectTransform, 0f, 0f,
                  RefineryScreen.ScreenWidth, RefineryScreen.ScreenHeight);

            PaletteFile palette = null;
            if (TryBuildSprite(RefineryScreen.BackdropId, out _refineryBackdropTexture,
                               out _refineryBackdropSprite, out palette, out ContentProblem problem))
            {
                _refineryBackdrop.sprite = _refineryBackdropSprite;
            }
            else
            {
                Debug.LogError("StartupSequence: SOFTLOGO.SPR: " + problem);
            }

            var globeObject = new GameObject("Refinery Globe");
            globeObject.transform.SetParent(transform, false);
            _globe = globeObject.AddComponent<RefineryGlobeView>();
            if (palette != null && _globe.SetUp(palette))
            {
                _globeImage = CreateRawImage(_refineryRoot.transform, "Globe", _globe.Texture);
                Place(_globeImage.rectTransform, 0f, 0f,
                      RefineryScreen.ScreenWidth, RefineryScreen.ScreenHeight);
            }
            else
            {
                Debug.LogError("StartupSequence: the refinery globe did not assemble: " +
                               (_globe.Problem ?? "no palette"));
            }

            var creditFont = ScreenFonts.Build(RefineryScreen.CreditFontId, RefineryScreen.BackdropId);
            var metrics = ScreenText.FontOf(RefineryScreen.CreditFontId);
            _creditGlyphHeight = metrics != null && metrics.Height > 0 ? metrics.Height : 9;
            int pitch = _creditGlyphHeight + 1;   // [0x29CB6] is font height + 1 (FUN_0002A66A)

            _creditLines = new TMP_Text[2];
            for (int line = 0; line < 2; line++)
            {
                var label = CreateLabelWithFont(_refineryRoot.transform, "Credit " + (line + 1), creditFont);
                ScreenText.Place(label, 0f, RefineryScreen.CreditRow + line * pitch,
                                 RefineryScreen.ScreenWidth - 1, _creditGlyphHeight, ScreenText.AlignCentre);
                label.color = Color.white;
                _creditLines[line] = label;
            }

            _credits = new RefineryScreen.CreditRun(_alternateCredits);
            RefreshCreditLines();

            var bootstrap = GameBootstrap.Instance != null
                ? GameBootstrap.Instance : FindFirstObjectByType<GameBootstrap>();
            _frontEndAudio = bootstrap != null ? bootstrap.FrontEndAudio : null;
            _frontEndAudio?.PlayStudioLogoOnce();
        }

        void RefreshCreditLines()
        {
            if (_credits == null || _creditLines == null) return;
            string[] lines = RefineryScreen.SplitLines(_credits.Current);
            for (int i = 0; i < _creditLines.Length; i++)
            {
                var label = _creditLines[i];
                if (label == null) continue;
                bool used = i < lines.Length && !string.IsNullOrEmpty(lines[i]);
                label.gameObject.SetActive(used);
                label.text = used ? lines[i] : string.Empty;
            }
        }

        void FinishStartup(string reason)
        {
            if (CurrentStage == Stage.Completed) return;
            CurrentStage = Stage.Completed;
            Cleanup();
            Debug.Log("StartupSequence: " + reason + ", opening " + ContentBoot.NextScene);
            var bootstrap = GameBootstrap.Instance != null
                ? GameBootstrap.Instance : FindFirstObjectByType<GameBootstrap>();
            if (bootstrap != null) bootstrap.GoTo(ContentBoot.NextScene);
            else SceneManager.LoadScene(ContentBoot.NextScene);
        }

        void DestroyIntro()
        {
            if (_introPlayer != null) _introPlayer.Stop();
            if (_introRoot != null) _introRoot.SetActive(false);
            if (_introRoot != null) Discard(_introRoot);
            _introRoot = null;
            _introPicture = null;
            _introPlayer = null;
        }

        void DestroyGremlin()
        {
            if (_gremlinRoot != null) _gremlinRoot.SetActive(false);
            if (_gremlinRoot != null) Discard(_gremlinRoot);
            _gremlinRoot = null;
            _gremlinImage = null;
            _versionLabel = null;
            DiscardOwned(ref _gremlinSprite, ref _gremlinTexture);
        }

        void DestroyRefinery()
        {
            _frontEndAudio?.StopStudioLogo();
            if (_globe != null) _globe.SetVisible(false);
            if (_globe != null) Discard(_globe.gameObject);
            _globe = null;
            if (_refineryRoot != null) _refineryRoot.SetActive(false);
            if (_refineryRoot != null) Discard(_refineryRoot);
            _refineryRoot = null;
            _refineryBackdrop = null;
            _globeImage = null;
            _creditLines = null;
            _credits = null;
            DiscardOwned(ref _refineryBackdropSprite, ref _refineryBackdropTexture);
        }

        void Cleanup()
        {
            DestroyIntro();
            DestroyGremlin();
            DestroyRefinery();
            if (_canvas != null) _canvas.gameObject.SetActive(false);
            if (_canvas != null) Discard(_canvas.gameObject);
            _canvas = null;
            _screen = null;
        }

        void OnDestroy()
        {
            if (CurrentStage != Stage.Completed) Cleanup();
        }

        void EnsureListener()
        {
            if (FindAnyObjectByType<AudioListener>() != null) return;
            var camera = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();
            if (camera != null) camera.gameObject.AddComponent<AudioListener>();
        }

        void BuildShell()
        {
            var canvasObject = new GameObject("Startup Canvas", typeof(Canvas), typeof(CanvasScaler));
            canvasObject.transform.SetParent(transform, false);
            _canvas = canvasObject.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(ReferenceWidth, ReferenceHeight);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            scaler.matchWidthOrHeight = 0f;

            // Black outside the 4:3 frame, including the side bars a 16:9 window leaves.
            var backdrop = CreateImage(canvasObject.transform, "Black Background");
            Stretch(backdrop.rectTransform);
            backdrop.color = Color.black;

            var screenObject = new GameObject("Screen", typeof(RectTransform));
            screenObject.transform.SetParent(canvasObject.transform, false);
            _screen = (RectTransform)screenObject.transform;
            _screen.anchorMin = new Vector2(0.5f, 0.5f);
            _screen.anchorMax = new Vector2(0.5f, 0.5f);
            _screen.pivot = new Vector2(0.5f, 0.5f);
            _screen.anchoredPosition = Vector2.zero;
            _screen.sizeDelta = new Vector2(RefineryScreen.ScreenWidth, RefineryScreen.ScreenHeight);
            _screen.localScale = new Vector3(1f, PixelAspectScale, 1f);
        }

        static bool TryBuildSprite(string id, out Texture2D texture, out Sprite sprite,
                                   out PaletteFile palette, out ContentProblem problem)
        {
            texture = null;
            sprite = null;
            palette = null;
            if (!MenuArt.TryRead(id, out byte[] bytes, out problem)) return false;
            var parsed = SpriteFile.Parse(bytes, id);
            if (!parsed.Ok)
            {
                problem = parsed.Problem;
                return false;
            }
            palette = parsed.Value.Palette;
            texture = SpriteTexture.Build(parsed.Value, palette, id);
            if (texture == null)
            {
                problem = new ContentProblem(ContentError.BadHeader, id + " has no size", id);
                return false;
            }
            sprite = SpriteTexture.ToSprite(texture, id);
            problem = null;
            return true;
        }

        static Image CreateImage(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.raycastTarget = false;
            image.preserveAspect = false;
            return image;
        }

        static RawImage CreateRawImage(Transform parent, string name, Texture texture)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<RawImage>();
            image.raycastTarget = false;
            image.texture = texture;
            image.color = Color.white;
            return image;
        }

        static TMP_Text CreateLabel(Transform parent, string name, string fontId, string paletteScreen)
        {
            return CreateLabelWithFont(parent, name, ScreenFonts.Build(fontId, paletteScreen));
        }

        static TMP_Text CreateLabelWithFont(Transform parent, string name, TMP_FontAsset font)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var label = go.GetComponent<TMP_Text>();
            if (font != null) label.font = font;
            else if (label.font == null) label.font = TMP_Settings.defaultFontAsset;
            label.raycastTarget = false;
            label.richText = false;
            return label;
        }

        static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        static void Place(RectTransform rect, float x, float top, float width, float height)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -top);
            rect.sizeDelta = new Vector2(width, height);
        }

        static bool ConfirmPressed()
        {
            if (GamepadUi.ConfirmButtonPressed()) return true;
            var mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame) return true;
            var keyboard = Keyboard.current;
            if (keyboard == null) return false;
            return keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame;
        }

        static bool AnyKeyPressed()
        {
            if (GamepadUi.ConfirmButtonPressed() || GamepadUi.BackButtonPressed()) return true;
            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.anyKey.wasPressedThisFrame) return true;
            var mouse = Mouse.current;
            return mouse != null && (mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame);
        }

        static bool VersionHeld()
        {
            var keyboard = Keyboard.current;
            return keyboard != null && keyboard.vKey.isPressed;
        }

        static char PressedLetter()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null) return '\0';
            for (int i = 0; i < LetterKeys.Length; i++)
                if (keyboard[LetterKeys[i]].wasPressedThisFrame) return (char)('A' + i);
            return '\0';
        }

        static void DiscardOwned(ref Sprite sprite, ref Texture2D texture)
        {
            if (sprite != null) Discard(sprite);
            if (texture != null) Discard(texture);
            sprite = null;
            texture = null;
        }

        static void Discard(Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) Destroy(value);
            else DestroyImmediate(value);
        }
    }
}
