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

        static int ClampLanguage(int language) => language < 0 ? 0 : language > 2 ? 2 : language;

        /// <summary>
        /// The manual's action for each weapon (res/game/Manual.PDF, "Weapons Info"), condensed for
        /// the garage tooltip in English, French and German. The round counts are the records' +0x1C
        /// and the missing sights are the records' zero +0x2C (Smoker, Mini Mines). GARWEAP covers
        /// only 32..122, so the translations use ASCII letters (no accents/umlauts).
        /// </summary>
        static readonly string[][] WeaponDescriptions =
        {
            new[]
            {
                "BLASTER: standard free cannon. 1% engine and control damage; briefly slows " +
                "the target. Double effect on Hard.",
                "DISRUPTER: reverses the target's steering controls. 1% engine and control " +
                "damage. 8 rounds.",
                "FRAG: explosive missile. 2% engine damage and 15% control damage. 3 rounds.",
                "SUPER FRAG: more accurate seeker than Frag. 4% engine damage and 25% control " +
                "damage. 3 rounds.",
                "SEEKER: guided missile. 15% engine damage and 2% control damage. 3 rounds.",
                "SUPER SEEKER: more accurate seeker. 25% engine damage and 4% control damage. " +
                "4 rounds.",
                "AMBLER: cuts the target's engines briefly. 1% engine and control damage. 3 rounds.",
                "SCRAMBLER: guided missile that tracks around corners. 25% engine and control " +
                "damage. 3 rounds.",
                "HYPER NEURO: makes the target's steering hyper-sensitive. 1% engine and " +
                "control damage. 3 rounds.",
                "SMOKER: throws a smoke screen behind you - useful in tunnels. 3 rounds. " +
                "No aim sight.",
                "BOMBER: jams the target's accelerator on full. 1% engine and control damage. " +
                "3 rounds.",
                "MINI MINES: drops hovering air-mines. 10% engine and control damage. 8 rounds. " +
                "No aim sight.",
            },
            new[]
            {
                "BLASTER: blaster standard inclus. 1% degats moteur et commandes; ralentit " +
                "la cible. Effet double en mode Dur.",
                "DISRUPTER: inverse les commandes du joystick de la cible. 1% degats moteur " +
                "et commandes. 8 munitions.",
                "FRAG: missile explosif. 2% degats moteur et 15% degats commandes. 3 munitions.",
                "SUPER FRAG: plus precis que le Frag. 4% degats moteur et 25% degats commandes. " +
                "3 munitions.",
                "SEEKER: missile guide. 15% degats moteur et 2% degats commandes. 3 munitions.",
                "SUPER SEEKER: plus precis que le Seeker. 25% degats moteur et 4% degats " +
                "commandes. 4 munitions.",
                "AMBLER: bloque brievement le moteur de la cible. 1% degats moteur et " +
                "commandes. 3 munitions.",
                "SCRAMBLER: missile guide qui suit la cible dans les virages. 25% degats " +
                "moteur et commandes. 3 munitions.",
                "HYPER NEURO: rend la direction de la cible hyper-sensible. 1% degats moteur " +
                "et commandes. 3 munitions.",
                "SMOKER: cree un ecran de fumee derriere vous - utile en tunnel. 3 munitions. " +
                "Sans viseur.",
                "BOMBER: bloque l'accelerateur de la cible a fond. 1% degats moteur et " +
                "commandes. 3 munitions.",
                "MINI MINES: mines aeriennes flottantes. 10% degats moteur et commandes. " +
                "8 munitions. Sans viseur.",
            },
            new[]
            {
                "BLASTER: kostenlose Standardkanone. 1% Motor- und Steuerungsschaden; bremst " +
                "das Ziel kurz. Doppelte Wirkung auf Schwer.",
                "DISRUPTER: kehrt die Steuerung des Ziels um. 1% Motor- und " +
                "Steuerungsschaden. 8 Schuss.",
                "FRAG: Explosivrakete. 2% Motor- und 15% Steuerungsschaden. 3 Schuss.",
                "SUPER FRAG: genauer als Frag. 4% Motor- und 25% Steuerungsschaden. 3 Schuss.",
                "SEEKER: Lenkrakete. 15% Motor- und 2% Steuerungsschaden. 3 Schuss.",
                "SUPER SEEKER: genauer als Seeker. 25% Motor- und 4% Steuerungsschaden. 4 Schuss.",
                "AMBLER: stoppt den Motor des Ziels kurz. 1% Motor- und Steuerungsschaden. 3 Schuss.",
                "SCRAMBLER: Lenkrakete, folgt dem Ziel um Kurven. 25% Motor- und " +
                "Steuerungsschaden. 3 Schuss.",
                "HYPER NEURO: macht die Steuerung des Ziels hyperempfindlich. 1% Motor- und " +
                "Steuerungsschaden. 3 Schuss.",
                "SMOKER: Nebelwand hinter dem Fahrzeug - gut in Tunneln. 3 Schuss. Kein Visier.",
                "BOMBER: blockiert das Gaspedal des Ziels auf Vollgas. 1% Motor- und " +
                "Steuerungsschaden. 3 Schuss.",
                "MINI MINES: schwebende Luftminen. 10% Motor- und Steuerungsschaden. 8 Schuss. " +
                "Kein Visier.",
            },
        };

        public static string WeaponDescription(int id, int language = 0) =>
            id >= 0 && id < WeaponDescriptions[0].Length
                ? WeaponDescriptions[ClampLanguage(language)][id]
                : null;

        /// <summary>
        /// The turbo table's boost, as the manual's "Turbo Info" gives it: the record's +0x1C factor
        /// is the performance increase (0x4666 = +10%, ...) and +0x20 is the duration decay (0x1000
        /// = 4 s).
        /// </summary>
        static readonly string[][] TurboDescriptions =
        {
            new[]
            {
                "DELPHINE INJECTION: turbo thrust +10% for 4 seconds.",
                "COROLIS DYNAMIC: turbo thrust +15% for 5 seconds.",
                "DUAL DERWENT: turbo thrust +20% for 6 seconds.",
                "CLERIC QUINN: turbo thrust +25% for 8 seconds.",
                "TECH TECH 301: turbo thrust +30% for 16 seconds.",
            },
            new[]
            {
                "DELPHINE INJECTION: poussee turbo +10% pendant 4 secondes.",
                "COROLIS DYNAMIC: poussee turbo +15% pendant 5 secondes.",
                "DUAL DERWENT: poussee turbo +20% pendant 6 secondes.",
                "CLERIC QUINN: poussee turbo +25% pendant 8 secondes.",
                "TECH TECH 301: poussee turbo +30% pendant 16 secondes.",
            },
            new[]
            {
                "DELPHINE INJECTION: Turbo-Schub +10% fuer 4 Sekunden.",
                "COROLIS DYNAMIC: Turbo-Schub +15% fuer 5 Sekunden.",
                "DUAL DERWENT: Turbo-Schub +20% fuer 6 Sekunden.",
                "CLERIC QUINN: Turbo-Schub +25% fuer 8 Sekunden.",
                "TECH TECH 301: Turbo-Schub +30% fuer 16 Sekunden.",
            },
        };

        public static string TurboDescription(int index, int language = 0) =>
            index >= 0 && index < TurboDescriptions[0].Length
                ? TurboDescriptions[ClampLanguage(language)][index]
                : null;

        /// <summary>The three targeting systems' effects: the manual's descriptions and the mask bits at +0x46.</summary>
        static readonly string[][] SystemDescriptions =
        {
            new[]
            {
                "CHARGER: faster weapon recharge - fire again sooner.",
                "TARGETTER: doubles your aiming cone, making targets easier to hit.",
                "LOADER: doubles the rounds your weapons carry when bought (max 9).",
            },
            new[]
            {
                "CHARGER: recharge d'arme plus rapide - tirez plus vite.",
                "TARGETTER: double le cone de visee, cibles plus faciles a toucher.",
                "LOADER: double les munitions des armes achetees (max 9).",
            },
            new[]
            {
                "CHARGER: schnellere Waffenaufladung - schneller feuern.",
                "TARGETTER: verdoppelt den Zielkegel, Ziele leichter treffen.",
                "LOADER: verdoppelt die Munition gekaufter Waffen (max 9).",
            },
        };

        public static string SystemDescription(int index, int language = 0) =>
            index >= 0 && index < SystemDescriptions[0].Length
                ? SystemDescriptions[ClampLanguage(language)][index]
                : null;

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
