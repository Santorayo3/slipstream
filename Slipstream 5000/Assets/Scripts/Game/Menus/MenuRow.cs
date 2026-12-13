// One row of a front-end menu: the button bitmap the original blits and the rectangle it occupies.
//
// The rectangle is not authored here - it is the one MAINBT_<n>.SPR carries in its own header
// (+0x04 x, +0x06 y, +0x00 width, +0x02 height), which is what FUN_0005b87f returns to the widget at
// 0x4CF09.  The hover state swaps MAINBT_<n> for MAINBTH<n>, the two bitmaps the widget loads for
// every row (0x4D045 sets '_', 0x4D072 sets 'H'), and the dissolve level is the widget's
// [0x4D434] tweened 0..0xFFFF (FUN_00029ba8).
using Slipstream.Content;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Menu row")]
    [RequireComponent(typeof(Image))]
    public sealed class MenuRow : MonoBehaviour
    {
        [Tooltip("MAINBT_<n>.SPR's n, 1-based (the archive carries 1..6).")]
        [SerializeField] int number = 1;

        [Tooltip("The .ST0 tag whose text is stamped into the bitmap, e.g. \"OPT1\".")]
        [SerializeField] string stringTag = "";

        [Tooltip("The authored label, shown until the content path has composited the real bitmap.")]
        [SerializeField] TMP_Text previewLabel;

        Image _image;
        RectTransform _rect;
        Material _material;
        MenuButtonArt _art;
        bool _hovered;
        ushort _level = 0xFFFF;
        bool _warnedFade;

        public int Number => number;
        public string Tag => stringTag;
        public bool HasArt => _art.IsValid;
        public bool Built { get; private set; }
        public int X { get { return _art.IsValid ? _art.X : 0; } }
        public int Y { get { return _art.IsValid ? _art.Y : 0; } }
        public int Width { get { return _art.IsValid ? _art.Width : 120; } }
        public int Height { get { return _art.IsValid ? _art.Height : 15; } }

        void Awake()
        {
            _image = GetComponent<Image>();
            _rect = (RectTransform)transform;
            _image.raycastTarget = false;
        }

        void OnDestroy()
        {
            if (_material != null) Destroy(_material);
            if (!_art.IsValid) return;

            if (_art.Normal != null)
            {
                var texture = _art.Normal.texture;
                Destroy(_art.Normal);
                if (texture != null) Destroy(texture);
            }
            if (_art.Highlight != null)
            {
                var texture = _art.Highlight.texture;
                Destroy(_art.Highlight);
                if (texture != null) Destroy(texture);
            }
        }

        /// <summary>For the scene builder and the tests.</summary>
        public void Configure(int rowNumber, string rowTag, TMP_Text preview = null)
        {
            number = rowNumber;
            stringTag = rowTag ?? "";
            if (preview != null) previewLabel = preview;
        }

        /// <summary>
        /// Build the row from the user's archive - rectangle and both bitmaps with the label stamped
        /// in.  The authored sprite stays when this fails, so the scene is never blank.
        /// </summary>
        public bool Build(out ContentProblem problem)
        {
            if (_image == null) _image = GetComponent<Image>();
            if (_rect == null) _rect = (RectTransform)transform;

            Built = false;
            if (!MenuArt.TryReadLabel(stringTag, out string label, out problem)) return false;
            if (!MenuArt.TryBuild(number, label, out _art, out problem)) return false;

            var material = CreateDissolveMaterial(_art.Width, _art.Height);
            if (material != null)
            {
                _image.material = material;
                _material = material;
                _material.SetFloat("_Level", _level);
            }

            if (previewLabel != null) previewLabel.gameObject.SetActive(false);

            _rect.anchorMin = new Vector2(0f, 1f);
            _rect.anchorMax = new Vector2(0f, 1f);
            _rect.pivot = new Vector2(0f, 1f);
            _rect.anchoredPosition = new Vector2(_art.X, -_art.Y);
            _rect.sizeDelta = new Vector2(_art.Width, _art.Height);

            ApplySprite();
            Built = true;
            return true;
        }

        /// <summary>True when the point (x, y), measured from the screen's top-left, is inside the row.</summary>
        public bool Contains(float x, float y) =>
            x >= X && x < X + Width && y >= Y && y < Y + Height;

        public void SetHovered(bool hovered)
        {
            if (_hovered == hovered) return;
            _hovered = hovered;
            ApplySprite();
        }

        /// <summary>
        /// The widget's per-row blit level (FUN_0003259e's BX).  0xFFFF draws the bitmap solid; below
        /// that it dissolves.  The row the pointer confirmed is kept solid while the others go
        /// (FUN_0004d2c5 forces 0xFFFF for the selected row).
        /// </summary>
        public void SetLevel(ushort level)
        {
            _level = level;

            // a row the archive could not supply keeps the authored picture, so a scene without a
            // content source still shows its menu instead of an empty screen
            if (!Built) return;

            if (_material != null)
            {
                _material.SetFloat("_Level", level);
                return;
            }

            // no dissolve shader (stripped or not imported): a plain fade keeps the screen usable
            if (!_warnedFade)
            {
                _warnedFade = true;
                Debug.LogWarning("MenuRow: the dissolve shader is missing - falling back to a fade", this);
            }

            var colour = _image.color;
            colour.a = level / 65535f;
            _image.color = colour;
            if (previewLabel != null)
            {
                var labelColour = previewLabel.color;
                labelColour.a = colour.a;
                previewLabel.color = labelColour;
            }
        }

        void ApplySprite()
        {
            if (_image == null) return;
            if (_art.IsValid)
            {
                _image.sprite = _hovered ? _art.Highlight : _art.Normal;
                _image.preserveAspect = false;
                return;
            }
            _image.preserveAspect = false;
        }

        static Material CreateDissolveMaterial(int width, int height)
        {
            var shader = Shader.Find("Slipstream/Menu Dissolve");
            if (shader == null) return null;

            var pattern = MenuArt.Pattern(width, height);
            if (pattern == null) return null;

            var material = new Material(shader) { name = "menu row (dissolve)", hideFlags = HideFlags.DontSave };
            material.SetTexture("_Pattern", pattern);
            material.SetFloat("_Level", 65535f);
            return material;
        }
    }
}

