// The door presenter's code-derived rules (docs/formats/doors.md): the record basis (plus
// `FUN_0003C2EA`'s 180-degree Y draw flip) becomes the Unity rotation with the original row-vector
// convention, the quad's scale uses the template extents `FUN_0003C813` builds (swap when
// motionY == 0, then `(value >> 6) << 6`), the draw clip plane is through PointC with normal
// -storedAxis, and the transcribed `FUN_0003BF86` step clamps at StopA/Start and toggles state.
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Game;
using UnityEngine;

namespace Slipstream.Tests
{
    public class RaceDoorsTests
    {
        static TrackDoor TokyoDoorZero()
        {
            return new TrackDoor(
                0, 0, 0, 0, 0, 0x0006, new TrackVector3(0, 24128, 0), new TrackVector3(0, 0, -65536),
                43921, 24128,
                new[] { -5694, 0, 15363, 0, 16384, 0, -15363, 0, -5694 },
                0, 0x4000, 0,
                new TrackVector3(0, 48256, 0), new TrackVector3(0, 70876, 0), new TrackVector3(0, 47502, 0));
        }

        [Test]
        public void RotationAndScaleFollowTheRecordBasis()
        {
            TrackDoor door = TokyoDoorZero();
            Quaternion q = RaceDoors.RotationOf(door);
            Vector3 forward = q * Vector3.forward;
            Vector3 right = q * Vector3.right;
            Vector3 up = q * Vector3.up;

            // FUN_0003C2EA negates row0/row2 x/z (a 180-degree Y flip) before the draw.
            Assert.AreEqual(15363f / 16384f, forward.x, 1e-4f);
            Assert.AreEqual(0f, forward.y, 1e-4f);
            Assert.AreEqual(5694f / 16384f, forward.z, 1e-4f);
            Assert.AreEqual(5694f / 16384f, right.x, 1e-4f);
            Assert.AreEqual(0f, right.y, 1e-4f);
            Assert.AreEqual(-15363f / 16384f, right.z, 1e-4f);
            Assert.AreEqual(0f, up.x, 1e-4f);
            Assert.AreEqual(1f, up.y, 1e-4f);
            Assert.AreEqual(0f, up.z, 1e-4f);

            // FUN_0003C813 stores the template extents in 1/64 units: 43921 >> 6 << 6 = 43904.
            Vector3 scale = RaceDoors.ScaleOf(door);
            Assert.AreEqual(2f * 43904f / 65536f, scale.x, 1e-6f);
            Assert.AreEqual(2f * 24128f / 65536f, scale.y, 1e-6f);
            Assert.AreEqual(1f, scale.z, 1e-6f);
        }

        [Test]
        public void ViewSideSelectsTheSourceNodesFlippedDraw()
        {
            TrackDoor door = TokyoDoorZero();
            Vector3 normal = new Vector3(-15363f, 0f, -5694f).normalized;
            Vector3 center = new Vector3(0f, 24128f / 65536f, 0f);

            // The synthetic source slot origin is at z = -1, which is on the +normal side.
            Assert.IsTrue(RaceDoors.IsOnSourceSide(door, center + normal * 2f));
            Assert.IsFalse(RaceDoors.IsOnSourceSide(door, center - normal * 2f));

            Quaternion source = RaceDoors.RotationOf(door, true);
            Quaternion neighbour = RaceDoors.RotationOf(door, false);
            Assert.AreEqual(15363f / 16384f, (source * Vector3.forward).x, 1e-4f);
            Assert.AreEqual(-15363f / 16384f, (neighbour * Vector3.forward).x, 1e-4f);
        }

        [Test]
        public void HorizontalDoorTemplateSwapsAndQuantizesTheExtents()
        {
            TrackDoor door = new TrackDoor(
                0, 0, 0, 0, 0, 0x0006, new TrackVector3(0, 0, 0), new TrackVector3(0, 0, -65536),
                100000, 50000,
                new[] { 0, 0, 16384, 0, 16384, 0, -16384, 0, 0 },
                0x4000, 0, 0,
                new TrackVector3(0, 0, 50000), new TrackVector3(0, 0, 0), new TrackVector3(0, 0, 0));

            Assert.AreEqual(50000 >> 6 << 6, door.TemplateHalfWidth);
            Assert.AreEqual(100000 >> 6 << 6, door.TemplateHalfHeight);
            Vector3 scale = RaceDoors.ScaleOf(door);
            Assert.AreEqual(2f * (50000 >> 6 << 6) / 65536f, scale.x, 1e-6f);
            Assert.AreEqual(2f * (100000 >> 6 << 6) / 65536f, scale.y, 1e-6f);
        }

        [Test]
        public void ClipPlaneKeepsTheSideOppositeTheMotionThroughPointC()
        {
            TrackDoor door = TokyoDoorZero();
            Vector4 plane = RaceDoors.ClipPlaneOf(door);
            Vector3 normal = new Vector3(plane.x, plane.y, plane.z);
            // Stored motion axis is +Y, so the draw plane normal is -Y through PointC (the ceiling).
            Assert.AreEqual(0f, normal.x, 1e-6f);
            Assert.AreEqual(-1f, normal.y, 1e-6f);
            Assert.AreEqual(0f, normal.z, 1e-6f);
            Assert.AreEqual(door.PointC.RawY / 65536f, plane.w, 1e-6f);

            // Below the ceiling stays visible; above it is bit 0x2000 and is clipped.
            float below = new Vector3(0, door.Center.RawY / 65536f, 0).y;
            float atPlane = door.PointC.RawY / 65536f;
            float above = atPlane + 0.25f;
            Assert.Greater(Vector3.Dot(new Vector3(0, below, 0), normal) + plane.w, 0f);
            Assert.AreEqual(0f, Vector3.Dot(new Vector3(0, atPlane, 0), normal) + plane.w, 1e-6f);
            Assert.Less(Vector3.Dot(new Vector3(0, above, 0), normal) + plane.w, 0f);
        }

        [Test]
        public void MotionClampsAndTogglesAtBothStops()
        {
            TrackDoor door = TokyoDoorZero();
            int x = door.Start.RawX, y = door.Start.RawY, z = door.Start.RawZ;
            int state = 0, speed = RaceDoors.BaseSpeed;
            const uint deltaScale = 196; // 14 ms frame: ((14 >> 2) << 16) / 1000

            Assert.IsFalse(RaceDoors.StepMotion(ref x, ref y, ref z, ref state, ref speed, door, deltaScale));
            Assert.AreEqual(door.Start.RawY + 171, y);
            Assert.AreEqual(0, state);

            bool toggled = false;
            for (int i = 0; i < 200 && !toggled; i++)
                toggled = RaceDoors.StepMotion(ref x, ref y, ref z, ref state, ref speed, door, deltaScale);
            Assert.IsTrue(toggled);
            Assert.AreEqual(door.StopA.RawY, y);
            Assert.AreEqual(-1, state);
            Assert.AreEqual(RaceDoors.BaseSpeed, speed);

            Assert.IsFalse(RaceDoors.StepMotion(ref x, ref y, ref z, ref state, ref speed, door, deltaScale));
            Assert.AreEqual(door.StopA.RawY - 171, y);
            Assert.AreEqual(-1, state);

            toggled = false;
            for (int i = 0; i < 200 && !toggled; i++)
                toggled = RaceDoors.StepMotion(ref x, ref y, ref z, ref state, ref speed, door, deltaScale);
            Assert.IsTrue(toggled);
            Assert.AreEqual(door.Start.RawY, y);
            Assert.AreEqual(0, state);
        }
    }
}
