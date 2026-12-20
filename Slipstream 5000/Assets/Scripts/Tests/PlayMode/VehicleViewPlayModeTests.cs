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

            // With a gamepad connected the showroom pre-selects the first craft; the amber box sits
            // over its picture and under its text.
            Assert.IsTrue(vehicle.PreselectForGamepad(), "the showroom pre-selects the first craft");
            Assert.AreEqual(1, vehicle.HoverZone, "the first craft is pre-selected");
            Assert.IsTrue(vehicle.Highlight.Visible);
            Assert.AreSame(vehicle.transform.Find("Screen/Craft 1"), vehicle.Highlight.Image.transform.parent,
                           "the box is over the craft's own picture");
            Assert.AreEqual(GamepadUi.HighlightColour, (Color32)vehicle.Highlight.Image.color);
            var craft = vehicle.Art.Crafts[0];
            Assert.AreEqual(new Vector2(craft.Width, craft.Height), vehicle.Highlight.Image.rectTransform.sizeDelta);

            // The gamepad walks the showroom's three rows (CH_TEAM's layout: top 10-9-5, middle
            // 7-6-8-4, bottom 2-1-3 by the measured FR1 rectangles, docs/formats/vehicle-select.md):
            // left/right step along the row and hold at its ends, up/down jump to the craft of the
            // row above/below nearest in x.
            vehicle.Navigate(-1, 0);
            Assert.AreEqual(2, vehicle.HoverZone, "left from 1 is 2, its neighbour on the bottom row");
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
            for (int i = 0; i < 40 && vehicle.Phase != VehicleScreen.Stage.Panel; i++) vehicle.Tick(0.02f, false, false);
            Assert.AreEqual(VehicleScreen.Stage.Panel, vehicle.Phase, "the panel opened");

            Assert.AreEqual(-1, vehicle.HoverSlot);
            Assert.IsTrue(vehicle.PreselectForGamepad(), "the panel pre-selects Accept");
            Assert.AreEqual(0, vehicle.HoverSlot, "Accept is the first slot");
            var slotBox = vehicle.Highlight;
            Assert.IsTrue(slotBox.Visible);
            var portrait = vehicle.transform.Find("Screen/Portrait");
            Assert.AreSame(portrait, slotBox.Image.transform.parent, "the box scales with the portrait");
            Assert.Less(slotBox.Image.transform.GetSiblingIndex(), portrait.Find("Slot 1").GetSiblingIndex(),
                        "the box draws over the portrait and below the slot labels");
            var accept = VehicleArt.PanelSlots[0];
            Assert.AreEqual(new Vector2(accept.x, -accept.y), slotBox.Image.rectTransform.anchoredPosition);
            Assert.AreEqual(new Vector2(accept.width, accept.height), slotBox.Image.rectTransform.sizeDelta);

            // Accept / Cancel / View are stacked (208,138/150/162), so Down/Up walk them and
            // left/right stay put.
            vehicle.Navigate(-1, 0);
            Assert.AreEqual(0, vehicle.HoverSlot, "left does not leave Accept: the slots are stacked");
            vehicle.Navigate(0, 1);
            Assert.AreEqual(1, vehicle.HoverSlot, "down from Accept is Cancel");
            vehicle.Navigate(0, 1);
            Assert.AreEqual(2, vehicle.HoverSlot, "down from Cancel is View");
            var view = VehicleArt.PanelSlots[2];
            Assert.AreEqual(new Vector2(view.x, -view.y), slotBox.Image.rectTransform.anchoredPosition);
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
            Assert.IsFalse(vehicle.Highlight.Visible, "no highlight box sits on the model preview");

            var model = vehicle.ModelView;
            Assert.IsNotNull(model, "the view has a model");
            Assert.IsTrue(model.Visible, "the model is showing");
            Assert.IsNotNull(model.Texture, "the model has a render texture");

            for (int i = 0; i < 5; i++) yield return null;

            float first = model.Yaw;
            model.Tick(1f);
            Assert.Greater(model.Yaw, first, "the model turned");
            Assert.AreEqual(360f / VehicleView.TurnSeconds, model.Yaw - first, 0.001f);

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
            Assert.IsFalse(vehicle.Highlight.Visible, "the View's box is gone with its hover cleared");
            Assert.IsFalse(model.Visible, "the model is put away");
            Assert.IsNull(vehicle.ViewArt, "the view's pictures are released");

            var unload = SceneManager.UnloadSceneAsync(scene);
            if (unload != null) while (!unload.isDone) yield return null;
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            yield return null;
        }
    }
}

