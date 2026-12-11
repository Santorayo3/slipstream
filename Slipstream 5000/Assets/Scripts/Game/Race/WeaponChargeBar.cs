// The cockpit's weapon charge bar - FUN_0005733B, transcribed quad for quad.
//
// The original fills (x1 - x0 + 1) * value / 0x4000 pixels from x0 and draws each piece of the bar as
// three rows (FUN_00057394): the top and bottom rows in the piece's outline colour, the middle row in
// its fill colour.  The charged piece is green (0xFC) inside a brown outline (0x85); the empty
// remainder is dark red (0x39) inside a darker one (0x33).  A bar *at full* uses 0x78 for the outline
// instead of 0x85, and a bar at 0 draws only the empty piece.
//
// So the bar is not a fillAmount: two pieces, each three rows.  The RectTransform is the original's
// 46x3 pixel box; RaceHud supplies the charge and the five palette colours.
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.UI;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Weapon charge bar")]
    public sealed class WeaponChargeBar : MaskableGraphic
    {
        [Tooltip("FUN_0005733B's charged outline (0x85) - the scene's placeholder until the palette loads.")]
        [SerializeField] Color32 chargedOutline = new Color32(113, 65, 24, 255);

        [Tooltip("The charged fill (0xFC, the system tail's green).")]
        [SerializeField] Color32 chargedFill = new Color32(0, 255, 0, 255);

        [Tooltip("The outline a *full* bar uses instead of 0x85 (0x78).")]
        [SerializeField] Color32 fullOutline = new Color32(52, 81, 60, 255);

        [Tooltip("The empty remainder's outline (0x33).")]
        [SerializeField] Color32 emptyOutline = new Color32(97, 0, 0, 255);

        [Tooltip("The empty remainder's fill (0x39).")]
        [SerializeField] Color32 emptyFill = new Color32(146, 28, 28, 255);

        int _charge = int.MinValue;
        bool _hasCharge;

        /// <summary>
        /// The charge word the bar shows, 0..0x4000 (FUN_000521E4's ECX).  Until RaceHud sets one the
        /// bar draws *full*, which is what the original shows in its first frame and what the Editor
        /// preview needs (a weapon at full charge).
        /// </summary>
        public int Charge => _hasCharge ? _charge : RaceWeapons.FullCharge;

        public void SetCharge(int value)
        {
            value = Mathf.Clamp(value, 0, RaceWeapons.FullCharge);
            if (_hasCharge && value == _charge) return;
            _charge = value;
            _hasCharge = true;
            SetVerticesDirty();
        }

        /// <summary>RaceHud hands over the palette's five colours once the palette is readable.</summary>
        public void SetColours(Color32 charged, Color32 fill, Color32 full, Color32 emptyLine, Color32 empty)
        {
            chargedOutline = charged;
            chargedFill = fill;
            fullOutline = full;
            emptyOutline = emptyLine;
            emptyFill = empty;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect rect = GetPixelAdjustedRect();
            int charge = Mathf.Clamp(Charge, 0, RaceWeapons.FullCharge);

            float filled = charge == 0 ? 0f : rect.width * charge / RaceWeapons.FullCharge;
            float left = rect.xMin;
            if (filled > 0f)
            {
                // the original's full bar takes 0x78, a partial one 0x85
                Color32 line = charge == RaceWeapons.FullCharge ? fullOutline : chargedOutline;
                AddPiece(vh, rect, left, left + filled, line, chargedFill);
            }
            if (filled < rect.width)
                AddPiece(vh, rect, left + filled, rect.xMax, emptyOutline, emptyFill);
        }

        /// <summary>FUN_00057394: the top and bottom rows in the outline colour, the middle row in the fill.</summary>
        void AddPiece(VertexHelper vh, Rect rect, float x0, float x1, Color32 outline, Color32 fill)
        {
            if (x1 <= x0) return;
            float row = rect.height / 3f;
            AddQuad(vh, x0, rect.yMin, x1, rect.yMin + row, outline);
            AddQuad(vh, x0, rect.yMin + row, x1, rect.yMax - row, fill);
            AddQuad(vh, x0, rect.yMax - row, x1, rect.yMax, outline);
        }

        static void AddQuad(VertexHelper vh, float x0, float y0, float x1, float y1, Color32 colour)
        {
            int index = vh.currentVertCount;
            var vertex = UIVertex.simpleVert;
            vertex.color = colour;
            vertex.uv0 = new Vector2(0.5f, 0.5f);

            vertex.position = new Vector3(x0, y0);
            vh.AddVert(vertex);
            vertex.position = new Vector3(x0, y1);
            vh.AddVert(vertex);
            vertex.position = new Vector3(x1, y1);
            vh.AddVert(vertex);
            vertex.position = new Vector3(x1, y0);
            vh.AddVert(vertex);

            vh.AddTriangle(index, index + 1, index + 2);
            vh.AddTriangle(index, index + 2, index + 3);
        }
    }
}
