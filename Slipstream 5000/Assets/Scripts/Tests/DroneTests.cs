// The DRONE targets: the race loop's timer-spawned entity (docs/race-screen.md 7.5,
// docs/formats/records.md).  Its record is identified by draw body 0x4A399 (FUN_0004A399 ->
// FUN_00011E2F, the model assembly draw of DRONE.ART) and per-frame body 0x4A3B2.
using NUnit.Framework;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;

namespace Slipstream.Tests
{
    public class DroneTests
    {
        GameObject _go;

        [TearDown]
        public void TearDown()
        {
            if (_go != null) Object.DestroyImmediate(_go);
        }

        static void Write(byte[] records, int record, int offset, int value)
        {
            int at = record * EntityRecordTable.Stride + offset;
            records[at] = (byte)value;
            records[at + 1] = (byte)(value >> 8);
            records[at + 2] = (byte)(value >> 16);
            records[at + 3] = (byte)(value >> 24);
        }

        static void WriteWord(byte[] records, int record, int offset, short value)
        {
            int at = record * EntityRecordTable.Stride + offset;
            records[at] = (byte)value;
            records[at + 1] = (byte)(value >> 8);
        }

        RaceDrones Presenter(byte[] records, int count)
        {
            _go = new GameObject("drone test");
            var drones = _go.AddComponent<RaceDrones>();
            drones.LoadRecords(records, count);
            return drones;
        }

        [Test]
        public void TheDroneDrawBodyIsItsOwnFamily()
        {
            // 0x4A3B2 and 0x4A399 are the handler and draw body FUN_0004A306 installs; the car's
            // assembly draw is 0x5949A and an effect's body is not a drone.
            Assert.AreEqual(0x4A3B2u, RaceDrones.DroneUpdateBody);
            Assert.AreEqual(0x4A399u, RaceDrones.DroneDrawBody);
            Assert.AreEqual("drone.art", RaceDrones.Model);
            Assert.IsTrue(RaceDrones.IsDroneDraw(0x4A399));
            Assert.IsFalse(RaceDrones.IsDroneDraw(0x5949A), "a car's assembly is not a drone");
            Assert.IsFalse(RaceDrones.IsDroneDraw(0x42B99), "a pickup is not a drone");
            Assert.IsFalse(RaceDrones.IsDroneDraw(0x1FB0C), "a debris fragment is not a drone");
            Assert.IsFalse(RaceDrones.IsDroneDraw(0));
            Assert.IsFalse(RaceEffects.IsEffectDraw(RaceDrones.DroneDrawBody),
                "the drone is a model assembly, not an effect record");
        }

        [Test]
        public void TheDroneRecordIsClassifiedAndPosed()
        {
            var records = new byte[4 * EntityRecordTable.Stride];

            // record 0: the player's car - same model-assembly family, different draw body
            Write(records, 0, 0x00, 1);
            Write(records, 0, 0x3C, 0x5949A);

            // record 1: a live drone at (69.5, 16.7, 52.5) with the identity attitude
            Write(records, 1, 0x00, 1);
            Write(records, 1, 0x14, (int)(69.5f * 65536f));
            Write(records, 1, 0x18, (int)(16.7f * 65536f));
            Write(records, 1, 0x1C, (int)(52.5f * 65536f));
            Write(records, 1, 0x38, (int)RaceDrones.DroneUpdateBody);
            Write(records, 1, 0x3C, (int)RaceDrones.DroneDrawBody);
            WriteWord(records, 1, 0x48, 0x4000);            // right  = (1, 0, 0)
            WriteWord(records, 1, 0x50, 0x4000);            // up     = (0, 1, 0)
            WriteWord(records, 1, 0x58, 0x4000);            // forward= (0, 0, 1)

            // record 2: a freed record keeps its last draw body but is not live
            Write(records, 2, 0x00, 0);
            Write(records, 2, 0x3C, (int)RaceDrones.DroneDrawBody);

            // record 3: a live drone whose attitude has not been written yet - direction fallback
            Write(records, 3, 0x00, 1);
            Write(records, 3, 0x3C, (int)RaceDrones.DroneDrawBody);
            Write(records, 3, 0x5A, 0x4000);            // direction = +x

            var drones = Presenter(records, 4);

            Assert.IsTrue(drones.IsDrone(1), "a live 0x4A399 record is a drone");
            Assert.IsTrue(drones.IsDrone(3), "a live drone with only a direction word is still one");
            Assert.IsFalse(drones.IsDrone(0), "the car's draw body is not a drone");
            Assert.IsFalse(drones.IsDrone(2), "a freed slot draws nothing");
            Assert.AreEqual(4, drones.RecordCount);

            Vector3 position = drones.PositionOf(1);
            Assert.That(position.x, Is.EqualTo(69.5f).Within(1e-3f));
            Assert.That(position.y, Is.EqualTo(16.7f).Within(1e-3f));
            Assert.That(position.z, Is.EqualTo(52.5f).Within(1e-3f));
            Assert.That(Quaternion.Angle(drones.RotationOf(1), Quaternion.identity), Is.LessThan(0.01f));

            Quaternion turned = drones.RotationOf(3);
            Vector3 forward = turned * Vector3.forward;
            Assert.That(forward.x, Is.EqualTo(1f).Within(1e-3f), "an unwritten attitude follows the direction word");
        }

        [Test]
        public void TheBasisIsReadFromTheNineWordsAt0x48()
        {
            // The nine words at +0x48..+0x59 are the drone's attitude: words 0..2 right,
            // 3..5 up, 6..8 forward (0x4000 = 1.0).  The model's rotation must be the full
            // basis, including the bank the motion function puts into the up row.
            Quaternion expected = Quaternion.Euler(10f, 30f, 15f); // pitch, yaw, roll
            Vector3 right = expected * Vector3.right;
            Vector3 up = expected * Vector3.up;
            Vector3 forward = expected * Vector3.forward;

            var records = new byte[2 * EntityRecordTable.Stride];
            Write(records, 1, 0x00, 1);
            Write(records, 1, 0x3C, (int)RaceDrones.DroneDrawBody);
            WriteBasis(records, 1, right, up, forward);
            // direction words (0x5A..0x5E) must not override a written basis
            WriteWord(records, 1, 0x5A, 0);
            WriteWord(records, 1, 0x5C, 0);
            WriteWord(records, 1, 0x5E, 16384);

            var drones = Presenter(records, 2);
            Quaternion actual = drones.RotationOf(1);
            Assert.That(Quaternion.Angle(actual, expected), Is.LessThan(0.5f),
                "the rotation is the +0x48 basis, not shifted words or the direction fallback");
            Assert.That(Vector3.Dot(actual * Vector3.forward, forward), Is.GreaterThan(0.999f),
                "word 6..8 is the forward axis");
            Assert.That(Vector3.Dot(actual * Vector3.up, up), Is.GreaterThan(0.999f),
                "word 3..5 is the up axis");
            Assert.That(Vector3.Dot(actual * Vector3.right, right), Is.GreaterThan(0.999f));
        }

        static void WriteBasis(byte[] records, int record, Vector3 right, Vector3 up, Vector3 forward)
        {
            Vector3[] axes = { right, up, forward };
            for (int row = 0; row < 3; row++)
            {
                WriteWord(records, record, 0x48 + row * 6, (short)Mathf.RoundToInt(axes[row].x * 16384f));
                WriteWord(records, record, 0x48 + row * 6 + 2, (short)Mathf.RoundToInt(axes[row].y * 16384f));
                WriteWord(records, record, 0x48 + row * 6 + 4, (short)Mathf.RoundToInt(axes[row].z * 16384f));
            }
        }
    }
}
