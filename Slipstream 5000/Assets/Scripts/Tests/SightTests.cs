// The weapon sight's rules (docs/race-screen.md section 7.3): the blit offsets the original uses,
// the blink flag's two sprites, the weapon gate, and the target word the machine hands over at
// entity +0x7C.
using NUnit.Framework;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;

namespace Slipstream.Tests
{
    public class SightTests
    {
        const float K = RaceHud.PixelAspect;

        static void Put(byte[] raw, int offset, int value)
        {
            raw[offset] = (byte)value;
            raw[offset + 1] = (byte)(value >> 8);
            raw[offset + 2] = (byte)(value >> 16);
            raw[offset + 3] = (byte)(value >> 24);
        }

        static void SetType(RaceState state, int entity, int type) =>
            state.Entities.Raw[entity * EntityRecordTable.Stride + 0x74] = (byte)type;

        [Test]
        public void TheNeutralSightIsBlittedOnTheProjectionCentre()
        {
            // FUN_0005C28B: (centre - 0xE, centre - 0xB) for a 29x23 bitmap, so the ink straddles the
            // point the view looks down - the original's centre is [0x1814C]/[0x18150]
            Vector2 position = RaceSight.SpriteRect(RaceSight.SightWidth, RaceSight.SightHeight,
                                                    new Vector2(160f, 87f), RaceSight.SightLeft, RaceSight.SightAbove);
            Assert.AreEqual((160f - 14f) * K, position.x, 1e-3f);
            Assert.AreEqual(200f - (87f - 11f) - 23f, position.y, 1e-3f);

            // the bitmap's own centre lands half a pixel past the centre point
            Assert.AreEqual(160.5f, 160f - RaceSight.SightLeft + RaceSight.SightWidth * 0.5f, 1e-3f);
            Assert.AreEqual(87.5f, 87f - RaceSight.SightAbove + RaceSight.SightHeight * 0.5f, 1e-3f);
        }

        [Test]
        public void TheLockIsBlittedOnTheTargetsPixel()
        {
            // FUN_0005C25B: (hit - 6, hit - 6) for a 13x13 bitmap (0x5C272/0x5C275)
            Vector2 position = RaceSight.SpriteRect(RaceSight.LockWidth, RaceSight.LockHeight,
                                                    new Vector2(200f, 120f), RaceSight.LockOffset, RaceSight.LockOffset);
            Assert.AreEqual(194f * K, position.x, 1e-3f);
            Assert.AreEqual(200f - 114f - 13f, position.y, 1e-3f);
            Assert.AreEqual(200.5f, 200f - RaceSight.LockOffset + RaceSight.LockWidth * 0.5f, 1e-3f);
            Assert.AreEqual(120.5f, 120f - RaceSight.LockOffset + RaceSight.LockHeight * 0.5f, 1e-3f);
        }

        [Test]
        public void TheTargetIsTheWordTheMachineWrote()
        {
            // FUN_000522C0 reads word[vehicle + 0x1C] - entity +0x7C - and FUN_0005C25B projects the
            // entity that handle names.  The port reads the same word, so the scan's own verdict (a
            // craft the shot would hit, or 0) decides whether the lock is drawn at all.
            var entities = new EntityRecordTable();
            int record = 4;
            Assert.AreEqual(0, entities.TargetHandle(record), "an untouched state has no target");

            Put(entities.Raw, record * EntityRecordTable.Stride + 0x7C, 3 * EntityRecordTable.Stride);
            Put(entities.Raw, record * EntityRecordTable.Stride + 0x7E, 0x1234);

            Assert.AreEqual(3 * EntityRecordTable.Stride, entities.TargetHandle(record));
            Assert.AreEqual(0, entities.TargetHandle(record + 1), "the word belongs to one entity only");
            // the handle is the record's byte offset, exactly as FUN_00026F95 indexes the pool
            Assert.AreEqual(3, entities.TargetHandle(record) / EntityRecordTable.Stride);
        }

        [Test]
        public void TheWeaponTypePicksTheIdAndTheTurboHasNone()
        {
            // 0x522C0: type 0 = record 0, types 1/2 = the driver's slots, type 3 = no sight
            var state = new RaceState();
            Put(state.Drivers.Raw, 0x32, 5);                   // slot 1 = Seeker
            Put(state.Drivers.Raw, 0x36, 7);                   // slot 2 = Scrambler

            int entity = 2;
            SetType(state, entity, 0);
            Assert.AreEqual(0, RaceSight.WeaponId(state, entity));
            SetType(state, entity, 1);
            Assert.AreEqual(5, RaceSight.WeaponId(state, entity));
            SetType(state, entity, 2);
            Assert.AreEqual(7, RaceSight.WeaponId(state, entity));
            SetType(state, entity, RaceSight.TurboWeaponType);
            Assert.AreEqual(-1, RaceSight.WeaponId(state, entity));
        }

        [Test]
        public void OnlyTheWeaponsWithASightAngleDrawOne()
        {
            // FUN_0005C234 returns when the record's +0x2C is zero; the ten sighted weapons carry
            // 0x145 and Smoker (9) / Mini Mines (11) carry 0 (measured in the shipped image)
            Assert.AreEqual(0x2C, RaceWeapons.SightAngleField);
            Assert.AreEqual(RaceWeapons.NameTable + 3 * RaceWeapons.RecordBytes + 0x2C,
                            RaceWeapons.SightAngleAddress(3));
            Assert.IsTrue(RaceWeapons.HasSight(0x145));
            Assert.IsFalse(RaceWeapons.HasSight(0));
            Assert.IsFalse(RaceWeapons.HasName(12));
        }

        [Test]
        public void OnlyTheCockpitViewDrawsTheSight()
        {
            // FUN_000522C0 has a single caller: the cockpit view routine (0x44B22 inside
            // FUN_00044AF1, the view table's row 3).  The chase, TV, external, rear, spring and
            // finished-position cameras never call it - so the attract race, whose opening view 0
            // switches to TV while [0x54410] is set (0x44C2D) and whose FUN_00043EA3 cycle is TV /
            // external only (0x43FF7), draws no crosshair and no target lock.
            Assert.IsTrue(RaceSight.ShowsSight(RaceViewMode.Cockpit));
            foreach (RaceViewMode mode in System.Enum.GetValues(typeof(RaceViewMode)))
                if (mode != RaceViewMode.Cockpit)
                    Assert.IsFalse(RaceSight.ShowsSight(mode), mode + " is not the cockpit view");
        }

        [Test]
        public void TheLockAlternatesTheTwoSprites()
        {
            // [0x43211]/[0x43213], indexed by [0x5BFC1] (0x5C278)
            Assert.AreEqual(2, RaceSight.LockSprites.Length);
            Assert.AreEqual("tsight0.spr", RaceSight.LockSprites[0]);
            Assert.AreEqual("tsight1.spr", RaceSight.LockSprites[1]);
            Assert.AreEqual("nsight.spr", RaceSight.SightSprite);
            Assert.AreEqual(0xE, RaceSight.SightLeft);
            Assert.AreEqual(0xB, RaceSight.SightAbove);
            Assert.AreEqual(6, RaceSight.LockOffset);
        }
    }
}
