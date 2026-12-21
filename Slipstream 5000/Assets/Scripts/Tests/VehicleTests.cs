// The vehicle selection screen's measurable rules (docs/formats/vehicle-select.md): the zone map the
// pointer is tested against, where each craft's frames sit, the zoom's interpolation, the frame cycle
// and the palette ramp.
using System;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Game;
using UnityEngine;

namespace Slipstream.Tests
{
    public class VehicleTests
    {
        [SetUp]
        public void UseDefaultLanguage()
        {
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
        }

        static string Archive()
        {
            string path = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game", "SLIPCD.RES");
            return File.Exists(path) ? path : null;
        }

        static void OpenContent()
        {
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-vehicle-tests-" +
                                                              Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
        }

        static byte[] Read(string id)
        {
            Assert.IsTrue(MenuArt.TryRead(id, out byte[] bytes, out var problem), problem?.ToString());
            return bytes;
        }

        static VehicleArt BuildArt()
        {
            OpenContent();
            var art = new VehicleArt();
            Assert.IsTrue(art.TryBuild(out var problem), problem?.ToString());
            return art;
        }

        // ---------------------------------------------------------------- the zone map

        /// <summary>
        /// A map is a row count, one offset per row, and per row a default zone followed by
        /// { x, zone } transitions: the value in force at x is the last transition whose x is passed.
        /// FUN_0005b801 walks exactly that (0x5b82e: stop at 0xFFFF, stop when x &lt; the transition).
        /// </summary>
        [Test]
        public void AZoneRowIsItsDefaultAndItsTransitions()
        {
            // 2 rows: row 0 = zone 3 up to x 10, then 4 up to 20, then 5; row 1 = zone 9 only
            var bytes = new byte[]
            {
                2, 0,             // two rows
                6, 0, 15, 0,      // row offsets, measured from the start of the entry
                3, 10, 0, 4, 20, 0, 5, 0xFF, 0xFF,
                9, 0xFF, 0xFF,
            };

            var parsed = ZoneMap.Parse(bytes, "test");
            Assert.IsTrue(parsed.Ok, parsed.Problem?.ToString());

            var map = parsed.Value;
            Assert.AreEqual(2, map.RowCount);
            Assert.AreEqual(3, map.ZoneAt(0, 0));
            Assert.AreEqual(3, map.ZoneAt(9, 0));
            Assert.AreEqual(4, map.ZoneAt(10, 0));
            Assert.AreEqual(4, map.ZoneAt(19, 0));
            Assert.AreEqual(5, map.ZoneAt(20, 0));
            Assert.AreEqual(5, map.ZoneAt(319, 0));
            Assert.AreEqual(9, map.ZoneAt(200, 1));

            // the row index is the y coordinate; outside the map there is no zone
            Assert.AreEqual(0, map.ZoneAt(100, 2));
            Assert.AreEqual(0, map.ZoneAt(100, -1));
        }

        /// <summary>
        /// CH_TEAMZ.ZON covers the screen: 200 rows for the 200 scan lines.  Two points measured in the
        /// original: the first craft's sprite position (145, 136) is zone 1, and (45, 95) is zone 7.
        /// </summary>
        [Test]
        public void TheScreenMapAnswersTheCraftsZones()
        {
            OpenContent();
            var parsed = ZoneMap.Parse(Read("ch_teamz.zon"), "ch_teamz.zon");
            Assert.IsTrue(parsed.Ok, parsed.Problem?.ToString());

            var map = parsed.Value;
            Assert.AreEqual(VehicleArt.ScreenHeight, map.RowCount);
            Assert.AreEqual(1, map.ZoneAt(145, 136));
            Assert.AreEqual(7, map.ZoneAt(45, 95));
        }

        // ---------------------------------------------------------------- the showroom's pictures

        /// <summary>
        /// Ten crafts, each drawn at the position its own FR1 header carries (FUN_0005b87f at 0x45949),
        /// with four animation frames.  The values are the archive's headers.
        /// </summary>
        [Test]
        public void EveryCraftSitsWhereItsFirstFrameSaysAndHasFourFrames()
        {
            var art = BuildArt();

            Assert.AreEqual(VehicleArt.CraftCount, art.Crafts.Length);
            Assert.AreEqual(320, art.Background.texture.width);
            Assert.AreEqual(200, art.Background.texture.height);

            var first = art.Crafts[0];
            Assert.AreEqual(1, first.Zone);
            Assert.AreEqual(145, first.X);
            Assert.AreEqual(136, first.Y);
            Assert.AreEqual(16, first.Width);
            Assert.AreEqual(31, first.Height);

            var seventh = art.Crafts[6];
            Assert.AreEqual(7, seventh.Zone);
            Assert.AreEqual(24, seventh.X);
            Assert.AreEqual(82, seventh.Y);
            Assert.AreEqual(21, seventh.Width);
            Assert.AreEqual(25, seventh.Height);

            foreach (var craft in art.Crafts)
            {
                Assert.IsTrue(craft.IsValid, "craft " + craft.Zone);
                for (int frame = 0; frame < 4; frame++)
                {
                    Assert.IsNotNull(craft.Frames[frame], "craft " + craft.Zone + " frame " + (frame + 1));
                    Assert.AreEqual(craft.Width, craft.Frames[frame].texture.width);
                    Assert.AreEqual(craft.Height, craft.Frames[frame].texture.height);
                }
            }

            art.Release();
        }

        /// <summary>
        /// The title is the string table's TITL, drawn across the whole width so the centring is the
        /// original's own ((320 - measure) / 2), in one ink (FUN_00032b94, ink 0x90 at 0x470ab).  The
        /// line is a TMP label now, so the facts left to pin are the string, the box and the ink index.
        /// </summary>
        [Test]
        public void TheTitleIsTheTablesTitlInOneInk()
        {
            var art = BuildArt();
            Assert.AreEqual("SELECT YOUR VEHICLE", art.Strings.Get(VehicleArt.TitleTag));

            var text = art.TextOf(VehicleArt.TitleTag, out var problem);
            Assert.AreEqual("SELECT YOUR VEHICLE", text, problem?.ToString());

            // pen row 10, ink 0x90, the whole 320-pixel width, centred: the label's box
            Assert.AreEqual(10, VehicleArt.TitleY);
            Assert.AreEqual(0x90, VehicleArt.TitleInk);
            Assert.Less(art.TitleFont.Measure(text), VehicleArt.ScreenWidth, "the title has to fit the screen");

            Assert.IsNull(art.TextOf("NOPE", out var missing));
            Assert.AreEqual(ContentError.MissingEntry, missing.Code, "an absent tag is named");

            art.Release();
        }

        // ---------------------------------------------------------------- the panel

        /// <summary>
        /// DRIVER&lt;n&gt;.SPR is 265x178 at (27,10) and its three slot rectangles carry Accept / Cancel /
        /// View (0x45e52); the lit button pictures are 50x10 in the same slots and read the same strings
        /// (0x45df8).  The pictures are the archive's own - the labels are the screen's TMP lines.
        /// </summary>
        [Test]
        public void ThePanelCarriesTheThreeLabelsInItsSlotsAndItsButtons()
        {
            var art = BuildArt();
            Assert.IsTrue(art.TryBuildPanel(7, out var panel, out var problem), problem?.ToString());

            Assert.AreEqual(VehicleArt.PanelX, panel.X);
            Assert.AreEqual(VehicleArt.PanelY, panel.Y);
            Assert.AreEqual(265, panel.Width);
            Assert.AreEqual(178, panel.Height);

            // the labels are the table's OPT1..OPT3, one per slot
            Assert.AreEqual(VehicleArt.ButtonCount, panel.Labels.Length);
            for (int i = 0; i < VehicleArt.ButtonCount; i++)
                Assert.AreEqual(art.Strings.Get(VehicleArt.ButtonTags[i]), panel.Labels[i], "slot " + i);

            // the portrait is the archive's picture: no ink was drawn into it
            var raw = SpriteFile.Parse(Read(VehicleArt.PortraitId(7)), "portrait").Value;
            var expected = ToPixels(raw, MenuArt.PaletteOverRamp(raw.Palette));
            var built = panel.Portrait.texture.GetPixels32();
            Assert.AreEqual(expected.Length, built.Length);
            for (int i = 0; i < built.Length; i++)
            {
                Assert.AreEqual(expected[i].r, built[i].r, "portrait pixel " + i + " r");
                Assert.AreEqual(expected[i].g, built[i].g, "portrait pixel " + i + " g");
                Assert.AreEqual(expected[i].b, built[i].b, "portrait pixel " + i + " b");
            }

            for (int i = 0; i < VehicleArt.ButtonCount; i++)
            {
                var button = panel.Buttons[i];
                Assert.IsNotNull(button, "button " + i);

                // the lit picture is drawn at its own header position (CX = 0x7FFF at 0x4605a), which
                // is the slot's screen place - the slots are panel-relative, these are not
                Assert.AreEqual(235, panel.ButtonX[i], "button " + i + " x");
                Assert.AreEqual(VehicleArt.PanelSlots[i].y + VehicleArt.PanelY, panel.ButtonY[i],
                                "button " + i + " y");
                Assert.AreEqual(50, button.texture.width);
                Assert.AreEqual(10, button.texture.height);
            }

            art.Release();
        }

        /// <summary>
        /// The composed frames the panel shows: index 0 has no button lit, 1..3 have the button's own
        /// picture blitted at its header place, which is the order 0x45f43 / 0x46052 draws in.
        /// </summary>
        [Test]
        public void ThePanelHasOneFramePerLitButton()
        {
            var art = BuildArt();

            for (int zone = 1; zone <= VehicleArt.CraftCount; zone++)
            {
                Assert.IsTrue(art.TryBuildPanel(zone, out var panel, out var problem), problem?.ToString());

                Assert.AreEqual(VehicleArt.ButtonCount + 1, panel.Panels.Length);
                Assert.AreSame(panel.Portrait, panel.Panels[0], "frame 0 is the portrait with nothing lit");

                for (int i = 0; i < VehicleArt.ButtonCount; i++)
                {
                    var frame = panel.Panels[i + 1];
                    Assert.IsNotNull(frame, "zone " + zone + " frame " + (i + 1));
                    Assert.AreEqual(panel.Width, frame.texture.width);
                    Assert.AreEqual(panel.Height, frame.texture.height);

                    // the picture lands on its own slot and nowhere else
                    var lit = frame.texture.GetPixels32();
                    var plain = panel.Portrait.texture.GetPixels32();
                    int changed = 0, outside = 0;
                    var slot = VehicleArt.PanelSlots[i];
                    for (int y = 0; y < panel.Height; y++)
                    {
                        int row = (panel.Height - 1 - y) * panel.Width;
                        for (int x = 0; x < panel.Width; x++)
                        {
                            if (lit[row + x].r == plain[row + x].r && lit[row + x].g == plain[row + x].g &&
                                lit[row + x].b == plain[row + x].b) continue;

                            changed++;
                            if (x < slot.x || x >= slot.xMax || y < slot.y || y >= slot.yMax) outside++;
                        }
                    }

                    int opaque = 0;
                    var source = panel.Buttons[i].texture.GetPixels32();
                    foreach (var pixel in source) if (pixel.a > 0) opaque++;

                    Assert.Greater(changed, 20, "zone " + zone + " frame " + (i + 1) +
                                               " has to show the lit picture (dx " +
                                               (panel.ButtonX[i] - VehicleArt.PanelX) + ", dy " +
                                               (panel.ButtonY[i] - VehicleArt.PanelY) + ", " + opaque +
                                               " opaque of " + source.Length + " source pixels)");
                    Assert.AreEqual(0, outside, "zone " + zone + " frame " + (i + 1) + " changed pixels outside its slot");
                }
            }

            art.Release();
        }

        /// <summary>
        /// The panel's labels are SMALL.FNT, not the title's TEAMFONT: FUN_0005b9a4 stamps with whatever
        /// font is current and TEAMFONT covers only 32..90, which cannot spell "Accept".  The title is
        /// TEAMFONT (selected at 0x47089) and its table text is upper case for that reason.
        /// </summary>
        [Test]
        public void TheLabelsUseTheLowerCaseFontAndTheTitleDoesNot()
        {
            var art = BuildArt();

            Assert.AreEqual("Accept", art.Strings.Get(VehicleArt.ButtonTags[0]));
            Assert.LessOrEqual(art.TitleFont.LastChar, (int)'Z', "TEAMFONT has no lower case");
            Assert.GreaterOrEqual(art.LabelFont.LastChar, (int)'z', "SMALL.FNT has lower case");

            art.Release();
        }

        // ---------------------------------------------------------------- the picture palettes

        /// <summary>
        /// A driver picture's palette block covers 64..248; the DAC below it is the 64-step grey ramp.
        /// Measured in guest RAM at 0x2B2B4 with the vehicle screen's panel up: entries 0..63 read
        /// 0,0,0 .. 63,63,63, entries 64..248 are `DRIVER<n>.SPR`'s own block, 249..255 the system tail.
        /// </summary>
        [Test]
        public void ADriverPictureSitsOnTheGreyRamp()
        {
            OpenContent();
            var parsed = SpriteFile.Parse(Read(VehicleArt.PortraitId(4)), "driver3.spr");
            Assert.IsTrue(parsed.Ok, parsed.Problem?.ToString());

            var block = parsed.Value.Palette;
            Assert.IsNotNull(block, "a driver picture carries a palette block of its own");
            Assert.AreEqual(PaletteFile.BaseRampEntries, block.FirstIndex, "the block starts at entry 64");
            Assert.AreEqual(185, block.Count);

            var dac = block.ToDacImageOverRamp();
            for (int i = 0; i < PaletteFile.BaseRampEntries; i++)
            {
                Assert.AreEqual(i, dac[i * 3], "ramp entry " + i);
                Assert.AreEqual(i, dac[i * 3 + 1], "ramp entry " + i);
                Assert.AreEqual(i, dac[i * 3 + 2], "ramp entry " + i);
            }

            // the block itself is untouched at its own entries
            Assert.AreEqual(block.Component6(0, 0), dac[64 * 3]);
            Assert.AreEqual(block.Component6(0, 1), dac[64 * 3 + 1]);
            Assert.AreEqual(block.Component6(0, 2), dac[64 * 3 + 2]);

            // and the eight system colours are above it
            Assert.AreEqual(0x3F, dac[255 * 3], "the tail's white");
        }

        /// <summary>
        /// The exported picture therefore has no black holes: every pixel below the block becomes a
        /// shade of grey.  Before the ramp was known those indices resolved to black - the patches the
        /// baked `driver3.spr` showed.
        /// </summary>
        [Test]
        public void ThePicturesLowIndicesResolveToGreysNotBlack()
        {
            OpenContent();
            var parsed = SpriteFile.Parse(Read(VehicleArt.PortraitId(4)), "driver3.spr");
            var sprite = parsed.Value;

            var rgb = sprite.ToRgb(null);
            int low = 0, black = 0;
            for (int i = 0; i < sprite.Indices.Length; i++)
            {
                if (sprite.Indices[i] >= PaletteFile.BaseRampEntries) continue;

                low++;
                byte r = rgb[i * 3], g = rgb[i * 3 + 1], b = rgb[i * 3 + 2];
                Assert.AreEqual(r, g, "index " + sprite.Indices[i] + " is a grey");
                Assert.AreEqual(r, b, "index " + sprite.Indices[i] + " is a grey");
                if (r == 0) black++;
            }

            Assert.Greater(low, 1000, "the picture uses the low entries a lot");
            Assert.Less(black, low / 10, "only index 0 may be black");
        }

        /// <summary>
        /// The panel draws with that same image: `MenuArt.PaletteOverRamp` is the ramp, the portrait's
        /// block and the tail, and the label ink 0xFF is the tail's white.
        /// </summary>
        [Test]
        public void ThePanelPaletteIsTheRampTheBlockAndTheTail()
        {
            OpenContent();
            var parsed = SpriteFile.Parse(Read(VehicleArt.PortraitId(1)), "driver0.spr");
            Assert.IsTrue(parsed.Ok, parsed.Problem?.ToString());

            var rgb = MenuArt.PaletteOverRamp(parsed.Value.Palette);
            Assert.AreEqual(0, rgb[0], "entry 0");
            Assert.AreEqual(PaletteFile.ToEightBit(63), rgb[63 * 3], "entry 63 closes the ramp");
            Assert.AreEqual(PaletteFile.ToEightBit(parsed.Value.Palette.Component6(0, 0)), rgb[64 * 3],
                            "entry 64 is the block's first colour");
            Assert.AreEqual(255, rgb[255 * 3], "the tail's white is the label ink");
            Assert.AreEqual(255, rgb[255 * 3 + 1]);
            Assert.AreEqual(255, rgb[255 * 3 + 2]);
        }

        static Color32[] ToPixels(SpriteFile sprite, byte[] rgb)
        {
            var pixels = new Color32[sprite.Width * sprite.Height];
            for (int y = 0; y < sprite.Height; y++)
            {
                int sourceRow = y * sprite.Width;
                int targetRow = (sprite.Height - 1 - y) * sprite.Width;
                for (int x = 0; x < sprite.Width; x++)
                {
                    int index = sprite.Indices[sourceRow + x];
                    int at = index * 3;
                    bool clear = sprite.TransparentIndex >= 0 && index == sprite.TransparentIndex;
                    pixels[targetRow + x] = new Color32(rgb[at], rgb[at + 1], rgb[at + 2],
                                                        clear ? (byte)0 : (byte)255);
                }
            }
            return pixels;
        }

        /// <summary>Counts a colour inside a rectangle that is given in the file's top-down rows.</summary>
        static int CountColour(Color32[] pixels, int width, int height, RectInt box, Color32 colour)
        {
            int count = 0;
            for (int y = box.y; y < box.yMax && y < height; y++)
            {
                int row = (height - 1 - y) * width;
                for (int x = box.x; x < box.xMax && x < width; x++)
                {
                    var pixel = pixels[row + x];
                    if (pixel.r == colour.r && pixel.g == colour.g && pixel.b == colour.b) count++;
                }
            }
            return count;
        }

        // ---------------------------------------------------------------- the zoom

        /// <summary>
        /// FUN_0005ba9c interpolates the destination rectangle: at level 0 it is the selected craft's own
        /// centre (one pixel) and at 0x4000 the portrait's place, (27, 10) at its full 265x178.
        /// </summary>
        [Test]
        public void TheZoomCollapsesOntoTheCraftAndOpensOnThePanel()
        {
            var craft = new RectInt(145, 136, 16, 31); // CAR0_FR1
            int centreX = craft.x + craft.width / 2;
            int centreY = craft.y + craft.height / 2;

            var closed = VehicleScreen.ZoomRect(0, craft.x, craft.y, craft.width, craft.height, 27, 10, 265, 178);
            Assert.AreEqual(new RectInt(centreX, centreY, 1, 1), closed);

            var open = VehicleScreen.ZoomRect(VehicleScreen.GreyTarget, craft.x, craft.y, craft.width,
                                              craft.height, 27, 10, 265, 178);
            Assert.AreEqual(new RectInt(27, 10, 265, 178), open);

            // a quarter of the way in, the rectangle has grown but is still inside the panel's, and it
            // grows monotonically: 0x45faf steps by 0x400, sixteen times
            var quarter = VehicleScreen.ZoomRect(VehicleScreen.ZoomStep * 4, craft.x, craft.y, craft.width,
                                                 craft.height, 27, 10, 265, 178);
            Assert.Greater(quarter.width, 1);
            Assert.Less(quarter.width, 265);
            Assert.GreaterOrEqual(quarter.x, 27);
            Assert.GreaterOrEqual(quarter.y, 10);

            int previous = 1;
            for (int level = 0; level <= VehicleScreen.GreyTarget; level += VehicleScreen.ZoomStep)
            {
                var rect = VehicleScreen.ZoomRect(level, craft.x, craft.y, craft.width, craft.height,
                                                  27, 10, 265, 178);
                Assert.GreaterOrEqual(rect.width, previous, "level " + level);
                previous = rect.width;
            }
        }

        // ---------------------------------------------------------------- the clock

        /// <summary>
        /// FUN_00047150: the craft under the pointer advances one frame and stops at the fourth; every
        /// other craft rewinds toward its background state and stops there.
        /// </summary>
        [Test]
        public void TheFrameCycleAdvancesTheHoveredCraftAndRewindsTheRest()
        {
            var frames = new int[VehicleArt.CraftCount];
            frames[2] = 3; // a craft that was animating and lost the pointer

            for (int step = 1; step <= 4; step++)
            {
                VehicleScreen.StepFrames(frames, 1);
                Assert.AreEqual(step, frames[0], "the hovered craft advances");
            }

            VehicleScreen.StepFrames(frames, 1);
            Assert.AreEqual(4, frames[0], "the fourth frame is the last one");
            Assert.AreEqual(0, frames[2], "a craft that lost the pointer rewinds at the same rate");

            // with the pointer off the crafts every one of them rewinds, the hovered one included
            frames[4] = 2;
            VehicleScreen.StepFrames(frames, 0);
            Assert.AreEqual(1, frames[4], "no pointer: the craft rewinds");
            Assert.AreEqual(3, frames[0], "no pointer: the craft that was animating rewinds too");
        }

        /// <summary>
        /// The palette ramp is exponential: each frame adds twice the level, so it triples.  The level
        /// runs 0 .. 0x4000 and stops on the target in both directions (0x45c5d-0x45c91).
        /// </summary>
        [Test]
        public void ThePaletteRampTriplesTowardTheTarget()
        {
            int level = 0;
            int frames = 0;
            while (level != VehicleScreen.GreyTarget && frames < 100)
            {
                level = VehicleScreen.Ramp(level, VehicleScreen.GreyTarget);
                frames++;
            }

            Assert.AreEqual(VehicleScreen.GreyTarget, level);
            Assert.LessOrEqual(frames, 16, "the fade has to finish quickly");

            Assert.AreEqual(1, VehicleScreen.Ramp(0, VehicleScreen.GreyTarget));
            Assert.AreEqual(3, VehicleScreen.Ramp(1, VehicleScreen.GreyTarget));
            Assert.AreEqual(9, VehicleScreen.Ramp(3, VehicleScreen.GreyTarget));
            Assert.AreEqual(VehicleScreen.GreyTarget, VehicleScreen.Ramp(10000, VehicleScreen.GreyTarget));

            // back to colour: the same ramp toward 0
            int back = VehicleScreen.GreyTarget;
            for (int i = 0; i < 100 && back != 0; i++) back = VehicleScreen.Ramp(back, 0);
            Assert.AreEqual(0, back);
        }

        /// <summary>
        /// CAR&lt;n-1&gt;P1.SPR is the craft the showroom was entered with ([0x457F4]): the name is
        /// built at 0x45991-0x4599D (digit = zone - 1 + '0') and the picture is drawn at the table
        /// 0x47128 indexed by zone - 1 (0x470E7..0x47108).  Player 2's showroom is entered with
        /// player 1's vehicle (0x55B11), which is what makes the marker and the reserved zone.
        /// </summary>
        [Test]
        public void TheReservedCraftIsCarNp1AtTheTablePosition()
        {
            Assert.AreEqual("car0p1.spr", VehicleArt.ReservedId(1));
            Assert.AreEqual("car9p1.spr", VehicleArt.ReservedId(10));

            int[] xs = { 109, 13, 206, 250, 200, 93, 2, 167, 123, 74 };
            int[] ys = { 116, 107, 115, 76, 45, 77, 66, 73, 43, 50 };
            for (int zone = 1; zone <= VehicleArt.CraftCount; zone++)
            {
                VehicleArt.ReservedPosition(zone, out int x, out int y);
                Assert.AreEqual(xs[zone - 1], x, "zone " + zone + " x");
                Assert.AreEqual(ys[zone - 1], y, "zone " + zone + " y");
            }

            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var art = new VehicleArt();
            try
            {
                OpenContent();
                Assert.IsTrue(art.TryBuild(out var problem), problem?.ToString());
                Assert.IsTrue(art.TryBuildReserved(1, out var sprite, out problem), problem?.ToString());
                Assert.IsNotNull(sprite);
                // CAR0P1.SPR is 89x83 in the archive; composed through CH_TEAM's palette
                Assert.AreEqual(89, (int)sprite.rect.width);
                Assert.AreEqual(83, (int)sprite.rect.height);
            }
            finally
            {
                art.Release();
                ContentRuntime.Shutdown();
            }
        }

        /// <summary>
        /// The ten 8-byte rectangles at 0x469BE, in screen coordinates - 0x45EF4 copies the selected
        /// zone's pair into the panel's hit record 3 moved by the panel origin (27,10) and 0x4603C
        /// moves the pointer the same way.  FUN_0005B84E's test makes both edges inclusive, which is
        /// why the widths and heights here are x2 - x1 + 1.
        /// </summary>
        [Test]
        public void ThePanelCraftRecordsAreTheTableAt469BE()
        {
            // x1, y1, x2, y2 as the image holds them (inclusive)
            int[][] table =
            {
                new[] { 96, 34, 140, 84 }, new[] { 173, 41, 218, 84 }, new[] { 89, 25, 131, 72 },
                new[] { 85, 45, 132, 85 }, new[] { 112, 49, 146, 85 }, new[] { 106, 28, 152, 81 },
                new[] { 98, 29, 147, 80 }, new[] { 109, 29, 143, 61 }, new[] { 136, 42, 175, 76 },
                new[] { 141, 34, 188, 76 },
            };
            Assert.AreEqual(VehicleArt.CraftCount, VehicleArt.PanelCraftRects.Length);
            for (int i = 0; i < table.Length; i++)
            {
                var rect = VehicleArt.PanelCraftRects[i];
                Assert.AreEqual(table[i][0], rect.x, "zone " + (i + 1) + " x1");
                Assert.AreEqual(table[i][1], rect.y, "zone " + (i + 1) + " y1");
                Assert.AreEqual(table[i][2], rect.x + rect.width - 1, "zone " + (i + 1) + " x2");
                Assert.AreEqual(table[i][3], rect.y + rect.height - 1, "zone " + (i + 1) + " y2");
            }
        }
    }
}
