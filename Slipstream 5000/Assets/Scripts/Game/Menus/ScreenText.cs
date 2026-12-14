// Where a menu line sits, and what font's metrics it uses.
//
// The screens own their text the way the race HUD does: one `TMP_Text` per line, authored in the scene
// with its baked font asset (Assets/Generated/Fonts) and a `TmpFontHydrator` beside it for the player,
// where the bake is stripped and the font is rebuilt from the user's `.FNT`.  Nothing here draws text -
// this only says which box a line occupies and which alignment its context used.
//
// The boxes come out of the original's own words: a line's row is the top of its glyph cell, its box is
// the x-range the code hands the text routine, and that routine's mode word picks the alignment
// (0/1 left, 2 centred, 3 right - the pod's rounds are the one mode-3 line in the garage).
using System.Collections.Generic;
using Slipstream.Content;
using TMPro;
using UnityEngine;

namespace Slipstream.Game
{
    public static class ScreenText
    {
        /// <summary>The text routine's mode word, as the original passes it.</summary>
        public const int AlignLeft = 0;

        public const int AlignCentre = 2;

        public const int AlignRight = 3;

        static readonly Dictionary<string, FontFile> Metrics = new Dictionary<string, FontFile>();

        /// <summary>The alignment a mode word asks for.</summary>
        public static TextAlignmentOptions Alignment(int mode) =>
            mode == AlignCentre ? TextAlignmentOptions.Top
            : mode == AlignRight ? TextAlignmentOptions.TopRight
            : TextAlignmentOptions.TopLeft;

        /// <summary>
        /// The .FNT's own metrics (glyph width, height, advances) - the row boxes are that tall and the
        /// font size is that many pixels, so a line lands on the original's pixel grid.
        /// </summary>
        public static FontFile FontOf(string fontId)
        {
            if (string.IsNullOrEmpty(fontId)) return null;
            if (Metrics.TryGetValue(fontId, out var cached)) return cached;

            FontFile font = null;
            if (MenuArt.TryRead(fontId, out byte[] bytes, out _))
            {
                var parsed = FontFile.Parse(bytes, fontId);
                if (parsed.Ok) font = parsed.Value;
            }

            Metrics[fontId] = font;
            return font;
        }

        /// <summary>
        /// A TMP line for a screen that builds its layers in code: the font comes from the user's `.FNT`
        /// through a <see cref="TmpFontHydrator"/>, so it works in the Editor and in a player alike (the
        /// bake is stripped from a build).
        /// </summary>
        public static TMP_Text Create(Transform parent, string name, string fontId, string paletteId,
                                      bool solidInk = false)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer),
                                    typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            go.SetActive(false);            // configure the hydrator before its OnEnable runs
            var rect = (RectTransform)go.transform;
            rect.localScale = Vector3.one;

            var text = go.GetComponent<TextMeshProUGUI>();
            text.text = string.Empty;
            text.alignment = TextAlignmentOptions.Top;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
            text.raycastTarget = false;
            text.richText = false;
            text.color = Color.white;

            var hydrator = go.AddComponent<TmpFontHydrator>();
            hydrator.Configure(fontId, string.Empty);
            hydrator.ConfigurePalette(paletteId);
            hydrator.SolidInk = solidInk;
            hydrator.ForceRuntimePath = true;
            go.SetActive(true);
            return text;
        }

        /// <summary>
        /// Puts a label in a box given in its parent's pixels (origin top-left, as every screen's
        /// coordinates are): <paramref name="left"/>..<paramref name="right"/> wide and one glyph cell
        /// tall from <paramref name="top"/>.
        /// </summary>
        public static void Place(TMP_Text label, float left, float top, float right, int glyphHeight, int mode)
        {
            if (label == null) return;

            var rect = label.rectTransform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(left, -top);
            rect.sizeDelta = new Vector2(right - left + 1f, glyphHeight);

            label.alignment = Alignment(mode);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Overflow;
            label.raycastTarget = false;
            label.richText = false;
            label.fontSize = glyphHeight;
            label.margin = default;
        }
    }
}
