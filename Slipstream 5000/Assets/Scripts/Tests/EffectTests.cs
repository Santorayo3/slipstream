using NUnit.Framework;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;

namespace Slipstream.Tests
{
    /// <summary>
    /// The weapons' effects (docs/race-screen.md section 7.5).  Every expectation is the original's own
    /// number: the draw body at `+0x3C` decides the primitive - `0x1FB0C` is the SHP model draw
    /// (`FUN_0001fb0c`), `0x27DB6`/`0x27DA2` the camera-space sprite square `FUN_00019acc` draws for a
    /// pickup too, and `0x28253`/`0x2823E` **two crossed one-pixel lines** (`FUN_0002cda9` /
    /// `FUN_0002cdbe`, not a filled quad) whose palette ink is the high word of `+0x30` and whose turn
    /// is the low one (0x4000 = 90 degrees, `FUN_00023270`/`0x2329d`).  The square's side is twice `+0x34`.
    /// </summary>
    public class EffectTests
    {
        const int CarDrawBody = 0x5949A;      // the vehicle assembly's draw body (records.md)
        const int PickupDrawBody = 0x42B99;   // the bonus billboard, a different primitive

        GameObject _go;

        [TearDown]
        public void TearDown()
        {
            if (_go != null) Object.DestroyImmediate(_go);
        }

        /// <summary>One car, one debris fragment, one spark, one turning explosion frame, one smoke puff.</summary>
        static byte[] Records()
        {
            var records = new byte[5 * EntityRecordTable.Stride];

            Write(records, 0, 0x00, 1);
            Write(records, 0, 0x3C, CarDrawBody);

            // a fragment: body 0x4F9EC, the SHP model draw, picture 0x169 (R1FRG50.SHP at the
            // measured poll), at (69.5, 16.7, 52.5) like the player's car
            Write(records, 1, 0x00, 1);
            Write(records, 1, 0x14, 4554752);      // 69.5 << 16
            Write(records, 1, 0x18, 1094451);      // 16.7 << 16
            Write(records, 1, 0x1C, 3440640);      // 52.5 << 16
            Write(records, 1, 0x30, 0x169);
            Write(records, 1, 0x38, (int)RaceEffects.FragmentBody);
            Write(records, 1, 0x3C, (int)RaceEffects.FragmentDrawBody);

            // an impact spark: the sprite square, half-size 0x1C98, picture in the low word (0x4F = SPARK)
            Write(records, 2, 0x00, 1);
            Write(records, 2, 0x30, 0x0004004F);
            Write(records, 2, 0x34, 0x1C98);
            Write(records, 2, 0x3C, (int)RaceEffects.ParticleDrawBody);

            // an explosion frame: the crossed lines, palette index in the high word (0x22F) and turn 0x2000 (45 deg)
            // turn in the low one (0x2000 = 45 degrees)
            Write(records, 3, 0x00, 1);
            Write(records, 3, 0x30, 0x022F2000);
            Write(records, 3, 0x34, 0x3000);
            Write(records, 3, 0x3C, (int)RaceEffects.RotatedParticleDrawBody);

            // a smoke puff whose draw body the race installs, the queued rotated form: the ink 0x5E in
            // the high word (measured on a burst: 0x00b50347 .. 0x00bd1fdd) and the turn in the low one
            Write(records, 4, 0x00, 1);
            Write(records, 4, 0x30, 0x005E1BB3);
            Write(records, 4, 0x34, 0x2000);
            Write(records, 4, 0x3C, (int)RaceEffects.RotatedQueuedDrawBody);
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

        RaceEffects Presenter()
        {
            _go = new GameObject("effect test");
            var effects = _go.AddComponent<RaceEffects>();
            effects.LoadRecords(Records(), 5);
            return effects;
        }

        [Test]
        public void TheDrawBodyNamesThePrimitive()
        {
            Assert.IsTrue(RaceEffects.IsFragmentDraw(0x1FB0C), "the SHP model draw is a fragment");
            Assert.IsTrue(RaceEffects.IsFragmentDraw(0x5C316),
                "the weapon's own model draw (FRAG.SHP) is the same primitive");
            Assert.IsTrue(RaceEffects.IsParticleDraw(0x27DB6), "FUN_00027db6 is the sprite square");
            Assert.IsTrue(RaceEffects.IsParticleDraw(0x27DA2), "and its queued form");
            Assert.IsTrue(RaceEffects.IsRotatedParticleDraw(0x28253), "FUN_00028253 turns the square");
            Assert.IsTrue(RaceEffects.IsRotatedParticleDraw(0x2823E), "and its queued form");

            Assert.IsFalse(RaceEffects.IsEffectDraw(0x5949A), "a car's assembly is not an effect");
            Assert.IsFalse(RaceEffects.IsEffectDraw(0x42B99), "the pickups' billboard is its own body");
            Assert.IsFalse(RaceEffects.IsEffectDraw(0), "a record with no draw body draws nothing");
        }

        [Test]
        public void EveryEffectRecordIsClassified()
        {
            RaceEffects effects = Presenter();

            Assert.IsTrue(effects.IsFragment(1), "0x1FB0C draws a mesh");
            Assert.IsFalse(effects.IsParticle(1), "and not a sprite");            Assert.IsTrue(effects.IsParticle(2), "0x27DB6 draws the sprite square");
            Assert.IsTrue(effects.IsParticle(3), "0x28253 draws it turned");
            Assert.IsTrue(effects.IsParticle(4), "0x2823E draws it turned, queued");
            Assert.IsFalse(effects.IsEffect(0), "the car is not one of them");

            Assert.AreEqual(0x169, effects.PictureWord(1), "+0x30's word is the fragment's picture");
            Assert.AreEqual(0x1C98, effects.HalfSizeOf(2), "+0x34 is the billboard's half-size");
            Assert.AreEqual(0x4F, effects.SpriteHandle(2), "the sprite square reads its handle");
            Assert.AreEqual(0, effects.TurnOf(2), "and has no turn");
            Assert.AreEqual(0, effects.SpriteHandle(3), "the crossed-line burst has no picture at all");
            Assert.AreEqual(0x2000, effects.TurnOf(3), "it turns by the low word of +0x30");
            Assert.AreEqual(0x22F, effects.FillColour(3), "and fills with the high word's palette index");
        }

        [Test]
        public void TheWeaponModelRecordIsAFragmentToo()
        {
            // measured in the live pool while the craft fired: draw=0x5c316 body=0x5d24b pic=0x12e
            // 'FRAG.SHP' half=0 - FUN_0005C2C6 runs the same model path the debris does
            var records = new byte[2 * EntityRecordTable.Stride];
            Write(records, 1, 0x00, 1);
            Write(records, 1, 0x30, 0x12E);
            Write(records, 1, 0x38, 0x5D24B);
            Write(records, 1, 0x3C, (int)RaceEffects.ImpactDrawBody);

            _go = new GameObject("effect test");
            var effects = _go.AddComponent<RaceEffects>();
            effects.LoadRecords(records, 2);

            Assert.IsTrue(effects.IsFragment(1), "the impact model is drawn as a mesh, like debris");
            Assert.IsTrue(effects.IsEffect(1), "so the presenter draws it");
            Assert.IsFalse(effects.IsParticle(1), "and not as a sprite");
            Assert.AreEqual(0x12E, effects.PictureWord(1), "its picture is the .SHP handle");
        }

        [Test]
        public void TheTwoFamiliesReadTheirWordsDifferently()
        {
            // measured: 0x00040240 drew SMKBLK6.SPR; 0x00b50347 drew a burst in palette 0xB5 turned
            // by 0x0347; and a live fragment read 0x110187 for the word 0x187
            byte[] records = Records();
            _go = new GameObject("effect test");
            var effects = _go.AddComponent<RaceEffects>();
            effects.LoadRecords(records, 5);

            Assert.AreEqual(0x4F, effects.SpriteHandle(2));
            Assert.AreEqual(0x5E, effects.FillColour(4));
            Assert.AreEqual(0x1BB3, effects.TurnOf(4));

            Write(records, 1, 0x30, 0x110187);
            effects.LoadRecords(records, 5);
            Assert.AreEqual(0x187, effects.PictureWord(1), "the fragment handle is the word");
        }

        [Test]
        public void TheSquareIsTwiceTheHalfSizeAcross()
        {
            // FUN_00019ACC builds a camera-space square at +/-r, the same call the pickups make
            Assert.AreEqual(2f * 7320f / 65536f, RaceEffects.SideOf(0x1C98), 1e-6f);
            Assert.AreEqual(RacePickups.SideOf(0x1C98), RaceEffects.SideOf(0x1C98), 0f);
        }

        [Test]
        public void TheAngleWordIsAQuarterTurnAtFourThousand()
        {
            Assert.AreEqual(90f, RaceEffects.SpriteAngleOf(0x4000), 1e-4f);
            Assert.AreEqual(45f, RaceEffects.SpriteAngleOf(0x2000), 1e-4f);
            Assert.AreEqual(0f, RaceEffects.SpriteAngleOf(0), 0f);
        }

        [Test]
        public void TheBurstCrossTurnsPositiveAboutTheViewAxis()
        {
            // FUN_00028253: endpoints (sin, cos) and (cos, -sin) in screen x-right/y-down.
            // In Unity camera-local (x-right, y-up) that is +angle about local +Z.
            Quaternion identity = RaceEffects.BurstRotation(Quaternion.identity, 0);
            Assert.AreEqual(0f, Quaternion.Angle(Quaternion.identity, identity), 1e-4f);

            Quaternion quarter = RaceEffects.BurstRotation(Quaternion.identity, 0x4000);
            Vector3 vertical = quarter * Vector3.up;
            Vector3 horizontal = quarter * Vector3.right;
            Assert.AreEqual(-1f, vertical.x, 1e-4f);
            Assert.AreEqual(0f, vertical.y, 1e-4f);
            Assert.AreEqual(0f, horizontal.x, 1e-4f);
            Assert.AreEqual(1f, horizontal.y, 1e-4f);

            Quaternion facing = Quaternion.Euler(10f, 20f, 30f);
            Vector3 turned = RaceEffects.BurstRotation(facing, 0x2000) * Vector3.up;
            Vector3 expected = facing * (Quaternion.Euler(0f, 0f, 45f) * Vector3.up);
            Assert.AreEqual(0f, Vector3.Distance(turned, expected), 1e-4f);
        }

        [Test]
        public void AFragmentsRotationIsItsOwnAttitude()
        {
            RaceEffects effects = Presenter();

            // the identity basis a spawn dump carries: 0x4000,0,0 / 0,0x4000,0 / 0,0,0x4000
            Assert.AreEqual(Quaternion.identity, effects.RotationOf(1));

            Vector3 position = effects.PositionOf(1);
            Assert.AreEqual(4554752f / 65536f, position.x, 1e-4f);
            Assert.AreEqual(1094451f / 65536f, position.y, 1e-4f);
            Assert.AreEqual(3440640f / 65536f, position.z, 1e-4f);
        }

        /// <summary>
        /// A row of the original's view, and the impact plate measured against it.  `R3FRG50.SHP`'s
        /// header bounds are 0x13D x 0x281 pool words (`docs/formats/shp.md` +0x20..+0x34, exponent 0),
        /// so its mesh is 0x281 / 64 = 10.0 local units across - a fragment of a craft, not a craft.
        /// </summary>
        [Test]
        public void TheImpactPlateKeepsOneRowOfTheOriginalView()
        {
            const float plate = 0x281 / 64f;                 // 10.0 local units, R3FRG50.SHP
            const float fov = 68f;                           // the race camera (20_Race.unity)
            float craftScale = RaceSession.CraftScale;       // 1/1024: the plate's measured world size

            // one row at two world units: 2 * 2 * tan(34 deg) / 200
            float row = RaceEffects.RowSize(2f, fov);
            Assert.AreEqual(0.0135f, row, 1e-4f);

            // 10 * 1/1024 = 0.00977 world units, which is less than a row: the presenter lifts it to
            // exactly one row so the burst survives a high-resolution rasteriser
            Assert.Less(plate * craftScale, row, "the plate is smaller than one original row at 2 units");
            float scale = RaceEffects.FragmentScale(craftScale, plate, 2f, fov);
            Assert.AreEqual(row / plate, scale, 1e-6f, "the plate is drawn one row across");
            Assert.AreEqual(row, plate * scale, 1e-6f);

            // held right in front of the camera it is already bigger than a row - untouched
            Assert.AreEqual(craftScale, RaceEffects.FragmentScale(craftScale, plate, 0.5f, fov), 0f);
            Assert.Greater(plate * craftScale, RaceEffects.RowSize(0.5f, fov));

            // and nothing degenerate moves it
            Assert.AreEqual(craftScale, RaceEffects.FragmentScale(craftScale, 0f, 2f, fov), 0f);
            Assert.AreEqual(craftScale, RaceEffects.FragmentScale(craftScale, plate, 0f, fov), 0f);
            Assert.AreEqual(craftScale, RaceEffects.FragmentScale(craftScale, plate, 2f, 0f), 0f);
            Assert.AreEqual(0f, RaceEffects.Extent(null), 0f);
        }

        /// <summary>
        /// The same floor for the sprite primitives.  `FUN_0004FD93` bursts 32 `SPARK` particles with
        /// half-size `0x3D0` (0.0298 world units across = 2 * 0x3D0 / 65536), and the sprite squares an
        /// effect record carries measure `0x200`..`0x3b0`; the impact fires them at `0x50A64` together
        /// with `FUN_0004FF2E`'s smoke and a `FUN_0004F3A0(6)` debris batch.
        /// </summary>
        [Test]
        public void TheImpactSparkKeepsOneRowOfTheOriginalView()
        {
            const float fov = 68f;
            float spark = RaceEffects.SideOf(0x3D0);          // 0.0298 world units across
            float small = RaceEffects.SideOf(0x200);          // 0.0156, the smallest measured square
            float row2 = RaceEffects.RowSize(2f, fov);

            Assert.AreEqual(0.0298f, spark, 1e-4f);
            Assert.AreEqual(spark, RaceEffects.SizeFloor(spark, 2f, fov), 1e-5f, "bigger than a row: kept");
            Assert.Greater(small, row2, "0x200 is still bigger than a row at two units");
            // at five units a row is 0.0337 world units, so the smallest square is lifted to it
            float row5 = RaceEffects.RowSize(5f, fov);
            Assert.Less(small, row5);
            Assert.AreEqual(row5, RaceEffects.SizeFloor(small, 5f, fov), 1e-6f, "smaller: lifted to a row");

            // close up everything is already bigger than a row, so nothing grows
            Assert.AreEqual(small, RaceEffects.SizeFloor(small, 0.5f, fov), 0f);

            // and the degenerate inputs leave the size alone
            Assert.AreEqual(small, RaceEffects.SizeFloor(small, 0f, fov), 0f);
            Assert.AreEqual(0f, RaceEffects.SizeFloor(0f, 2f, fov), 0f);
            Assert.AreEqual(small, RaceEffects.SizeFloor(small, 2f, 0f), 0f);
        }

        [Test]
        public void TheNamesInTheDirectoryAreReadBackAsText()
        {
            // the measured in-memory directory entries (poll 67 108 864 of the ten-car race)
            Assert.AreEqual("R1FRG50.SHP", GameResourceTable.Text(AsciiZ("R1FRG50.SHP")));
            Assert.AreEqual("EXPL1.SPR", GameResourceTable.Text(AsciiZ("EXPL1.SPR")));
            Assert.AreEqual("BONUS0.SPR", GameResourceTable.Text(AsciiZ("BONUS0.SPR")));
            Assert.IsNull(GameResourceTable.Text(null), "no bytes, no name");
            Assert.IsNull(GameResourceTable.Text(AsciiZ("SHORT")), "a name without an extension is not one");
        }

        static byte[] AsciiZ(string text)
        {
            var bytes = new byte[text.Length + 1];
            for (int i = 0; i < text.Length; i++) bytes[i] = (byte)text[i];
            return bytes;
        }
    }
}
