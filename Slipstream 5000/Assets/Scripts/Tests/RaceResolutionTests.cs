// The Detail panel's Resolution setting feeding the race's virtual render resolution.
using NUnit.Framework;
using Slipstream.Game;
using UnityEngine;

namespace Slipstream.Tests
{
    public class RaceResolutionTests
    {
        [Test]
        public void TheResolutionValuesMapToNativeAndVirtualHeights()
        {
            Assert.AreEqual(0, RaceResolutionRenderer.HeightFor(0), "High leaves the display resolution alone");
            Assert.AreEqual(480, RaceResolutionRenderer.HeightFor(1), "Medium renders 480 rows");
            Assert.AreEqual(240, RaceResolutionRenderer.HeightFor(2), "Low renders 240 rows");
        }

        [Test]
        public void TheVirtualTextureHeightIsFixedAndTheWidthFollowsTheAspectRatio()
        {
            Assert.AreEqual(new Vector2Int(320, 240), RaceResolutionRenderer.TextureSize(240, 640, 480));
            Assert.AreEqual(new Vector2Int(640, 480), RaceResolutionRenderer.TextureSize(480, 1024, 768));
            Assert.AreEqual(new Vector2Int(427, 240), RaceResolutionRenderer.TextureSize(240, 1920, 1080));
            Assert.AreEqual(new Vector2Int(853, 480), RaceResolutionRenderer.TextureSize(480, 1920, 1080));
            Assert.AreEqual(Vector2Int.zero, RaceResolutionRenderer.TextureSize(0, 1920, 1080));

            // 4:3 keeps the virtual frame at 4:3 whatever the display's aspect is
            Assert.AreEqual(new Vector2Int(320, 240),
                RaceResolutionRenderer.TextureSize(240, 1920, 1080, ConfigurationSettings.AspectFourThree));
            Assert.AreEqual(new Vector2Int(640, 480),
                RaceResolutionRenderer.TextureSize(480, 2560, 1080, ConfigurationSettings.AspectFourThree));
        }

        [Test]
        public void TheFourThreeAspectFitsACentredRectangleAndLeavesBlackBarsOutside()
        {
            Rect wide = RaceResolutionRenderer.AspectRect(16f / 9f);
            Assert.AreEqual(4f / 3f / (16f / 9f), wide.width, 0.0001f, "side bars on a wider display");
            Assert.AreEqual(1f, wide.height, 0.0001f);
            Assert.AreEqual((1f - wide.width) * 0.5f, wide.xMin, 0.0001f, "centred");

            Rect narrow = RaceResolutionRenderer.AspectRect(5f / 4f);
            Assert.AreEqual(1f, narrow.width, 0.0001f, "top/bottom bars on a narrower display");
            Assert.AreEqual((5f / 4f) / (4f / 3f), narrow.height, 0.0001f);
            Assert.AreEqual((1f - narrow.height) * 0.5f, narrow.yMin, 0.0001f);

            Rect exact = RaceResolutionRenderer.AspectRect(4f / 3f);
            Assert.AreEqual(new Rect(0f, 0f, 1f, 1f), exact, "no bars at 4:3");

            // Wide leaves the camera's base rect alone; 4:3 insets it into the fitted rectangle
            var half = new Rect(0f, 0.5f, 1f, 0.5f);
            Assert.AreEqual(half, RaceResolutionRenderer.ViewportRect(half, 16f / 9f, ConfigurationSettings.AspectWide));
            Rect inset = RaceResolutionRenderer.ViewportRect(half, 16f / 9f, ConfigurationSettings.AspectFourThree);
            Assert.AreEqual(wide.xMin, inset.xMin, 0.0001f);
            Assert.AreEqual(wide.width, inset.width, 0.0001f);
            Assert.AreEqual(0.5f + wide.yMin * 0.5f, inset.yMin, 0.0001f);
            Assert.AreEqual(0.5f, inset.height, 0.0001f);

            // a full-screen HUD frame fitted to 4:3 is 4:3
            Vector2 fitted = RaceResolutionRenderer.FitSize(306.87f, 200f);
            Assert.AreEqual(200f * 4f / 3f, fitted.x, 0.001f);
            Assert.AreEqual(200f, fitted.y, 0.001f);

            // the 4-column black margins leave the original 312-column viewport, which is the
            // console's own width: the cockpit art meets the bars exactly
            Rect content = RaceResolutionRenderer.AspectContentRect(wide);
            Assert.AreEqual(wide.xMin + wide.width * 4f / 320f, content.xMin, 0.0001f);
            Assert.AreEqual(wide.width * 312f / 320f, content.width, 0.0001f);
            Assert.AreEqual(RaceHud.ConsoleWidth / RaceHud.ScreenWidth, content.width / wide.width, 0.0001f);
            Assert.AreEqual(4, RaceResolutionRenderer.ViewportLeftColumn);
            Assert.AreEqual(315, RaceResolutionRenderer.ViewportRightColumn);
        }
    }
}
