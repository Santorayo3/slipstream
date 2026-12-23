// The racing scene's 3D cameras follow the Resolution setting: High renders straight to the
// display, Medium and Low render into a 480/240-row virtual texture shown by a canvas behind the HUD.
using System.Collections;
using NUnit.Framework;
using Slipstream.Game;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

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

        [UnityTest]
        public IEnumerator TheFourThreeAspectAddsBlackBarsAndMovesTheHudIntoTheFrame()
        {
            ConfigurationSettings previous = ConfigurationSettings.Current;
            var settings = ConfigurationSettings.Defaults();
            ConfigurationSettings.Use(settings);

            var cameraOne = new GameObject("Aspect test camera");
            var cam = cameraOne.AddComponent<Camera>();
            cameraOne.AddComponent<RaceCamera>();

            var hudGo = new GameObject("Aspect test HUD", typeof(Canvas), typeof(CanvasScaler), typeof(RaceHud));
            var canvas = hudGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = hudGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(320f, 200f);
            scaler.matchWidthOrHeight = 1f;

            var corner = new GameObject("Corner element", typeof(RectTransform));
            var cornerRect = (RectTransform)corner.transform;
            cornerRect.SetParent(hudGo.transform, false);
            cornerRect.anchorMin = cornerRect.anchorMax = cornerRect.pivot = new Vector2(1f, 1f);
            cornerRect.anchoredPosition = new Vector2(-10f, -10f);
            cornerRect.sizeDelta = new Vector2(20f, 10f);

            // the split screen's second HUD starts inactive, as 20_Race.unity's HUD 2 does
            var hudTwoGo = new GameObject("Aspect test HUD 2", typeof(Canvas), typeof(CanvasScaler), typeof(RaceHud));
            var canvasTwo = hudTwoGo.GetComponent<Canvas>();
            canvasTwo.renderMode = RenderMode.ScreenSpaceOverlay;
            var scalerTwo = hudTwoGo.GetComponent<CanvasScaler>();
            scalerTwo.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scalerTwo.referenceResolution = new Vector2(320f, 200f);
            scalerTwo.matchWidthOrHeight = 1f;
            hudTwoGo.SetActive(false);

            var host = new GameObject("Aspect test host");
            var renderer = host.AddComponent<RaceResolutionRenderer>();
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;

            // Wide: no bars, the HUD frame is the whole canvas and the camera covers the screen
            Assert.IsFalse(renderer.FourThreeActive);
            Assert.IsTrue(renderer.AspectBarsCanvas == null || !renderer.AspectBarsCanvas.gameObject.activeSelf);
            Assert.AreEqual(new Rect(0f, 0f, 1f, 1f), cam.rect);
            RectTransform frame = renderer.HudFrameOf(canvas);
            Assert.IsNotNull(frame, "the HUD canvas has its aspect frame");
            Assert.AreSame(frame, corner.transform.parent, "corner elements live inside the aspect frame");
            var canvasRect = (RectTransform)canvas.transform;
            Assert.AreEqual(canvasRect.rect.width, frame.rect.width, 0.01f);
            Assert.AreEqual(canvasRect.rect.height, frame.rect.height, 0.01f);

            // 4:3: black bars appear, the camera is inset and the corner element stays on the 4:3 frame
            settings.aspectRatio = ConfigurationSettings.AspectFourThree;
            ConfigurationSettings.NotifyChanged();
            yield return null;
            yield return null;

            Assert.IsTrue(renderer.FourThreeActive);
            Assert.IsNotNull(renderer.AspectBarsCanvas);
            Assert.IsTrue(renderer.AspectBarsCanvas.gameObject.activeSelf);
            Assert.AreEqual(RaceResolutionRenderer.AspectBarSortingOrder, renderer.AspectBarsCanvas.sortingOrder);
            Image[] bars = renderer.AspectBarsCanvas.GetComponentsInChildren<Image>(true);
            Assert.AreEqual(4, bars.Length, "left, right, top and bottom bars");
            foreach (Image bar in bars)
            {
                Assert.AreEqual(Color.black, bar.color);
                Assert.IsFalse(bar.raycastTarget);
            }

            float screenAspect = Screen.width / (float)Mathf.Max(1, Screen.height);
            Rect expectedViewport = RaceResolutionRenderer.AspectRect(screenAspect);
            Assert.AreEqual(expectedViewport.x, cam.rect.x, 0.0001f);
            Assert.AreEqual(expectedViewport.y, cam.rect.y, 0.0001f);
            Assert.AreEqual(expectedViewport.width, cam.rect.width, 0.0001f);
            Assert.AreEqual(expectedViewport.height, cam.rect.height, 0.0001f);

            // the side bars cover the original 4-column black margins, so the 312-column console
            // spans the whole visible viewport up to the bars
            Rect content = RaceResolutionRenderer.AspectContentRect(expectedViewport);
            var leftBar = (RectTransform)renderer.AspectBarsCanvas.transform.Find("Left");
            var rightBar = (RectTransform)renderer.AspectBarsCanvas.transform.Find("Right");
            Assert.AreEqual(content.xMin, leftBar.anchorMax.x, 0.0001f, "the left bar ends at the viewport");
            Assert.AreEqual(content.xMax, rightBar.anchorMin.x, 0.0001f, "the right bar starts at the viewport");
            Assert.AreEqual(RaceHud.ConsoleWidth / RaceHud.ScreenWidth, content.width / expectedViewport.width,
                            0.0001f, "the visible viewport is the console's 312-column width");
            var frameState = frame.GetComponent<RaceAspectFrame>();
            Assert.IsNotNull(frameState);
            Assert.IsTrue(frameState.FourThree);

            RectTransform frameAfter = renderer.HudFrameOf(canvas);
            Assert.AreSame(frame, frameAfter, "the same frame is reused");
            Assert.AreSame(frame, corner.transform.parent);
            Vector2 fitted = RaceResolutionRenderer.FitSize(canvasRect.rect.width, canvasRect.rect.height);
            Assert.AreEqual(fitted.x, frame.rect.width, 0.01f);
            Assert.AreEqual(fitted.y, frame.rect.height, 0.01f);
            Assert.AreEqual(fitted.x / fitted.y, RaceResolutionRenderer.OriginalAspect, 0.001f,
                            "the HUD frame is the 4:3 rectangle");
            Assert.AreEqual(new Vector2(1f, 1f), cornerRect.anchorMax, "the corner anchor survives");
            Assert.AreEqual(new Vector2(-10f, -10f), cornerRect.anchoredPosition, "and its corner offset");

            RectTransform frameTwo = renderer.HudFrameOf(canvasTwo);
            Assert.IsNotNull(frameTwo, "the inactive split-screen HUD also gets its frame");
            Assert.AreEqual(fitted.x, frameTwo.rect.width, 0.01f);
            Assert.AreEqual(fitted.y, frameTwo.rect.height, 0.01f);

            // Back to Wide: the bars hide and the HUD fills the screen again
            settings.aspectRatio = ConfigurationSettings.AspectWide;
            ConfigurationSettings.NotifyChanged();
            yield return null;
            yield return null;

            Assert.IsFalse(renderer.FourThreeActive);
            Assert.IsFalse(renderer.AspectBarsCanvas.gameObject.activeSelf);
            Assert.AreEqual(new Rect(0f, 0f, 1f, 1f), cam.rect);
            Assert.AreEqual(canvasRect.rect.width, frame.rect.width, 0.01f);
            Assert.AreEqual(canvasRect.rect.height, frame.rect.height, 0.01f);

            Object.Destroy(host);
            Object.Destroy(hudGo);
            Object.Destroy(hudTwoGo);
            Object.Destroy(cameraOne);
            ConfigurationSettings.Use(previous ?? ConfigurationSettings.Defaults());
            yield return null;
        }
    }
}
