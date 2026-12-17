// The "fastest laps" record book and the track-unlock progress (docs/formats/results.md).
//
// The original keeps both in the saved configuration block: ten track blocks of three entries
// from 0x493EA (stride 0x78 per track, the pointer table at 0x41FB0), each entry 0x28 bytes:
//
//   +0x00  u16       the vehicle type - 1 (0..9) - the craft that set the time
//   +0x02  char[32]  the driver's name, NUL-terminated (31 characters)
//   +0x22  u32       the lap time, milliseconds
//   +0x26  u16       the "new entry" flag: the caret blinks in the name while it is set
//
// FUN_000422EC walks the driver records after the results screen and inserts each human
// player's best lap (+0x16 read as a dword), shifting the slower entries down one slot;
// FUN_00042389 then reads a name for the entry it just filled.  The same block holds [0x493E6]
// (FUN_00049A23 / FUN_00049A39): the number of tracks the player has unlocked, which FUN_0005A820
// advances when the player finishes in the top four on the frontier track.
//
// The port keeps the book in its own JSON beside slipstream-config.json - the original's own
// file (SLIPSTRM.CFG) is read-only game data here.
using System;
using System.Collections.Generic;
using System.IO;
using Slipstream.Sim;
using UnityEngine;

namespace Slipstream.Game
{
    /// <summary>One row of a track's three-entry table (0x28 bytes in the original).</summary>
    [Serializable]
    public sealed class FastLapEntry
    {
        /// <summary>+0x00: the vehicle type - 1 (0..9); the icon of BESTF&lt;n&gt;.SPR.</summary>
        public int vehicle;

        /// <summary>+0x02: the driver's name, at most <see cref="FastLapBook.MaxNameLength"/> characters.</summary>
        public string name = "";

        /// <summary>+0x22: the lap time in milliseconds.</summary>
        public uint timeMs;

        /// <summary>+0x26: set while the name is being typed - the screen blinks the caret.</summary>
        [NonSerialized] public bool isNew;

        public FastLapEntry() { }

        public FastLapEntry(int vehicle, string name, uint timeMs)
        {
            this.vehicle = vehicle;
            this.name = name ?? "";
            this.timeMs = timeMs;
        }
    }

    /// <summary>The three entries of one track, fastest first.</summary>
    [Serializable]
    public sealed class FastLapTrack
    {
        public FastLapEntry[] entries = new FastLapEntry[FastLapBook.EntriesPerTrack];
    }

    [Serializable]
    public sealed class FastLapBook
    {
        public const string FileName = "slipstream-records.json";

        /// <summary>The ten tracks, indexed by track id - 1.</summary>
        public const int TrackCount = 10;

        /// <summary>Three entries per track (0x78 / 0x28).</summary>
        public const int EntriesPerTrack = 3;

        /// <summary>The name buffer at +0x02 is 32 bytes: 31 characters and the NUL.</summary>
        public const int MaxNameLength = 31;

        /// <summary>[0x493E6] in the shipped image: only the frontier track is open.</summary>
        public const int DefaultAllowedTrack = 1;

        /// <summary>
        /// DAT_00054e1a: the unlock ladder, indexed by the track id (1..10) - the image's bytes
        /// 02 08 09 05 07 01 03 04 06 0a from 0x54E1A.  The frontier track is Arizona (6); the
        /// ladder is then Chicago 1, London 7, Egypt 8, France 4, New York 9, Canyon 5, Hawaii 2,
        /// Tokyo 3 and Amazon 10.
        /// </summary>
        public static readonly int[] UnlockOrder = { 0, 2, 8, 9, 5, 7, 1, 3, 4, 6, 10 };

        /// <summary>[0x493E6] via FUN_00049A23 / FUN_00049A39: rungs of the ladder reached.</summary>
        public int allowedTrack = DefaultAllowedTrack;

        public FastLapTrack[] tracks = CreateDefaultTracks();

        /// <summary>The book the running game reads.  Null until <see cref="EnsureLoaded"/>.</summary>
        public static FastLapBook Current { get; private set; }

        /// <summary>Test aid: where Load and Save go when set, instead of <see cref="DefaultPath"/>.</summary>
        public static string PathOverride { get; set; }

        /// <summary>
        /// The portable file: beside slipstream-config.json
        /// (see <see cref="ConfigurationSettings.DefaultPath"/>).
        /// </summary>
        public static string DefaultPath
        {
            get
            {
                if (!string.IsNullOrEmpty(PathOverride)) return PathOverride;
                string config = ConfigurationSettings.DefaultPath;
                string folder = null;
                try { folder = Path.GetDirectoryName(config); }
                catch (ArgumentException) { folder = null; }
                return string.IsNullOrEmpty(folder) ? FileName : Path.Combine(folder, FileName);
            }
        }

        // The shipped table, read from the saved block at 0x493EA: for each track (track id - 1)
        // its three rows, fastest first - the vehicle type - 1, the time in ms and the name.
        static readonly int[] DefaultVehicleOffset = { 0, 3, 7, 9, 2, 5, 8, 1, 4, 7 };

        static readonly uint[][] DefaultTimes =
        {
            new uint[] { 50000, 55000, 60000 },
            new uint[] { 65000, 70000, 75000 },
            new uint[] { 65000, 70000, 75000 },
            new uint[] { 65000, 70000, 75000 },
            new uint[] { 60000, 65000, 70000 },
            new uint[] { 55000, 60000, 65000 },
            new uint[] { 60000, 65000, 70000 },
            new uint[] { 80000, 85000, 90000 },
            new uint[] { 70000, 75000, 80000 },
            new uint[] { 40000, 45000, 50000 },
        };

        static readonly string[][] DefaultNames =
        {
            new[] { "Slipstream 5000", "Gremlin Interactive", "The Software Refinery" },
            new[] { "Gremlin Interactive", "Slipstream 5000", "The Software Refinery" },
            new[] { "The Software Refinery", "Gremlin Interactive", "Slipstream 5000" },
            new[] { "Slipstream 5000", "The Software Refinery", "Gremlin Interactive" },
            new[] { "Slipstream 5000", "The Software Refinery", "Gremlin Interactive" },
            new[] { "Slipstream 5000", "The Software Refinery", "Gremlin Interactive" },
            new[] { "Slipstream 5000", "The Software Refinery", "Gremlin Interactive" },
            new[] { "Slipstream 5000", "The Software Refinery", "Gremlin Interactive" },
            new[] { "Slipstream 5000", "The Software Refinery", "Gremlin Interactive" },
            new[] { "Slipstream 5000", "The Software Refinery", "Gremlin Interactive" },
        };

        /// <summary>The ten tracks' shipped tables (the image's own block at 0x493EA).</summary>
        public static FastLapTrack[] CreateDefaultTracks()
        {
            var tracks = new FastLapTrack[TrackCount];
            for (int t = 0; t < TrackCount; t++)
            {
                tracks[t] = new FastLapTrack();
                for (int e = 0; e < EntriesPerTrack; e++)
                    tracks[t].entries[e] = new FastLapEntry((DefaultVehicleOffset[t] + e) % 10,
                                                            DefaultNames[t][e], DefaultTimes[t][e]);
            }
            return tracks;
        }

        public static FastLapBook Defaults() => new FastLapBook();

        /// <summary>Loads the file at <paramref name="path"/>; a missing or unreadable file gives the defaults.</summary>
        public static FastLapBook Load(string path = null)
        {
            var book = new FastLapBook();
            string file = string.IsNullOrEmpty(path) ? DefaultPath : path;
            try
            {
                if (File.Exists(file))
                {
                    string json = File.ReadAllText(file);
                    JsonUtility.FromJsonOverwrite(json, book);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException ||
                                      e is ArgumentException || e is NotSupportedException)
            {
                Debug.LogWarning("FastLapBook: could not read " + file + ": " + e.Message);
                book = new FastLapBook();
            }

            book.Clamp();
            return book;
        }

        /// <summary>Loads the book once per session.</summary>
        public static FastLapBook EnsureLoaded()
        {
            if (Current == null) Current = Load();
            return Current;
        }

        /// <summary>Installs a book (the tests use one backed by a temporary file).</summary>
        public static void Use(FastLapBook book)
        {
            Current = book ?? new FastLapBook();
            Current.Clamp();
        }

        public static void Reload() => Current = Load();

        public void ResetToDefaults()
        {
            allowedTrack = DefaultAllowedTrack;
            tracks = CreateDefaultTracks();
        }

        /// <summary>Writes the book to <paramref name="path"/> (or <see cref="DefaultPath"/>).</summary>
        public bool Save(string path = null)
        {
            string file = string.IsNullOrEmpty(path) ? DefaultPath : path;
            try
            {
                string folder = Path.GetDirectoryName(file);
                if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
                File.WriteAllText(file, JsonUtility.ToJson(this, true) + Environment.NewLine);
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException ||
                                      e is ArgumentException || e is NotSupportedException)
            {
                Debug.LogWarning("FastLapBook: could not save " + file + ": " + e.Message);
                return false;
            }
        }

        /// <summary>The three entries of track id <paramref name="trackId"/> (1..10), or null.</summary>
        public FastLapTrack Track(int trackId) =>
            trackId >= 1 && trackId <= TrackCount ? tracks[trackId - 1] : null;

        /// <summary>The track id the rung <paramref name="order"/> (1..10) belongs to, or 0.</summary>
        public static int TrackOfOrder(int order)
        {
            for (int id = 1; id <= TrackCount; id++)
                if (UnlockOrder[id] == order) return id;
            return 0;
        }

        /// <summary>True when the player may choose track id <paramref name="trackId"/> (FUN_0005B339).</summary>
        public bool IsTrackAvailable(int trackId) =>
            trackId >= 1 && trackId <= TrackCount && UnlockOrder[trackId] <= allowedTrack;

        /// <summary>
        /// FUN_0005A820's unlock step: the player finished in the top four with their own craft on
        /// the frontier track, so the next rung opens (FUN_00049A39).  Returns true when it did.
        /// </summary>
        public bool TryUnlock(int trackId, DriverRecordTable drivers, int playerVehicle)
        {
            if (trackId < 1 || trackId > TrackCount || drivers == null) return false;
            if (allowedTrack >= TrackCount) return false;

            for (int r = 0; r < drivers.Count && r < DriverRecordTable.MaxRecords; r++)
            {
                if (drivers.VehicleType(r) != playerVehicle) continue;      // FUN_0005842c
                if (!drivers.Finished(r)) return false;
                if (drivers.Rank(r) > 4) return false;
                if (allowedTrack != UnlockOrder[trackId]) return false;     // not the frontier track
                allowedTrack++;
                return true;
            }
            return false;
        }

        /// <summary>
        /// FUN_000422EC: inserts each human player's best lap (record +0x16 read as a dword) into
        /// the track's table, fastest first, shifting the slower entries down one slot.  The
        /// entries it filled are returned in the order the original prompts for their names, with
        /// <see cref="FastLapEntry.isNew"/> set.
        /// </summary>
        public List<FastLapEntry> Record(int trackId, DriverRecordTable drivers)
        {
            var inserted = new List<FastLapEntry>();
            FastLapTrack track = Track(trackId);
            if (track == null || drivers == null) return inserted;

            for (int r = 0; r < drivers.Count && r < DriverRecordTable.MaxRecords; r++)
            {
                int slot = drivers.PlayerSlot(r);
                if (slot != 0 && slot != 1) continue;                        // the two human players
                uint time = BestLapMs(drivers, r);
                if (time == 0) continue;

                int at = -1;
                for (int i = 0; i < EntriesPerTrack; i++)
                {
                    if (time < track.entries[i].timeMs) { at = i; break; }
                }
                if (at < 0) continue;

                for (int i = EntriesPerTrack - 1; i > at; i--) track.entries[i] = track.entries[i - 1];

                // the name starts empty: FUN_00042389 is handed the entry with its first byte cleared
                var entry = new FastLapEntry(drivers.VehicleType(r) - 1, "", time) { isNew = true };
                track.entries[at] = entry;
                inserted.Add(entry);
            }

            return inserted;
        }

        /// <summary>+0x16 as the dword the original compares: the best lap and the word above it.</summary>
        public static uint BestLapMs(DriverRecordTable drivers, int record)
        {
            int at = drivers.OffsetOf(record) + 0x16;
            byte[] raw = drivers.Raw;
            return (uint)(raw[at] | raw[at + 1] << 8 | raw[at + 2] << 16 | raw[at + 3] << 24);
        }

        /// <summary>The name the player may type: the original stores 31 characters and a NUL.</summary>
        public static string ClampName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            return name.Length <= MaxNameLength ? name : name.Substring(0, MaxNameLength);
        }

        void Clamp()
        {
            if (allowedTrack < 1) allowedTrack = 1;
            if (allowedTrack > TrackCount) allowedTrack = TrackCount;

            var defaults = CreateDefaultTracks();
            if (tracks == null) tracks = defaults;
            if (tracks.Length != TrackCount)
            {
                var resized = new FastLapTrack[TrackCount];
                for (int i = 0; i < TrackCount; i++)
                    resized[i] = i < tracks.Length && tracks[i] != null ? tracks[i] : defaults[i];
                tracks = resized;
            }

            for (int t = 0; t < TrackCount; t++)
            {
                var track = tracks[t];
                if (track == null) { tracks[t] = defaults[t]; continue; }
                if (track.entries == null) { track.entries = defaults[t].entries; continue; }
                var entries = new FastLapEntry[EntriesPerTrack];
                for (int e = 0; e < EntriesPerTrack; e++)
                {
                    var entry = e < track.entries.Length ? track.entries[e] : null;
                    if (entry == null) entry = defaults[t].entries[e];
                    if (entry.vehicle < 0 || entry.vehicle > 9) entry.vehicle = 0;
                    entry.name = ClampName(entry.name);
                    entries[e] = entry;
                }
                track.entries = entries;
            }
        }
    }
}
