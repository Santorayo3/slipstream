// The weapon grid's displayed price and the price BuyWeapon charges must both come from
// FUN_0005C06D: the garage's [0x47234] = -1 makes FUN_00049F04 answer [0x492EA] = 1, so both pods
// show and charge the middle price (+0x14).  With exactly $750, Ambler (750) is buyable while
// Super Frag (800) is not - even though its left-hand +0x10 price is 750.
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
    public class GaragePurchasePlayModeTests
    {
        Scene _scene;
        ContentSettings _settings;

        static string Archive()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "res", "game", "SLIPCD.RES"));
            return File.Exists(path) ? path : null;
        }

        [SetUp]
        public void SetUp()
        {
            CheatState.Reset();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            CheatState.Reset();
            if (_scene.IsValid() && _scene.isLoaded)
            {
                var unload = SceneManager.UnloadSceneAsync(_scene);
                if (unload != null) while (!unload.isDone) yield return null;
            }
            ContentRuntime.Shutdown();
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            if (_settings != null) Object.Destroy(_settings);
            yield return null;
        }

        static T FindInScene<T>(Scene scene) where T : Component
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                var found = root.GetComponentInChildren<T>(true);
                if (found != null) return found;
            }
            return null;
        }

        static IEnumerator WaitUntil(System.Func<bool> condition, string what, float seconds = 8f)
        {
            float deadline = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (condition()) yield break;
                yield return null;
            }
            Assert.Fail("timed out waiting for " + what);
        }

        static Vector2 CellCentre(GarageGrid kind, int tile)
        {
            int index = kind == GarageGrid.Weapons ? GarageArt.WeaponCellOfTile(tile) : tile;
            var cell = GarageArt.Cells(kind)[index];
            return new Vector2((cell[0] + cell[2]) * 0.5f, (cell[1] + cell[3]) * 0.5f);
        }

        [UnityTest]
        public IEnumerator TheWeaponGridShowsAndChargesTheMiddlePrice()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            _settings = ScriptableObject.CreateInstance<ContentSettings>();
            _settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-garage-price-" +
                                                              System.Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(_settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());

            var loading = SceneManager.LoadSceneAsync("11_Menus", LoadSceneMode.Additive);
            Assert.IsNotNull(loading);
            while (!loading.isDone) yield return null;
            yield return null;
            _scene = SceneManager.GetSceneByName("11_Menus");

            var controller = Object.FindFirstObjectByType<MenuController>();
            Assert.IsNotNull(controller);
            yield return WaitUntil(() => !controller.Transitioning && controller.CurrentMenu != null &&
                                        controller.CurrentMenu.name == "Start Menu",
                                   "the Start Menu");
            controller.enabled = false;

            var garage = FindInScene<VehicleLoadoutScreen>(_scene);
            Assert.IsNotNull(garage);
            Assert.IsTrue(garage.Ready, garage.Problem);
            garage.Reset();                              // $750, empty pods, default turbo
            garage.SetVisible(true);
            Assert.AreEqual(750, garage.Cash);

            var priceLabel = garage.transform.Find("Screen/Grid/Price").GetComponent<TMPro.TMP_Text>();
            Assert.IsNotNull(priceLabel, "the grid's price line");
            Assert.IsTrue(priceLabel.GetComponent<TmpFontHydrator>().SolidInk,
                          "the original stamps the price as solid ink (StampedSolid, 0xFC/0xFD)");

            garage.Point(63f, 90f);                      // row 1: Weapons
            garage.Tick(0f, true, false);
            Assert.AreEqual(VehicleLoadoutScreen.Stage.Pods, garage.Phase);
            garage.Point(63f, 120f);                     // Left Pod (row 2)
            garage.Tick(0.3f, true, false);
            Assert.AreEqual(VehicleLoadoutScreen.Stage.Weapons, garage.Phase);

            // Super Frag is weapon id 3, tile 2: +0x10 is 750, +0x14 is 800.  FUN_0005C06D uses
            // FUN_00049F04's 1, so the grid must show and charge 800, not the left slot's 750.
            Vector2 superFrag = CellCentre(GarageGrid.Weapons, 2);
            garage.Point(superFrag.x, superFrag.y);
            Assert.AreEqual(2, garage.HoveredTile);
            Assert.AreEqual(800, garage.HoveredPrice(), "the displayed price is the middle price");
            Assert.AreEqual("$800", priceLabel.text);
            Assert.AreEqual(new Color32(255, 0, 0, 255), (Color32)priceLabel.color,
                            "$800 cannot be afforded with $750: palette 0xFD red");
            garage.Tick(0.3f, true, false);
            Assert.AreEqual(VehicleLoadoutScreen.Stage.Weapons, garage.Phase,
                            "$750 cannot buy an $800 weapon");
            Assert.AreEqual(750, garage.Cash);
            Assert.AreEqual(-1, garage.WeaponIn(0));

            // Ambler is weapon id 6, tile 5: middle price 750, so exactly $750 buys it.
            Vector2 ambler = CellCentre(GarageGrid.Weapons, 5);
            garage.Point(ambler.x, ambler.y);
            Assert.AreEqual(5, garage.HoveredTile);
            Assert.AreEqual(750, garage.HoveredPrice(), "Ambler's middle price is $750");
            Assert.AreEqual("$750", priceLabel.text);
            Assert.AreEqual(new Color32(0, 255, 0, 255), (Color32)priceLabel.color,
                            "$750 is affordable: palette 0xFC green");
            garage.Tick(0f, true, false);
            Assert.AreEqual(VehicleLoadoutScreen.Stage.Menu, garage.Phase, "$750 buys the $750 weapon");
            Assert.AreEqual(6, garage.WeaponIn(0));
            Assert.AreEqual(0, garage.Cash);
            garage.SetVisible(false);
        }

        [UnityTest]
        public IEnumerator TheMouseHoversAndSelectsCancelInEveryGrid()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            _settings = ScriptableObject.CreateInstance<ContentSettings>();
            _settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-garage-cancel-" +
                                                              System.Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(_settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());

            var loading = SceneManager.LoadSceneAsync("11_Menus", LoadSceneMode.Additive);
            Assert.IsNotNull(loading);
            while (!loading.isDone) yield return null;
            yield return null;
            _scene = SceneManager.GetSceneByName("11_Menus");

            var controller = Object.FindFirstObjectByType<MenuController>();
            Assert.IsNotNull(controller);
            yield return WaitUntil(() => !controller.Transitioning && controller.CurrentMenu != null &&
                                        controller.CurrentMenu.name == "Start Menu",
                                   "the Start Menu");
            controller.enabled = false;

            var garage = FindInScene<VehicleLoadoutScreen>(_scene);
            Assert.IsNotNull(garage);
            Assert.IsTrue(garage.Ready, garage.Problem);
            garage.Reset();
            garage.SetVisible(true);

            // Weapons: row 1 -> Left Pod -> the grid; its last tile is a twelfth cell (Cancel),
            // not part of the eleven weapon cells.
            garage.Point(63f, 90f);
            garage.Tick(0f, true, false);
            garage.Point(63f, 120f);
            garage.Tick(0.3f, true, false);
            Assert.AreEqual(VehicleLoadoutScreen.Stage.Weapons, garage.Phase);
            int[] cancel = GarageArt.Cells(GarageGrid.Weapons)[GarageArt.WeaponCancelCell];
            garage.Point((cancel[0] + cancel[2]) * 0.5f, (cancel[1] + cancel[3]) * 0.5f);
            Assert.AreEqual(11, garage.HoveredTile, "the weapons grid's Cancel cell is hoverable");
            garage.Tick(0.3f, true, false);
            Assert.AreEqual(VehicleLoadoutScreen.Stage.Menu, garage.Phase, "clicking it cancels");

            // Turbo: row 2 opens its grid directly; the sixth cell (bottom-right) is Cancel.
            garage.Point(63f, 120f);
            garage.Tick(0f, true, false);
            Assert.AreEqual(VehicleLoadoutScreen.Stage.Turbos, garage.Phase);
            int[] turboCancel = GarageArt.Cells(GarageGrid.Turbos)[Garage.Turbos.Length];
            garage.Point((turboCancel[0] + turboCancel[2]) * 0.5f, (turboCancel[1] + turboCancel[3]) * 0.5f);
            Assert.AreEqual(Garage.Turbos.Length, garage.HoveredTile, "the turbo grid's Cancel cell is hoverable");
            garage.Tick(0.3f, true, false);
            Assert.AreEqual(VehicleLoadoutScreen.Stage.Menu, garage.Phase, "clicking it cancels");

            // Systems: row 3 opens its grid; the fourth cell is Exit.
            garage.Point(63f, 150f);
            garage.Tick(0f, true, false);
            Assert.AreEqual(VehicleLoadoutScreen.Stage.Systems, garage.Phase);
            int[] exit = GarageArt.Cells(GarageGrid.Systems)[VehicleLoadoutScreen.Systems.Length];
            garage.Point((exit[0] + exit[2]) * 0.5f, (exit[1] + exit[3]) * 0.5f);
            Assert.AreEqual(VehicleLoadoutScreen.Systems.Length, garage.HoveredTile,
                            "the systems grid's Exit cell is hoverable");
            garage.Tick(0.3f, true, false);
            Assert.AreEqual(VehicleLoadoutScreen.Stage.Menu, garage.Phase, "clicking it exits");
            garage.SetVisible(false);
        }

        [UnityTest]
        public IEnumerator TheTooltipExplainsTheHoveredItemAboveTheGrid()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            var configuration = ConfigurationSettings.Defaults();
            ConfigurationSettings.Use(configuration);
            _settings = ScriptableObject.CreateInstance<ContentSettings>();
            _settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-garage-tip-" +
                                                              System.Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(_settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());

            var loading = SceneManager.LoadSceneAsync("11_Menus", LoadSceneMode.Additive);
            Assert.IsNotNull(loading);
            while (!loading.isDone) yield return null;
            yield return null;
            _scene = SceneManager.GetSceneByName("11_Menus");

            var controller = Object.FindFirstObjectByType<MenuController>();
            Assert.IsNotNull(controller);
            yield return WaitUntil(() => !controller.Transitioning && controller.CurrentMenu != null &&
                                        controller.CurrentMenu.name == "Start Menu",
                                   "the Start Menu");
            controller.enabled = false;

            var garage = FindInScene<VehicleLoadoutScreen>(_scene);
            Assert.IsNotNull(garage);
            Assert.IsTrue(garage.Ready, garage.Problem);
            garage.Reset();
            garage.SetVisible(true);

            var box = garage.TooltipBox;
            var label = garage.TooltipLabel;
            Assert.IsNotNull(box, "the scene's tooltip box");
            Assert.IsNotNull(label, "the tooltip's text label");
            Assert.AreEqual("tooltip_box", box.sprite.name);
            Assert.AreEqual(new Vector2(VehicleLoadoutScreen.TooltipWidth, VehicleLoadoutScreen.TooltipHeight),
                            box.rectTransform.sizeDelta, "the box stays at its native 162x31 pixels");
            var tooltipHydrator = label.GetComponent<TmpFontHydrator>();
            Assert.AreEqual(GarageArt.PanelFontId, tooltipHydrator.FontId, "the tooltip uses the weapon-name font");
            Assert.AreSame(garage.transform.Find("Screen/Grid/Tile 1").GetComponent<TMPro.TMP_Text>().font,
                           label.font, "the tooltip shares GARWEAP with the tile labels");
            Assert.AreEqual(TMPro.TextAlignmentOptions.Center, label.alignment,
                            "the tooltip text is vertically centred in the box");
            Assert.IsFalse(garage.TooltipVisible, "the menu starts without a tooltip");

            // Weapons: hovering a tile shows its action above the grid; Cancel hides it.
            garage.Point(63f, 90f);
            garage.Tick(0f, true, false);
            garage.Point(63f, 120f);
            garage.Tick(0.3f, true, false);
            Assert.AreEqual(VehicleLoadoutScreen.Stage.Weapons, garage.Phase);
            Vector2 superFrag = CellCentre(GarageGrid.Weapons, 2);
            garage.Point(superFrag.x, superFrag.y);
            Assert.AreEqual(2, garage.HoveredTile);
            Assert.IsTrue(garage.TooltipVisible, "the tooltip appears over the hovered weapon");
            Assert.AreEqual(Garage.WeaponDescription(3), garage.TooltipDescription);
            StringAssert.Contains("SUPER FRAG", garage.TooltipDescription);
            StringAssert.Contains("25% control damage", garage.TooltipDescription);
            Assert.AreSame(garage.transform.Find("Screen/Grid"), box.transform.parent,
                           "the tooltip sits above the grid selection box");
            float gridWidth = ((RectTransform)garage.transform.Find("Screen/Grid")).rect.width;
            Assert.AreEqual(new Vector2(Mathf.RoundToInt((gridWidth - VehicleLoadoutScreen.TooltipWidth) * 0.5f),
                                        VehicleLoadoutScreen.TooltipHeight + VehicleLoadoutScreen.TooltipGap),
                            box.rectTransform.anchoredPosition,
                            "the native box is centred above the grid");
            label.ForceMeshUpdate();
            Assert.LessOrEqual(label.textInfo.lineCount, 4, "the description fits the box");
            Assert.LessOrEqual(label.preferredHeight, label.rectTransform.rect.height + 0.01f,
                               "the wrapped text stays inside the box's interior");

            configuration.language = 1;
            ConfigurationSettings.NotifyChanged();
            yield return null;
            Assert.AreEqual(Garage.WeaponDescription(3, 1), garage.TooltipDescription);
            StringAssert.Contains("degats", garage.TooltipDescription);

            configuration.language = 2;
            ConfigurationSettings.NotifyChanged();
            yield return null;
            Assert.AreEqual(Garage.WeaponDescription(3, 2), garage.TooltipDescription);
            StringAssert.Contains("Steuerungsschaden", garage.TooltipDescription);

            configuration.language = 0;
            ConfigurationSettings.NotifyChanged();
            yield return null;
            Assert.AreEqual(Garage.WeaponDescription(3), garage.TooltipDescription);

            var cancel = GarageArt.Cells(GarageGrid.Weapons)[GarageArt.WeaponCancelCell];
            garage.Point((cancel[0] + cancel[2]) * 0.5f, (cancel[1] + cancel[3]) * 0.5f);
            Assert.AreEqual(11, garage.HoveredTile);
            Assert.IsFalse(garage.TooltipVisible, "Cancel has no tooltip");
            garage.Tick(0.3f, true, false);
            Assert.AreEqual(VehicleLoadoutScreen.Stage.Menu, garage.Phase);

            // Turbo: the hovered turbo's performance and duration are shown.
            garage.Point(63f, 120f);
            garage.Tick(0f, true, false);
            Vector2 techTech = CellCentre(GarageGrid.Turbos, 4);
            garage.Point(techTech.x, techTech.y);
            Assert.AreEqual(4, garage.HoveredTile);
            Assert.IsTrue(garage.TooltipVisible);
            StringAssert.Contains("TECH TECH 301", garage.TooltipDescription);
            StringAssert.Contains("+30%", garage.TooltipDescription);
            Assert.AreEqual(Garage.TurboDescription(4), garage.TooltipDescription);
            int[] turboCancel = GarageArt.Cells(GarageGrid.Turbos)[Garage.Turbos.Length];
            garage.Point((turboCancel[0] + turboCancel[2]) * 0.5f, (turboCancel[1] + turboCancel[3]) * 0.5f);
            Assert.IsFalse(garage.TooltipVisible, "turbo Cancel has no tooltip");
            garage.Tick(0.3f, true, false);

            // Systems: each upgrade explains itself; Exit hides the box.
            garage.Point(63f, 150f);
            garage.Tick(0f, true, false);
            Vector2 charger = CellCentre(GarageGrid.Systems, 0);
            garage.Point(charger.x, charger.y);
            Assert.AreEqual(0, garage.HoveredTile);
            Assert.IsTrue(garage.TooltipVisible);
            StringAssert.Contains("CHARGER", garage.TooltipDescription);
            Assert.AreEqual(Garage.SystemDescription(0), garage.TooltipDescription);
            int[] exit = GarageArt.Cells(GarageGrid.Systems)[VehicleLoadoutScreen.Systems.Length];
            garage.Point((exit[0] + exit[2]) * 0.5f, (exit[1] + exit[3]) * 0.5f);
            Assert.IsFalse(garage.TooltipVisible, "Exit has no tooltip");
            garage.Tick(0.3f, true, false);

            for (int language = 0; language < Localisation.LanguageCount; language++)
            {
                for (int tile = 0; tile < 11; tile++)
                    AssertTooltipFits(label, VehicleLoadoutScreen.TooltipFor(GarageGrid.Weapons, tile, language),
                                      "weapon " + tile + " in language " + language);
                for (int tile = 0; tile < Garage.Turbos.Length; tile++)
                    AssertTooltipFits(label, VehicleLoadoutScreen.TooltipFor(GarageGrid.Turbos, tile, language),
                                      "turbo " + tile + " in language " + language);
                for (int tile = 0; tile < VehicleLoadoutScreen.Systems.Length; tile++)
                    AssertTooltipFits(label, VehicleLoadoutScreen.TooltipFor(GarageGrid.Systems, tile, language),
                                      "system " + tile + " in language " + language);
            }

            garage.SetVisible(false);
        }

        static void AssertTooltipFits(TMPro.TMP_Text label, string text, string what)
        {
            Assert.IsFalse(string.IsNullOrEmpty(text), what);
            label.text = text;
            label.ForceMeshUpdate();
            Assert.LessOrEqual(label.textInfo.lineCount, 4, what + " wraps into more than 4 lines");
            Assert.LessOrEqual(label.preferredHeight, label.rectTransform.rect.height + 0.01f,
                               what + " is taller than the box's interior");
        }

        [UnityTest]
        public IEnumerator TheGamepadNavigatesTheGarageRowsPodsAndWeaponTiles()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            _settings = ScriptableObject.CreateInstance<ContentSettings>();
            _settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-garage-gamepad-" +
                                                              System.Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(_settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());

            var loading = SceneManager.LoadSceneAsync("11_Menus", LoadSceneMode.Additive);
            Assert.IsNotNull(loading);
            while (!loading.isDone) yield return null;
            yield return null;
            _scene = SceneManager.GetSceneByName("11_Menus");

            var controller = Object.FindFirstObjectByType<MenuController>();
            Assert.IsNotNull(controller);
            yield return WaitUntil(() => !controller.Transitioning && controller.CurrentMenu != null &&
                                        controller.CurrentMenu.name == "Start Menu",
                                   "the Start Menu");
            controller.enabled = false;

            var garage = FindInScene<VehicleLoadoutScreen>(_scene);
            Assert.IsNotNull(garage);
            Assert.IsTrue(garage.Ready, garage.Problem);
            garage.Reset();
            garage.SetVisible(true);

            // With a gamepad connected the menu pre-selects its first row, Weapons (row 1); the box
            // sits on its band over the row frames and under the row labels.
            Assert.IsTrue(garage.PreselectForGamepad(), "the menu pre-selects Weapons");
            Assert.AreEqual(1, garage.HoveredRow);
            Assert.IsFalse(garage.PreselectForGamepad(), "a second call keeps the highlighted row");
            var box = garage.Highlight;
            Assert.IsNotNull(box);
            Assert.IsTrue(box.Visible);
            Assert.AreEqual(GamepadUi.HighlightColour, (Color32)box.Image.color);
            var labels = garage.transform.Find("Screen/Row labels");
            Assert.AreSame(labels, box.Image.transform.parent);
            Assert.Less(box.Image.transform.GetSiblingIndex(), labels.Find("Row 1").GetSiblingIndex(),
                        "the box draws above the row frames and below the labels");
            Assert.AreEqual(new Vector2(0f, 0f), box.Image.rectTransform.anchoredPosition);
            Assert.AreEqual(new Vector2(VehicleLoadoutScreen.RowWidth, VehicleLoadoutScreen.RowHeight),
                            box.Image.rectTransform.sizeDelta);

            // Down steps through the four rows and wraps; up moves back and wraps from the first.
            garage.Navigate(0, 1);
            Assert.AreEqual(2, garage.HoveredRow);
            Assert.AreEqual(-(float)VehicleLoadoutScreen.RowStep, box.Image.rectTransform.anchoredPosition.y);
            garage.Navigate(0, -1);
            Assert.AreEqual(1, garage.HoveredRow);
            garage.Navigate(0, -1);
            Assert.AreEqual(4, garage.HoveredRow, "up from the first row wraps to Start Race");
            Assert.AreEqual(-(float)(VehicleLoadoutScreen.RowStep * 3), box.Image.rectTransform.anchoredPosition.y);
            garage.Navigate(0, 1);
            Assert.AreEqual(1, garage.HoveredRow, "down from Start Race wraps to Weapons");

            garage.Tick(0f, true, false);                // Weapons opens the pod chooser
            Assert.AreEqual(VehicleLoadoutScreen.Stage.Pods, garage.Phase);
            Assert.AreEqual(0, garage.HoveredRow);
            Assert.IsFalse(garage.Highlight.Visible, "the pod chooser starts with no highlight");

            // The pod chooser pre-selects Left Pod (row 2); the box is on the second band, and
            // down/up step between the pod rows.
            Assert.IsTrue(garage.PreselectForGamepad(), "the pod chooser pre-selects Left Pod");
            Assert.AreEqual(VehicleLoadoutScreen.PodFirstRow, garage.HoveredRow);
            Assert.IsTrue(garage.Highlight.Visible);
            Assert.AreEqual(-(float)VehicleLoadoutScreen.RowStep, garage.Highlight.Image.rectTransform.anchoredPosition.y);
            garage.Navigate(0, 1);
            Assert.AreEqual(VehicleLoadoutScreen.PodFirstRow + 1, garage.HoveredRow, "down steps to Right Pod");
            garage.Navigate(0, -1);
            Assert.AreEqual(VehicleLoadoutScreen.PodFirstRow, garage.HoveredRow);
            garage.Tick(0.3f, true, false);              // Left Pod opens the weapons grid
            Assert.AreEqual(VehicleLoadoutScreen.Stage.Weapons, garage.Phase);
            Assert.AreEqual(-1, garage.HoveredTile);
            Assert.IsFalse(garage.Highlight.Visible, "the grid starts with no highlight");

            // The weapons grid pre-selects tile 0.  It is four columns by three rows: right 1,
            // down 5 (a full row of four), up 1, left 0; the box covers the tile's cell under the labels.
            Assert.IsTrue(garage.PreselectForGamepad(), "the weapons grid pre-selects tile 0");
            Assert.AreEqual(0, garage.HoveredTile);
            var grid = garage.transform.Find("Screen/Grid");
            Assert.AreSame(grid, garage.Highlight.Image.transform.parent);
            Assert.Less(garage.Highlight.Image.transform.GetSiblingIndex(), grid.Find("Price").GetSiblingIndex(),
                        "the box draws above the grid picture and below the tile labels");
            GarageArt.PanelOrigin(GarageGrid.Weapons, out int originX, out int originY);
            var cell = GarageArt.Cells(GarageGrid.Weapons)[GarageArt.WeaponCellOfTile(0)];
            int cellWidth = cell[2] - cell[0] + 1, cellHeight = cell[3] - cell[1] + 1;
            Assert.AreEqual(new Vector2(cell[0] - originX, -(cell[1] - originY)),
                            garage.Highlight.Image.rectTransform.anchoredPosition);
            Assert.AreEqual(new Vector2(cellWidth, cellHeight), garage.Highlight.Image.rectTransform.sizeDelta);

            garage.Navigate(1, 0);
            Assert.AreEqual(1, garage.HoveredTile);
            garage.Navigate(0, 1);
            Assert.AreEqual(5, garage.HoveredTile, "down moves one grid row of four tiles");
            garage.Navigate(0, -1);
            Assert.AreEqual(1, garage.HoveredTile);
            garage.Navigate(-1, 0);
            Assert.AreEqual(0, garage.HoveredTile);
            garage.SetVisible(false);
        }
    }
}
