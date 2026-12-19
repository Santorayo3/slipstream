// The garage's item tables - the loadout screen's content, transcribed from the game image
// (docs/formats/garage.md).  These are *content*, like the track names in TrackSelect: the original
// keeps them in its own data segment and the port cannot read them from the user's `res/game`
// archive, so every field is written down here with the address it came from.
using System.Collections.Generic;

namespace Slipstream.Game
{
    /// <summary>The garage's items: the weapons its pods take and the turbos it sells.</summary>
    public static class Garage
    {
        /// <summary>0x5D612: the weapon table - 12 records of 0x38 bytes, indexed by weapon id.</summary>
        public const uint WeaponTable = 0x5D612;

        /// <summary>0x38: the stride the cockpit's own name lookup multiplies by (FUN_0005C00F).</summary>
        public const int WeaponRecordBytes = 0x38;

        /// <summary>0x5BD46: the turbo table - five records, each a name then three dwords.</summary>
        public const uint TurboTable = 0x5BD46;

        /// <summary>One weapon record: the name at +0x00, a price per pod slot, the sight half-angle.</summary>
        public readonly struct Weapon
        {
            public Weapon(string name, int slot1, int slot2, int slot3, int sightAngle, int ammo)
            {
                Name = name;
                Slot1Price = slot1;
                Slot2Price = slot2;
                Slot3Price = slot3;
                SightAngle = sightAngle;
                Ammo = ammo;
            }

            public readonly string Name;

            /// <summary>+0x10, +0x14, +0x18: what the weapon costs at difficulty 0, 1 and 2.
            /// The garage's hover overlay and purchase both call FUN_0005C06D, whose FUN_00049F04
            /// resolves [0x47234] = -1 (0x4CD71) through the configured [0x492EA]; the shipped
            /// image's difficulty 1 shows and charges the middle price (`+0x14`), which is the
            /// reference frame's `$550` on Frag with cash `$750`.</summary>
            public readonly int Slot1Price;
            public readonly int Slot2Price;
            public readonly int Slot3Price;

            /// <summary>+0x2C: the sight half-angle in the game's 16-bit units - 0x145 on the ten weapons
            /// that draw a sight, 0 on Smoker and Mini Mines (RaceWeapons.HasSight).</summary>
            public readonly int SightAngle;

            /// <summary>
            /// +0x1C: the rounds a purchase puts in the pod.  `FUN_0005C0B3` is the loader the garage
            /// calls (`EBX = [0x5D612 + id*0x38 + 0x1C]`) between taking the cash and writing the pod's
            /// count at +0x3A, doubling the value when the loader system is fitted and capping it at 9
            /// (0x4C067..0x4C07C).  The Blaster's is -1, which is why its pod shows no bracket.
            /// </summary>
            public readonly int Ammo;

            /// <summary>The price of filling <paramref name="slot"/> (0-based, 0..2); 0 outside.</summary>
            public int PriceForSlot(int slot) => slot == 0 ? Slot1Price : slot == 1 ? Slot2Price : slot == 2 ? Slot3Price : 0;
        }

        /// <summary>One turbo record: a name then its price, its 16.16 factor and a duration word.</summary>
        public readonly struct Turbo
        {
            public Turbo(string name, int price, int factor, int duration)
            {
                Name = name;
                Price = price;
                Factor = factor;
                Duration = duration;
            }

            public readonly string Name;

            /// <summary>The dword after the name: the price the garage charges.</summary>
            public readonly int Price;

            /// <summary>The next dword, 1/16384: 0x4666, 0x4999, 0x4CCC, 0x5000, 0x5333 - the thrust
            /// the turbo adds, rising with the price.</summary>
            public readonly int Factor;

            /// <summary>The last dword: 0x1000, 0xC00, 0xA00, 0x800, 0x400 - falling as the thrust
            /// rises, i.e. the shortest-lived turbo is the strongest.</summary>
            public readonly int Duration;
        }

        /// <summary>
        /// The twelve weapons in table order - the order the garage's grid draws them in.  Blaster's
        /// three prices are 0: it is the pod's free starting weapon.
        /// </summary>
        public static readonly Weapon[] Weapons =
        {
            new Weapon("Blaster", 0, 0, 0, 0x145, -1),
            new Weapon("Disrupter", 800, 850, 900, 0x145, 8),
            new Weapon("Frag", 500, 550, 600, 0x145, 3),
            new Weapon("Super Frag", 750, 800, 850, 0x145, 3),
            new Weapon("Seeker", 650, 700, 750, 0x145, 3),
            new Weapon("Super Seeker", 750, 800, 850, 0x145, 4),
            new Weapon("Ambler", 700, 750, 800, 0x145, 3),
            new Weapon("Scrambler", 900, 950, 1000, 0x145, 3),
            new Weapon("Hyper Neuro", 500, 550, 600, 0x145, 3),
            new Weapon("Smoker", 600, 650, 700, 0, 3),
            new Weapon("Bomber", 650, 700, 750, 0x145, 3),
            new Weapon("Mini Mines", 500, 550, 600, 0, 8),
        };

        /// <summary>The five turbos in table order, which is also the grid's order; the fitted one is
        /// the first on a fresh profile ("TURBO: DELPHINE INJECTION" in the reference frame).</summary>
        public static readonly Turbo[] Turbos =
        {
            new Turbo("Delphine Injection", 480, 0x4666, 0x1000),
            new Turbo("Corolis Dynamic", 720, 0x4999, 0xC00),
            new Turbo("Dual Derwent", 960, 0x4CCC, 0xA00),
            new Turbo("Cleric Quinn", 1450, 0x5000, 0x800),
            new Turbo("Tech Tech 301", 2010, 0x5333, 0x400),
        };

        /// <summary>
        /// The hover overlay's rule: a component's cost is printed green when the driver's cash covers
        /// it and red when it does not (measured - the reference frame shows `$550` in green against
        /// `CASH: $750`, and `$480` in red on a run whose cash had already been spent).
        /// </summary>
        public static bool CanAfford(int cash, int price) => price <= cash;

        /// <summary>The name of a weapon id, or null past the table (the cockpit's lookup does the same).</summary>
        public static string WeaponName(int id) => id >= 0 && id < Weapons.Length ? Weapons[id].Name : null;

        /// <summary>A weapon's record, for the caller that has an id from a driver record.</summary>
        public static bool TryWeapon(int id, out Weapon weapon)
        {
            if (id >= 0 && id < Weapons.Length)
            {
                weapon = Weapons[id];
                return true;
            }

            weapon = default;
            return false;
        }

        /// <summary>
        /// The original's default price slot (Normal = 1): `FUN_0005C06D` indexes the record's price
        /// dwords by `FUN_00049F04`, and the garage sets [0x47234] to -1 on entry (0x4CD71) so that
        /// getter answers [0x492EA], the configured difficulty from the Difficulty panel.  This
        /// constant is the shipped image's starting value, not a fixed price index.
        /// </summary>
        public const int PurchaseSlot = 1;

        /// <summary>
        /// The rounds a pod gets: the record's `+0x1C`, doubled when the **loader** is fitted (bit 2 of
        /// the systems mask at record `+0x46`) and capped at 9 (0x4C067..0x4C07C).  -1 (the Blaster) stays
        /// -1: no bracket is drawn for it.
        /// </summary>
        public static int AmmoFor(int weapon, bool loaderFitted)
        {
            if (weapon < 0 || weapon >= Weapons.Length) return -1;
            int ammo = Weapons[weapon].Ammo;
            if (ammo < 0) return -1;
            if (!loaderFitted) return ammo;
            ammo <<= 1;
            return ammo > 9 ? 9 : ammo;
        }

        /// <summary>The fitted turbo's index in <see cref="Turbos"/>, or -1.</summary>
        public static int TurboIndex(string name)
        {
            for (int i = 0; i < Turbos.Length; i++)
                if (Turbos[i].Name == name) return i;
            return -1;
        }

        /// <summary>
        /// The three systems' prices, the dwords at image 0x4C46A that the systems body indexes by the
        /// hovered cell (`MOV EBX,[EAX*4 + 0x4C46A]`, 0x4C337): charger 300, targetter 500, loader 700.
        /// A system you have already fitted is skipped by the price draw (`BT [0x4C466],EAX`), the
        /// fitted set being one bit per system in that word, which leaves the screen as driver record
        /// +0x46 together with the cash (+0x04).
        /// </summary>
        public const uint SystemPriceTable = 0x4C46A;

        public static readonly int[] SystemPrices = { 300, 500, 700 };
    }
}
