// The racing scene's 3D cameras follow the Resolution setting: High renders straight to the
// display, Medium and Low render into a 480/240-row virtual texture shown by a canvas behind the HUD.
using System.Collections;
using NUnit.Framework;
using Slipstream.Game;
using UnityEngine;
using UnityEngine.TestTools;

namespace Slipstream.PlayMode.Tests
{
    public class RaceResolutionPlayModeTests
    {
        [UnityTest]
        public IEnumerator TheResolutionSettingResizesTheVirtualRaceTexture()
        {
            ConfigurationSettings previous = ConfigurationSettings.Current;
            var settings = ConfigurationSettings.Defaults();
            ConfigurationSettings.Use(settings);

            var cameraOne = new GameObject("Resolution test camera 1");
            var cam1 = cameraOne.AddComponent<Camera>();
            cameraOne.AddComponent<RaceCamera>();
            var cameraTwo = new GameObject("Resolution test camera 2");
            cameraTwo.SetActive(false);
            var cam2 = cameraTwo.AddComponent<Camera>();
            cameraTwo.AddComponent<RaceCamera>();

            var host = new GameObject("Resolution test host");
            var renderer = host.AddComponent<RaceResolutionRenderer>();
            yield return null;

            // High: nothing changes, the cameras still draw straight to the display
            Assert.IsFalse(renderer.VirtualResolutionActive);
            Assert.AreEqual(0, renderer.VirtualHeight);
            Assert.IsNull(cam1.targetTexture);
            Assert.IsNull(cam2.targetTexture);
            Assert.IsTrue(renderer.PresentedTexture == null);

            // Medium: 480 rows, width following the current display aspect
            settings.resolution = 1;
            ConfigurationSettings.NotifyChanged();
            yield return null;

            Vector2Int medium = RaceResolutionRenderer.TextureSize(480, Screen.width, Screen.height);
            Assert.IsTrue(renderer.VirtualResolutionActive);
            Assert.AreEqual(480, renderer.VirtualHeight);
            Assert.AreEqual(medium.x, renderer.Texture.width);
            Assert.AreEqual(medium.y, renderer.Texture.height);
            Assert.AreEqual(Mathf.Max(1, QualitySettings.antiAliasing), renderer.Texture.antiAliasing,
                            "the virtual race texture takes the Quality setting's MSAA");
            Assert.AreSame(renderer.Texture, cam1.targetTexture);
            Assert.AreSame(renderer.Texture, cam2.targetTexture, "the split screen's second camera is invisible in one player but wired too");
            Assert.AreSame(renderer.Texture, renderer.PresentedTexture);
            Assert.IsNotNull(renderer.PresenterCanvas);
            Assert.IsTrue(renderer.PresenterCanvas.gameObject.activeSelf);
            Assert.AreEqual(RaceResolutionRenderer.PresenterSortingOrder, renderer.PresenterCanvas.sortingOrder);
            Assert.Less(renderer.PresenterCanvas.sortingOrder, 0, "the presenter sits behind the HUD canvases");

            // Low: 240 rows
            settings.resolution = 2;
            ConfigurationSettings.NotifyChanged();
            yield return null;

            Vector2Int low = RaceResolutionRenderer.TextureSize(240, Screen.width, Screen.height);
            Assert.IsTrue(renderer.VirtualResolutionActive);
            Assert.AreEqual(240, renderer.VirtualHeight);
            Assert.AreEqual(low.x, renderer.Texture.width);
            Assert.AreEqual(low.y, renderer.Texture.height);
            Assert.AreSame(renderer.Texture, cam1.targetTexture);
            Assert.AreSame(renderer.Texture, cam2.targetTexture);
            Assert.AreSame(renderer.Texture, renderer.PresentedTexture);

            // Back to High: the virtual texture goes away and the display path is restored
            settings.resolution = 0;
            ConfigurationSettings.NotifyChanged();
            yield return null;

            Assert.IsFalse(renderer.VirtualResolutionActive);
            Assert.AreEqual(0, renderer.VirtualHeight);
            Assert.IsNull(cam1.targetTexture);
            Assert.IsNull(cam2.targetTexture);
            Assert.IsTrue(renderer.PresentedTexture == null);
            Assert.IsFalse(renderer.PresenterCanvas.gameObject.activeSelf);

            Object.Destroy(host);
            Object.Destroy(cameraOne);
            Object.Destroy(cameraTwo);
            ConfigurationSettings.Use(previous ?? ConfigurationSettings.Defaults());
            yield return null;
        }
    }
}
