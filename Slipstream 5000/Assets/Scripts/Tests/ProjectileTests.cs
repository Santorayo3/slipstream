// The projectiles' rule (docs/race-screen.md section 7.4): a shot is an entity record whose
// per-frame body is 0x5C481, and it is drawn as a one-pixel tracer from the position stored for it
// last frame to the position it has now, in the ink word 0xFD00FE (0xFE, or 0xFD when its flag is
// set) - which is why the sprite pass never draws one.
using NUnit.Framework;
using Slipstream.Game;
using Slipstream.Sim;

namespace Slipstream.Tests
{
    public class ProjectileTests
    {
        static void Put(byte[] raw, int offset, int value)
        {
            raw[offset] = (byte)value;
            raw[offset + 1] = (byte)(value >> 8);
            raw[offset + 2] = (byte)(value >> 16);
            raw[offset + 3] = (byte)(value >> 24);
        }

        [Test]
        public void AShotIsTheRecordWhoseBodyIsTheShotBody()
        {
            // measured in the pool right after a trigger pull: body 0x5C481, draw body and picture 0
            Assert.AreEqual(0x5C481, RaceProjectiles.ShotBody);
            var entities = new EntityRecordTable();
            int record = 25;
            int offset = record * EntityRecordTable.Stride;
            entities.Raw[offset] = 1;
            Put(entities.Raw, offset + 0x38, RaceProjectiles.ShotBody);

            Assert.IsTrue(entities.Live(record));
            Assert.AreEqual(RaceProjectiles.ShotBody, entities.Handler(record));
            Assert.AreEqual(0, entities.SpriteHandle(record), "a shot has no picture");
            Assert.AreEqual(0u, entities.HandlerArgument(record), "and no sprite draw body");
        }

        [Test]
        public void TheTracerRunsFromTheStoredPositionToTheLiveOne()
        {
            // the shot body's draw branch writes the record's world position into the vehicle
            // block's +0xC/+0x10/+0x14 (entity +0x6C/+0x70/+0x74) - the next frame's line starts there
            var entities = new EntityRecordTable();
            int record = 25;
            int offset = record * EntityRecordTable.Stride;
            Put(entities.Raw, offset + 0x14, 4 * 65536);
            Put(entities.Raw, offset + 0x18, 2 * 65536);
            Put(entities.Raw, offset + 0x1C, 9 * 65536);
            Put(entities.Raw, offset + 0x6C, 4 * 65536);
            Put(entities.Raw, offset + 0x70, 2 * 65536);
            Put(entities.Raw, offset + 0x74, 6 * 65536);

            Assert.AreEqual(4f, entities.X(record) / 65536f, 1e-4f);
            Assert.AreEqual(6f, entities.ShotFromZ(record) / 65536f, 1e-4f);
            Assert.AreEqual(9f, entities.Z(record) / 65536f, 1e-4f);
        }

        [Test]
        public void TheTracerUsesTheInkWordTheShotBodyQueues()
        {
            // 0xFD00FE: low byte 0xFE (yellow), high byte 0xFD (red, when the hit/moved flag is set)
            Assert.AreEqual(0xFE, RaceProjectiles.ShotInk);
            Assert.AreEqual(0xFD, RaceProjectiles.ShotHitInk);
        }

        [Test]
        public void TheImpactIsAFireSpriteHeldForAPresentationDuration()
        {
            // FUN_00035DF3 draws the Fire*.SPR family through FUN_00019ACC with EDX = 0xA00 as the
            // half-size, cycling the family's four frames on the shared index 0x35DF1.
            Assert.AreEqual(0xA00, RaceProjectiles.FlashHalfSize, "the sprite square's half-size");
            Assert.AreEqual(4, RaceProjectiles.FlashFrames, "the family is four frames");

            // the original paints the picture into one 70 Hz frame; the port shows the same picture
            // for a third of a second, and never drops it in the pass that created it
            Assert.AreEqual(1f / 3f, RaceProjectiles.DefaultFlashSeconds, 1e-6f, "a third of a second");
            float held = RaceProjectiles.DefaultFlashSeconds;
            Assert.IsFalse(RaceProjectiles.FlashExpired(false, 10.0, held), "not dropped before it was drawn");
            Assert.IsFalse(RaceProjectiles.FlashExpired(true, 0.0, held), "it is drawn on its own frame");
            Assert.IsFalse(RaceProjectiles.FlashExpired(true, held * 0.99, held), "it stays for the duration");
            Assert.IsTrue(RaceProjectiles.FlashExpired(true, held, held), "and goes when the time is up");
        }
    }
}
