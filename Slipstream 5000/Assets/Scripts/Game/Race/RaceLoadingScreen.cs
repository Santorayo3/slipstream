// The race's loading cover: the original's race setup takes a moment to load and the player's
// craft is only placed by its spawn pass.  Before that the driver record has no entity handle
// (or its entity has no world position yet), so the camera reads the origin and shows an
// arbitrary view.  A black screen with "Loading" covers everything until the player is placed
// at the start, then fades out quickly.  This is the port's presentation (Tier B), not a rule
// read from the original's draw code.
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Race loading screen")]
    [DefaultExecutionOrder(100)]                 // after RaceSession's LateUpdate picked the frames
    [DisallowMultipleComponent]
    public sealed class RaceLoadingScreen : MonoBehaviour
    {
        public const string LoadingText = "Loading";

        /// <summary>How long the cover takes to fade once the player's craft is placed.</summary>
        public const float FadeSeconds = 0.35f;

        public const float ReferenceWidth = 320f;
        public const float ReferenceHeight = 240f;
        public const int SortingOrder = 1000;

        [SerializeField] RaceSession session;

        Canvas _canvas;
        CanvasGroup _group;
        float _alpha = 1f;
        bool _fading;

        public bool IsShowing => _canvas != null && _alpha > 0f;
        public bool IsFading => _fading;
        public float Alpha => _alpha;

        void Awake()
        {
            if (session == null) session = GetComponent<RaceSession>();
            if (session == null) session = FindFirstObjectByType<RaceSession>();
            if (_canvas == null) BuildOverlay();
        }

        void OnDestroy()
        {
            if (_canvas != null) Destroy(_canvas.gameObject);
        }

        /// <summary>
        /// Runs after RaceSession's LateUpdate (order -50), where the presentation picks the two
        /// frames it blends: the cover opens only once both of them carry the placed craft.
        /// </summary>
        void LateUpdate()
        {
            if (_group == null) return;

            if (!_fading)
            {
                if (session == null || !session.PlayerAtStart) return;
                _fading = true;
            }

            _alpha = Mathf.MoveTowards(_alpha, 0f, Time.unscaledDeltaTime / FadeSeconds);
            _group.alpha = _alpha;
            if (_alpha > 0f) return;

            _canvas.gameObject.SetActive(false);
        }

        void BuildOverlay()
        {
            var canvasGo = new GameObject("Race Loading Canvas", typeof(Canvas), typeof(CanvasScaler),
                                          typeof(CanvasGroup));
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = SortingOrder;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(ReferenceWidth, ReferenceHeight);
            scaler.matchWidthOrHeight = 0f;
            _group = canvasGo.GetComponent<CanvasGroup>();
            _group.alpha = 1f;
            _group.interactable = false;
            _group.blocksRaycasts = false;

            var backgroundGo = new GameObject("Black", typeof(RectTransform), typeof(Image));
            backgroundGo.transform.SetParent(canvasGo.transform, false);
            var background = backgroundGo.GetComponent<Image>();
            background.color = Color.black;
            background.raycastTarget = false;
            var backgroundRect = backgroundGo.GetComponent<RectTransform>();
            backgroundRect.anchorMin = Vector2.zero;
            backgroundRect.anchorMax = Vector2.one;
            backgroundRect.offsetMin = Vector2.zero;
            backgroundRect.offsetMax = Vector2.zero;

            var labelGo = new GameObject("Loading", typeof(RectTransform), typeof(TextMeshProUGUI));
            labelGo.transform.SetParent(canvasGo.transform, false);
            var label = labelGo.GetComponent<TextMeshProUGUI>();
            var font = TMP_Settings.defaultFontAsset;
            if (font != null) label.font = font;
            label.fontSize = 24f;
            label.color = Color.white;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.Normal;
            label.overflowMode = TextOverflowModes.Overflow;
            label.raycastTarget = false;
            label.text = LoadingText;

            var rect = labelGo.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(ReferenceWidth - 24f, 60f);
            rect.anchoredPosition = Vector2.zero;
        }
    }
}
