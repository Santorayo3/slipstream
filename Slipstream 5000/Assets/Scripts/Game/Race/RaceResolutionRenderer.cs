// The Detail panel's Resolution and Aspect Ratio settings in the race scene.
//
// High (0) leaves the cameras rendering straight to the display, exactly as before.  Medium (1)
// and Low (2) render the race's 3D cameras into one virtual render texture whose height is 480 or
// 240 pixels; its width follows the display's aspect ratio (or is 4:3 when Aspect Ratio is 4:3);
// a full-screen presenter canvas behind the HUD (and behind the pause/configuration overlays)
// displays that texture.  The display resolution, the HUD canvases and the rear-view mirror's own
// render texture are untouched.
//
// Aspect Ratio Wide (0) leaves the layout as before (Hor+).  4:3 (1) fits the race into a centred
// 4:3 rectangle: the 3D cameras' viewports are inset into it, the HUD canvases' elements are laid
// out inside it, and black side bars cover the rest of the display - the original's 4:3 viewport.
//
// The texture's normalised viewport rectangles therefore split the same 480/240-pixel-high
// virtual frame in the split screen as the display splits the screen in one player.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Race resolution renderer")]
    [DisallowMultipleComponent]
    public sealed class RaceResolutionRenderer : MonoBehaviour
    {
        public const int MediumHeight = 480;
        public const int LowHeight = 240;

        /// <summary>The original 320x200 frame was shown on a 4:3 screen; 4:3 is that frame.</summary>
        public const float OriginalAspect = 4f / 3f;

        /// <summary>The original screen is 320 columns wide; columns 0..3 and 316..319 are black.</summary>
        public const int ScreenColumns = 320;
        public const int ViewportLeftColumn = 4;
        public const int ViewportRightColumn = 315;

        /// <summary>The presenter sits behind the HUD (order 0), pause menu (5) and configuration (10).</summary>
        public const int PresenterSortingOrder = -100;

        /// <summary>Black side bars cover the display outside the 4:3 rectangle, below the HUD.</summary>
        public const int AspectBarSortingOrder = -50;

        readonly List<Camera> _cameras = new List<Camera>();
        readonly List<RaceCamera> _raceCameras = new List<RaceCamera>();
        readonly List<Canvas> _hudCanvases = new List<Canvas>();
        readonly List<RectTransform> _hudFrames = new List<RectTransform>();

        ConfigurationSettings _settings;
        RenderTexture _texture;
        int _requestedHeight;
        Canvas _presenterCanvas;
        RawImage _presenterImage;
        Canvas _barsCanvas;
        Image _barLeft, _barRight, _barTop, _barBottom;
        bool _fourThree;
        int _screenWidth, _screenHeight;

        /// <summary>The virtual height for a Resolution value: 0 for High, 480 for Medium, 240 for Low.</summary>
        public static int HeightFor(int resolution)
        {
            switch (resolution)
            {
                case 1: return MediumHeight;
                case 2: return LowHeight;
                default: return 0;
            }
        }

        /// <summary>The virtual texture's size for a height and a display size (width follows aspect).</summary>
        public static Vector2Int TextureSize(int height, int screenWidth, int screenHeight) =>
            TextureSize(height, screenWidth, screenHeight, ConfigurationSettings.AspectWide);

        /// <summary>
        /// The virtual texture's size: wide mode follows the display's aspect ratio; 4:3 mode is
        /// always 4:3, the frame the presenter then centres on the display.
        /// </summary>
        public static Vector2Int TextureSize(int height, int screenWidth, int screenHeight, int aspectRatio)
        {
            if (height <= 0) return Vector2Int.zero;
            float aspect = aspectRatio == ConfigurationSettings.AspectFourThree
                ? OriginalAspect
                : Mathf.Max(1, screenWidth) / (float)Mathf.Max(1, screenHeight);
            return new Vector2Int(Mathf.Max(1, Mathf.RoundToInt(height * aspect)), height);
        }

        /// <summary>
        /// The normalised display rectangle a target aspect fits inside: full height with side bars
        /// on a wider screen, full width with top/bottom bars on a narrower one, exactly full at 4:3.
        /// </summary>
        public static Rect AspectRect(float screenAspect, float targetAspect = OriginalAspect)
        {
            if (screenAspect <= 0f || targetAspect <= 0f) return new Rect(0f, 0f, 1f, 1f);
            if (screenAspect > targetAspect)
            {
                float width = targetAspect / screenAspect;
                return new Rect((1f - width) * 0.5f, 0f, width, 1f);
            }
            if (screenAspect < targetAspect)
            {
                float height = screenAspect / targetAspect;
                return new Rect(0f, (1f - height) * 0.5f, 1f, height);
            }
            return new Rect(0f, 0f, 1f, 1f);
        }

        /// <summary>
        /// A base viewport (a camera's full-screen or split half rect) placed inside the fitted 4:3
        /// rectangle; Wide returns the base rect unchanged.
        /// </summary>
        public static Rect ViewportRect(Rect baseRect, float screenAspect, int aspectRatio)
        {
            if (aspectRatio != ConfigurationSettings.AspectFourThree) return baseRect;
            Rect fit = AspectRect(screenAspect, OriginalAspect);
            return new Rect(fit.x + baseRect.x * fit.width, fit.y + baseRect.y * fit.height,
                            baseRect.width * fit.width, baseRect.height * fit.height);
        }

        /// <summary>The size a full canvas rect takes when fitted to <paramref name="targetAspect"/>.</summary>
        public static Vector2 FitSize(float width, float height, float targetAspect = OriginalAspect)
        {
            if (width <= 0f || height <= 0f || targetAspect <= 0f) return new Vector2(width, height);
            float aspect = width / height;
            if (aspect > targetAspect) return new Vector2(height * targetAspect, height);
            if (aspect < targetAspect) return new Vector2(width, width / targetAspect);
            return new Vector2(width, height);
        }

        /// <summary>
        /// The 312-column viewport inside a fitted 4:3 rectangle: the original draws its scene and
        /// console in columns 4..315 and leaves columns 0..3 and 316..319 black on every row.
        /// </summary>
        public static Rect AspectContentRect(Rect fit)
        {
            float margin = fit.width * (ViewportLeftColumn / (float)ScreenColumns);
            return new Rect(fit.xMin + margin, fit.yMin,
                            fit.width - 2f * margin, fit.height);
        }

        public RenderTexture Texture => _texture;

        public int VirtualHeight => _requestedHeight;

        public bool VirtualResolutionActive => _texture != null;

        /// <summary>True while the 4:3 Aspect Ratio is active and the presentation is letterboxed.</summary>
        public bool FourThreeActive => _fourThree;

        /// <summary>The normalised display rectangle the race view occupies (full in Wide).</summary>
        public Rect AspectViewport =>
            _fourThree && Screen.height > 0 ? AspectRect(Screen.width / (float)Screen.height) : new Rect(0f, 0f, 1f, 1f);

        /// <summary>The texture the presenter canvas displays, or null while High resolution is active.</summary>
        public Texture PresentedTexture => _presenterImage != null ? _presenterImage.texture : null;

        public Canvas PresenterCanvas => _presenterCanvas;

        /// <summary>The black side-bar canvas, or null while 4:3 has not been active.</summary>
        public Canvas AspectBarsCanvas => _barsCanvas;

        /// <summary>The HUD canvas's 4:3 frame, when race presentation has created one for it.</summary>
        public RectTransform HudFrameOf(Canvas canvas)
        {
            if (canvas == null) return null;
            for (int i = 0; i < _hudCanvases.Count && i < _hudFrames.Count; i++)
                if (_hudCanvases[i] == canvas) return _hudFrames[i];
            return null;
        }

        void Awake()
        {
            if (ConfigurationSettings.Current == null) ConfigurationSettings.EnsureLoaded();
            RefreshRaceCameras();
            Apply(ConfigurationSettings.Current);
        }

        void OnEnable()
        {
            ConfigurationSettings.Changed += OnSettingsChanged;
        }

        void OnDisable()
        {
            ConfigurationSettings.Changed -= OnSettingsChanged;
            DisableVirtualResolution();
            ResetAspectPresentation();
        }

        void OnDestroy()
        {
            ConfigurationSettings.Changed -= OnSettingsChanged;
            DisableVirtualResolution();
            if (_presenterCanvas != null)
            {
                GameObject go = _presenterCanvas.gameObject;
                if (Application.isPlaying) Destroy(go);
                else DestroyImmediate(go);
                _presenterCanvas = null;
                _presenterImage = null;
            }
            if (_barsCanvas != null)
            {
                GameObject go = _barsCanvas.gameObject;
                if (Application.isPlaying) Destroy(go);
                else DestroyImmediate(go);
                _barsCanvas = null;
                _barLeft = _barRight = _barTop = _barBottom = null;
            }
        }

        void OnSettingsChanged() => Apply(ConfigurationSettings.Current);

        void Update()
        {
            if (Screen.width == _screenWidth && Screen.height == _screenHeight) return;
            _screenWidth = Screen.width;
            _screenHeight = Screen.height;
            Apply(_settings);
        }

        void LateUpdate()
        {
            // RaceCamera.Awake sets its full/split rect; re-assert the fitted viewport after it and
            // whenever the display changes.  The layouts are cheap and idempotent.
            ApplyAspectPresentation();
        }

        /// <summary>Re-applies a settings object's Resolution and Aspect Ratio (the scene calls it through Changed).</summary>
        public void Apply(ConfigurationSettings settings)
        {
            _settings = settings ?? ConfigurationSettings.Defaults();
            RefreshRaceCameras();
            int height = HeightFor(_settings.resolution);
            if (height <= 0)
            {
                DisableVirtualResolution();
            }
            else
            {
                EnsureTexture(height);
            }
            ApplyAspectPresentation();
        }

        void RefreshRaceCameras()
        {
            _raceCameras.Clear();
            foreach (RaceCamera raceCamera in FindObjectsByType<RaceCamera>(FindObjectsInactive.Include,
                                                                           FindObjectsSortMode.None))
                if (raceCamera != null) _raceCameras.Add(raceCamera);
        }

        bool SettingsFourThree => _settings != null &&
                                  _settings.aspectRatio == ConfigurationSettings.AspectFourThree;

        void EnsureTexture(int height)
        {
            _requestedHeight = height;
            int aspect = _settings != null ? _settings.aspectRatio : ConfigurationSettings.AspectWide;
            Vector2Int size = TextureSize(height, Screen.width, Screen.height, aspect);

            if (_texture == null || _texture.width != size.x || _texture.height != size.y)
            {
                RenderTexture old = _texture;
                _texture = CreateTexture(size, height);
                if (old != null) ReleaseTexture(old);
            }

            EnsurePresenter();
            if (_presenterImage != null && _presenterImage.texture != _texture)
                _presenterImage.texture = _texture;
            if (_presenterCanvas != null && !_presenterCanvas.gameObject.activeSelf)
                _presenterCanvas.gameObject.SetActive(true);

            _cameras.Clear();
            if (_raceCameras.Count == 0) RefreshRaceCameras();
            foreach (RaceCamera raceCamera in _raceCameras)
            {
                Camera camera = raceCamera != null ? raceCamera.GetComponent<Camera>() : null;
                if (camera == null || _cameras.Contains(camera)) continue;
                _cameras.Add(camera);
                if (camera.targetTexture != _texture) camera.targetTexture = _texture;
            }
        }

        static RenderTexture CreateTexture(Vector2Int size, int height)
        {
            var texture = new RenderTexture(size.x, size.y, 24, RenderTextureFormat.ARGB32,
                                            RenderTextureReadWrite.sRGB)
            {
                name = "Race view (" + height + "p)",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
                autoGenerateMips = false,
                antiAliasing = Mathf.Max(1, QualitySettings.antiAliasing),
            };
            texture.Create();
            return texture;
        }

        void EnsurePresenter()
        {
            if (_presenterCanvas != null) return;

            var canvasGo = new GameObject("Race View Presenter", typeof(Canvas));
            canvasGo.transform.SetParent(transform, false);
            _presenterCanvas = canvasGo.GetComponent<Canvas>();
            _presenterCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _presenterCanvas.sortingOrder = PresenterSortingOrder;
            _presenterCanvas.pixelPerfect = false;

            var backgroundGo = new GameObject("Background", typeof(RectTransform), typeof(Image));
            backgroundGo.transform.SetParent(canvasGo.transform, false);
            var background = backgroundGo.GetComponent<Image>();
            background.color = Color.black;
            background.raycastTarget = false;
            Stretch(backgroundGo.GetComponent<RectTransform>());

            var pictureGo = new GameObject("Picture", typeof(RectTransform), typeof(RawImage));
            pictureGo.transform.SetParent(canvasGo.transform, false);
            _presenterImage = pictureGo.GetComponent<RawImage>();
            _presenterImage.color = Color.white;
            _presenterImage.raycastTarget = false;
            Stretch(pictureGo.GetComponent<RectTransform>());
        }

        static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        void ApplyAspectPresentation()
        {
            _fourThree = SettingsFourThree;
            _screenWidth = Screen.width;
            _screenHeight = Screen.height;
            float screenAspect = Mathf.Max(1, Screen.width) / (float)Mathf.Max(1, Screen.height);
            bool virtualActive = _texture != null;

            if (_raceCameras.Count == 0) RefreshRaceCameras();
            foreach (RaceCamera raceCamera in _raceCameras)
            {
                if (raceCamera == null) continue;
                Camera camera = raceCamera.GetComponent<Camera>();
                if (camera == null) continue;
                bool split = raceCamera.Session != null && raceCamera.Session.IsSplitScreen;
                Rect baseRect = RaceCamera.ViewportRect(split, raceCamera.Player);
                if (virtualActive)
                {
                    // The render texture is itself 4:3 in 4:3 mode, so the cameras keep the
                    // full/split rects inside it; the presenter fits the texture on the display.
                    camera.rect = baseRect;
                    if (camera.targetTexture != _texture) camera.targetTexture = _texture;
                }
                else
                {
                    camera.rect = ViewportRect(baseRect, screenAspect, _fourThree
                        ? ConfigurationSettings.AspectFourThree
                        : ConfigurationSettings.AspectWide);
                    if (camera.targetTexture == _texture) camera.targetTexture = null;
                }
            }

            ApplyPresenterLayout();

            if (_fourThree)
            {
                EnsureAspectBars();
                LayoutAspectBars(AspectRect(screenAspect));
                if (_barsCanvas != null && !_barsCanvas.gameObject.activeSelf)
                    _barsCanvas.gameObject.SetActive(true);
            }
            else if (_barsCanvas != null && _barsCanvas.gameObject.activeSelf)
            {
                _barsCanvas.gameObject.SetActive(false);
            }

            ApplyHudFrames();
        }

        void ApplyPresenterLayout()
        {
            if (_presenterImage == null) return;
            RectTransform rect = _presenterImage.rectTransform;
            if (!_fourThree || _texture == null)
            {
                Stretch(rect);
                return;
            }
            Rect fit = AspectRect(Screen.width / (float)Mathf.Max(1, Screen.height));
            rect.anchorMin = new Vector2(fit.xMin, fit.yMin);
            rect.anchorMax = new Vector2(fit.xMax, fit.yMax);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        void EnsureAspectBars()
        {
            if (_barsCanvas != null) return;
            var canvasGo = new GameObject("Race Aspect Bars", typeof(Canvas));
            canvasGo.transform.SetParent(transform, false);
            _barsCanvas = canvasGo.GetComponent<Canvas>();
            _barsCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _barsCanvas.sortingOrder = AspectBarSortingOrder;
            _barsCanvas.pixelPerfect = false;
            _barLeft = CreateBar("Left", canvasGo.transform);
            _barRight = CreateBar("Right", canvasGo.transform);
            _barTop = CreateBar("Top", canvasGo.transform);
            _barBottom = CreateBar("Bottom", canvasGo.transform);
            canvasGo.SetActive(false);
        }

        static Image CreateBar(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.color = Color.black;
            image.raycastTarget = false;
            return image;
        }

        void LayoutAspectBars(Rect fit)
        {
            if (_barLeft == null) return;
            // The bars cover the letterbox AND the original's four black columns on each side,
            // so the 312-column console and HUD elements meet the bars exactly.
            Rect content = AspectContentRect(fit);
            SetBarRect(_barLeft, 0f, 0f, content.xMin, 1f);
            SetBarRect(_barRight, content.xMax, 0f, 1f, 1f);
            SetBarRect(_barTop, 0f, fit.yMax, 1f, 1f);
            SetBarRect(_barBottom, 0f, 0f, 1f, fit.yMin);
        }

        static void SetBarRect(Image bar, float minX, float minY, float maxX, float maxY)
        {
            RectTransform rect = bar.rectTransform;
            rect.anchorMin = new Vector2(minX, minY);
            rect.anchorMax = new Vector2(maxX, maxY);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        void RefreshHudCanvases()
        {
            _hudCanvases.Clear();
            foreach (RaceHud hud in FindObjectsByType<RaceHud>(FindObjectsInactive.Include,
                                                               FindObjectsSortMode.None))
            {
                if (hud == null) continue;
                Canvas canvas = hud.GetComponentInParent<Canvas>(true);
                if (canvas == null) continue;
                canvas = canvas.rootCanvas;
                if (canvas != null && !_hudCanvases.Contains(canvas)) _hudCanvases.Add(canvas);
            }
        }

        void ApplyHudFrames()
        {
            if (_hudCanvases.Count == 0) RefreshHudCanvases();
            while (_hudFrames.Count < _hudCanvases.Count) _hudFrames.Add(null);
            while (_hudFrames.Count > _hudCanvases.Count) _hudFrames.RemoveAt(_hudFrames.Count - 1);

            for (int i = 0; i < _hudCanvases.Count; i++)
            {
                Canvas canvas = _hudCanvases[i];
                if (canvas == null) { _hudFrames[i] = null; continue; }
                RectTransform frame = _hudFrames[i];
                if (frame == null || frame.parent != canvas.transform)
                    frame = FindOrCreateHudFrame(canvas);
                _hudFrames[i] = frame;
                if (frame == null) continue;

                float width = 0f, height = 0f;
                RectTransform root = canvas.transform as RectTransform;
                if (root != null)
                {
                    width = root.rect.width;
                    height = root.rect.height;
                }
                if (TryScaledCanvasSize(canvas, out float scaledWidth, out float scaledHeight))
                {
                    bool rootMatches = width > 0f && height > 0f &&
                                       Mathf.Abs(height - scaledHeight) <= Mathf.Max(1f, scaledHeight * 0.02f);
                    if (!rootMatches)
                    {
                        width = scaledWidth;
                        height = scaledHeight;
                    }
                }
                else if (width <= 0f || height <= 0f)
                {
                    width = Mathf.Max(1, Screen.width);
                    height = Mathf.Max(1, Screen.height);
                }

                frame.anchorMin = frame.anchorMax = frame.pivot = new Vector2(0.5f, 0.5f);
                frame.anchoredPosition = Vector2.zero;
                frame.sizeDelta = _fourThree ? FitSize(width, height) : new Vector2(width, height);
                RaceAspectFrame frameState = frame.GetComponent<RaceAspectFrame>();
                if (frameState != null) frameState.FourThree = _fourThree;

                // HUD code may add elements (the view-name label) after this renderer starts, so
                // every direct child other than the frame is moved under it.
                for (int c = canvas.transform.childCount - 1; c >= 0; c--)
                {
                    Transform child = canvas.transform.GetChild(c);
                    if (child == frame) continue;
                    if (child.GetComponent<RaceAspectFrame>() != null) continue;
                    child.SetParent(frame, false);
                }
            }
        }

        static RectTransform FindOrCreateHudFrame(Canvas canvas)
        {
            for (int i = 0; i < canvas.transform.childCount; i++)
            {
                RectTransform child = canvas.transform.GetChild(i) as RectTransform;
                if (child != null && child.GetComponent<RaceAspectFrame>() != null) return child;
            }

            var go = new GameObject("Race Aspect Frame", typeof(RectTransform), typeof(RaceAspectFrame));
            var frame = (RectTransform)go.transform;
            frame.SetParent(canvas.transform, false);
            frame.SetAsFirstSibling();
            frame.anchorMin = frame.anchorMax = frame.pivot = new Vector2(0.5f, 0.5f);
            frame.anchoredPosition = Vector2.zero;
            go.GetComponent<RaceAspectFrame>().Canvas = canvas;
            return frame;
        }

        /// <summary>
        /// The logical size the canvas's <see cref="CanvasScaler"/> gives it on the current display.
        /// Other presentation code (the track preview) uses the same calculation for its frame.
        /// </summary>
        public static bool TryScaledCanvasSize(Canvas canvas, out float width, out float height)
        {
            width = height = 0f;
            CanvasScaler scaler = canvas != null ? canvas.GetComponent<CanvasScaler>() : null;
            if (scaler == null || scaler.uiScaleMode != CanvasScaler.ScaleMode.ScaleWithScreenSize ||
                Screen.width <= 0 || Screen.height <= 0) return false;
            Vector2 reference = scaler.referenceResolution;
            if (reference.x <= 0f || reference.y <= 0f) return false;

            float scale;
            if (scaler.screenMatchMode == CanvasScaler.ScreenMatchMode.Expand)
                scale = Mathf.Min(Screen.width / reference.x, Screen.height / reference.y);
            else if (scaler.screenMatchMode == CanvasScaler.ScreenMatchMode.Shrink)
                scale = Mathf.Max(Screen.width / reference.x, Screen.height / reference.y);
            else
            {
                float logWidth = Mathf.Log(Screen.width / reference.x, 2f);
                float logHeight = Mathf.Log(Screen.height / reference.y, 2f);
                scale = Mathf.Pow(2f, Mathf.Lerp(logWidth, logHeight, Mathf.Clamp01(scaler.matchWidthOrHeight)));
            }
            if (scale <= 0f) return false;
            width = Screen.width / scale;
            height = Screen.height / scale;
            return true;
        }

        void ResetAspectPresentation()
        {
            _fourThree = false;
            if (_raceCameras.Count == 0) RefreshRaceCameras();
            foreach (RaceCamera raceCamera in _raceCameras)
            {
                if (raceCamera == null) continue;
                Camera camera = raceCamera.GetComponent<Camera>();
                if (camera == null) continue;
                bool split = raceCamera.Session != null && raceCamera.Session.IsSplitScreen;
                camera.rect = RaceCamera.ViewportRect(split, raceCamera.Player);
            }
            if (_presenterImage != null) Stretch(_presenterImage.rectTransform);
            if (_barsCanvas != null && _barsCanvas.gameObject.activeSelf)
                _barsCanvas.gameObject.SetActive(false);
            ApplyHudFrames();
        }

        void DisableVirtualResolution()
        {
            if (_texture != null)
            {
                foreach (RaceCamera raceCamera in FindObjectsByType<RaceCamera>(FindObjectsInactive.Include,
                                                                               FindObjectsSortMode.None))
                {
                    Camera camera = raceCamera.GetComponent<Camera>();
                    if (camera != null && camera.targetTexture == _texture) camera.targetTexture = null;
                }
            }

            foreach (Camera camera in _cameras)
            {
                if (camera != null && camera.targetTexture == _texture) camera.targetTexture = null;
            }
            _cameras.Clear();

            if (_presenterImage != null) _presenterImage.texture = null;
            if (_presenterCanvas != null && _presenterCanvas.gameObject.activeSelf)
                _presenterCanvas.gameObject.SetActive(false);

            if (_texture != null)
            {
                ReleaseTexture(_texture);
                _texture = null;
            }
            _requestedHeight = 0;
        }

        static void ReleaseTexture(RenderTexture texture)
        {
            if (texture == null) return;
            texture.Release();
            if (Application.isPlaying) Destroy(texture);
            else DestroyImmediate(texture);
        }
    }

    /// <summary>Marks the centred HUD sub-rect a race's 4:3 presentation lays its elements out in.</summary>
    public sealed class RaceAspectFrame : MonoBehaviour
    {
        public Canvas Canvas { get; set; }
        public bool FourThree { get; set; }
    }
}
