// The Championship series between races, transcribed from FUN_000557B6's Championship branch
// (docs/formats/results.md section 1.4).
//
// The driver records are the same 0x4E-byte array the race runs on.  What the series carries
// from one round to the next is the subset of words the original keeps across the race setup:
// the ten vehicles and player slots, the AI classes, each driver's cash (+0x04), points (+0x08),
// standing (+0x0A) and start-grid rank (+0x24).  After the results screen the points step
// FUN_000561cf adds the rank's points and prize money to every finished record and reorders the
// standings by points (ties favour the later record, the signed CMP JL does); the game then shows
// the Championship Positions (FUN_0005623e) after rounds 1..N-1 and Final Positions (FUN_00056ff0)
// after the last round.  Continuing to the next round increments [0x543FE] and reverses the grid
// (+0x24 = 0x0B - rank), then runs the round's track introduction, preview, report, garage and
// race again.
using System;

namespace Slipstream.Sim
{
    /// <summary>The one-player Championship: rounds, points and the field carried between races.</summary>
    public sealed class ChampionshipSeries
    {
        public const int FieldSize = 10;

        /// <summary>The three series lengths at 0x543E4 (indexed by FUN_00049F04's difficulty word).</summary>
        public static readonly int[] SeriesLengths = { 6, 8, 10 };

        /// <summary>[0x492EA] starts at 1 in the shipped image, so a default series is eight rounds.</summary>
        public const int DefaultDifficulty = 1;

        /// <summary>0x556E8: the points by finishing place 1..10 (0 after the sixth).</summary>
        public static readonly int[] PointsByRank = { 10, 6, 4, 3, 2, 1, 0, 0, 0, 0 };

        /// <summary>0x556FC: the prize money by finishing place 1..10.</summary>
        public static readonly int[] PrizeByRank = { 650, 450, 350, 200, 100, 50, 0, 0, 0, 0 };

        /// <summary>
        /// byte[0x54E0F + round] for rounds 1..10: the round-to-track permutation the track list
        /// also uses (round 1 is track 6, Arizona).
        /// </summary>
        public static readonly int[] TrackByRound = { 0, 6, 1, 7, 8, 4, 9, 5, 2, 3, 10 };

        /// <summary>0x55DCC: each record's next grid rank is 0xB - its finishing rank.</summary>
        public const int GridReverseBase = 0x0B;

        /// <summary>One driver's persistent Championship record.</summary>
        [Serializable]
        public sealed class Entry
        {
            /// <summary>+0x00: vehicle type 1..10.</summary>
            public int VehicleType;
            /// <summary>+0x02: 0 player 1, 1 player 2, 2 an AI driver.</summary>
            public int PlayerSlot;
            /// <summary>+0x4A: the AI class 0..3 (3 on the player's record).</summary>
            public int AiClass;
            /// <summary>+0x04: cash carried (+ prize money).</summary>
            public int Cash;
            /// <summary>+0x08: Championship points.</summary>
            public int Points;
            /// <summary>+0x0A: 1-based standing, assigned by the points step.</summary>
            public int Standing;
            /// <summary>
            /// +0x24: at race start the 1-based grid rank; after the race the finishing rank
            /// (the same word the game stores its live rank in).  Its low word is the saved
            /// game slot's +0x0C word.
            /// </summary>
            public int Grid;

            // The rest of the driver record the save format's 0x32-byte compact form carries
            // (FUN_00053DA9 / FUN_00053B17, docs/formats/save-game.md).

            /// <summary>+0x2A: engine damage (record copy 0x0E).</summary>
            public int EngineDamage;
            /// <summary>+0x2E: control damage (record copy 0x12).</summary>
            public int ControlDamage;
            /// <summary>+0x32: left pod weapon id (record copy 0x16).</summary>
            public int LeftWeapon = -1;
            /// <summary>+0x3A: left pod rounds/level (record copy 0x1E).</summary>
            public int LeftAmmo;
            /// <summary>+0x36: right pod weapon id (record copy 0x1A).</summary>
            public int RightWeapon = -1;
            /// <summary>+0x3E: right pod rounds/level (record copy 0x22).</summary>
            public int RightAmmo;
            /// <summary>+0x42: fitted turbo index (record copy 0x26).</summary>
            public int Turbo = -1;
            /// <summary>+0x46: systems mask (record copy 0x2A).</summary>
            public int Systems;
        }

        /// <summary>[0x543FE], 1-based round the series is on.</summary>
        public int Round { get; set; } = 1;

        /// <summary>Index into <see cref="SeriesLengths"/> (FUN_00049F04's value).</summary>
        public int Difficulty { get; set; } = DefaultDifficulty;

        /// <summary>The number of rounds in this series (6, 8 or 10).</summary>
        public int SeriesLength => SeriesLengthForDifficulty(Difficulty);

        /// <summary>The showroom craft zone (1..10), or 0 when the fixture's own craft is kept.</summary>
        public int PlayerVehicle { get; set; }

        /// <summary>The garage's current state for the player (cash is the carried entry's +0x04).</summary>
        public RaceLoadout Loadout { get; set; } = RaceLoadout.None;

        /// <summary>False until a race has been read back: the fixture supplies the initial roster.</summary>
        public bool RosterKnown { get; set; }

        /// <summary>The ten records in the game's array order (the player is record 0).</summary>
        public Entry[] Entries { get; private set; } = NewEntries();

        /// <summary>
        /// The record count word [0x54444] carried by the series: 10 in a full Championship
        /// field, fewer when a loaded file or a test race leaves a shorter table.
        /// </summary>
        public int DriverCount { get; set; } = FieldSize;

        static Entry[] NewEntries()
        {
            var entries = new Entry[FieldSize];
            for (int i = 0; i < entries.Length; i++) entries[i] = new Entry();
            return entries;
        }

        /// <summary>FUN_000557B6's Championship entry: round 1, cash 750, empty loadout.</summary>
        public static ChampionshipSeries NewGame(int playerVehicle, int difficulty = DefaultDifficulty)
        {
            if (playerVehicle < 0 || playerVehicle > 10)
                throw new ArgumentOutOfRangeException(nameof(playerVehicle), "a vehicle is 0..10");
            return new ChampionshipSeries
            {
                Round = 1,
                Difficulty = difficulty,
                PlayerVehicle = playerVehicle,
                Loadout = new RaceLoadout(-1, 0, -1, 0, 0, 0, 750),
                RosterKnown = false,
            };
        }

        /// <summary>
        /// The difficulty word's series length: 0, 1, 2 -> 6, 8, 10 rounds (0x543E4).  Out of
        /// range values clamp to the nearest table entry.
        /// </summary>
        public static int SeriesLengthForDifficulty(int difficulty)
        {
            if (difficulty < 0) difficulty = 0;
            if (difficulty >= SeriesLengths.Length) difficulty = SeriesLengths.Length - 1;
            return SeriesLengths[difficulty];
        }

        /// <summary>The track the round runs on (byte[0x54E0F + round]); 0 outside 1..10.</summary>
        public static int TrackOfRound(int round) =>
            round >= 1 && round < TrackByRound.Length ? TrackByRound[round] : 0;

        /// <summary>True once the current round is the series's last.</summary>
        public bool IsFinalRound => Round >= SeriesLength;

        /// <summary>The track for the current round.</summary>
        public int CurrentTrack => TrackOfRound(Round);

        /// <summary>The player record index (slot +0x02 == 0), or -1.</summary>
        public int PlayerRecord
        {
            get
            {
                if (Entries == null) return -1;
                int count = Math.Min(Math.Max(DriverCount, 0), Entries.Length);
                for (int r = 0; r < count; r++)
                    if (Entries[r] != null && Entries[r].PlayerSlot == 0) return r;
                return -1;
            }
        }

        /// <summary>
        /// The points step FUN_000561cf, run after the results screen's Continue: every finished
        /// record adds the finishing rank's points (+0x08) and prize (+0x04); then the records are
        /// given their 1-based standing (+0x0A) by descending points, the signed compare picking
        /// the later record on a tie.  The finishing rank is kept in <see cref="Entry.Grid"/>
        /// until <see cref="AdvanceRound"/> reverses it.
        /// </summary>
        public void ApplyRaceResult(DriverRecordTable drivers)
        {
            if (drivers == null) throw new ArgumentNullException(nameof(drivers));
            int count = Math.Min((int)drivers.Count, FieldSize);
            if (Entries == null || Entries.Length != FieldSize) Entries = NewEntries();

            for (int r = 0; r < FieldSize; r++)
            {
                if (r >= count)
                {
                    Entries[r].Standing = -1;
                    continue;
                }

                var entry = Entries[r];
                entry.VehicleType = drivers.VehicleType(r);
                entry.PlayerSlot = drivers.PlayerSlot(r);
                entry.AiClass = (int)drivers.AiClass(r);
                entry.Cash = (int)drivers.Cash(r);
                entry.Points = drivers.Points(r);
                entry.Grid = drivers.Rank(r);
                entry.EngineDamage = drivers.EngineDamage(r);
                entry.ControlDamage = drivers.ControlDamage(r);
                entry.LeftWeapon = drivers.WeaponId(r, 1);
                entry.LeftAmmo = drivers.WeaponLevel(r, 1);
                entry.RightWeapon = drivers.WeaponId(r, 2);
                entry.RightAmmo = drivers.WeaponLevel(r, 2);
                entry.Turbo = drivers.TurboIndex(r);
                entry.Systems = (int)drivers.SystemsMask(r);

                int rank = drivers.Rank(r);
                if (drivers.Finished(r) && rank >= 1 && rank <= PointsByRank.Length)
                {
                    entry.Points += PointsByRank[rank - 1];
                    entry.Cash += PrizeByRank[rank - 1];
                }
                entry.Standing = -1;
            }
            DriverCount = count;
            RosterKnown = count == FieldSize;

            for (int place = 1; place <= count; place++)
            {
                int best = -1;
                int bestPoints = -1;                    // 0xFFFF as a signed word
                for (int r = 0; r < count; r++)
                {
                    if (Entries[r].Standing != -1) continue;
                    if (Entries[r].Points >= bestPoints)   // the signed CMP/JL picks the later on a tie
                    {
                        bestPoints = Entries[r].Points;
                        best = r;
                    }
                }
                if (best < 0) break;
                Entries[best].Standing = place;
            }

            int player = PlayerRecord;
            if (player >= 0)
            {
                var p = Entries[player];
                Loadout = new RaceLoadout(
                    drivers.WeaponId(player, 1), drivers.WeaponId(player, 1) >= 0 ? drivers.WeaponLevel(player, 1) : 0,
                    drivers.WeaponId(player, 2), drivers.WeaponId(player, 2) >= 0 ? drivers.WeaponLevel(player, 2) : 0,
                    drivers.TurboIndex(player), (int)drivers.SystemsMask(player), p.Cash);
                PlayerVehicle = p.VehicleType;
            }
        }

        /// <summary>
        /// 0x55DAD..0x55DD7: next round and the reversed grid (+0x24 = 0x0B - finishing rank).
        /// The standing order (+0x0A) and points stay; the next race's setup resets the per-race
        /// fields in the machine fixture.
        /// </summary>
        public void AdvanceRound()
        {
            Round++;
            if (Entries == null) return;
            int count = Math.Min(Math.Max(DriverCount, 0), Entries.Length);
            for (int r = 0; r < count; r++)
            {
                if (Entries[r] == null) continue;
                Entries[r].Grid = GridReverseBase - Entries[r].Grid;
            }
        }

        /// <summary>The rows the positions screens draw: one per standing place 1..count.</summary>
        public sealed class StandingRow
        {
            public int Place;
            public int Record;
            public int VehicleType;
            public int PlayerSlot;
            public string Name;
            public int Points;
            public bool Ai => PlayerSlot == 2;
        }

        /// <summary>
        /// FUN_0005623e / FUN_00056ff0's row scan: for each 1-based place, the record whose
        /// +0x0A equals it.  A place no record claims is omitted (the original's scan would run
        /// on; a complete field always claims every place).
        /// </summary>
        public System.Collections.Generic.List<StandingRow> Standings()
        {
            var rows = new System.Collections.Generic.List<StandingRow>();
            if (Entries == null) return rows;
            int count = Math.Min(Math.Min(Math.Max(DriverCount, 0), Entries.Length), FieldSize);
            for (int place = 1; place <= count; place++)
            {
                int found = -1;
                for (int r = 0; r < count; r++)
                {
                    if (Entries[r] != null && Entries[r].Standing == place) { found = r; break; }
                }
                if (found < 0) continue;
                var e = Entries[found];
                rows.Add(new StandingRow
                {
                    Place = place,
                    Record = found,
                    VehicleType = e.VehicleType,
                    PlayerSlot = e.PlayerSlot,
                    Name = StandingName(e.VehicleType),
                    Points = e.Points,
                });
            }
            return rows;
        }

        /// <summary>The racer names at 0x54E94, indexed by vehicle type 1..10.</summary>
        public static readonly string[] RacerNames =
        {
            "Charles Edward-Royce", "Rysho", "Horst", "Victoria Venice", "The Shaman",
            "Slayed", "Cobra", "Isis the Crisis", "Kin and Gin Matsu", "Ted 'Malibu' Beech",
        };

        public static string StandingName(int vehicleType) =>
            vehicleType >= 1 && vehicleType <= RacerNames.Length ? RacerNames[vehicleType - 1] : "";
    }
}
