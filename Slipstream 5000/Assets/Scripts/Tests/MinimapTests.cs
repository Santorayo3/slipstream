// The minimap's rule, checked against the original's own machine state (docs/race-screen.md 13).
//
// FUN_0003AF50 draws the track's centreline projected from `distance` units above the craft.  The
// fixture is the outline's ink (palette index 0xFC) of the original's 320x200 framebuffer at poll
// 37 661 579 of a CAN race (build32/frame-m37.bin, taken with the craft at (68.135, 16.683, 62.277)
// heading (-1776, 16286) - the driver record's +0x14..+0x1C and +0x5A..+0x5E of that same frame),
// as a 120x100 bit mask of screen columns 10..129 and rows 20..119, little-endian per byte.
using System;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Game;
using UnityEngine;

namespace Slipstream.Tests
{
    public class MinimapTests
    {
        const int MaskX = 10, MaskY = 20, MaskWidth = 120, MaskHeight = 100;

        static byte[] Entry(string name, string extension)
        {
            string path = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game", "SLIPCD.RES");
            Assert.IsTrue(File.Exists(path), "SLIPCD.RES is the content source");
            using (var archive = ResArchive.Open(path).Value)
            {
                var read = archive.Read(ContentId.FromEntry(name, extension));
                Assert.IsTrue(read.Ok, read.Problem?.ToString());
                return read.Value;
            }
        }

        static bool[] InkMask()
        {
            string path = Path.Combine(Application.dataPath, "Scripts", "Tests", "Fixtures", "minimap-can.ink.txt");
            byte[] bits = Convert.FromBase64String(File.ReadAllText(path).Trim());
            var mask = new bool[MaskWidth * MaskHeight];
            for (int i = 0; i < mask.Length; i++)
                mask[i] = (bits[i >> 3] & (1 << (i & 7))) != 0;
            return mask;
        }

        static bool Inked(bool[] mask, int x, int y)
        {
            // one pixel of tolerance: the original's line walk and a 1-px Bresenham can differ at an end
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int mx = x + dx - MaskX, my = y + dy - MaskY;
                    if (mx < 0 || my < 0 || mx >= MaskWidth || my >= MaskHeight) continue;
                    if (mask[my * MaskWidth + mx]) return true;
                }
            return false;
        }

        [Test]
        public void TheCanTrackCarriesTheCentrelineTheMinimapDraws()
        {
            var graph = TrackSlotGraph.Parse(Entry("CAN", ".TRD"), "CAN.TRD");
            Assert.IsTrue(graph.Ok, graph.Problem?.ToString());
            var cells = graph.Value.Cells;
            // measured in the .TRD file at poolEnd (0x1EF6) and in the running game's own array
            Assert.AreEqual(79, cells.Count);
            Assert.AreEqual(0x1EF6 + 2, cells[0].Offset);
            Assert.AreEqual(0x1F2A, cells[0].Next);
            Assert.AreEqual(0, cells[0].Branch);
            Assert.AreEqual(68.097, cells[0].Origin.X, 0.001);
            Assert.AreEqual(16.683, cells[0].Origin.Y, 0.001);
            Assert.AreEqual(64.0, cells[0].Origin.Z, 0.001);
            Assert.AreEqual(70.671, cells[1].Origin.X, 0.001);
            Assert.AreEqual(69.815, cells[1].Origin.Z, 0.001);
        }

        [Test]
        public void TheProjectionPutsTheCraftOnTheTracksCentrePixel()
        {
            // 0x55680[6] = (70, 56) and 0x556A8[6] = 352: the map's own camera sits 352 units up
            var projection = new RaceMinimap.MapProjection(6, 68f, 16f, 62f, 0f, 1f);
            Assert.AreEqual(70, projection.PixelX);
            Assert.AreEqual(56, projection.PixelY);

            int x, y;
            Assert.IsTrue(projection.TryProject(68f, 16f, 62f, out x, out y));
            Assert.AreEqual(70, x);
            Assert.AreEqual(56, y);

            // ten units along the heading (dir = +Z, i.e. the craft's forward) go *up* the map:
            // 10 * 256 / 352 = 7 px
            Assert.IsTrue(projection.TryProject(68f, 16f, 72f, out x, out y));
            Assert.AreEqual(70, x);
            Assert.AreEqual(56 - 7, y);

            // ten units to the craft's right (dir = +Z, so +X is the map's right) go right
            Assert.IsTrue(projection.TryProject(78f, 16f, 62f, out x, out y));
            Assert.AreEqual(70 + 7, x);
            Assert.AreEqual(56, y);

            // a point above the map's camera is behind it and is not drawn (the camera looks down)
            Assert.IsFalse(projection.TryProject(68f, 400f, 62f, out x, out y));
        }

        [Test]
        public void TheMarkerIsTheOriginalsPlusInsideABlackRing()
        {
            var pixels = new Color32[RaceMinimap.ScreenWidth * RaceMinimap.ScreenHeight];
            var ink = new Color32(255, 255, 0, 255);
            RaceMinimap.Marker(pixels, 70, 56, ink);

            Func<int, int, Color32> at = (x, y) => pixels[y * RaceMinimap.ScreenWidth + x];
            // the ink is a plus of five pixels ...
            Assert.AreEqual(ink, at(70, 56));
            Assert.AreEqual(ink, at(69, 56));
            Assert.AreEqual(ink, at(71, 56));
            Assert.AreEqual(ink, at(70, 55));
            Assert.AreEqual(ink, at(70, 57));
            // ... the ring is black, including the 3x3 block's corners
            Assert.AreEqual(new Color32(0, 0, 0, 255), at(68, 56));
            Assert.AreEqual(new Color32(0, 0, 0, 255), at(72, 56));
            Assert.AreEqual(new Color32(0, 0, 0, 255), at(70, 54));
            Assert.AreEqual(new Color32(0, 0, 0, 255), at(70, 58));
            Assert.AreEqual(new Color32(0, 0, 0, 255), at(69, 55));
            Assert.AreEqual(new Color32(0, 0, 0, 255), at(71, 57));
            // and nothing outside the 5x5 box
            Assert.AreEqual(default(Color32), at(67, 56));
            Assert.AreEqual(default(Color32), at(73, 56));
        }

        [Test]
        public void TheOutlineLandsOnTheInkTheOriginalDraws()
        {
            var graph = TrackSlotGraph.Parse(Entry("CAN", ".TRD"), "CAN.TRD");
            Assert.IsTrue(graph.Ok, graph.Problem?.ToString());

            // the craft's own pose of that frame, from the driver record
            var projection = new RaceMinimap.MapProjection(6,
                68.1351f, 16.6828f, 62.2770f,
                -1776f / 16384f, 16286f / 16384f);

            var pixels = new Color32[RaceMinimap.ScreenWidth * RaceMinimap.ScreenHeight];
            var ink = new Color32(0, 255, 0, 255);
            var cells = graph.Value.Cells;
            int drawn = 0;
            for (int i = 0; i < cells.Count; i++)
            {
                int x0, y0;
                if (!projection.TryProject(cells[i].Origin.X, cells[i].Origin.Y, cells[i].Origin.Z, out x0, out y0)) continue;
                for (int k = 0; k < 2; k++)
                {
                    int to = k == 0 ? cells[i].Next : cells[i].Branch;
                    if (to == 0) continue;
                    TrackCell other;
                    if (!graph.Value.TryGetCell(to, out other)) continue;
                    int x1, y1;
                    if (!projection.TryProject(other.Origin.X, other.Origin.Y, other.Origin.Z, out x1, out y1)) continue;
                    RaceMinimap.Line(pixels, x0, y0, x1, y1, ink);
                    drawn++;
                }
            }
            Assert.Greater(drawn, 70, "the chain is the track's centreline");

            bool[] mask = InkMask();
            int hit = 0, total = 0;
            for (int y = 0; y < RaceMinimap.ScreenHeight; y++)
                for (int x = 0; x < RaceMinimap.ScreenWidth; x++)
                {
                    if (pixels[y * RaceMinimap.ScreenWidth + x].a == 0) continue;
                    total++;
                    if (Inked(mask, x, y)) hit++;
                }
            Assert.Greater(total, 150, "the outline is a whole curve, not a stub (" + total + " px)");
            Assert.GreaterOrEqual(hit / (double)total, 0.9,
                "the projected centreline follows the original's ink (" + hit + " of " + total + ")");
        }
    }
}
