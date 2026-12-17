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
        }
    }
}
