// What the v1 game cannot run without (docs/content-pipeline.md, section 3).  A source that lacks
// one of these is rejected by name; it is never silently skipped, because the game would fail much
// later with a much worse message.
//
// Tier B adds its asset sets (the SHP/SPR/FNT/MAT/PAL/SMP families) when the decoders exist; this
// list is the part the simulation reads today.
using System.Collections.Generic;

namespace Slipstream.Content
{
    public static class ContentRequirements
    {
        /// <summary>The ten track names in the data, in the archive's own spelling.</summary>
        public static readonly string[] TrackNames =
        {
            "CHICAGO", "CAN", "NEWYORK", "AMAZON", "EGYPT", "LONDON", "NORWAY", "HAWAII", "TOKYO", "CAVE",
        };

        /// <summary>
        /// The ten tracks by the game's own id (1..10), in the archive's spelling.  The mapping is the
        /// measured Choose Track permutation (docs/formats/constants.md section 10 - row 1 returns
        /// track 6 and so on) applied to the screen's labels, which differ from the entry names:
        /// the screen shows *Arizona* where the data says CAN, and *France* where it says CAVE.
        /// </summary>
        public static readonly string[] TrackNamesById =
        {
            "CHICAGO", "HAWAII", "TOKYO", "NORWAY", "CAVE", "CAN", "AMAZON", "LONDON", "EGYPT", "NEWYORK",
        };

        /// <summary>The archive name of game track id <paramref name="id"/> (1..10).</summary>
        public static string TrackName(int id)
        {
            if (id < 1 || id > TrackNamesById.Length)
                throw new System.ArgumentOutOfRangeException(nameof(id), "a track id is 1.." + TrackNamesById.Length);
            return TrackNamesById[id - 1];
        }

        /// <summary>The six per-track gameplay files every track must have.</summary>
        public static readonly string[] TrackExtensions = { ".TRD", ".TRC", ".TRK", ".CAM", ".MAT", ".PAL" };

        /// <summary>MATHS.BIN: the sin/asin/atan tables, present only in SLIPCD.RES.</summary>
        public static readonly ContentId MathsBin = ContentId.FromEntry("MATHS", ".BIN");

        /// <summary>Required entries: MATHS.BIN and the ten tracks' six gameplay files each (61 ids).</summary>
        public static readonly IReadOnlyList<ContentId> V1TierA = BuildRequired();

        /// <summary>The per-track annotations and the intro/report scripts (table 0x580d4, 0x57930).</summary>
        public static readonly IReadOnlyList<ContentId> V1Optional = BuildOptional();

        static IReadOnlyList<ContentId> BuildRequired()
        {
            var ids = new List<ContentId> { MathsBin };
            foreach (string track in TrackNames)
                foreach (string extension in TrackExtensions)
                    ids.Add(ContentId.FromEntry(track, extension));
            return ids;
        }

        static IReadOnlyList<ContentId> BuildOptional()
        {
            var ids = new List<ContentId>();
            // the ten preview scripts: the gameplay's CAN entry has its annotation as COLORADO.ANN
            foreach (string track in TrackNames)
                if (track != "CAN") ids.Add(ContentId.FromEntry(track, ".ANN"));
            ids.Add(ContentId.FromEntry("COLORADO", ".ANN"));

            // the twenty introduction/report scripts (*INT.ANN, *IN1.ANN, table 0x57930)
            string[] prefixes =
            {
                "CHI", "HAW", "TOK", "NOR", "CAV", "COL", "AMA", "LON", "EGY", "NYC",
            };
            foreach (string prefix in prefixes)
            {
                ids.Add(ContentId.FromEntry(prefix + "INT", ".ANN"));
                ids.Add(ContentId.FromEntry(prefix + "IN1", ".ANN"));
            }
            return ids;
        }

        /// <summary>The ids of <paramref name="candidates"/> the registry does not hold.</summary>
        public static IReadOnlyList<ContentId> Missing(ContentRegistry registry, IEnumerable<ContentId> candidates)
        {
            var missing = new List<ContentId>();
            foreach (var id in candidates)
                if (!registry.TryGet(id, out _)) missing.Add(id);
            return missing;
        }
    }
}
