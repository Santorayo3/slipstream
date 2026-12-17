// The garage's item tables (docs/formats/garage.md): the weapon records at image 0x5D612 and the
// turbo records at 0x5BD46, transcribed in table order - the order the garage's grids draw them in.
using System.Linq;
using NUnit.Framework;
using Slipstream.Game;
using Slipstream.Sim;

namespace Slipstream.Tests
{
    public class GarageTests
    {
        [Test]
        public void TheTwelveWeaponsAreTheNameTableInOrder()
        {
            Assert.AreEqual(0x5D612u, Garage.WeaponTable);
            Assert.AreEqual(0x38, Garage.WeaponRecordBytes);
            CollectionAssert.AreEqual(
                new[]
                {
                    "Blaster", "Disrupter", "Frag", "Super Frag", "Seeker", "Super Seeker",
                    "Ambler", "Scrambler", "Hyper Neuro", "Smoker", "Bomber", "Mini Mines",
                },
                Enumerable.Range(0, Garage.Weapons.Length).Select(Garage.WeaponName).ToArray());
        }

        [Test]
        public void FragCostsFiveFiftyInTheSecondPod()
        {
            // the reference frame shows $550 on Frag with CASH: $750 - the middle price
            var frag = Garage.Weapons[2];
            Assert.AreEqual("Frag", frag.Name);
            Assert.AreEqual(500, frag.Slot1Price);
            Assert.AreEqual(550, frag.Slot2Price);
            Assert.AreEqual(600, frag.Slot3Price);
            Assert.AreEqual(550, frag.PriceForSlot(1));
            Assert.AreEqual(0, frag.PriceForSlot(7), "past the third pod there is no price");
        }

        [Test]
        public void BlasterIsTheFreeStartingWeapon()
        {
            var blaster = Garage.Weapons[0];
            Assert.AreEqual("Blaster", blaster.Name);
            Assert.AreEqual(0, blaster.Slot1Price);
            Assert.AreEqual(0, blaster.Slot2Price);
            Assert.AreEqual(0, blaster.Slot3Price);
        }

        [Test]
        public void OnlySmokerAndMiniMinesCarryNoSight()
        {
            foreach (var weapon in Garage.Weapons)
            {
                bool expected = weapon.Name != "Smoker" && weapon.Name != "Mini Mines";
                Assert.AreEqual(expected, weapon.SightAngle == 0x145, weapon.Name);
                Assert.IsTrue(weapon.SightAngle == 0 || weapon.SightAngle == 0x145, weapon.Name);
            }
        }

        [Test]
        public void TheFiveTurbosArePricedInRisingOrder()
        {
            Assert.AreEqual(0x5BD46u, Garage.TurboTable);
            CollectionAssert.AreEqual(
                new[] { "Delphine Injection", "Corolis Dynamic", "Dual Derwent", "Cleric Quinn", "Tech Tech 301" },
                Enumerable.Range(0, Garage.Turbos.Length).Select(i => Garage.Turbos[i].Name).ToArray());
            CollectionAssert.AreEqual(new[] { 480, 720, 960, 1450, 2010 },
                                      Enumerable.Range(0, Garage.Turbos.Length).Select(i => Garage.Turbos[i].Price).ToArray());

            // the thrust rises with the price and the duration falls
            for (int i = 1; i < Garage.Turbos.Length; i++)
            {
                Assert.Greater(Garage.Turbos[i].Factor, Garage.Turbos[i - 1].Factor, "factor " + i);
                Assert.Less(Garage.Turbos[i].Duration, Garage.Turbos[i - 1].Duration, "duration " + i);
            }
        }

        [Test]
        public void TheFirstTurboIsTheOneTheReferenceFrameShowsFitted()
        {
            Assert.AreEqual(0, Garage.TurboIndex("Delphine Injection"));
            Assert.AreEqual(-1, Garage.TurboIndex("No Such Turbo"));
        }

        [Test]
        public void ACostIsGreenWhenTheCashCoversIt()
        {
            Assert.IsTrue(Garage.CanAfford(750, 550), "the reference frame: $550 against CASH: $750");
            Assert.IsTrue(Garage.CanAfford(750, 750), "exactly enough is enough");
            Assert.IsFalse(Garage.CanAfford(750, 800));
            Assert.IsFalse(Garage.CanAfford(0, 1));
        }

        [Test]
        public void TheRaceConfigCarriesTheGaragesLoadout()
        {
            // the original garage writes the loadout into the player's driver record; the
            // config handed to the race must keep all of it (docs/formats/garage.md)
            var loadout = new RaceLoadout(2, 3, 7, 6, 3, 5, 200);
            Assert.IsTrue(loadout.Supplied);
            Assert.AreEqual(2, loadout.LeftWeapon);
            Assert.AreEqual(3, loadout.LeftAmmo);
            Assert.AreEqual(7, loadout.RightWeapon);
            Assert.AreEqual(6, loadout.RightAmmo);
            Assert.AreEqual(3, loadout.Turbo);
            Assert.AreEqual(5, loadout.Systems);
            Assert.AreEqual(200, loadout.Cash);

            var race = RaceConfig.Track(RaceBootMode.SingleRace, 6, loadout);
            Assert.IsTrue(race.Loadout.Supplied, "the config carried the loadout");
            Assert.AreEqual(5, race.Loadout.Systems);
            Assert.IsFalse(RaceConfig.Track(RaceBootMode.SingleRace, 6).Loadout.Supplied,
                           "a race without a loadout leaves the fixture's record alone");
        }
    }
}
