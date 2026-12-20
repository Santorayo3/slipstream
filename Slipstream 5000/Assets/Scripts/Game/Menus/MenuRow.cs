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
        TMP_Text _label;
        Material _labelMaterial;
        Material _labelSource;
        readonly Vector3[] _corners = new Vector3[4];

        public int Number => number;
        public string Tag => stringTag;
        public bool HasArt => _art.IsValid;
        public bool Built { get; private set; }

        /// <summary>The line the row currently shows, for tests and probes.</summary>
        public string LabelText => _label != null ? _label.text : null;

        /// <summary>The row's TMP label (the gamepad highlight box goes under it).</summary>
        public TMP_Text Label => _label != null ? _label : previewLabel;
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
            if (_labelMaterial != null) Destroy(_labelMaterial);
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
        /// Build the row from the user's archive - the rectangle and both bitmaps - and put the label's
        /// line over them.  The authored sprite stays when this fails, so the scene is never blank.
        /// </summary>
        public bool Build(out ContentProblem problem)
        {
            if (_image == null) _image = GetComponent<Image>();
            if (_rect == null) _rect = (RectTransform)transform;

            Built = false;
            if (previewLabel == null) previewLabel = GetComponentInChildren<TMP_Text>(true);
            if (previewLabel == null)
            {
                problem = new ContentProblem(ContentError.MissingEntry,
                    "the row has no TMP label in the scene", stringTag);
                return false;
            }

            if (!MenuArt.TryReadLabel(stringTag, out string label, out problem)) return false;
            if (!MenuArt.TryBuild(number, out _art, out problem)) return false;

            var material = CreateDissolveMaterial(_art.Width, _art.Height);
            if (material != null)
            {
                _image.material = material;
                _material = material;
                _material.SetFloat("_Level", _level);
            }

            _rect.anchorMin = new Vector2(0f, 1f);
            _rect.anchorMax = new Vector2(0f, 1f);
            _rect.pivot = new Vector2(0f, 1f);
            _rect.anchoredPosition = new Vector2(_art.X, -_art.Y);
            _rect.sizeDelta = new Vector2(_art.Width, _art.Height);

            BuildLabel(label);
            ApplySprite();
            Built = true;
            return true;
        }

        /// <summary>Re-reads the row's label in the current language after the configuration changed.</summary>
        public bool ReloadLabel(out ContentProblem problem)
        {
            if (!Built || _label == null)
            {
                problem = new ContentProblem(ContentError.NotFound, "the menu row has not been built", stringTag);
                return false;
            }

            if (!MenuArt.TryReadLabel(stringTag, out string label, out problem)) return false;
            _label.text = label ?? string.Empty;
            return true;
        }

        /// <summary>
        /// The row's line: the authored TMP label in the scene (with its baked MENUFONT and the
        /// menu's palette).  Its box is the bitmap's own width, the string centred, the pen at row 2
        /// (FUN_0005b9a4, measured at x 15..104 on a 120-pixel button).
        /// </summary>
        void BuildLabel(string text)
        {
            _label = previewLabel;
            _label.text = text ?? string.Empty;
            _label.gameObject.SetActive(true);

            var font = ScreenText.FontOf(MenuArt.FontId);
            int glyph = font != null ? font.Height : 12;
            ScreenText.Place(_label, 0f, MenuArt.LabelTop, _art.Width - 1, glyph, ScreenText.AlignCentre);
        }

        /// <summary>
        /// The label dissolves with its row, so it samples the row's own 16-bit sequence: the material is
        /// an instance of the label's font material (which owns the atlas), and <c>_RowRect</c> is the
        /// row's rect in the canvas - a UI vertex is in the canvas root's local space, so mapping the
        /// label's vertices against that rect gives the row pixel the pattern would have been tested at.
        /// </summary>
        void LateUpdate()
        {
            if (!Built || _label == null) return;

            var source = _label.fontSharedMaterial;
            if (source == null || source.shader == null) return;

            if (_labelMaterial == null || _labelSource != source)
            {
                if (_labelMaterial != null) Destroy(_labelMaterial);
                _labelMaterial = new Material(source)
                {
                    name = "menu row label (dissolve)",
                    hideFlags = HideFlags.DontSave,
                };
                _labelSource = source;
            }

            if (_label.fontMaterial != _labelMaterial) _label.fontMaterial = _labelMaterial;

            var pattern = MenuArt.Pattern(Width, Height);
            if (pattern != null)
            {
                _labelMaterial.SetTexture("_Pattern", pattern);
                _labelMaterial.SetVector("_PatternSize", new Vector4(Width, Height, 0f, 0f));
            }
            _labelMaterial.SetFloat("_Level", _level);

            var canvas = _image != null ? _image.canvas : null;
            if (canvas != null)
            {
                _rect.GetWorldCorners(_corners);
                Vector3 low = canvas.transform.InverseTransformPoint(_corners[0]);
                Vector3 high = canvas.transform.InverseTransformPoint(_corners[2]);
                _labelMaterial.SetVector("_RowRect",
                    new Vector4(low.x, low.y, high.x - low.x, high.y - low.y));
            }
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
            if (_label != null)
            {
                var labelColour = _label.color;
                labelColour.a = colour.a;
                _label.color = labelColour;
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

