// The View panel in a real play loop: FUN_00046a94's model has to reach the render texture, and the
// render texture is the only place that can show it - the edit-mode tests pin the tables, the layout
// and the projection, but not that the ship is actually drawn into the panel's window.
//
// Needs the user's copy (res/game); where it is missing the test says so instead of failing.
using System.Collections;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Game;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Slipstream.PlayMode.Tests
{
    public class VehicleViewPlayModeTests
    {
        static string Archive()
        {
            // <project>/Assets -> <repository>/res/game; the PlayMode assembly has no Editor reference,
            // so the repository is found from the data path rather than through BuildAudit
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "res", "game", "SLIPCD.RES"));
            return File.Exists(path) ? path : null;
        }

        static void OpenContent()
        {
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-view-play-" +
                                                              System.Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
        }

        [UnityTest]
        public IEnumerator TheShipIsDrawnIntoThePanelAndTurns()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();

            // The screen is the authored one in 11_Menus, not constructed here: its images and TMP
            // labels are scene content (docs/formats/vehicle-select.md section 8).
            var loading = SceneManager.LoadSceneAsync("11_Menus", LoadSceneMode.Additive);
            Assert.IsNotNull(loading, "11_Menus is in the build settings");
            while (!loading.isDone) yield return null;
            yield return null;

            var scene = SceneManager.GetSceneByName("11_Menus");
            Assert.IsTrue(scene.IsValid() && scene.isLoaded);

            var controller = Object.FindFirstObjectByType<MenuController>();
            if (controller != null) controller.enabled = false;

            VehicleScreen vehicle = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                vehicle = root.GetComponentInChildren<VehicleScreen>(true);
                if (vehicle != null) break;
            }

            Assert.IsNotNull(vehicle, "the authored Vehicle Select screen is in the scene");
            Assert.IsTrue(vehicle.Ready, "the scene's MenuController set the authored screen up");
            vehicle.SetVisible(true);
            vehicle.Reset();
            yield return null;

            // With a gamepad connected the showroom pre-selects the first craft; the arrow sits above
            // it and bobs up and down in an endless loop.
            Assert.IsTrue(vehicle.PreselectForGamepad(), "the showroom pre-selects the first craft");
            Assert.AreEqual(1, vehicle.HoverZone, "the first craft is pre-selected");
            Assert.IsTrue(vehicle.ArrowVisible, "the arrow marks the pre-selected craft");
            var arrow = vehicle.Arrow;
            Assert.IsNotNull(arrow, "the scene's arrow image");
            Assert.IsNotNull(arrow.sprite, "arrow.png is assigned");
            Assert.AreSame(vehicle.transform.Find("Screen"), arrow.transform.parent, "the arrow is on the screen");
            var craft = vehicle.Art.Crafts[0];
            var arrowRect = arrow.rectTransform;
            Assert.AreEqual(new Vector2(VehicleScreen.ArrowSize, VehicleScreen.ArrowSize), arrowRect.sizeDelta);
            Assert.AreEqual(Mathf.RoundToInt(craft.X + craft.Width * 0.5f - VehicleScreen.ArrowSize * 0.5f),
                            arrowRect.anchoredPosition.x, "the arrow is centred over the craft");
            float baseY = -(craft.Y - VehicleScreen.ArrowSize);
            Assert.AreEqual(baseY, arrowRect.anchoredPosition.y, "the arrow sits above the craft");
            Assert.Greater(arrow.transform.GetSiblingIndex(),
                           vehicle.transform.Find("Screen/Craft 1").GetSiblingIndex(),
                           "the arrow draws above the crafts");

            vehicle.Tick(VehicleScreen.ArrowBobPeriod * 0.25f, false, false);
            Assert.AreEqual(baseY - VehicleScreen.ArrowBobAmplitude, arrowRect.anchoredPosition.y, 1f,
                            "a quarter period puts the arrow at its lowest bob");
            vehicle.Tick(VehicleScreen.ArrowBobPeriod * 0.5f, false, false);
            Assert.AreEqual(baseY + VehicleScreen.ArrowBobAmplitude, arrowRect.anchoredPosition.y, 1f,
                            "half a period later it is at its highest bob");
            vehicle.Tick(VehicleScreen.ArrowBobPeriod * 0.25f, false, false);
            Assert.AreEqual(baseY, arrowRect.anchoredPosition.y, 1f, "a full period loops back");

            // The gamepad walks the showroom's three rows (CH_TEAM's layout: top 10-9-5, middle
            // 7-6-8-4, bottom 2-1-3 by the measured FR1 rectangles, docs/formats/vehicle-select.md):
            // left/right step along the row and hold at its ends, up/down jump to the craft of the
            // row above/below nearest in x.
            vehicle.Navigate(-1, 0);
            Assert.AreEqual(2, vehicle.HoverZone, "left from 1 is 2, its neighbour on the bottom row");
            var second = vehicle.Art.Crafts[1];
            Assert.AreEqual(Mathf.RoundToInt(second.X + second.Width * 0.5f - VehicleScreen.ArrowSize * 0.5f),
                            arrowRect.anchoredPosition.x, "the arrow follows to craft 2");
            Assert.AreEqual(-(second.Y - VehicleScreen.ArrowSize), arrowRect.anchoredPosition.y,
                            "and sits above it");
            vehicle.Navigate(-1, 0);
            Assert.AreEqual(2, vehicle.HoverZone, "the bottom row's left end holds");
            vehicle.Navigate(1, 0);
            Assert.AreEqual(1, vehicle.HoverZone, "right returns to 1");
            vehicle.Navigate(1, 0);
            Assert.AreEqual(3, vehicle.HoverZone, "right from 1 is 3, the bottom row's right end");
            vehicle.Navigate(1, 0);
            Assert.AreEqual(3, vehicle.HoverZone, "the bottom row's right end holds");
            vehicle.Navigate(0, -1);
            Assert.AreEqual(4, vehicle.HoverZone, "up from 3 is 4 (middle row, nearest x)");
            vehicle.Navigate(-1, 0);
            Assert.AreEqual(8, vehicle.HoverZone, "left from 4 is 8, the same middle row");
            vehicle.Navigate(1, 0);
            Assert.AreEqual(4, vehicle.HoverZone, "right from 8 is 4: the middle row stays whole");
            vehicle.Navigate(-1, 0);
            vehicle.Navigate(-1, 0);
            Assert.AreEqual(6, vehicle.HoverZone, "left from 8 is 6");
            vehicle.Navigate(-1, 0);
            Assert.AreEqual(7, vehicle.HoverZone, "left from 6 is 7, the middle row's left end");
            vehicle.Navigate(-1, 0);
            Assert.AreEqual(7, vehicle.HoverZone, "the middle row's left end holds");
            vehicle.Navigate(1, 0);
            vehicle.Navigate(0, -1);
            Assert.AreEqual(9, vehicle.HoverZone, "up from 6 is 9 (top row, nearest x)");
            vehicle.Navigate(1, 0);
            Assert.AreEqual(5, vehicle.HoverZone, "right from 9 is 5, the top row's right end");
            vehicle.Navigate(1, 0);
            Assert.AreEqual(5, vehicle.HoverZone, "the top row's right end holds");
            vehicle.Navigate(-1, 0);
            vehicle.Navigate(-1, 0);
            Assert.AreEqual(10, vehicle.HoverZone, "left from 5 is 9 then 10");
            vehicle.Navigate(0, 1);
            Assert.AreEqual(6, vehicle.HoverZone, "down from 10 is 6 (middle row, nearest x)");
            vehicle.Navigate(0, 1);
            Assert.AreEqual(1, vehicle.HoverZone, "down from 6 is 1 (bottom row, nearest x)");
            vehicle.Navigate(0, 1);
            Assert.AreEqual(1, vehicle.HoverZone, "nothing below the bottom row: the highlight stays");

            // the panel up for craft 1, then its View slot - the hit list's third record.
            // Point (145,136) is inside CAR0_FR1 (docs/formats/vehicle-select.md, the measured zones)
            vehicle.Point(145, 136);
            Assert.AreEqual(1, vehicle.HoverZone, "the pointer is over craft 1");
            vehicle.Tick(0f, true, false);                     // confirm: the fade starts
            Assert.IsFalse(vehicle.ArrowVisible, "the arrow hides once the craft is confirmed");
            for (int i = 0; i < 40 && vehicle.Phase != VehicleScreen.Stage.Panel; i++) vehicle.Tick(0.02f, false, false);
            Assert.AreEqual(VehicleScreen.Stage.Panel, vehicle.Phase, "the panel opened");

            Assert.AreEqual(-1, vehicle.HoverSlot);
            Assert.IsTrue(vehicle.PreselectForGamepad(), "the panel pre-selects Accept");
            Assert.AreEqual(0, vehicle.HoverSlot, "Accept is the first slot");
            Assert.IsFalse(vehicle.ArrowVisible, "the arrow marks only the showroom's craft");

            // Accept / Cancel / View are stacked (208,138/150/162), so Down/Up walk them and
            // left/right stay put.
            vehicle.Navigate(-1, 0);
            Assert.AreEqual(0, vehicle.HoverSlot, "left does not leave Accept: the slots are stacked");
            vehicle.Navigate(0, 1);
            Assert.AreEqual(1, vehicle.HoverSlot, "down from Accept is Cancel");
            vehicle.Navigate(0, 1);
            Assert.AreEqual(2, vehicle.HoverSlot, "down from Cancel is View");
            vehicle.Navigate(0, 1);
            Assert.AreEqual(2, vehicle.HoverSlot, "nothing below View: the highlight stays");
            vehicle.Navigate(0, -1);
            Assert.AreEqual(1, vehicle.HoverSlot, "up from View is Cancel");
            vehicle.Navigate(0, -1);
            Assert.AreEqual(0, vehicle.HoverSlot, "up from Cancel is Accept");
            vehicle.Navigate(0, -1);
            Assert.AreEqual(0, vehicle.HoverSlot, "nothing above Accept: the highlight stays");

            vehicle.Point(235, 172);                           // the View button's own place (235,172)
            Assert.AreEqual(2, vehicle.HoverSlot, "the pointer is over View");
            vehicle.Tick(0.02f, true, false);
            Assert.AreEqual(VehicleScreen.Stage.View, vehicle.Phase, "the view opened");
            Assert.IsFalse(vehicle.ArrowVisible, "no arrow sits on the model preview");

            var model = vehicle.ModelView;
            Assert.IsNotNull(model, "the view has a model");
            Assert.IsTrue(model.Visible, "the model is showing");
            Assert.IsNotNull(model.Texture, "the model has a render texture");
            Assert.AreEqual(Mathf.Max(1, QualitySettings.antiAliasing), model.Texture.antiAliasing,
                            "the View panel's texture takes the Quality setting's MSAA");

            for (int i = 0; i < 5; i++) yield return null;

            float first = model.Yaw;
            model.Tick(1f);
            Assert.Greater(model.Yaw, first, "the model turned");
            Assert.AreEqual(360f / VehicleView.TurnSeconds, model.Yaw - first, 0.001f);

            // FUN_00046dd1 on the same delta: RACER0 has one fan (class 12, about Y) and no pods
            Assert.IsNotNull(model.FanNode(0), "RACER0.ART's fan1 is in the assembly");
            Assert.IsNull(model.FanNode(1), "and there is only one");
            Assert.IsNull(model.JetNode(0), "RACER0.ART has no jet pod");
            Assert.AreEqual(0x7FFF, model.FanAngle(0), "the fan took twice the delta: half a turn in 1 s");
            Assert.AreEqual(0, model.PodDirection, "the ping-pong is still rising");
            Assert.AreEqual(0x4000, model.PodAngle, 1, "and is at its quarter turn after 1 s");
            Assert.AreEqual(Quaternion.Euler(0f, -VehicleView.AngleDegrees(0x7FFF), 0f),
                            model.FanNode(0).localRotation, "the node turned about its class word's axis");

            // the ship is in the texture: the panel's window is not empty.  The camera is rendered by
            // hand so the read does not depend on where in the frame the test resumes.
            var previous = RenderTexture.active;
            model.Camera.targetTexture = model.Texture;
            model.Camera.Render();
            RenderTexture.active = model.Texture;
            var pixels = new Texture2D(model.Texture.width, model.Texture.height, TextureFormat.RGBA32, false);
            pixels.ReadPixels(new Rect(0, 0, model.Texture.width, model.Texture.height), 0, 0);
            pixels.Apply();
            RenderTexture.active = previous;

            int drawn = 0;
            var data = pixels.GetPixels32();
            for (int i = 0; i < data.Length; i++) if (data[i].a > 0) drawn++;
            Object.Destroy(pixels);

            Assert.Greater(drawn, 1000, "the model reached the render texture");
            Assert.Less(drawn, data.Length, "the window is not filled solid");

            // any key or click closes the panel and gives the portrait back (0x46d4f, 0x46117)
            vehicle.Tick(0f, true, false);
            Assert.AreEqual(VehicleScreen.Stage.Panel, vehicle.Phase, "the panel is back");
            Assert.IsFalse(vehicle.ArrowVisible, "the View's arrow is gone with its hover cleared");
            Assert.IsFalse(model.Visible, "the model is put away");
            Assert.IsNull(vehicle.ViewArt, "the view's pictures are released");

            var unload = SceneManager.UnloadSceneAsync(scene);
            if (unload != null) while (!unload.isDone) yield return null;
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            yield return null;
        }

        /// <summary>
        /// The scripted idle sequence ([0x46A8C], FUN_000458C8's EBX) and the craft's own hit record
        /// (the table at 0x469BE): with a script the screen reads no input and answers its words a
        /// second apart - word 0 is the showroom zone, the words after it the panel's answers
        /// (0 accepts, non-zero cancels); without one the panel's last record is the craft's
        /// silhouette, which lights no button (0x4604D), plays the craft's sample on a mouse click
        /// (0x460B3) and still accepts Enter.
        /// </summary>
        [UnityTest]
        public IEnumerator TheIdleScriptDrivesTheScreenAndTheCraftRecordLightsNoButton()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();

            var loading = SceneManager.LoadSceneAsync("11_Menus", LoadSceneMode.Additive);
            Assert.IsNotNull(loading, "11_Menus is in the build settings");
            while (!loading.isDone) yield return null;
            yield return null;

            var scene = SceneManager.GetSceneByName("11_Menus");
            Assert.IsTrue(scene.IsValid() && scene.isLoaded);

            var controller = Object.FindFirstObjectByType<MenuController>();
            if (controller != null) controller.enabled = false;

            VehicleScreen vehicle = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                vehicle = root.GetComponentInChildren<VehicleScreen>(true);
                if (vehicle != null) break;
            }

            Assert.IsNotNull(vehicle, "the authored Vehicle Select screen is in the scene");
            Assert.IsTrue(vehicle.Ready, "the scene's MenuController set the authored screen up");
            vehicle.SetVisible(true);
            vehicle.Reset();
            yield return null;

            // ---- the idle script ----
            vehicle.IdleWords = new[] { 3, 0 };
            vehicle.Tick(0.6f, true, false);
            Assert.AreEqual(VehicleScreen.Stage.Showroom, vehicle.Phase, "600 ms is not a second");
            Assert.AreEqual(0, vehicle.HoverZone, "the pointer is not read with a script (0x45A8A)");
            vehicle.Point(145, 136);
            Assert.AreEqual(0, vehicle.HoverZone, "the zone map hit test is skipped");
            Assert.IsFalse(vehicle.PreselectForGamepad(), "no gamepad pre-selection either");
            vehicle.Navigate(1, 0);
            Assert.AreEqual(0, vehicle.HoverZone, "and no navigation");

            vehicle.Tick(0.6f, false, false);
            Assert.AreEqual(3, vehicle.HoverZone, "word 0 is read when the 1000 ms timer runs out");
            Assert.IsTrue(vehicle.IdleArmed, "the word's own second is running ([0x46A92] = 1)");

            vehicle.Tick(1.05f, true, false);
            Assert.AreEqual(VehicleScreen.Stage.Fading, vehicle.Phase, "the armed word is confirmed");
            Assert.AreEqual(3, vehicle.SelectedZone, "the zone the word named");
            Assert.IsFalse(vehicle.IdleArmed);

            for (int i = 0; i < 60 && vehicle.Phase != VehicleScreen.Stage.Panel; i++)
                vehicle.Tick(0.02f, false, false);
            Assert.AreEqual(VehicleScreen.Stage.Panel, vehicle.Phase, "the panel opened");
            Assert.AreEqual(0, vehicle.IdleIndex, "no panel word has been read yet");

            vehicle.Tick(0.6f, true, false);
            Assert.IsFalse(vehicle.AcceptRequested, "Enter is ignored while the script runs");
            vehicle.Tick(0.6f, false, false);
            Assert.IsTrue(vehicle.AcceptRequested, "word 1 = 0 accepts");
            Assert.AreEqual(3, vehicle.AcceptedZone, "the accepted zone");
            Assert.AreEqual(1, vehicle.IdleIndex);
            vehicle.AcceptRequested = false;
            vehicle.IdleWords = null;

            // ---- the craft's hit record ----
            vehicle.Reset();
            vehicle.Point(145, 136);
            Assert.AreEqual(1, vehicle.HoverZone, "the pointer is over craft 1");
            vehicle.Tick(0f, true, false);
            for (int i = 0; i < 60 && vehicle.Phase != VehicleScreen.Stage.Panel; i++)
                vehicle.Tick(0.02f, false, false);
            Assert.AreEqual(VehicleScreen.Stage.Panel, vehicle.Phase, "the panel opened again");

            var portrait = vehicle.transform.Find("Screen/Portrait").GetComponent<UnityEngine.UI.Image>();
            Assert.IsNotNull(portrait, "the panel's portrait image");
            vehicle.Point(5, 190);                           // outside every record: the bare panel
            Assert.AreEqual(-1, vehicle.HoverSlot);
            Assert.IsFalse(vehicle.PointerOnCraft);
            var bare = portrait.sprite;
            Assert.IsNotNull(bare, "the panel's own picture");

            var record = VehicleArt.PanelCraftRects[0];      // craft 1: (96,34)-(140,84)
            vehicle.Point(record.x + 2, record.y + 2);
            Assert.IsTrue(vehicle.PointerOnCraft, "the table at 0x469BE names the craft's silhouette");
            Assert.AreEqual(0, vehicle.HoverSlot, "and its handler falls through to Accept");
            Assert.AreSame(bare, portrait.sprite, "but no lit button picture is drawn for it (0x4604D)");
            Assert.IsFalse(vehicle.ArrowVisible, "and the arrow stays off it");

            vehicle.Point(record.x, record.y);               // inclusive edges (FUN_0005B84E)
            Assert.IsTrue(vehicle.PointerOnCraft, "the top-left corner is inside");
            vehicle.Point(record.x - 1, record.y);
            Assert.IsFalse(vehicle.PointerOnCraft, "one pixel left is outside");

            vehicle.Point(record.x + 2, record.y + 2);
            vehicle.Tick(0.02f, true, false, true);
            Assert.IsFalse(vehicle.AcceptRequested, "a mouse click on the craft plays its sample instead");
            vehicle.Tick(0.02f, true, false, false);
            Assert.IsTrue(vehicle.AcceptRequested, "Enter on it accepts");
            Assert.AreEqual(1, vehicle.AcceptedZone);

            // the View slot is still the hit list's third record
            vehicle.Reset();
            vehicle.Point(145, 136);
            vehicle.Tick(0f, true, false);
            for (int i = 0; i < 60 && vehicle.Phase != VehicleScreen.Stage.Panel; i++)
                vehicle.Tick(0.02f, false, false);
            vehicle.Point(235, 172);
            Assert.AreEqual(2, vehicle.HoverSlot, "the pointer is over View");
            Assert.IsFalse(vehicle.PointerOnCraft);

            var unload = SceneManager.UnloadSceneAsync(scene);
            if (unload != null) while (!unload.isDone) yield return null;
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            yield return null;
        }
    }
}

