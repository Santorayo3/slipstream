// The amber box behind the highlighted option's text (docs/unity-plan.md section 6): one uGUI
// Image built on demand and parented to the option's own rect, inserted just before the option's
// label so it draws above the button graphic and below the text.  The scene content itself is still
// authored; this is the gamepad marker, not part of any screen's pictures.
using UnityEngine;
using UnityEngine.UI;

namespace Slipstream.Game
{
    public sealed class UiHighlightBox
    {
        Image _image;

        /// <summary>The box Image once it has been shown, or null while it was never needed.</summary>
        public Image Image => _image;

        /// <summary>True while the box is drawn.</summary>
        public bool Visible => _image != null && _image.gameObject.activeSelf;

        /// <summary>
        /// Draws the box at (x, y, width, height) in <paramref name="parent"/>'s pixels (origin
        /// top-left), inserted before <paramref name="before"/> when that is a child of the parent.
        /// </summary>
        public Image Show(RectTransform parent, int x, int y, int width, int height, Transform before = null)
        {
            if (parent == null || width <= 0 || height <= 0)
            {
                Hide();
                return null;
            }

            if (_image == null)
            {
                var go = new GameObject("Highlight Box", typeof(RectTransform), typeof(Image));
                _image = go.GetComponent<Image>();
                _image.color = GamepadUi.HighlightColour;
                _image.raycastTarget = false;
            }

            var rect = (RectTransform)_image.transform;
            if (rect.parent != parent) rect.SetParent(parent, false);

            if (before != null && before.parent == parent)
            {
                int beforeIndex = before.GetSiblingIndex();
                if (rect.GetSiblingIndex() > beforeIndex) rect.SetSiblingIndex(beforeIndex);
            }
            else
            {
                rect.SetAsLastSibling();
            }

            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);

            _image.gameObject.SetActive(true);
            _image.enabled = true;
            return _image;
        }

        public void Hide()
        {
            if (_image == null) return;
            _image.enabled = false;
            if (_image.gameObject.activeSelf) _image.gameObject.SetActive(false);
        }
    }
}
