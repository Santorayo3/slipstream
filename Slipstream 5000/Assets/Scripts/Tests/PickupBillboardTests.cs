using NUnit.Framework;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;

namespace Slipstream.Tests
{
    /// <summary>
    /// The pickup billboards (docs/race-screen.md section 12).  Every expectation is the original's
    /// own number: `+0x34` is 0x1C98 (7320 = 0.1117 world units) and `FUN_00019ACC` draws a square of
    /// **twice** that across, stretching the 65x63 picture into it; the record that draws one has
    /// `+0x3C = 0x42B99`; and its type at `+0x60` names the picture `BONUS&lt;type&gt;.SPR`.
    /// </summary>
    public class PickupBillboardTests
    {
        const int CarDrawBody = 0x5949A;      // the vehicle assembly's draw body (records.md)

        GameObject _go;

        [TearDown]
        public void TearDown()
        {
            if (_go != null) Object.DestroyImmediate(_go);
        }

        static byte[] Records(out int bonus)
        {
            var records = new byte[2 * EntityRecordTable.Stride];

            // record 0: a car - live, but not a sprite billboard
            Write(records, 0, 0x00, 1);
            Write(records, 0, 0x3C, CarDrawBody);

            // record 1: a bonus of type 2 at 4364242, 1086182, 6066072 (the first entry of CAN's list)
            bonus = 1;
            Write(records, 1, 0x00, 1);
            Write(records, 1, 0x14, 4364242);
            Write(records, 1, 0x18, 1086182);
            Write(records, 1, 0x1C, 6066072);
            Write(records, 1, 0x30, 0x141);
            Write(records, 1, 0x34, 0x1C98);
            Write(records, 1, 0x38, 0x42BD5);
            Write(records, 1, 0x3C, 0x42B99);
            Write(records, 1, 0x60, 2);
            Write(records, 1, 0x64, -1);
            return records;
        }

        static void Write(byte[] records, int record, int offset, int value)
        {
            int at = record * EntityRecordTable.Stride + offset;
            records[at] = (byte)value;
            records[at + 1] = (byte)(value >> 8);
            records[at + 2] = (byte)(value >> 16);
            records[at + 3] = (byte)(value >> 24);
        }

        RacePickups Presenter(out int bonus)
        {
            _go = new GameObject("pickup test");
            var pickups = _go.AddComponent<RacePickups>();
            pickups.LoadRecords(Records(out bonus), 2);
            return pickups;
        }

        [Test]
        public void OnlyASpriteRecordIsABillboard()
        {
            RacePickups pickups = Presenter(out int bonus);

            Assert.IsTrue(pickups.IsPickup(bonus), "the record whose draw body is 0x42B99 is a billboard");
            Assert.IsFalse(pickups.IsPickup(0), "the car's draw body renders a mesh, not a sprite");
            Assert.AreEqual(2, pickups.TypeOf(bonus), "the type names the picture");
            Assert.AreEqual(0x1C98, pickups.HalfSizeOf(bonus), "+0x34 is the original's half-size");
        }

        [Test]
        public void TheSquareIsTwiceTheHalfSizeAcross()
        {
            // 0x1C98 = 7320 of 65536 world units: FUN_00019ACC builds a camera-space square at ±r.
            Assert.AreEqual(2f * 7320f / 65536f, RacePickups.SideOf(0x1C98), 1e-6f);
            Assert.AreEqual(0.22339f, RacePickups.SideOf(RacePickups.DefaultHalfSize), 1e-4f);
        }

        [Test]
        public void ThePictureIsStretchedIntoTheSquare()
        {
            float side = RacePickups.SideOf(RacePickups.DefaultHalfSize);
            Vector3 scale = RacePickups.ScaleFor(side, 65, 63);

            // the two axes differ, because the 65x63 picture fills a square quad
            Assert.AreEqual(side, scale.x * 65f / RacePickups.PixelsPerUnit, 1e-6f);
            Assert.AreEqual(side, scale.y * 63f / RacePickups.PixelsPerUnit, 1e-6f);
            Assert.AreNotEqual(scale.x, scale.y, "a stretched picture is not an aspect-preserving one");
        }

        [Test]
        public void PositionsAreTheRecordsSixteenSixteenWord()
        {
            RacePickups pickups = Presenter(out int bonus);
            Vector3 position = pickups.PositionOf(bonus);

            Assert.AreEqual(4364242f / 65536f, position.x, 1e-4f);
            Assert.AreEqual(1086182f / 65536f, position.y, 1e-4f);
            Assert.AreEqual(6066072f / 65536f, position.z, 1e-4f);
        }

        [Test]
        public void TheSixPicturesAreBonusZeroToFive()
        {
            Assert.AreEqual("bonus0.spr", RacePickups.PictureOf(0).Value);
            Assert.AreEqual("bonus5.spr", RacePickups.PictureOf(5).Value);
        }
    }
}
