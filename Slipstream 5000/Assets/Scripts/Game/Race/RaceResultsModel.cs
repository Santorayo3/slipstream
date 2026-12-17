// The results screen's data, read off FUN_0005A820 and its helpers (docs/formats/results.md).
//
// The screen itself takes the driver records and nothing else: for each finishing place it finds
// the record whose rank word (+0x24) is that place and draws three things - the place as "%d."
// at x = 20, the racer's name at x = 40 and the total time at x = 240, one row every 13 pixels
// from y = 40.  The name is not on the record: the record carries the vehicle type word (+0x00)
// and the name is the pointer table at 0x54E98 (index = the type, 1..10).  An AI driver
// (+0x02 == 2) is drawn in RESULTSB.FNT, the two human players in RESULTSA.FNT.
//
// The time is the original's clock buffer: FUN_00017DB4 fills "HH:MM:SS:hh", the screen replaces
// the minutes' and seconds' colon with ' and " and prints from buffer+3, so the hours are dropped
// and minutes and hundredths are shown as two digits: 00'48"00.
//
// The announcement (only for a one-player race) takes its line from comment bank 1 (0x5231C,
// twelve records named EM28a, EM28c, EM28e, EM29..EM37): rank 1 is EM28a or EM28c chosen at
// random (FUN_000242C0(2)), every other rank is the table at 0x5ACBC - rank + 1, i.e. rank 2 is
// EM29 and rank 10 is EM37.  The same choice picks WIN.HMP (top three) or LOSE.HMP.
using System.Collections.Generic;
using Slipstream.Sim;

namespace Slipstream.Game
{
    public static class RaceResultsModel
    {
        /// <summary>The screen's string table: RACERES.ST&lt;lang&gt; (tags TIT0..TIT9, BUT1, BUT2).</summary>
        public const string TableStem = "raceres";

        /// <summary>The two buttons' tags: Replay and Continue (0x5ad18).</summary>
        public static readonly string[] ButtonTags = { "BUT1", "BUT2" };

        public static readonly string[] FallbackButtons = { "Replay", "Continue" };

        /// <summary>0x5ad16: the hit table - count 2, inclusive (x1, y1, x2, y2).</summary>
        public static readonly int[][] ButtonRects =
        {
            new[] { 40, 175, 127, 191 },       // Replay
            new[] { 190, 175, 277, 191 },      // Continue
        };

        /// <summary>The title's box: (59,10)-(258,26), tag "TIT" + (track id - 1).</summary>
        public static readonly int[] TitleRect = { 59, 10, 258, 26 };

        /// <summary>The ten track labels the title's tag selects (TIT0 = Chicago ... TIT9 = New York).</summary>
        public static readonly string[] TrackTitles =
        {
            "Chicago", "Hawaii", "Tokyo", "Norway", "France",
            "Arizona", "Amazon", "London", "Egypt", "New York",
        };

        /// <summary>Where the rows start and how far apart they are (0x5aac2, 0x5ab12).</summary>
        public const int RowTop = 40;
        public const int RowStep = 13;

        /// <summary>The three columns (FUN_0005abf6: rank CX = 0x14, name CX = 0x28, time CX = 0xF0).</summary>
        public const int RankColumn = 20;
        public const int NameColumn = 40;
        public const int TimeColumn = 240;

        /// <summary>0x54E98: the racer's name, by vehicle type (1..10).</summary>
        public static readonly string[] RacerNames =
        {
            "Charles Edward-Royce", "Rysho", "Horst", "Victoria Venice", "The Shaman",
            "Slayed", "Cobra", "Isis the Crisis", "Kin and Gin Matsu", "Ted 'Malibu' Beech",
        };

        /// <summary>PlayerSlot value that selects RESULTSB.FNT (word[+0x02] == 2, i.e. an AI driver).</summary>
        public const int AiSlot = 2;

        /// <summary>The racer's name for a vehicle type word (1..10); empty for anything else.</summary>
        public static string RacerName(int vehicleType) =>
            vehicleType >= 1 && vehicleType <= RacerNames.Length ? RacerNames[vehicleType - 1] : "";

        /// <summary>
        /// FUN_00017DB4 + 0x5ac40: "HH:MM:SS:hh" with the two colons replaced by ' and ", printed
        /// from the minutes: 01'48"98 for 108 980 ms.
        /// </summary>
        public static string FormatClock(uint milliseconds)
        {
            uint hours = milliseconds / 3600000u;
            uint rest = milliseconds - hours * 3600000u;
            uint minutes = rest / 60000u;
            uint seconds = (rest / 1000u) % 60u;
            uint hundredths = (rest % 1000u) / 10u;
            return minutes.ToString("00") + "'" + seconds.ToString("00") + "\"" + hundredths.ToString("00");
        }

        /// <summary>0x5ac86: the rank template "%d." with the rank word as its argument.</summary>
        public static string RankLabel(int rank) => rank + ".";

        /// <summary>One row of the table: one finishing place.</summary>
        public sealed class Row
        {
            public int Rank;
            public int Record;
            public int Slot;              // the record's +0x02: 0/1 human, 2 AI
            public int VehicleType;       // the record's +0x00
            public string Name;
            public string Time;
            public bool Finished;

            /// <summary>True when the row is drawn in RESULTSB.FNT (the AI font).</summary>
            public bool Ai => Slot == AiSlot;
        }

        /// <summary>
        /// The table FUN_0005A820 draws: one row per finishing place 1..count, taking the record
        /// whose rank word (+0x24) is that place.  A place no record claims draws nothing (the
        /// original would print whatever record its scan stopped on - a record always claims one).
        /// </summary>
        public static List<Row> Rows(DriverRecordTable drivers)
        {
            var rows = new List<Row>();
            if (drivers == null) return rows;

            int count = drivers.Count;
            if (count > DriverRecordTable.MaxRecords) count = DriverRecordTable.MaxRecords;
            for (int rank = 1; rank <= count; rank++)
            {
                int found = -1;
                for (int r = 0; r < count; r++)
                {
                    if (drivers.Rank(r) == rank) { found = r; break; }
                }
                if (found < 0) continue;

                bool finished = drivers.Finished(found);
                rows.Add(new Row
                {
                    Rank = rank,
                    Record = found,
                    Slot = drivers.PlayerSlot(found),
                    VehicleType = drivers.VehicleType(found),
                    Name = RacerName(drivers.VehicleType(found)),
                    Time = finished ? FormatClock(drivers.TotalMs(found)) : RetiredTime(drivers, found),
                    Finished = finished,
                });
            }
            return rows;
        }

        /// <summary>
        /// The row of a record that is not marked finished.  The original's format string is
        /// "%ldms" (0x5ac90) with the same argument pointer as the rank above, so it prints the
        /// rank word and the resource handle packed beside it - a quirk that is unreachable in play
        /// because FUN_0005A461 marks every remaining record finished (docs/formats/results.md).
        /// The port shows the word the original would have printed for an honest, readable gap.
        /// </summary>
        static string RetiredTime(DriverRecordTable drivers, int record) =>
            drivers.TotalMs(record) + "ms";

        /// <summary>The title's string-table tag: "TIT" + (track id - 1), 0x5449542F + track id.</summary>
        public static string TitleTag(int trackId) =>
            "TIT" + (trackId >= 1 && trackId <= TrackTitles.Length ? (trackId - 1).ToString() : "0");

        /// <summary>The title when the string table cannot be read: "Race Results - Arizona".</summary>
        public static string TitleFallback(int trackId)
        {
            string name = trackId >= 1 && trackId <= TrackTitles.Length ? TrackTitles[trackId - 1] : "";
            return name.Length > 0 ? "Race Results - " + name : "Race Results";
        }

        // ---------------------------------------------------------------- the announcement

        /// <summary>
        /// Comment bank 1 (0x5231C): the twelve lines the results screen selects from, in the
        /// bank's own order (records at 0x52320, stride 0x1C).
        /// </summary>
        public static readonly string[] AnnounceSamples =
        {
            "em28a.smp", "em28c.smp", "em28e.smp", "em29.smp", "em30.smp", "em31.smp",
            "em32.smp", "em33.smp", "em34.smp", "em35.smp", "em36.smp", "em37.smp",
        };

        /// <summary>
        /// The line the screen announces for a finishing place: the winner gets EM28a or EM28c
        /// (FUN_000242C0(2) picks), every other place goes through the table at 0x5ACBC, which
        /// holds rank + 1 - rank 2 is EM29 and rank 10 is EM37.  -1 for a place the screen has no
        /// line for.
        /// </summary>
        public static int AnnounceId(int rank, int random01)
        {
            if (rank == 1) return random01 & 1;
            // the table at 0x5ACBC runs from rank 2 (EM29) to rank 10 (EM37): the last id is 11
            if (rank >= 2 && rank <= AnnounceSamples.Length - 2) return rank + 1;
            return -1;
        }

        /// <summary>The bank-1 sample id for an announcement id, or null.</summary>
        public static string AnnounceSample(int id) =>
            id >= 0 && id < AnnounceSamples.Length ? AnnounceSamples[id] : null;

        /// <summary>0x5ac56 / 0x5ac5e: WIN.HMP when the player finished in the top three, else LOSE.HMP.</summary>
        public static string MusicFor(bool playerOnPodium) => playerOnPodium ? "win.hmp" : "lose.hmp";

        /// <summary>The player's finishing place: the rank word of the record whose slot is 0, or 0.</summary>
        public static int PlayerRank(DriverRecordTable drivers)
        {
            if (drivers == null) return 0;
            int record = drivers.FindPlayerRecord(1);
            return record >= 0 ? drivers.Rank(record) : 0;
        }
    }
}

