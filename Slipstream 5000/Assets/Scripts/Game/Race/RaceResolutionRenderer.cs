// The Detail panel's Resolution setting in the race scene.
//
// High (0) leaves the cameras rendering straight to the display, exactly as before.  Medium (1)
// and Low (2) render the race's 3D cameras into one virtual render texture whose height is 480 or
// 240 pixels and whose width follows the display's aspect ratio; a full-screen presenter canvas
// behind the HUD (and behind the pause/configuration overlays) displays that texture.  The
// display resolution, the HUD canvases and the rear-view mirror's own render texture are
// untouched.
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

        /// <summary>The presenter sits behind the HUD (order 0), pause menu (5) and configuration (10).</summary>
        public const int PresenterSortingOrder = -100;

        readonly List<Camera> _cameras = new List<Camera>();

        ConfigurationSettings _settings;
        RenderTexture _texture;
        int _requestedHeight;
        Canvas _presenterCanvas;
        RawImage _presenterImage;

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
        public static Vector2Int TextureSize(int height, int screenWidth, int screenHeight)
        {
            if (height <= 0) return Vector2Int.zero;
            float aspect = Mathf.Max(1, screenWidth) / (float)Mathf.Max(1, screenHeight);
            return new Vector2Int(Mathf.Max(1, Mathf.RoundToInt(height * aspect)), height);
        }

        public RenderTexture Texture => _texture;

        public int VirtualHeight => _requestedHeight;

        public bool VirtualResolutionActive => _texture != null;

        /// <summary>The texture the presenter canvas displays, or null while High resolution is active.</summary>
        public Texture PresentedTexture => _presenterImage != null ? _presenterImage.texture : null;

        public Canvas PresenterCanvas => _presenterCanvas;

        void Awake()
        {
            if (ConfigurationSettings.Current == null) ConfigurationSettings.EnsureLoaded();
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
        }

        void OnSettingsChanged() => Apply(ConfigurationSettings.Current);

        void Update()
        {
            if (_texture == null || _requestedHeight <= 0) return;
            Vector2Int size = TextureSize(_requestedHeight, Screen.width, Screen.height);
            if (_texture.width == size.x && _texture.height == size.y) return;
            Apply(_settings);
        }

        /// <summary>Re-applies a settings object's Resolution (the scene calls it through Changed).</summary>
        public void Apply(ConfigurationSettings settings)
        {
            _settings = settings ?? ConfigurationSettings.Defaults();
            int height = HeightFor(_settings.resolution);
            if (height <= 0)
            {
                DisableVirtualResolution();
                return;
            }
            EnsureTexture(height);
        }

        void EnsureTexture(int height)
        {
            _requestedHeight = height;
            Vector2Int size = TextureSize(height, Screen.width, Screen.height);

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
            foreach (RaceCamera raceCamera in FindObjectsByType<RaceCamera>(FindObjectsInactive.Include,
                                                                           FindObjectsSortMode.None))
            {
                Camera camera = raceCamera.GetComponent<Camera>();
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
}
