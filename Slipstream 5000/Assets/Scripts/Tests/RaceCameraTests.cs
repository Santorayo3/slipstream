// The camera rules this file pins (docs/race-screen.md sections 3 and 4):
//
//  * FUN_00044EFC's 0x2000 damping budget and the sequential forward/right steps 0x212F8/0x219AC;
//  * the fixed 0xFC00 (-5.625 degree) chase pitch (0x22B40) and the min(0x34CED, 0x5000 + speed>>4)
//    distance (0x44E8D);
//  * the viewport-centre damage jitter (0x42DBC/0x42DBE -> 0x448E6 -> (rand & 7) - 3) mapped into
//    the projection matrix of the original's 312-pixel-wide viewport.
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;

namespace Slipstream.Tests
{
    public class RaceCameraTests
    {
        static string Archive()
        {
            string path = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game", "SLIPCD.RES");
            return File.Exists(path) ? path : null;
        }

        static TrackModel Track(string name)
        {
            string main = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game", "SLIPSTRM.RES");
            foreach (string archive in new[] { main, Archive() })
            {
                if (archive == null || !File.Exists(archive)) continue;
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

        [Test]
        public void TheChaseDampingBudgetIsTheFrameDeltaScaledByTwoThousand()
        {
            uint scale = SimulationClock.DeltaScaleOf(100);
            Assert.AreEqual(1638u, scale);
            // (0x2000 * 1638) >> 14 = 819 angle units -> 819 * 360 / 65536 = 4.499 degrees
            Assert.AreEqual(819f * 360f / 65536f, RaceCamera.ChaseDampingAngle(scale), 1e-3f);
            Assert.AreEqual(0f, RaceCamera.ChaseDampingAngle(0), 0f);
        }

        [Test]
        public void TheDampedBasisTurnsTowardsTheCraftAndConverges()
        {
            Quaternion craft = Quaternion.Euler(0f, 45f, 0f);
            Quaternion basis = Quaternion.identity;
            float before = Vector3.Angle(basis * Vector3.forward, craft * Vector3.forward);

            uint scale = SimulationClock.DeltaScaleOf(100);
            Quaternion once = RaceCamera.StepChaseBasis(basis, craft, scale);
            float after = Vector3.Angle(once * Vector3.forward, craft * Vector3.forward);
            Assert.Less(after, before, "the forward row turns toward the craft");
            Assert.Greater(after, 0f, "one 4.5-degree budget does not snap 45 degrees");
            Assert.AreEqual(1f, (once * Vector3.forward).magnitude, 1e-4f);
            Assert.AreEqual(1f, (once * Vector3.up).magnitude, 1e-4f);
            Assert.AreEqual(0f, Vector3.Dot(once * Vector3.forward, once * Vector3.up), 1e-4f);

            for (int i = 0; i < 120 && after > 0.01f; i++)
            {
                basis = RaceCamera.StepChaseBasis(once, craft, scale);
                once = basis;
                after = Vector3.Angle(once * Vector3.forward, craft * Vector3.forward);
            }
            Assert.Less(after, 0.5f, "the damped basis converges on the craft attitude");
        }

        [Test]
        public void TheChaseViewHasTheFixedDownPitch()
        {
            Quaternion view = RaceCamera.ChaseViewRotation(Quaternion.identity);
            Vector3 forward = view * Vector3.forward;
            Assert.AreEqual(-Mathf.Sin(RaceCamera.ChasePitchDegrees * Mathf.Deg2Rad), forward.y, 1e-5f);
            Assert.AreEqual(RaceCamera.ChasePitchDegrees, Vector3.Angle(Vector3.forward, forward), 1e-4f);
            Assert.AreEqual(0f, Vector3.Distance(Vector3.right, view * Vector3.right), 1e-4f,
                            "the right row stays fixed");
        }

        [Test]
        public void TheChaseDistanceIsCappedByClearanceBeforeHalving()
        {
            Assert.AreEqual(0x5000, RaceCamera.ChaseDistance(0, 0x7FFFFFFF));
            Assert.AreEqual(0x6000, RaceCamera.ChaseDistance(0x10000, 0x7FFFFFFF));
            Assert.AreEqual(0x2250, RaceCamera.ChaseDistance(0, 0x2250));
            Assert.AreEqual(0x2250, RaceCamera.ChaseDistance(0x10000, 0x2250));
            Assert.AreEqual(0x5000, RaceCamera.ChaseDistance(0, 0x5000));
        }

        [Test]
        public void TheJitterOffsetIsTheLowThreeBitsMinusThree()
        {
            int[] expected = { -3, -2, -1, 0, 1, 2, 3, 4 };
            for (int i = 0; i < 8; i++)
                Assert.AreEqual(expected[i], RaceCamera.JitterOffsetOf(i), "random word low bits " + i);
            Assert.AreEqual(-3, RaceCamera.JitterOffsetOf(0xFFF8));
            Assert.AreEqual(4, RaceCamera.JitterOffsetOf(0xFFFF));
        }

        [Test]
        public void TheJitterShiftsTheProjectionInTheOriginalPixels()
        {
            Matrix4x4 projection = Matrix4x4.Perspective(60f, 1.6f, 0.1f, 1000f);
            Matrix4x4 single = RaceCamera.WithViewportJitter(projection, new Vector2Int(2, -1),
                                                              false, 1, RaceViewMode.Chase);
            Assert.AreEqual(projection.m02 - 2f * 2f / 312f, single.m02, 1e-6f);
            Assert.AreEqual(projection.m12 + 2f * -1f / 159f, single.m12, 1e-6f);
            Assert.AreEqual(projection.m00, single.m00, 0f);

            Matrix4x4 cockpit = RaceCamera.WithViewportJitter(projection, new Vector2Int(2, -1),
                                                               false, 1, RaceViewMode.Cockpit);
            Assert.AreEqual(projection.m12 + 2f * -1f / 135f, cockpit.m12, 1e-6f);

            Matrix4x4 top = RaceCamera.WithViewportJitter(projection, new Vector2Int(-3, 4),
                                                           true, 1, RaceViewMode.Chase);
            Assert.AreEqual(projection.m12 + 2f * 4f / 88f, top.m12, 1e-6f);

            Matrix4x4 bottom = RaceCamera.WithViewportJitter(projection, new Vector2Int(-3, 4),
                                                              true, 2, RaceViewMode.Chase);
            Assert.AreEqual(projection.m12 + 2f * 4f / 87f, bottom.m12, 1e-6f);

            Matrix4x4 zero = RaceCamera.WithViewportJitter(projection, Vector2Int.zero,
                                                            false, 1, RaceViewMode.Chase);
            Assert.AreEqual(projection, zero);
        }

        [Test]
        public void TheClearanceQueryReadsTheTrackPanels()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            TrackModel track = Track("CAN");
            Assert.IsNotNull(track, "CAN.TRD/CAN.TRC are in the game archives");

            // a point outside every slot is FUN_00034CED's 0x2250 fallback
            Assert.AreEqual(0x2250, track.ChaseClearance(0x7fffffff, 0, 0, 0, -16384, 0));

            int testedPanels = 0;
            foreach (TrackSlot slot in track.Slots)
            {
                TrackBoxGeometry geometry;
                if (!track.TryGetBoxGeometry(slot.Offset, out geometry)) continue;
                for (int i = 0; i < geometry.Panels.Count; i++)
                {
                    TrackPanel panel = geometry.Panels[i];
                    if ((panel.Flags & 0x41) != 0 || panel.Indices.Count < 3) continue;
                    long cx = 0, cy = 0, cz = 0;
                    bool valid = true;
                    for (int k = 0; k < panel.Indices.Count; k++)
                    {
                        int index = panel.Indices[k];
                        if (index < 0 || index >= geometry.Pool.Vertices.Count) { valid = false; break; }
                        TrackPoint p = geometry.Pool.Vertices[index];
                        cx += (long)p.X << 6;
                        cy += (long)p.Y << 6;
                        cz += (long)p.Z << 6;
                    }
                    if (!valid) continue;
                    int n = panel.Indices.Count;
                    cx = slot.Origin.RawX + cx / n;
                    cy = slot.Origin.RawY + cy / n;
                    cz = slot.Origin.RawZ + cz / n;

                    // 0.5 world units on the positive-normal side of the panel
                    long scale = 0x8000L / 16384L;
                    int px = (int)(cx + panel.NormalX * scale);
                    int py = (int)(cy + panel.NormalY * scale);
                    int pz = (int)(cz + panel.NormalZ * scale);
                    if (!track.Contains(slot.Offset, px, py, pz)) continue;
                    testedPanels++;

                    int found = track.FindSlotAt(0, px, py, pz);
                    int hit = track.ChaseClearance(px, py, pz, -panel.NormalX, -panel.NormalY, -panel.NormalZ);
                    if (hit == 0x7fffffff)
                    {
                        Assert.AreEqual(slot.Offset, found,
                            "FindSlotAt picked another slot for panel " + panel + " in " + slot.Offset);
                        continue;
                    }
                    Assert.GreaterOrEqual(hit, 0x10);
                    Assert.LessOrEqual(hit, 0x40000);
                    return;
                }
            }
            if (testedPanels == 0) Assert.Ignore("no route panel had an interior point in its slot");
            Assert.Fail("no panel hit from " + testedPanels + " interior test points");
        }
    }
}