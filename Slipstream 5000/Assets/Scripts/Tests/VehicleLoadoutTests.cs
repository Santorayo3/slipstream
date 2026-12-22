// The garage screen's geometry and its purchase rules (docs/formats/garage.md).
using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Game;
using UnityEngine;

namespace Slipstream.Tests
{
    public class VehicleLoadoutTests
    {
        [SetUp]
        public void UseDefaultLanguage()
        {
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            CheatState.Reset();
        }

        [TearDown]
        public void ResetCheat()
        {
            CheatState.Reset();
        }

        [Test]
        public void TheRefineryCheatBuysWithoutPaying()
        {
            Assert.IsFalse(VehicleLoadoutScreen.CanPurchase(0, 550), "cash 0 cannot pay 550");
            Assert.AreEqual(200, VehicleLoadoutScreen.CashAfterPurchase(750, 550));

            CheatState.Set(true);
            Assert.IsTrue(VehicleLoadoutScreen.CanPurchase(0, 550), "0x4C3B2 skips the cash comparison");
            Assert.AreEqual(0, VehicleLoadoutScreen.CashAfterPurchase(0, 550), "no cash is deducted");
            Assert.AreEqual(750, VehicleLoadoutScreen.CashAfterPurchase(750, 550));
        }

        [Test]
        public void TheFourRowsAreTheMeasuredRectangles()
        {
            // measured on the original's frames: four rows 28 apart from y = 83, x 13..113, 23 tall
            Assert.AreEqual(13, VehicleLoadoutScreen.RowX);
            Assert.AreEqual(101, VehicleLoadoutScreen.RowWidth);
            Assert.AreEqual(23, VehicleLoadoutScreen.RowHeight);
            Assert.AreEqual(28, VehicleLoadoutScreen.RowStep);
            Assert.AreEqual(83, VehicleLoadoutScreen.RowTop);
            Assert.AreEqual(4, VehicleLoadoutScreen.StartRow);

            for (int row = 1; row <= 4; row++)
            {
                int top = VehicleLoadoutScreen.RowTop + VehicleLoadoutScreen.RowStep * (row - 1);
                Assert.AreEqual(row, VehicleLoadoutScreen.RowAt(63f, top, 4), "row " + row + " top");
                Assert.AreEqual(row, VehicleLoadoutScreen.RowAt(63f, top + 22, 4), "row " + row + " bottom");
            }

            // the gaps between the rows are nobody's, and so is the space beside them
            Assert.AreEqual(0, VehicleLoadoutScreen.RowAt(63f, 108f, 4), "the gap between rows 1 and 2");
            Assert.AreEqual(0, VehicleLoadoutScreen.RowAt(5f, 90f, 4), "left of the rows");
            Assert.AreEqual(0, VehicleLoadoutScreen.RowAt(200f, 90f, 4), "right of the rows");
        }

        [Test]
        public void TheRowsAreWeaponsTurboSystemsAndStartRace()
        {
            Assert.AreEqual("Weapons", VehicleLoadoutScreen.RowLabel(1));
            Assert.AreEqual("Turbo", VehicleLoadoutScreen.RowLabel(2));
            Assert.AreEqual("Systems", VehicleLoadoutScreen.RowLabel(3));
            Assert.AreEqual("Start Race", VehicleLoadoutScreen.RowLabel(4));
            Assert.IsNull(VehicleLoadoutScreen.RowLabel(5));
        }

        [Test]
        public void ThePodChooserIsAHeaderOverLeftPodRightPodAndOk()
        {
            // FUN_0004BF26 draws "Load..." (WEP0) on row 1 and only three rows are in the hit table:
            // the two purchase paths it takes are rows 1 and 2 of that table, i.e. screen rows 2 and 3.
            Assert.AreEqual(2, VehicleLoadoutScreen.PodFirstRow);
            Assert.AreEqual(3, VehicleLoadoutScreen.PodRows);
            Assert.AreEqual(4, VehicleLoadoutScreen.PodOkRow);

            Assert.AreEqual(0, VehicleLoadoutScreen.RowAt(63f, 90f, VehicleLoadoutScreen.PodFirstRow, 3),
                            "the Load... header is not clickable");
            Assert.AreEqual(2, VehicleLoadoutScreen.RowAt(63f, 111f, VehicleLoadoutScreen.PodFirstRow, 3));
            Assert.AreEqual(3, VehicleLoadoutScreen.RowAt(63f, 139f, VehicleLoadoutScreen.PodFirstRow, 3));
            Assert.AreEqual(4, VehicleLoadoutScreen.RowAt(63f, 167f, VehicleLoadoutScreen.PodFirstRow, 3));
        }

        [Test]
        public void ThePanelRowsAreTheOriginalsConstants()
        {
            // FUN_0004C9B2's FUN_00029DF4 calls, matched on the frame: the text sits at screen
            // y 97/111/142/149/156/171 with the panel at (137,83)
            Assert.AreEqual(137, GarageArt.PanelX);
            Assert.AreEqual(83, GarageArt.PanelY);
            Assert.AreEqual(0x0E, GarageArt.CashRow);
            Assert.AreEqual(0x1C, GarageArt.PodRow);
            Assert.AreEqual(0x3B, GarageArt.SystemRow);
            Assert.AreEqual(7, GarageArt.SystemRowStep);
            Assert.AreEqual(0x58, GarageArt.TurboRow);

            Assert.AreEqual(83 + GarageArt.CashRow, 97);
            Assert.AreEqual(83 + GarageArt.PodRow, 111);
            Assert.AreEqual(83 + GarageArt.SystemRow, 142);
            Assert.AreEqual(83 + GarageArt.SystemRow + GarageArt.SystemRowStep, 149);
            Assert.AreEqual(83 + GarageArt.SystemRow + 2 * GarageArt.SystemRowStep, 156);
            Assert.AreEqual(83 + GarageArt.TurboRow, 171);
        }

        [Test]
        public void TheGridsAreFourByThreeAndThreeByTwo()
        {
            GarageArt.GridShape(GarageGrid.Weapons, out int columns, out int rows);
            Assert.AreEqual(4, columns);
            Assert.AreEqual(3, rows);

            GarageArt.GridShape(GarageGrid.Turbos, out columns, out rows);
            Assert.AreEqual(3, columns);
            Assert.AreEqual(2, rows);
        }

        [Test]
        public void TheWeaponGridListsTheElevenWeaponsForSaleAndCancel()
        {
            // Blaster is the pod's own free weapon, so the grid starts at Disrupter
            string[] labels = VehicleLoadoutScreen.TileLabelsForTest(GarageGrid.Weapons);
            Assert.AreEqual(12, labels.Length);
            Assert.AreEqual("DISRUPTER", labels[0]);
            Assert.AreEqual("FRAG", labels[1]);
            Assert.AreEqual("MINI MINES", labels[10]);
            Assert.AreEqual("Cancel", labels[11]);
            Assert.IsFalse(labels.Contains("BLASTER"));
        }

        [Test]
        public void TheTurboGridListsTheFiveTurbosAndCancel()
        {
            string[] labels = VehicleLoadoutScreen.TileLabelsForTest(GarageGrid.Turbos);
            Assert.AreEqual(6, labels.Length);
            Assert.AreEqual("DELPHINE INJECTION", labels[0]);
            Assert.AreEqual("TECH TECH 301", labels[4]);
            Assert.AreEqual("Cancel", labels[5]);
        }

        [Test]
        public void ThePodsPriceTheSameWeaponDifferently()
        {
            // the panel's two pods take the record's first two prices (Frag 500 in the left, 550 right)
            var frag = Garage.Weapons[2];
            Assert.AreEqual(500, frag.PriceForSlot(0));
            Assert.AreEqual(550, frag.PriceForSlot(1));
            Assert.IsFalse(Garage.CanAfford(VehicleLoadoutScreen.StartCash - 300, frag.PriceForSlot(1)),
                           "spending three hundred leaves too little for the right pod");
            Assert.IsTrue(Garage.CanAfford(VehicleLoadoutScreen.StartCash, frag.PriceForSlot(1)),
                          "a fresh profile can afford it");
        }

        [Test]
        public void TheCellsAreTheOriginalsOwnTables()
        {
            // the boxes are data: eight-byte entries (left, top, right, bottom) in the grids' own tables
            Assert.AreEqual(13, GarageArt.WeaponCells.Length);   // weapon ids 0..11, then the grid's CANCEL cell
            CollectionAssert.AreEqual(new[] { 24, 99, 84, 122 }, GarageArt.WeaponCells[1]);   // id 1, Disrupter
            CollectionAssert.AreEqual(new[] { 228, 159, 288, 182 }, GarageArt.WeaponCells[12]);  // CANCEL
            Assert.AreEqual(12, GarageArt.WeaponCancelCell);
            Assert.AreEqual(1, GarageArt.WeaponCellOfTile(0));
            Assert.AreEqual(12, GarageArt.WeaponCellOfTile(11));

            Assert.AreEqual(6, GarageArt.TurboCells.Length);
            CollectionAssert.AreEqual(new[] { 23, 101, 105, 138 }, GarageArt.TurboCells[0]);
            CollectionAssert.AreEqual(new[] { 203, 144, 285, 181 }, GarageArt.TurboCells[5]);

            Assert.AreEqual(4, GarageArt.SystemCells.Length);
            CollectionAssert.AreEqual(new[] { 24, 112, 84, 165 }, GarageArt.SystemCells[0]);
            CollectionAssert.AreEqual(new[] { 228, 112, 288, 165 }, GarageArt.SystemCells[3]);

            // the pen inside a cell, and where the price goes: 1 for weapons, 2 for the others, +10 for the price
            Assert.AreEqual(1, GarageArt.NameOffset(GarageGrid.Weapons));
            Assert.AreEqual(2, GarageArt.NameOffset(GarageGrid.Turbos));
            Assert.AreEqual(2, GarageArt.NameOffset(GarageGrid.Systems));
            Assert.AreEqual(10, GarageArt.PriceOffset);

            // the panel''s two pod boxes and its three text ranges, from FUN_0004C9B2''s own rectangles
            Assert.AreEqual(18, GarageArt.PodBoxLeft);
            Assert.AreEqual(25, GarageArt.PodBoxTop);
            Assert.AreEqual(77, GarageArt.PodBoxRight);
            Assert.AreEqual(49, GarageArt.PodBoxBottom);
            Assert.AreEqual(86, GarageArt.RightPodBoxLeft);
            Assert.AreEqual(146, GarageArt.RightPodBoxRight);
            Assert.AreEqual(15, GarageArt.PanelTextLeft);
            Assert.AreEqual(148, GarageArt.PanelTextRight);
        }

        [Test]
        public void TheGridsSitWhereTheOriginalsBlitsPutThem()
        {
            Assert.AreEqual(12, GarageArt.WeaponGridX);
            Assert.AreEqual(0x52, GarageArt.WeaponGridY);
            Assert.AreEqual(13, GarageArt.TurboGridX);
            Assert.AreEqual(0x53, GarageArt.TurboGridY);
            Assert.AreEqual(12, GarageArt.SystemGridX);
            Assert.AreEqual(0x65, GarageArt.SystemGridY);   // GARBOX4 is at y 101, not with the others
        }

        [Test]
        public void EveryGridItemHasATooltipAndCancelExitDoNot()
        {
            // the weapon ids 1..11 (Blaster is not in the grid), the five turbos and the three systems
            for (int tile = 0; tile < 11; tile++)
            {
                string tip = VehicleLoadoutScreen.TooltipFor(GarageGrid.Weapons, tile);
                Assert.IsFalse(string.IsNullOrEmpty(tip), "weapon tile " + tile);
                StringAssert.StartsWith(Garage.Weapons[tile + 1].Name.ToUpperInvariant(), tip);
            }
            Assert.IsNull(VehicleLoadoutScreen.TooltipFor(GarageGrid.Weapons, 11), "weapon Cancel");

            for (int tile = 0; tile < Garage.Turbos.Length; tile++)
            {
                string tip = VehicleLoadoutScreen.TooltipFor(GarageGrid.Turbos, tile);
                Assert.IsFalse(string.IsNullOrEmpty(tip), "turbo tile " + tile);
                StringAssert.Contains(Garage.Turbos[tile].Name.ToUpperInvariant(), tip);
                StringAssert.Contains("seconds", tip);
            }
            Assert.IsNull(VehicleLoadoutScreen.TooltipFor(GarageGrid.Turbos, Garage.Turbos.Length), "turbo Cancel");

            for (int tile = 0; tile < VehicleLoadoutScreen.Systems.Length; tile++)
            {
                string tip = VehicleLoadoutScreen.TooltipFor(GarageGrid.Systems, tile);
                Assert.IsFalse(string.IsNullOrEmpty(tip), "system tile " + tile);
                StringAssert.StartsWith(VehicleLoadoutScreen.Systems[tile].ToUpperInvariant(), tip);
            }
            Assert.IsNull(VehicleLoadoutScreen.TooltipFor(GarageGrid.Systems, VehicleLoadoutScreen.Systems.Length),
                          "systems Exit");
        }

        [Test]
        public void EveryTooltipHasFrenchAndGermanTranslations()
        {
            for (int language = 0; language < Localisation.LanguageCount; language++)
            {
                for (int tile = 0; tile < 11; tile++)
                    AssertTranslatedTooltip(GarageGrid.Weapons, tile, language, "weapon tile " + tile);
                Assert.IsNull(VehicleLoadoutScreen.TooltipFor(GarageGrid.Weapons, 11, language), "weapon Cancel");

                for (int tile = 0; tile < Garage.Turbos.Length; tile++)
                    AssertTranslatedTooltip(GarageGrid.Turbos, tile, language, "turbo tile " + tile);
                Assert.IsNull(VehicleLoadoutScreen.TooltipFor(GarageGrid.Turbos, Garage.Turbos.Length, language),
                              "turbo Cancel");

                for (int tile = 0; tile < VehicleLoadoutScreen.Systems.Length; tile++)
                    AssertTranslatedTooltip(GarageGrid.Systems, tile, language, "system tile " + tile);
                Assert.IsNull(VehicleLoadoutScreen.TooltipFor(GarageGrid.Systems, VehicleLoadoutScreen.Systems.Length,
                                                              language), "systems Exit");
            }
        }

        static void AssertTranslatedTooltip(GarageGrid kind, int tile, int language, string what)
        {
            string tip = VehicleLoadoutScreen.TooltipFor(kind, tile, language);
            Assert.IsFalse(string.IsNullOrEmpty(tip), what + " in language " + language);
            foreach (char c in tip)
                Assert.IsTrue(c >= 32 && c <= 122,
                              what + " in language " + language + " uses a glyph GARWEAP lacks: '" + c + "'");
            if (language != 0)
                Assert.AreNotEqual(VehicleLoadoutScreen.TooltipFor(kind, tile, 0), tip,
                                   what + " is untranslated in language " + language);
            if (language == 2)
                Assert.AreNotEqual(VehicleLoadoutScreen.TooltipFor(kind, tile, 1), tip,
                                   what + " repeats the French text in German");
        }

        [Test]
        public void TheSystemGridIsOneRowOfThreeUpgradesAndCancel()
        {
            // GARBOX4 is 289x76 with four cells side by side: the three upgrades and cancel
            GarageArt.GridShape(GarageGrid.Systems, out int columns, out int rows);
            Assert.AreEqual(4, columns);
            Assert.AreEqual(1, rows);

            string[] labels = VehicleLoadoutScreen.TileLabelsForTest(GarageGrid.Systems);
            CollectionAssert.AreEqual(new[] { "Charger", "Targetter", "Loader", "Exit" }, labels);
            Assert.AreEqual(3, VehicleLoadoutScreen.Systems.Length);
        }

        [Test]
        public void AFittedSystemGetsItsMarkAtTheOriginalsPoint()
        {
            // 0x4C444 holds three points; 0x4C2C3/0x4C2C6 take 0x18 off x and 0x12 off y before the
            // blit, so the marks sit at screen (30,120), (98,120) and (166,120), i.e. (18,19),
            // (86,19) and (154,19) in GARBOX4's own space (its origin is (12,101))
            CollectionAssert.AreEqual(new[] { 0x36, 0x7A, 0xBE }, GarageArt.FittedMarkX);
            Assert.AreEqual(0x8A, GarageArt.FittedMarkY);
            Assert.AreEqual(30, GarageArt.FittedMarkX[0] - GarageArt.FittedMarkOffsetX);
            Assert.AreEqual(120, GarageArt.FittedMarkY - GarageArt.FittedMarkOffsetY);

            var art = new GarageArt();
            Assert.IsTrue(art.TryBuild(0, out var problem), problem?.ToString());
            try
            {
                var plain = art.ComposeGrid(GarageGrid.Systems, 0);
                var first = art.ComposeGrid(GarageGrid.Systems, 1);       // Charger, bit 0
                var last = art.ComposeGrid(GarageGrid.Systems, 4);        // Loader, bit 2
                Assert.AreEqual(plain.texture.width, first.texture.width);
                Assert.AreEqual(plain.texture.height, first.texture.height);

                Color32[] bare = plain.texture.GetPixels32();
                int width = plain.texture.width, height = plain.texture.height;

                // the mark is GARGOT.SPR: 40x34, its index 0 transparent
                int changed = 0, minX = int.MaxValue, maxX = -1, minY = int.MaxValue, maxY = -1;
                Color32[] marked = first.texture.GetPixels32();
                for (int i = 0; i < bare.Length; i++)
                {
                    if (bare[i].Equals(marked[i])) continue;
                    changed++;
                    int x = i % width, y = height - 1 - i / width;        // texture rows are bottom-up
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }

                Assert.GreaterOrEqual(changed, 60, "the fitted mark is drawn over the grid");
                Assert.GreaterOrEqual(minX, 18, "the first mark starts at x 18");
                Assert.LessOrEqual(maxX, 18 + 40 - 1, "and is 40 wide");
                Assert.GreaterOrEqual(minY, 19, "the first mark starts at row 19");
                Assert.LessOrEqual(maxY, 19 + 34 - 1, "and is 34 high");

                // bit 2's mark is the third point, 136 columns further right; the picture's own
                // transparent margin means its first inked column is not the box's left edge
                Color32[] third = last.texture.GetPixels32();
                int thirdMinX = int.MaxValue, thirdMaxX = -1;
                for (int i = 0; i < bare.Length; i++)
                {
                    if (bare[i].Equals(third[i])) continue;
                    int x = i % width;
                    if (x < thirdMinX) thirdMinX = x;
                    if (x > thirdMaxX) thirdMaxX = x;
                }
                Assert.GreaterOrEqual(thirdMinX, 154, "Loader's mark sits in the box at (154,19)");
                Assert.LessOrEqual(thirdMaxX, 154 + 40 - 1);
                Assert.AreEqual(136, thirdMinX - minX, "the third point is 0x88 columns after the first");
            }
            finally
            {
                art.Release();
            }
        }

        [Test]
        public void AFittedPodShowsTheWeaponsOwnCellPicture()
        {
            // FUN_0004C9B2 blits the weapon's cell out of the weapons picture into the pod box
            Assert.AreEqual("Empty", GarageArt.PodLabel(-1));
            Assert.AreEqual("Frag", GarageArt.PodLabel(2));
            Assert.AreEqual("Blaster", GarageArt.PodLabel(0));

            // Frag's cell (id 2 → table entry 2 of 0x4BA8E) is 60x24, the box 60x25
            var art = new GarageArt();
            Assert.IsTrue(art.TryBuild(0, out var problem), problem?.ToString());
            art.GridCell(GarageGrid.Weapons, 2, out int x, out int y, out int w, out int h);
            Assert.AreEqual(92 - 12, x, "Frag's cell x in the picture's own space");
            Assert.AreEqual(99 - 0x52, y, "Frag's cell y in the picture's own space");
            Assert.AreEqual(61, w);   // the entry is inclusive: 92..152
            Assert.AreEqual(24, h);
            Assert.AreEqual(60, GarageArt.PodBoxRight - GarageArt.PodBoxLeft + 1);
            Assert.AreEqual(25, GarageArt.PodBoxBottom - GarageArt.PodBoxTop + 1);
            art.Release();
        }

        [Test]
        public void APodShowsItsRoundsInBracketsAtTheBoxesBottomRight()
        {
            // the panel builds "name[digit]" and splits it at the bracket: name on row 0x1C,
            // the bracket on row 0x28; a -1 count (the Blaster) never gets one
            Assert.AreEqual("[3]", GarageArt.AmmoLabel(3));
            Assert.AreEqual("[9]", GarageArt.AmmoLabel(9));
            Assert.IsNull(GarageArt.AmmoLabel(-1));
            Assert.AreEqual(0x28, GarageArt.AmmoRow);

            // Frag's record +0x1C is 3; the loader (bit 2) doubles it, capped at 9
            Assert.AreEqual(3, Garage.Weapons[2].Ammo);
            Assert.AreEqual(-1, Garage.Weapons[0].Ammo);
            Assert.AreEqual(3, Garage.AmmoFor(2, false));
            Assert.AreEqual(6, Garage.AmmoFor(2, true));
            Assert.AreEqual(9, Garage.AmmoFor(1, true), "Disrupter's 8 doubles past the cap");
        }

        [Test]
        public void TheGaragePictureIsTheCraftAndAZoneIsTheCraftPlusOne()
        {
            // the loader at 0x4BAEE patches 'record[0] + 0x2F' into GARAGE?A/B, and the record's word is
            // the zone the showroom answered with - the same 0x2F + zone it uses for CAR<n> (0x45996)
            Assert.AreEqual(0, GarageArt.CraftOf(1));
            Assert.AreEqual(4, GarageArt.CraftOf(5));
            Assert.AreEqual(9, GarageArt.CraftOf(10));
            Assert.AreEqual("garage0a.spr", GarageArt.BackdropIdFor(1));
            Assert.AreEqual("garage4a.spr", GarageArt.BackdropIdFor(5));
            Assert.AreEqual("garage4b.spr", GarageArt.OverlayIdFor(5));
            Assert.AreEqual("garage9a.spr", GarageArt.BackdropIdFor(10));
        }

        [Test]
        public void APodsWeaponCostsTheMiddlePriceWhicheverPod()
        {
            // FUN_0005C06D indexes +0x10 + slot*4 by 0x47234, which the screen sets to -1 (0x4CD71),
            // so FUN_00049F04 answers 1 and both pods pay the +0x14 price: Frag 550, not 500
            Assert.AreEqual(1, Garage.PurchaseSlot);
            Assert.AreEqual(550, Garage.Weapons[2].PriceForSlot(Garage.PurchaseSlot));
            Assert.AreEqual(200, VehicleLoadoutScreen.StartCash - 550);
        }

        [Test]
        public void ThePanelOpensFromItsAnchorInHalfASecond()
        {
            // [0x4BECC] 0 -> 0x4000 at 2*delta a frame (0x4BCBA), delta in 0x4000-per-second units;
            // FUN_0005BA9C lerps the panel's rect from (217,118) to (137,83)-(298,189)
            Assert.AreEqual(0x4000, VehicleLoadoutScreen.PopupFull);
            Assert.AreEqual(217, VehicleLoadoutScreen.PopupAnchorX);
            Assert.AreEqual(118, VehicleLoadoutScreen.PopupAnchorY);
            Assert.AreEqual(0.5f, VehicleLoadoutScreen.PopupSeconds);

            VehicleLoadoutScreen.PopupRect(0, 162, 107, out float x, out float y, out float w, out float h);
            Assert.AreEqual(217f, x, 0.001f);
            Assert.AreEqual(118f, y, 0.001f);
            Assert.AreEqual(1f, w, 0.001f);
            Assert.AreEqual(1f, h, 0.001f);

            VehicleLoadoutScreen.PopupRect(0x4000, 162, 107, out x, out y, out w, out h);
            Assert.AreEqual(137f, x, 0.001f);
            Assert.AreEqual(83f, y, 0.001f);
            Assert.AreEqual(162f, w, 0.001f);
            Assert.AreEqual(107f, h, 0.001f);

            // half way: the frame is half-sized on both axes, still around the anchor
            VehicleLoadoutScreen.PopupRect(0x2000, 162, 107, out x, out y, out w, out h);
            Assert.AreEqual(177f, x, 0.001f);
            Assert.AreEqual(100.5f, y, 0.001f);
            Assert.AreEqual(81.5f, w, 0.001f);
            Assert.AreEqual(54f, h, 0.001f);
        }

        [Test]
        public void TheButtonsAreFourLinesInTheCodesOwnColours()
        {
            // FUN_0005609F: top 0x25, left 0x2B, bottom and right 0x0A, label at top + 5
            Assert.AreEqual(0x25, GarageArt.RowEdgeTop);
            Assert.AreEqual(0x2B, GarageArt.RowEdgeLeft);
            Assert.AreEqual(0x0A, GarageArt.RowEdgeBottomRight);
            Assert.AreEqual(5, GarageArt.LabelOffset);
        }

        [Test]
        public void AFreshGarageCarriesAnEmptyLoadoutWithTheStartingTurbo()
        {
            // a fresh driver record is +0x32/+0x36 = -1, +0x3A/+0x3E = 0, +0x42 = 0 (the
            // Delphine Injection), +0x46 = 0 and cash 750 (FUN_000585D1)
            var go = new GameObject();
            try
            {
                var screen = go.AddComponent<VehicleLoadoutScreen>();
                screen.Reset();
                var selection = screen.Selection;
                Assert.IsTrue(selection.Supplied);
                Assert.AreEqual(-1, selection.LeftWeapon);
                Assert.AreEqual(0, selection.LeftAmmo);
                Assert.AreEqual(-1, selection.RightWeapon);
                Assert.AreEqual(0, selection.RightAmmo);
                Assert.AreEqual(0, selection.Turbo);
                Assert.AreEqual(0, selection.Systems);
                Assert.AreEqual(VehicleLoadoutScreen.StartCash, selection.Cash);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void TheSystemsCostThreeFiveAndSevenHundred()
        {
            // the dwords the systems body indexes by cell: MOV EBX,[EAX*4 + 0x4C46A]
            Assert.AreEqual(0x4C46Au, Garage.SystemPriceTable);
            CollectionAssert.AreEqual(new[] { 300, 500, 700 }, Garage.SystemPrices);

            Assert.IsTrue(Garage.CanAfford(VehicleLoadoutScreen.StartCash, Garage.SystemPrices[1]));
            Assert.IsFalse(Garage.CanAfford(400, Garage.SystemPrices[1]));
        }

        [Test]
        public void ThePricesUseResultsFontAndThePanelsUseGarweap()
        {
            // the grid loops select 0x4BA72 (RESULTS.FNT) for the price and 0x4BA74 (GARWEAP.FNT)
            // for the names; the panel body's text is GARWEAP too (measured: 5 rows tall, 38 px wide),
            // and the four buttons keep the front end's MENUFONT (the start menu's own face)
            Assert.AreEqual("results.fnt", GarageArt.PriceFontId);
            Assert.AreEqual("garweap.fnt", GarageArt.PanelFontId);
            Assert.AreEqual(MenuArt.FontId, GarageArt.LabelFontId);
            Assert.AreEqual("menufont.fnt", GarageArt.LabelFontId);
        }

        [Test]
        public void EachCraftHasItsOwnHangarPair()
        {
            Assert.AreEqual("garage0a.spr", GarageArt.BackdropIdFor(1));
            Assert.AreEqual("garage0b.spr", GarageArt.OverlayIdFor(1));
            Assert.AreEqual("garage9a.spr", GarageArt.BackdropIdFor(10));
            Assert.AreEqual("garage9b.spr", GarageArt.OverlayIdFor(10));

            var settings = OpenContent();
            try
            {
                for (int zone = 1; zone <= 10; zone++)
                {
                    Assert.IsTrue(MenuArt.TryRead(GarageArt.BackdropIdFor(zone), out _, out var problem),
                                  GarageArt.BackdropIdFor(zone) + ": " + problem?.ToString());
                    Assert.IsTrue(MenuArt.TryRead(GarageArt.OverlayIdFor(zone), out _, out problem),
                                  GarageArt.OverlayIdFor(zone) + ": " + problem?.ToString());
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        [Test]
        public void TheScreensStringsAreTheArchivesGarageBlock()
        {
            // the loader at 0x4723c reads this block with CNFFONT, GARAGEA, GARAGEB and CNFBLOCK; the
            // labels are data, not code - the hardware image carries none of them
            var settings = OpenContent();
            try
            {
                Assert.IsTrue(MenuArt.TryRead(GarageArt.StringsId, out byte[] bytes, out var problem),
                              problem?.ToString());
                var table = StringTableFile.Parse(bytes, GarageArt.StringsId);
                Assert.IsTrue(table.Ok, table.Problem?.ToString());

                CollectionAssert.AreEqual(
                    new[] { "REP3", "BUT1", "BUT2", "BUT3", "BUT4", "WEP0", "WEP1", "WEP2", "CANC", "EXIT" },
                    table.Value.Entries.Select(e => e.Tag).ToArray());
                Assert.AreEqual("Ok", table.Value.Get("REP3"));
                Assert.AreEqual("Weapons", table.Value.Get("BUT1"));
                Assert.AreEqual("Turbo", table.Value.Get("BUT2"));
                Assert.AreEqual("Systems", table.Value.Get("BUT3"));
                Assert.AreEqual("Start Race", table.Value.Get("BUT4"));
                Assert.AreEqual("Load...", table.Value.Get("WEP0"));
                Assert.AreEqual("Left Pod", table.Value.Get("WEP1"));
                Assert.AreEqual("Right Pod", table.Value.Get("WEP2"));
                Assert.AreEqual("Cancel", table.Value.Get("CANC"));

                foreach (string id in new[] { GarageArt.BackdropId, GarageArt.OverlayId, GarageArt.LabelFontId,
                                              GarageArt.PanelFontId, GarageArt.PanelId, GarageArt.WeaponGridId,
                                              GarageArt.TurboGridId, GarageArt.SystemGridId })
                    Assert.IsTrue(MenuArt.TryRead(id, out _, out var missing), id + ": " + missing?.ToString());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        static ContentSettings OpenContent()
        {
            string path = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game", "SLIPCD.RES");
            if (!File.Exists(path)) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(path, Path.Combine(Path.GetTempPath(), "slipstream-garage-tests-" +
                                                       Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
            return settings;
        }
    }
}
