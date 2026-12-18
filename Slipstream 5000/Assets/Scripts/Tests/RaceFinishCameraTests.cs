using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Game;
using UnityEngine;

namespace Slipstream.Tests
{
    /// <summary>
    /// The finished-position camera (FUN_00044CCC, mode 2):
    ///
    ///  * the station pick is the 60-record walk at 0x44CE0 over the `.CAM` table - nearest by
    ///    squared 16.16 distance, `x == -1` skipped, strictly-less comparison so a tie keeps the
    ///    lower index;
    ///  * the basis is FUN_0002260A's: column 2 = the direction, column 0 = the horizontal right
    ///    `(z, 0, -x)`, column 1 = `dir x right`, with the constants at 0x22690 / 0x226a4 for a
    ///    direction straight up or down.
    /// </summary>
    public class RaceFinishCameraTests
    {
        static void Put32(byte[] b, int at, int value)
        {
            b[at] = (byte)value;
            b[at + 1] = (byte)(value >> 8);
            b[at + 2] = (byte)(value >> 16);
            b[at + 3] = (byte)(value >> 24);
        }

        static CameraFile Cam(params int[][] stations)
        {
            var bytes = new byte[CameraFile.Bytes];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = 0xFF;   // -1: every record starts empty
            foreach (int[] s in stations)
            {
                if (s.Length == 1) continue;   // left empty (-1)
                int at = s[0] * CameraFile.StationBytes;
                Put32(bytes, at, s[1]);
                Put32(bytes, at + 4, s[2]);
                Put32(bytes, at + 8, s[3]);
            }
            var parsed = CameraFile.Parse(bytes, "test.cam");
            Assert.IsTrue(parsed.Ok, parsed.Problem?.ToString());
            return parsed.Value;
        }

        [Test]
        public void TheStationPickSkipsEmptyRecordsAndKeepsTheLowerIndexOnATie()
        {
            const int ten = 10 << 16, twenty = 20 << 16;
            CameraFile cam = Cam(
                new[] { 0 },                       // x = -1: empty
                new[] { 1, ten, 0, 0 },            // 10 world units along x
                new[] { 2, twenty, 0, 0 },         // 20
                new[] { 3, ten, 0, 0 });           // duplicate of 1

            // the tie between record 1 and record 3 keeps the lower index
            CameraStation pick = cam.Nearest(ten, 0, 0);
            Assert.AreEqual(1, pick.Index);
            Assert.AreEqual(10f, pick.X, 1e-6f);
            Assert.AreEqual(0f, pick.Y, 1e-6f);
            Assert.AreEqual(0f, pick.Z, 1e-6f);

            // the nearest is chosen by the squared 16.16 distance, not by the record order
            Assert.AreEqual(2, cam.Nearest(19 << 16, 0, 0).Index);
            Assert.AreEqual(1, cam.Nearest(11 << 16, 0, 0).Index);

            // an empty record is never picked, even when its sentinel is nearest to the point
            Assert.AreEqual(1, cam.Nearest(0, 0, 0).Index);

            // 16.16 units: one raw unit is 1/65536 world unit
            CameraStation exact = cam.Nearest(ten + 1, 0, 0);
            Assert.AreEqual(1, exact.Index);
            Assert.AreEqual(ten, exact.RawX);
        }

        [Test]
        public void TheFinishedBasisTakesItsAxesFromTheRoutines()
        {
            var directions = new[]
            {
                Vector3.forward, Vector3.right, Vector3.left,
                new Vector3(1f, 0.5f, -2f).normalized,
                new Vector3(-0.3f, 0.8f, 0.4f).normalized,
            };
            foreach (Vector3 direction in directions)
            {
                Quaternion q = RaceCamera.FinishedBasis(direction);
                Vector3 right = new Vector3(direction.z, 0f, -direction.x).normalized;
                Vector3 up = Vector3.Cross(direction, right).normalized;

                Assert.Less(Vector3.Angle(q * Vector3.forward, direction), 0.05f,
                            "column 2 is the direction to the craft");
                Assert.Less(Vector3.Angle(q * Vector3.right, right), 0.05f,
                            "column 0 is the horizontal right (z, 0, -x)");
                Assert.Less(Vector3.Angle(q * Vector3.up, up), 0.05f,
                            "column 1 is dir x right");
            }
        }

        [Test]
        public void StraightUpAndDownUseTheConstantBases()
        {
            // 0x22690: right +x, up -z, forward +y
            Quaternion up = RaceCamera.FinishedBasis(Vector3.up);
            Assert.Less(Vector3.Angle(up * Vector3.forward, Vector3.up), 0.01f);
            Assert.Less(Vector3.Angle(up * Vector3.right, Vector3.right), 0.01f);
            Assert.Less(Vector3.Angle(up * Vector3.up, Vector3.back), 0.01f);

            // 0x226a4: right +x, up +z, forward -y
            Quaternion down = RaceCamera.FinishedBasis(Vector3.down);
            Assert.Less(Vector3.Angle(down * Vector3.forward, Vector3.down), 0.01f);
            Assert.Less(Vector3.Angle(down * Vector3.right, Vector3.right), 0.01f);
            Assert.Less(Vector3.Angle(down * Vector3.up, Vector3.forward), 0.01f);
        }
    }
}
