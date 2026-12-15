// The track renderer's view mask and underwater atmosphere (docs/formats/track.md, "the draw mask").
// Every number here is an instruction or a constant from the executable; the content tests read the
// same words out of HAWAII's .TRD/.TRC/.MAT/.PAL.
using System;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Sim;

namespace Slipstream.Tests
{
    public class TrackAtmosphereTests
    {
        static TrackModel HawaiiOrNull()
        {
            string path = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game", "SLIPCD.RES");
            if (!File.Exists(path)) return null;
            using (var archive = ResArchive.Open(path).Value)
            {
                var trd = archive.Read(ContentId.FromEntry("HAWAII", ".TRD"));
                var trc = archive.Read(ContentId.FromEntry("HAWAII", ".TRC"));
                Assert.IsTrue(trd.Ok && trc.Ok);
                return TrackModel.Parse("hawaii", trd.Value, trc.Value);
            }
        }

        static int Raw(float world) => (int)Math.Round(world * 65536.0);

        [Test]
        public void TheViewSlotReturnsZeroWhenNoBoxPlaneContainsTheEye()
        {
            TrackModel track = HawaiiOrNull();
            if (track == null) return;

            // HAWAII's tunnel entrance box 0x87FF (slot 0x1BCC): its SDCage planes reject the
            // cockpit-height eye at z=50.74 while the bounds still contain it.  FUN_000383F8 then
            // returns no slot, so 39C58 leaves the frame mask at 0xFFFF and 3AA60's second pass
            // draws all layers - including the tunnel boxes 0xC86/0xCA8/0x20A8 whose word is 0x9.
            Assert.AreEqual(0x1BCC, track.FindSlotAt(0x1BCC, Raw(62.0f), Raw(15.38f), Raw(50.74f)));
            Assert.IsFalse(track.Contains(0x1BCC, Raw(62.0f), Raw(15.78f), Raw(50.74f)));
            Assert.AreEqual(0, track.FindSlotAt(0x1BCC, Raw(62.0f), Raw(15.78f), Raw(50.74f)));
            Assert.AreEqual(0, track.FindSlotAt(0, Raw(0f), Raw(0f), Raw(0f)));
        }

        [Test]
        public void TheTunnelSlotConnectsToItsTunnelNeighboursThroughPortalPanels()
        {
            TrackModel track = HawaiiOrNull();
            if (track == null) return;

            var portals = track.PortalsFrom(0x1BCC);
            Assert.AreEqual(2, portals.Count);
            TrackPortal tunnel = null;
            TrackPortal surface = null;
            for (int i = 0; i < portals.Count; i++)
            {
                if (portals[i].ToSlot == 0xC86) tunnel = portals[i];
                if (portals[i].ToSlot == 0x1BAA) surface = portals[i];
            }
            Assert.IsNotNull(tunnel);
            Assert.IsNotNull(surface);
            Assert.AreEqual(0x8879, tunnel.PanelOffset);
            Assert.AreEqual(4, tunnel.Corners.Length);
            Assert.AreEqual(0x8865, surface.PanelOffset);
            Assert.AreEqual(0x0CA8, track.PortalsFrom(0xC86)[1].ToSlot);
        }

        [Test]
        public void TheFrameMaskIsTheBoxWordMaskedToFiveF()
        {
            Assert.AreEqual(TrackVisibility.MaskBits, 0x5F);
            Assert.AreEqual(0x10, TrackVisibility.ViewMask(0x1010));
            Assert.AreEqual(0x14, TrackVisibility.ViewMask(0x1014));
            Assert.AreEqual(0x01, TrackVisibility.ViewMask(0x0021));
            Assert.AreEqual(0x10, TrackVisibility.Underwater);
            Assert.IsTrue(TrackVisibility.IsUnderwater(0x10));
            Assert.IsFalse(TrackVisibility.IsUnderwater(0x14), "only the exact 0x10 mask is underwater");
            Assert.IsFalse(TrackVisibility.IsUnderwater(0x18));
        }

        [Test]
        public void TheBoxGateIsIntersectNonZeroAndTheBitEightRule()
        {
            // FUN_00039a6e: box+0x16 & [0x33EF0] must be non-zero; and when the frame mask lacks 8,
            // a box carrying 8 is skipped even if another bit intersects.
            Assert.IsTrue(TrackVisibility.IsVisible(0x0001, 0x01));
            Assert.IsTrue(TrackVisibility.IsVisible(0x0021, 0x01));
            Assert.IsFalse(TrackVisibility.IsVisible(0x0009, 0x01));
            Assert.IsTrue(TrackVisibility.IsVisible(0x0009, 0x09));
            Assert.IsTrue(TrackVisibility.IsVisible(0x0008, 0x09));

            Assert.IsTrue(TrackVisibility.IsVisible(0x0010, 0x10));
            Assert.IsTrue(TrackVisibility.IsVisible(0x1010, 0x10));
            Assert.IsTrue(TrackVisibility.IsVisible(0x0014, 0x10));
            Assert.IsFalse(TrackVisibility.IsVisible(0x0018, 0x10));
            Assert.IsFalse(TrackVisibility.IsVisible(0x0001, 0x10));
            Assert.IsFalse(TrackVisibility.IsVisible(0x0010, 0x01));

            // No slot contains the eye: [0x33EF0] stays 0xFFFF, so the bit-8 rule passes and
            // every box and scenery object is drawn (HAWAII's tunnel entrance, 39C58/3AA60).
            Assert.AreEqual(0xFFFF, TrackVisibility.NoSlotMask);
            Assert.IsTrue(TrackVisibility.IsVisible(0x0009, TrackVisibility.NoSlotMask));
            Assert.IsTrue(TrackVisibility.IsVisible(0x0001, TrackVisibility.NoSlotMask));
            Assert.IsTrue(TrackVisibility.IsVisible(0x1010, TrackVisibility.NoSlotMask));
            Assert.IsTrue(TrackVisibility.IsObjectVisible(0x0001, TrackVisibility.NoSlotMask));

            // FUN_00037931, the scenery object gate, has no bit-8 rule
            Assert.IsTrue(TrackVisibility.IsObjectVisible(0x0010, 0x10));
            Assert.IsTrue(TrackVisibility.IsObjectVisible(0x0011, 0x10));
            Assert.IsFalse(TrackVisibility.IsObjectVisible(0x0001, 0x10));
        }

        [Test]
        public void TheFogCurveIsFun0001c57e()
        {
            Assert.AreEqual(0x3B920, UnderwaterFog.StartRaw);
            Assert.AreEqual(0x8EF80, UnderwaterFog.EndRaw);
            Assert.AreEqual(0xEE480, UnderwaterFog.FarClipRaw);
            Assert.AreEqual(0, UnderwaterFog.TargetShade);
            Assert.AreEqual(UnderwaterFog.StartRaw / 65536f, UnderwaterFog.StartWorld, 1e-6f);
            Assert.AreEqual(UnderwaterFog.EndRaw / 65536f, UnderwaterFog.EndWorld, 1e-6f);
            Assert.AreEqual(UnderwaterFog.FarClipRaw / 65536f, UnderwaterFog.FarClipWorld, 1e-6f);

            Assert.AreEqual(0, UnderwaterFog.FactorRaw(0));
            Assert.AreEqual(0, UnderwaterFog.FactorRaw(UnderwaterFog.StartRaw));
            Assert.AreEqual(0x4000, UnderwaterFog.FactorRaw(UnderwaterFog.EndRaw));
            Assert.AreEqual(0x4000, UnderwaterFog.FactorRaw(UnderwaterFog.EndRaw * 2));

            // (depth - start) * 0x4000 / (end - start), truncated
            int range = UnderwaterFog.EndRaw - UnderwaterFog.StartRaw;
            Assert.AreEqual(0x1000, UnderwaterFog.FactorRaw(UnderwaterFog.StartRaw + range / 4));
            Assert.AreEqual(0x2000, UnderwaterFog.FactorRaw(UnderwaterFog.StartRaw + range / 2));
            Assert.AreEqual(0x3000, UnderwaterFog.FactorRaw(UnderwaterFog.StartRaw + (range * 3) / 4));
            Assert.Greater(UnderwaterFog.FactorRaw(UnderwaterFog.StartRaw + range / 100), 0);
        }

        [Test]
        public void TheFogBlendsTheShadeToTheRampsBase()
        {
            Assert.AreEqual(0x3333, UnderwaterFog.ApplyShade(0x3333, 0));
            Assert.AreEqual(0, UnderwaterFog.ApplyShade(0x3333, 0x4000));
            Assert.AreEqual(0x1000, UnderwaterFog.ApplyShade(0x4000, 0x3000));

            // TrackFloor1's ramp 4..18: 7 at the mode shade 0x1000, 4 at the fog's target 0
            Assert.AreEqual(7, UnderwaterFog.ShadeIndex(4, 18, 0x1000, 0));
            Assert.AreEqual(4, UnderwaterFog.ShadeIndex(4, 18, 0x1000, 0x4000));
            // a partially fogged shade sits between the two
            int mid = UnderwaterFog.ShadeIndex(4, 18, 0x1000, 0x2000);
            Assert.That(mid, Is.InRange(5, 6));
        }
    }
}
