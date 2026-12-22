// The refuel tunnel's lightning (docs/race-screen.md, "The refuel tunnel's lightning"):
// FUN_0003d568's "REFUEL 3" slot, FUN_0003d8c0's eight alternating mount bolts, FUN_0003667b's
// LFSR, and FUN_0003db46's eight-piece view-space ribbon.
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;

namespace Slipstream.Tests
{
    public class RefuelEffectTests
    {
        static TrackModel Track(string name)
        {
            string main = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game", "SLIPSTRM.RES");
            string cd = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game", "SLIPCD.RES");
            foreach (string archive in new[] { main, cd })
            {
                if (!File.Exists(archive)) continue;
                byte[] trd, trc;
                try
                {
                    using (var file = ResArchive.Open(archive).Value)
                    {
                        trd = file.Read(ContentId.FromEntry(name, ".TRD")).Value;
                        trc = file.Read(ContentId.FromEntry(name, ".TRC")).Value;
                    }
                }
                catch
                {
                    continue;
                }
                if (trd != null && trc != null) return TrackModel.Parse(name, trd, trc);
            }
            return null;
        }

        static int Raw(float world) => Mathf.RoundToInt(world * 65536f);

        [Test]
        public void TheRefuelSlotIsTheGroupRunSlotWhosePanelNamesRefuel3()
        {
            TrackModel chicago = Track("CHICAGO");
            if (chicago == null) return;

            // FUN_0003d568 scans the group table's +0x04 slot runs for the box's first panel list
            // whose material name starts "REFUEL 3" (0x55464552 / 0x33204c45); CHICAGO's is 0x1A42.
            Assert.AreEqual(0x1A42, chicago.RefuelSlot);
            TrackSlot slot;
            Assert.IsTrue(chicago.TryGetSlot(0x1A42, out slot), "the refuel slot's record is kept");
            Assert.AreEqual(0x6F2E, slot.BoxOffset, "CHICAGO's refuel box");
            TrackBoxGeometry box;
            Assert.IsTrue(chicago.TryGetBoxGeometry(0x1A42, out box));
            int refuelPanels = 0;
            foreach (TrackPanel panel in box.Panels)
            {
                for (int i = 0; i < chicago.Geometry.NameRecords.Count; i++)
                {
                    TrackNameRecord record = chicago.Geometry.NameRecords[i];
                    if (record.MaterialKey == (panel.MaterialIndex & 0x7FFF) &&
                        record.Name.StartsWith("REFUEL 3", System.StringComparison.OrdinalIgnoreCase))
                        refuelPanels++;
                }
            }
            Assert.Greater(refuelPanels, 0, "the slot's first list really carries REFUEL 3");
        }

        [Test]
        public void EveryTrackHasItsRefuelSlot()
        {
            var expected = new Dictionary<string, int>
            {
                { "CAN", 0x390 }, { "CHICAGO", 0x1A42 }, { "HAWAII", 0x1CC }, { "TOKYO", 0x1796 },
                { "NORWAY", 0xB5E }, { "CAVE", 0x26E }, { "AMAZON", 0x122E }, { "LONDON", 0x147C },
                { "EGYPT", 0xAAE }, { "NEWYORK", 0x35F4 },
            };
            int checkedTracks = 0;
            foreach (var pair in expected)
            {
                TrackModel track = Track(pair.Key);
                if (track == null) continue;
                checkedTracks++;
                Assert.AreEqual(pair.Value, track.RefuelSlot, pair.Key + " refuel slot");
            }
            Assert.Greater(checkedTracks, 0, "the game archives are present");
        }

        [Test]
        public void TheRefuelSlotShadeOverrideMapsOntoPalette40To4F()
        {
            // FUN_0001abd1(0x40, 0x4F): the ramp endpoints become 0x40 and 0x4F
            Assert.AreEqual(0x40, TrackShading.RefuelBase);
            Assert.AreEqual(0x4F, TrackShading.RefuelTop);
            Assert.AreEqual(0x40, TrackShading.RefuelIndex(0));
            Assert.AreEqual(0x4F, TrackShading.RefuelIndex(TrackShading.Scale));
            Assert.AreEqual(0x47, TrackShading.RefuelIndex(TrackShading.Scale / 2));
            // the refuel panel lookup uses the slot's own light word (or the pulsing one)
            int ambient, diffuse;
            TrackShading.SlotLight(0x4000, out ambient, out diffuse);
            Assert.That(TrackShading.RefuelIndex(diffuse), Is.InRange(0x40, 0x4F));
        }

        [Test]
        public void TheBoltRngIsTheGames16BitLfsr()
        {
            // FUN_0003667b: t = state + 1; carry = t & 1; t >>= 1; if (carry) t ^= 0xB400
            Assert.AreEqual((ushort)0x5A4A, RaceRefuelEffect.FirstRngState);
            Assert.AreEqual((ushort)0xB400, RaceRefuelEffect.RngFeedback);
            var rng = new RaceRefuelEffect.BoltRng(RaceRefuelEffect.FirstRngState);
            Assert.AreEqual((ushort)0x9925, rng.Next());
            Assert.AreEqual((ushort)0x4C93, rng.Next());
            Assert.AreEqual((ushort)0x264A, rng.Next());
            Assert.AreEqual((ushort)0xA725, rng.Next());
        }

        [Test]
        public void ABoltIsEightAlternatingMountSegments()
        {
            Assert.AreEqual(8, RaceRefuelEffect.BoltsPerCraft, "ECX = 8 in FUN_0003d8c0");
            Assert.AreEqual(8, RaceRefuelEffect.SegmentsPerBolt, "ECX = 8 in FUN_0003db46");
            Assert.AreEqual(0xEE480, RaceRefuelEffect.BoltLength);
            Assert.AreEqual(0xEE480 / 65536f, RaceRefuelEffect.BoltLengthWorld, 1e-7f);
            Assert.AreEqual(0x40, RaceRefuelEffect.HalfWidth);
            Assert.AreEqual(0x200, RaceRefuelEffect.JitterBase);
            Assert.AreEqual(5, RaceRefuelEffect.JitterShift);
            Assert.AreEqual(0x40, RaceRefuelEffect.InkBase);
            Assert.AreEqual(0x10, RaceRefuelEffect.InkCount);
            Assert.AreEqual(0x3FFD, RaceRefuelEffect.DirectionReject);
            Assert.AreEqual(0x3D0, RaceRefuelEffect.ClipSkin);
            Assert.AreEqual(12, RaceRefuelEffect.ClipBisections);

            // [0x3dacc] starts 0, is XORed with -1, so the first bolt is the right mount "lasr"
            Assert.AreEqual("lasr", RaceRefuelEffect.MountTag(0));
            Assert.AreEqual("lasl", RaceRefuelEffect.MountTag(1));
            Assert.AreEqual("lasr", RaceRefuelEffect.MountTag(2));
            Assert.AreEqual("lasl", RaceRefuelEffect.MountTag(7));
        }

        [Test]
        public void TheBoltDirectionIsThePitchedAndYawedHorizontalForward()
        {
            Vector3 forward = RaceRefuelEffect.BoltDirection(0f, 0f, 0f);
            Assert.AreEqual(0f, forward.x, 1e-5f);
            Assert.AreEqual(0f, forward.y, 1e-5f);
            Assert.AreEqual(1f, forward.z, 1e-5f);

            Vector3 right = RaceRefuelEffect.BoltDirection(Mathf.PI * 0.5f, 0f, 0f);
            Assert.AreEqual(1f, right.x, 1e-5f);
            Assert.AreEqual(0f, right.z, 1e-5f, "base yaw turns +Z to +X");

            Vector3 up = RaceRefuelEffect.BoltDirection(0f, Mathf.PI * 0.5f, 0f);
            Assert.AreEqual(0f, up.x, 1e-5f);
            Assert.AreEqual(1f, up.y, 1e-5f, "pitch 90 degrees about the right axis is up");
            Assert.AreEqual(0f, up.z, 1e-5f);

            Vector3 yawed = RaceRefuelEffect.BoltDirection(0f, 0f, Mathf.PI * 0.5f);
            Assert.AreEqual(1f, yawed.x, 1e-5f, "the second yaw turns +Z to +X");
            Assert.AreEqual(0f, yawed.z, 1e-5f);
        }

        [Test]
        public void TheRibbonIsEightQuadsRejectedOnlyNearTheViewAxis()
        {
            var jitter = new ushort[8];
            var corners = new Vector3[32];
            const float fov = 68f;

            // straight ahead: the view-space z is 1.0 > 0x3FFD / 0x4000
            Assert.AreEqual(0, RaceRefuelEffect.Ribbon(new Vector3(0f, 0f, 1f), new Vector3(0f, 0f, 5f), fov,
                                                       jitter, corners));
            // a diagonal segment is accepted and gives all eight pieces
            var start = new Vector3(0.2f, 0.1f, 2f);
            var end = new Vector3(2.2f, 0.1f, 10f);
            int quads = RaceRefuelEffect.Ribbon(start, end, fov, jitter, corners);
            Assert.AreEqual(8, quads);
            for (int q = 0; q < quads; q++)
            {
                Vector3 a = corners[q * 4], b = corners[q * 4 + 1];
                Vector3 c = corners[q * 4 + 2], d = corners[q * 4 + 3];
                Assert.AreEqual(a.z, d.z, 1e-5f, "the first edge is at the previous joint's depth");
                Assert.AreEqual(b.z, c.z, 1e-5f, "the second edge is at the new joint's depth");
                float expected = RaceEffects.RowSize(Mathf.Max(a.z, 1e-3f), fov);
                Assert.AreEqual(Mathf.Max(2f * RaceRefuelEffect.HalfWidthWorld, expected),
                                (d - a).magnitude, 1e-5f, "the width is at least one original row");
            }
        }

        [Test]
        public void TheJitterAlternatesAlongTheScreenPerpendicular()
        {
            var jitter = new ushort[8];
            jitter[0] = 0xFFFF;      // (0xFFFF >> 5) + 0x200 = 0x9FF
            jitter[1] = 0x0000;      // 0x200
            var corners = new Vector3[32];
            var start = new Vector3(0f, 0f, 2f);
            var end = new Vector3(4f, 0f, 10f);
            const float fov = 68f;
            Assert.AreEqual(8, RaceRefuelEffect.Ribbon(start, end, fov, jitter, corners));

            Vector3 dir = (end - start).normalized;
            Vector3 row0 = Vector3.Cross(Vector3.forward, dir).normalized;
            Vector3 row1 = Vector3.Cross(row0, dir).normalized;
            if (Vector3.Dot(start, row1) > 0f) row0 = -row0;

            Vector3 step = (end - start) / 8f;
            // the middle of the joint's two corners is the joint; each joint is the previous joint
            // plus delta plus its own jitter (the jitter accumulates, as the original's does)
            Vector3 joint0 = (corners[2] + corners[1]) * 0.5f;
            Vector3 straight0 = start + step;
            Assert.AreEqual(0x9FF / 65536f, Vector3.Dot(joint0 - straight0, row0), 1e-5f, "first joint positive");
            Vector3 joint1 = (corners[6] + corners[5]) * 0.5f;
            Assert.AreEqual(-0x200 / 65536f, Vector3.Dot(joint1 - joint0 - step, row0), 1e-5f,
                            "the second joint's own jitter is negative");
            Assert.AreEqual((0x9FF - 0x200) / 65536f, Vector3.Dot(joint1 - (straight0 + step), row0), 1e-5f,
                            "so the second joint's deviation is the sum of both");
        }

        [Test]
        public void TheBoltIsClippedToTheRefuelSlot()
        {
            TrackModel chicago = Track("CHICAGO");
            if (chicago == null) return;
            int slot = chicago.RefuelSlot;
            Assert.AreEqual(0x1A42, slot);

            TrackVector3 origin = chicago.OriginOf(slot);
            var start = new Vector3(origin.RawX / 65536f, origin.RawY / 65536f, origin.RawZ / 65536f);
            if (!chicago.Contains(slot, Raw(start.x), Raw(start.y), Raw(start.z)))
            {
                // the slot origin itself can sit on a wall panel; use a point the slot contains
                Assert.Ignore("CHICAGO's refuel slot does not contain its own origin");
            }

            // a short step along +X stays inside the tunnel: the endpoint is returned unchanged
            var inside = start + new Vector3(0.2f, 0f, 0f);
            Assert.IsTrue(chicago.Contains(slot, Raw(inside.x), Raw(inside.y), Raw(inside.z)));
            Assert.AreEqual(inside, RaceRefuelEffect.ClipToSlot(chicago, slot, start, inside));

            // the full bolt length leaves the 6.9-unit tunnel: FUN_00035aae cuts it at the slot
            var direction = new Vector3(0f, 0f, 1f);
            var end = start + direction * RaceRefuelEffect.BoltLengthWorld;
            Assert.IsFalse(chicago.Contains(slot, Raw(end.x), Raw(end.y), Raw(end.z)));
            Vector3 clipped = RaceRefuelEffect.ClipToSlot(chicago, slot, start, end);
            Assert.IsTrue(chicago.Contains(slot, Raw(clipped.x), Raw(clipped.y), Raw(clipped.z)),
                          "the clipped endpoint is still inside the slot");
            Assert.Less((clipped - start).magnitude, (end - start).magnitude);
            Assert.Greater((clipped - start).magnitude, 0.5f, "and it is not cut at the mount");
        }
    }
}
