// The View panel's measurable rules (docs/formats/vehicle-select.md, "The View panel"): the picture's
// place, the description's layout - the three rules of the front end's text engine - the per-craft
// model table and the projection the turning model is drawn with.
//
// The expected numbers are the original's own: the layout was measured on a frame of the running game
// with craft 7 ("Cobra") up (the text's ink starts at x = 66, 37, 86 and y = 141, 151, 161), and the
// camera's pitch is the matrix FUN_00046e7e left at 0x46faa (cos 0x3d3e, sin 0x1294).
using System;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Game;
using UnityEngine;

namespace Slipstream.Tests
{
    public class VehicleViewTests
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
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-view-tests-" +
                                                              Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
        }

        static byte[] Read(string id)
        {
            Assert.IsTrue(MenuArt.TryRead(id, out byte[] bytes, out var problem), problem?.ToString());
            return bytes;
        }

        static FontFile ViewFont()
        {
            OpenContent();
            var parsed = FontFile.Parse(Read(VehicleView.FontId), VehicleView.FontId);
            Assert.IsTrue(parsed.Ok, parsed.Problem?.ToString());
            return parsed.Value;
        }

        static VehicleViewArt BuildView(int zone)
        {
            OpenContent();
            var art = new VehicleArt();
            Assert.IsTrue(art.TryBuild(out var problem), problem?.ToString());
            Assert.IsTrue(art.TryBuildView(zone, out var view, out problem), problem?.ToString());
            return view;
        }

        // ---------------------------------------------------------------- the picture

        /// <summary>
        /// viewcar&lt;n&gt;.spr is the panel's rectangle - 265x178 at (27,10) - and carries 185 palette
        /// entries from 64, the same shape as a driver portrait: the name in its header is part of the
        /// picture, because the only string the screen draws is the description (0x46b6b, 0x46d26).
        /// </summary>
        [Test]
        public void TheViewPictureIsThePanelRectangle()
        {
            OpenContent();
            var parsed = SpriteFile.Parse(Read(VehicleView.PictureId(7)), VehicleView.PictureId(7));
            Assert.IsTrue(parsed.Ok, parsed.Problem?.ToString());

            var picture = parsed.Value;
            Assert.AreEqual(265, picture.Width);
            Assert.AreEqual(178, picture.Height);
            Assert.AreEqual(VehicleArt.PanelX, picture.DefaultX);
            Assert.AreEqual(VehicleArt.PanelY, picture.DefaultY);
            Assert.IsNotNull(picture.Palette);
            Assert.AreEqual(64, picture.Palette.FirstIndex);
            Assert.AreEqual(185, picture.Palette.Count);
        }

        /// <summary>The ids are built from the zone's digit, which is zone - 1 (0x46a9a: zone + 0x2f).</summary>
        [Test]
        public void EveryCraftHasItsOwnPictureAndModel()
        {
            Assert.AreEqual("viewcar0.spr", VehicleView.PictureId(1));
            Assert.AreEqual("viewcar9.spr", VehicleView.PictureId(10));
            Assert.AreEqual("racer0.art", VehicleView.AssemblyId(1));
            Assert.AreEqual("racer9.art", VehicleView.AssemblyId(10));
            Assert.AreEqual("view0.mat", VehicleView.MaterialId(1));
            Assert.AreEqual("CAR6", VehicleView.DescriptionTag(7));
        }

        // ---------------------------------------------------------------- the description

        /// <summary>
        /// The three rules of the front end's text engine, on the string the original shows for craft 7:
        /// the box is (33, 285) and a line breaks when the next glyph would reach the right edge
        /// (FUN_0002a297), each line is centred in the box (0x2a4be), the pitch is the font's cell height
        /// plus one, and the block is centred in the band 130..179 (FUN_00029ea8).
        /// </summary>
        [Test]
        public void TheDescriptionBreaksIntoTheOriginalsThreeLines()
        {
            FontFile font = ViewFont();
            Assert.AreEqual(6, font.Width);
            Assert.AreEqual(9, font.Height);
            Assert.AreEqual(10, VehicleView.LinePitch(font));

            string text = "Cobra and the N.U.3 Series Viper. An intimidating man, Cobra hails from a " +
                          "strict self imposed military background.";
            string[] lines = VehicleView.Wrap(font, text, VehicleView.TextLeft, VehicleView.TextRight);

            Assert.AreEqual(3, lines.Length);
            Assert.AreEqual("Cobra and the N.U.3 Series Viper. An", lines[0]);
            Assert.AreEqual("intimidating man, Cobra hails from a strict self", lines[1]);
            Assert.AreEqual("imposed military background.", lines[2]);

            Assert.AreEqual(186, font.Measure(lines[0]));
            Assert.AreEqual(246, font.Measure(lines[1]));
            Assert.AreEqual(146, font.Measure(lines[2]));
        }

        /// <summary>
        /// Where those lines land: the original's frame has the first line's ink at y = 141, the second at
        /// 151 and the third at 161, and their ink columns start at 66, 37 and 86 - i.e. the block's top
        /// is row 140 (130 + (179 - 130 + 1 - 30) / 2) and each line starts at
        /// 33 + (285 - 33 + 1 - width) / 2.
        /// </summary>
        [Test]
        public void TheDescriptionLandsOnTheOriginalsRowsAndColumns()
        {
            FontFile font = ViewFont();
            const string text = "Cobra and the N.U.3 Series Viper. An intimidating man, Cobra hails from a " +
                                "strict self imposed military background.";

            VehicleView.Layout(font, text, out int[] lefts, out int[] tops);

            CollectionAssert.AreEqual(new[] { 66, 36, 86 }, lefts);
            CollectionAssert.AreEqual(new[] { 140, 150, 160 }, tops);
        }

        /// <summary>The band's rule (0x29ec9): centred, and the original's "does not fit" branch is the top.</summary>
        [Test]
        public void TheBlockIsCentredInItsBand()
        {
            FontFile font = ViewFont();
            Assert.AreEqual(140, VehicleView.BlockTop(font, 3, 130, 179));
            Assert.AreEqual(130, VehicleView.BlockTop(font, 5, 130, 179));   // 50 rows of 10 do not fit
        }

        /// <summary>
        /// The description comes from the view screen's own table, tag "CAR&lt;n&gt;" (0x46ab0, 0x46d26),
        /// laid out on the original's rows; its ink is the font's own indices - 3..43, the DAC's grey
        /// ramp - and the TMP line resolves them through the view picture's palette, whose low entries
        /// are that ramp (PaletteFile.TryComponent).
        /// </summary>
        [Test]
        public void TheDescriptionIsTheTablesTextInTheRampGreys()
        {
            var view = BuildView(7);

            Assert.AreEqual(3, view.Lines.Length);
            StringAssert.StartsWith("Cobra and the N.U.3 Series Viper.", view.Lines[0]);
            CollectionAssert.AreEqual(new[] { 140, 150, 160 }, view.LineY);
            CollectionAssert.AreEqual(new[] { 66, 36, 86 }, view.LineX);
            Assert.AreEqual(9, view.LineHeight, "one VIEWDESC cell per row; the lines advance by 10");

            // the glyph bytes are the ink indices, and every one of them is a grey in the picture's DAC
            FontFile font = ViewFont();
            var picture = SpriteFile.Parse(Read(VehicleView.PictureId(7)), "viewcar6.spr").Value;
            var seen = new System.Collections.Generic.HashSet<byte>();
            for (int c = 'A'; c <= 'z'; c++)
            {
                if (!font.Contains(c)) continue;
                foreach (byte index in font.Glyph(c)) if (index != 0) seen.Add(index);
            }

            Assert.Greater(seen.Count, 0, "the font carries ink");
            foreach (byte index in seen)
            {
                Assert.IsTrue(picture.Palette.TryComponent(index, out byte r, out byte g, out byte b),
                              "ink index " + index + " resolves");
                Assert.AreEqual(r, g, "ink index " + index + " is grey");
                Assert.AreEqual(g, b, "ink index " + index + " is grey");
            }
        }

        // ---------------------------------------------------------------- the model

        /// <summary>
        /// 0x457f6's ten records and the voices of sound bank 2 (0x52470), craft by craft.  Craft 7 is
        /// the one the harness measured: distance 17080, pitch -0xC00 and the -18 row shift.
        /// </summary>
        [Test]
        public void TheModelTableIsTheOriginals()
        {
            var first = VehicleView.Model(1);
            Assert.AreEqual(14640, first.Distance);
            Assert.AreEqual(-0x1000, first.Pitch);
            Assert.AreEqual(-17, first.RowOffset);
            Assert.AreEqual("racer0.art", first.Assembly);
            Assert.AreEqual("view0.mat", first.Materials);
            Assert.AreEqual("ef01.smp", first.Voice);

            var seventh = VehicleView.Model(7);
            Assert.AreEqual(17080, seventh.Distance);
            Assert.AreEqual(-0xC00, seventh.Pitch);
            Assert.AreEqual(-18, seventh.RowOffset);
            Assert.AreEqual("racer6.art", seventh.Assembly);
            Assert.AreEqual("view6.mat", seventh.Materials);
            Assert.AreEqual("ef02.smp", seventh.Voice);

            var tenth = VehicleView.Model(10);
            Assert.AreEqual(12200, tenth.Distance);
            Assert.AreEqual("racer9.art", tenth.Assembly);
            Assert.AreEqual("em25.smp", tenth.Voice);
        }

        /// <summary>
        /// The pitch is an angle in the 3D library's units (0x10000 per turn): craft 7's -0xC00 is
        /// 16.875 degrees, and the matrix FUN_00046e7e left at 0x46faa holds cos 0x3d3e and sin 0x1294 -
        /// 0.9569 and 0.2903, the sine and cosine of exactly that.
        /// </summary>
        [Test]
        public void ThePitchIsTheAngleTheOriginalsCameraHad()
        {
            float degrees = VehicleView.TiltDegrees(-0xC00);
            Assert.AreEqual(16.875f, degrees, 0.001f);
            Assert.AreEqual(0x3d3e / 16384f, Mathf.Cos(degrees * Mathf.Deg2Rad), 0.001f);
            Assert.AreEqual(0x1294 / 16384f, Mathf.Sin(degrees * Mathf.Deg2Rad), 0.001f);

            Assert.AreEqual(22.5f, VehicleView.TiltDegrees(-0x1000), 0.001f);
        }

        /// <summary>
        /// 0x46eb9's tick is <c>(0x4000 * delta) >> 14</c> over the library's own frame delta
        /// [0x12D70] (ms delta halved twice, 16.16 over 1000 = 0x4000 for a 1000 ms frame), so the
        /// model turns once (0x10000) in 4 s and a 1 s tick is exactly a quarter turn.  The port
        /// steps by the continuous rate - 0x4000 units a second, 16.384 a millisecond - because the
        /// original's integer form truncates the delta to 4 ms steps.
        /// </summary>
        [Test]
        public void TheModelTurnsOnceInFourSeconds()
        {
            Assert.AreEqual(4f, VehicleView.TurnSeconds, 0.0005f);
            Assert.AreEqual(0xC4, VehicleView.ModelDelta(14));           // the original's integer form
            Assert.AreEqual(0x4000, VehicleView.ModelDelta(1000));

            Assert.AreEqual(16384f, VehicleView.FrameDelta(1f), 0.001f);
            Assert.AreEqual(16384f, VehicleView.FrameDelta(1f / 60f) * 60f, 0.5f, "smooth at any pacing");
            Assert.AreEqual(16384f, VehicleView.TurnStep(16384f), 0.001f);
            Assert.AreEqual(90f, VehicleView.AngleDegrees(VehicleView.TurnStep(VehicleView.FrameDelta(1f))),
                            0.001f);
            Assert.AreEqual(16.384f, VehicleView.UnitsPerMillisecond, 0.0005f);
        }

        /// <summary>
        /// 0x46dd1: the fan step is <c>(0x7FFF * delta) >> 14</c> (twice the delta, 0x8000 a second
        /// - a turn in 2 s), the ping-pong takes half of it (0 to 0x4000 in 1 s), runs
        /// 0 -> 0x4000 -> 0 and a fan's angle wraps at one turn.
        /// </summary>
        [Test]
        public void ThePodsPingPongAndTheFansAccumulate()
        {
            float delta = VehicleView.FrameDelta(1f / 60f);              // 16.384 * 16.67 = 273
            float step = VehicleView.PodStep(delta);
            Assert.AreEqual(2f * delta, step, 0.05f);
            Assert.AreEqual(32768f, VehicleView.PodStep(VehicleView.FrameDelta(1f)), 1.5f,
                            "a rotor turns 0x10000 in 2 s (0x7fff not 0x8000 is the top of the step)");

            float angle = 0f;
            int direction = 0;
            VehicleView.StepPods(ref angle, ref direction, VehicleView.PodHalfStep(step));
            Assert.AreEqual(step * 0.5f, angle, 0.01f, "rising from 0");
            Assert.AreEqual(0, direction);
            VehicleView.StepPods(ref angle, ref direction, 16384f);
            Assert.AreEqual(16384f, angle, 0.01f, "clamped at the top");
            Assert.AreEqual(1, direction, "and the direction turns over");
            VehicleView.StepPods(ref angle, ref direction, 100f);
            Assert.AreEqual(16384f - 100f, angle, 0.01f, "falling");
            VehicleView.StepPods(ref angle, ref direction, 16384f);
            Assert.AreEqual(0f, angle, 0.01f, "clamped at the bottom");
            Assert.AreEqual(0, direction, "rising again");
            Assert.AreEqual(16384f,
                            VehicleView.PodHalfStep(VehicleView.PodStep(VehicleView.FrameDelta(1f))),
                            1f, "the ping-pong crosses its quarter turn in 1 s");

            Assert.AreEqual(0, VehicleView.AngleWord(65536f), "a fan's angle word wraps at one turn");
            Assert.AreEqual(0xFFFE, VehicleView.AngleWord(-2f), "and wraps below zero");
        }

        /// <summary>
        /// The class word picks the axis (table 0x11CC6): 4 about X, 8 about Z, 12 about Y.  A
        /// quarter turn is 90 degrees and the Y sign is the hull's own (negated).
        /// </summary>
        [Test]
        public void TheClassWordPicksTheNodesAxis()
        {
            Assert.AreEqual(Quaternion.Euler(90f, 0f, 0f), VehicleView.NodeRotation(4, 0x4000));
            Assert.AreEqual(Quaternion.Euler(0f, 0f, -90f), VehicleView.NodeRotation(8, 0x4000));
            Assert.AreEqual(Quaternion.Euler(0f, -90f, 0f), VehicleView.NodeRotation(12, 0x4000));
            Assert.AreEqual(Quaternion.identity, VehicleView.NodeRotation(0, 0x4000));
        }

        /// <summary>
        /// 0x1cb9b: the origin lands on the projection centre (159, 98 + the record's row shift) and one
        /// world unit at the model's distance is 256 / distance pixels (the focal at 0x18108).
        /// </summary>
        [Test]
        public void TheProjectionIsTheOriginalsFocalAndCentre()
        {
            var centre = VehicleView.Project(0, 0, 17080, 320, 200, 159, 80);
            Assert.AreEqual(159f, centre.x, 0.0001f);
            Assert.AreEqual(80f, centre.y, 0.0001f);

            var right = VehicleView.Project(1708, 0, 17080, 320, 200, 159, 80);
            Assert.AreEqual(159f + 25.6f, right.x, 0.0001f);      // 1708 * 256 / 17080

            var up = VehicleView.Project(0, 1708, 17080, 320, 200, 159, 80);
            Assert.AreEqual(80f - 25.6f, up.y, 0.0001f);           // the one negation in the chain
        }

        /// <summary>The model's window is FUN_00018b71's rectangle (0x46c42) and the focal is 0x100.</summary>
        [Test]
        public void TheViewWindowIsTheOriginals()
        {
            Assert.AreEqual(31, VehicleView.ViewLeft);
            Assert.AreEqual(14, VehicleView.ViewTop);
            Assert.AreEqual(287, VehicleView.ViewRight);
            Assert.AreEqual(183, VehicleView.ViewBottom);
            Assert.AreEqual(159, VehicleView.CentreX);
            Assert.AreEqual(98, VehicleView.CentreY);
            Assert.AreEqual(0x100, VehicleView.FocalPixels);
            Assert.AreEqual(257, VehicleView.ViewWidth);
            Assert.AreEqual(170, VehicleView.ViewHeight);
        }
    }
}





