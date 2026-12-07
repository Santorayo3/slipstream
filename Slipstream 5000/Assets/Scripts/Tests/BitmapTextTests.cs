// The text graphic's layout, checked against the numbers the .FNT decode produces: one quad per glyph,
// the pen advancing by the entry's advance, and the quad's UVs coming from the atlas grid.  The ids and
// the advances here are the ones docs/formats/fnt.md pins - "One Player" in MENUFONT.
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Game;
using UnityEngine;
using UnityEngine.UI;

namespace Slipstream.Tests
{
    public sealed class BitmapTextTests
    {
        static FontFile MenuFont()
        {
            string archive = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game", "SLIPCD.RES");
            if (!File.Exists(archive)) Assert.Ignore("res/game is not present; skipping the real-font part");

            using (var res = ResArchive.Open(archive).Value)
            {
                var bytes = res.Read(ContentId.Parse("menufont.fnt"));
                Assert.That(bytes.Ok, bytes.Problem?.ToString());
                var parsed = FontFile.Parse(bytes.Value, "MENUFONT.FNT");
                Assert.That(parsed.Ok, parsed.Problem?.ToString());
                return parsed.Value;
            }
        }

        static BitmapText Make(BakedFont font, string body, out VertexHelper vh)
        {
            var host = new GameObject("bitmap text", typeof(RectTransform), typeof(BitmapText));
            host.SetActive(false);                       // no OnEnable: the test drives the mesh itself
            var rect = (RectTransform)host.transform;
            rect.sizeDelta = new Vector2(320f, 200f);

            var text = host.GetComponent<BitmapText>();
            text.Configure(font, body);
            vh = new VertexHelper();
            text.Populate(vh);
            return text;
        }

        [Test]
        public void OnePlayerLaysOutOneQuadPerGlyphAtTheMeasuredAdvances()
        {
            var font = BakedFont.FromFont(MenuFont(), "menufont");
            VertexHelper vh;
            var text = Make(font, "One Player", out vh);
            try
            {
                Assert.That(text.Resolved, Is.SameAs(font));
                Assert.That(vh.currentVertCount, Is.EqualTo(10 * 4), "ten characters, four vertices each");
                Assert.That(vh.currentIndexCount, Is.EqualTo(10 * 6));

                // the first glyph: whole cell wide, starting at the rect's left edge
                var firstTopLeft = new UIVertex();
                var firstTopRight = new UIVertex();
                var firstBottomLeft = new UIVertex();
                var secondTopLeft = new UIVertex();
                vh.PopulateUIVertex(ref firstTopLeft, 0);
                vh.PopulateUIVertex(ref firstTopRight, 1);
                vh.PopulateUIVertex(ref firstBottomLeft, 3);
                vh.PopulateUIVertex(ref secondTopLeft, 4);

                Assert.That(firstTopLeft.position.x, Is.EqualTo(-160f), "the pen starts at the rect's left edge");
                Assert.That(firstTopRight.position.x - firstTopLeft.position.x, Is.EqualTo(font.cellWidth),
                            "the quad is one whole cell wide");
                Assert.That(firstTopLeft.position.y - firstBottomLeft.position.y, Is.EqualTo(font.cellHeight),
                            "the quad is one whole cell tall");
                Assert.That(font.cellHeight, Is.EqualTo(13), "MENUFONT's cells are 13 rows tall");
                Assert.That(secondTopLeft.position.x - firstTopLeft.position.x, Is.EqualTo(font.Advance('O')),
                            "the pen advances by the table's advance, not by the cell width");

                // 'O' is menu character 47: row 2, column 15 of the atlas grid
                Rect uv = font.Uv('O');
                Assert.That(firstTopLeft.uv0.x, Is.EqualTo(uv.xMin).Within(1e-5f));
                Assert.That(firstTopLeft.uv0.y, Is.EqualTo(uv.yMax).Within(1e-5f));
                Assert.That(uv.xMin, Is.EqualTo(15f * font.cellWidth / font.Width).Within(1e-5f));
                Assert.That(uv.yMax, Is.EqualTo(1f - 2f * font.cellHeight / font.Height).Within(1e-5f));
            }
            finally
            {
                vh.Dispose();
                Object.DestroyImmediate(font.atlas);
                Object.DestroyImmediate(font);
                Object.DestroyImmediate(text.gameObject);
            }
        }

        [Test]
        public void TheAtlasCarriesTheInkAsCoverage()
        {
            var font = BakedFont.FromFont(MenuFont(), "menufont");
            try
            {
                Assert.That(font.Width, Is.EqualTo(BakedFont.Columns * font.cellWidth));
                Assert.That(font.Height, Is.EqualTo(font.rows * font.cellHeight));
                Assert.That(font.atlas.filterMode, Is.EqualTo(FilterMode.Point));
                Assert.That(font.atlas.wrapMode, Is.EqualTo(TextureWrapMode.Clamp));

                // ink is coverage: opaque where the file's index is non-zero, transparent where it is 0
                int ink = 0, clear = 0;
                foreach (Color32 pixel in font.atlas.GetPixels32())
                {
                    if (pixel.a == 0) clear++;
                    else ink++;
                }
                Assert.That(ink, Is.GreaterThan(0), "no glyph pixel reached the atlas");
                Assert.That(clear, Is.GreaterThan(0), "every pixel is ink - the transparent cells are gone");

                // the advances are the file's own, in character order
                Assert.That(font.Advance('O'), Is.EqualTo(11));
                Assert.That(font.Advance('l'), Is.EqualTo(5));
                Assert.That(font.Contains('z'), Is.True);
                Assert.That(font.Contains(' '), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(font.atlas);
                Object.DestroyImmediate(font);
            }
        }
    }
}
