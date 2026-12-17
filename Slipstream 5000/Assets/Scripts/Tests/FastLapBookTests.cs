// The fastest-lap record book and the track-unlock ladder (docs/formats/results.md).
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Slipstream.Game;
using Slipstream.Sim;

namespace Slipstream.Tests
{
    public class FastLapBookTests
    {
        static DriverRecordTable Drivers(params (int slot, int vehicle, uint bestLap)[] records)
        {
            var table = new DriverRecordTable { Count = (ushort)records.Length };
            for (int r = 0; r < records.Length; r++)
            {
                table.SetVehicleType(r, records[r].vehicle);
                table.SetBestLapMs(r, (ushort)records[r].bestLap);
                table.Raw[table.OffsetOf(r) + 2] = (byte)records[r].slot;
                table.Raw[table.OffsetOf(r) + 3] = 0;
                table.SetRank(r, (ushort)(r + 1));
            }
            return table;
        }

        [Test]
        public void TheShippedTableIsTheImagesOwnBlockAt0x493EA()
        {
            var book = new FastLapBook();
            Assert.AreEqual(10, book.tracks.Length);
            Assert.AreEqual(1, book.allowedTrack, "the shipped image opens only the frontier track");

            var arizona = book.Track(6);
            Assert.AreEqual(5, arizona.entries[0].vehicle);
            Assert.AreEqual(55000u, arizona.entries[0].timeMs);
            Assert.AreEqual("Slipstream 5000", arizona.entries[0].name);
            Assert.AreEqual(6, arizona.entries[1].vehicle);
            Assert.AreEqual(60000u, arizona.entries[1].timeMs);
            Assert.AreEqual("The Software Refinery", arizona.entries[1].name);
            Assert.AreEqual(7, arizona.entries[2].vehicle);
            Assert.AreEqual(65000u, arizona.entries[2].timeMs);
            Assert.AreEqual("Gremlin Interactive", arizona.entries[2].name);

            // the vehicles wrap round the ten (track 4 holds 9, 0, 1)
            var norway = book.Track(4);
            Assert.AreEqual(9, norway.entries[0].vehicle);
            Assert.AreEqual(0, norway.entries[1].vehicle);
            Assert.AreEqual(1, norway.entries[2].vehicle);
            Assert.AreEqual(75000u, norway.entries[2].timeMs);

            // the tables are not all the same order of names (Tokyo is Refinery, Gremlin, Slipstream)
            var tokyo = book.Track(3);
            Assert.AreEqual("The Software Refinery", tokyo.entries[0].name);
            Assert.AreEqual("Gremlin Interactive", tokyo.entries[1].name);
            Assert.AreEqual("Slipstream 5000", tokyo.entries[2].name);
            Assert.AreEqual(75000u, tokyo.entries[2].timeMs);
        }

        [Test]
        public void ANewBestLapIsInsertedInOrderAndTheSlowerEntriesShiftDown()
        {
            var book = new FastLapBook();
            var drivers = Drivers((0, 7, 52000), (2, 3, 30000));

            var inserted = book.Record(6, drivers);
            Assert.AreEqual(1, inserted.Count, "only the human player's record counts");

            var track = book.Track(6);
            Assert.AreEqual(52000u, track.entries[0].timeMs, "52 000 beats the 55 000 default");
            Assert.AreEqual(6, track.entries[0].vehicle, "the vehicle index is the type - 1 (7 - 1)");
            Assert.AreEqual("", track.entries[0].name, "the name starts empty for the name entry");
            Assert.IsTrue(track.entries[0].isNew, "the new entry carries the caret flag");
            Assert.AreEqual(55000u, track.entries[1].timeMs, "the old first entry shifts down");
            Assert.AreEqual("Slipstream 5000", track.entries[1].name);
            Assert.AreEqual(60000u, track.entries[2].timeMs, "and the third entry falls off the table");
        }

        [Test]
        public void ASlowerLapThanTheThirdEntryIsNotRecorded()
        {
            var book = new FastLapBook();
            var inserted = book.Record(6, Drivers((0, 7, 65000)));
            Assert.AreEqual(0, inserted.Count, "65 000 is not faster than the 65 000 third entry");
            Assert.AreEqual("Slipstream 5000", book.Track(6).entries[0].name,
                            "the table is unchanged");
        }

        [Test]
        public void BothHumanPlayersInsertAndTheSecondLapSeesTheFirst()
        {
            var book = new FastLapBook();
            var drivers = Drivers((0, 7, 54000), (1, 4, 52000), (2, 1, 10000));

            var inserted = book.Record(6, drivers);
            Assert.AreEqual(2, inserted.Count, "split screen fills an entry for each player");

            var track = book.Track(6);
            Assert.AreEqual(52000u, track.entries[0].timeMs);
            Assert.AreEqual(3, track.entries[0].vehicle, "player 2's craft, type 4");
            Assert.AreEqual(54000u, track.entries[1].timeMs);
            Assert.AreEqual(6, track.entries[1].vehicle, "player 1's craft, type 7");
            Assert.AreEqual(55000u, track.entries[2].timeMs);
            Assert.AreSame(inserted[1], track.entries[0], "the second (faster) lap ends up first");
            Assert.AreSame(inserted[0], track.entries[1], "and pushes the first one down");
        }

        [Test]
        public void AZeroBestLapIsNotARecord()
        {
            var book = new FastLapBook();
            Assert.AreEqual(0, book.Record(6, Drivers((0, 7, 0))).Count);
        }

        [Test]
        public void OnlyTheFrontierTrackUnlocksAndOnlyFromTheTopFour()
        {
            var book = new FastLapBook();
            Assert.AreEqual(1, book.allowedTrack);
            Assert.IsTrue(book.IsTrackAvailable(6), "Arizona is the frontier track");
            Assert.IsFalse(book.IsTrackAvailable(1), "Chicago is the second rung");

            // third place on the frontier track opens the next rung
            var drivers = Drivers((0, 7, 40000));
            drivers.SetRank(0, 3);
            drivers.SetFinished(0, true);
            Assert.IsTrue(book.TryUnlock(6, drivers, 7));
            Assert.AreEqual(2, book.allowedTrack);
            Assert.IsTrue(book.IsTrackAvailable(1));

            // fifth place does not
            var book2 = new FastLapBook();
            drivers.SetRank(0, 5);
            Assert.IsFalse(book2.TryUnlock(6, drivers, 7));
            Assert.AreEqual(1, book2.allowedTrack);

            // the ladder is not in track order: on rung 1 only Arizona's order is 1
            Assert.IsFalse(book2.TryUnlock(1, driversWithRank(1), 7));

            // an unfinished record does not count
            var unfinished = Drivers((0, 7, 40000));
            unfinished.SetRank(0, 1);
            Assert.IsFalse(new FastLapBook().TryUnlock(6, unfinished, 7));
        }

        static DriverRecordTable driversWithRank(int rank)
        {
            var drivers = Drivers((0, 7, 40000));
            drivers.SetRank(0, (ushort)rank);
            drivers.SetFinished(0, true);
            return drivers;
        }

        [Test]
        public void TheLadderIsTheImagesOwnPermutation()
        {
            CollectionAssert.AreEqual(new[] { 0, 2, 8, 9, 5, 7, 1, 3, 4, 6, 10 }, FastLapBook.UnlockOrder);
            Assert.AreEqual(6, FastLapBook.TrackOfOrder(1));
            Assert.AreEqual(1, FastLapBook.TrackOfOrder(2));
            Assert.AreEqual(3, FastLapBook.TrackOfOrder(9));
        }

        [Test]
        public void TheBookSurvivesASaveAndLoad()
        {
            string path = Path.Combine(Path.GetTempPath(), "slipstream-records-" +
                                                      System.Guid.NewGuid().ToString("N").Substring(0, 8) + ".json");
            try
            {
                var book = new FastLapBook();
                book.Record(6, Drivers((0, 7, 52000)));
                book.Track(6).entries[0].name = "Santor";
                book.allowedTrack = 4;
                Assert.IsTrue(book.Save(path));

                var loaded = FastLapBook.Load(path);
                Assert.AreEqual(4, loaded.allowedTrack);
                Assert.AreEqual("Santor", loaded.Track(6).entries[0].name);
                Assert.AreEqual(52000u, loaded.Track(6).entries[0].timeMs);
                Assert.AreEqual(6, loaded.Track(6).entries[0].vehicle);
                Assert.IsFalse(loaded.Track(6).entries[0].isNew, "the caret flag is not saved");
                Assert.AreEqual("Slipstream 5000", loaded.Track(6).entries[1].name);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void AMissingOrBrokenFileGivesTheShippedBook()
        {
            var missing = FastLapBook.Load(Path.Combine(Path.GetTempPath(), "no-such-records-file.json"));
            Assert.AreEqual(1, missing.allowedTrack);
            Assert.AreEqual(55000u, missing.Track(6).entries[0].timeMs);

            string path = Path.Combine(Path.GetTempPath(), "slipstream-records-bad-" +
                                                      System.Guid.NewGuid().ToString("N").Substring(0, 8) + ".json");
            try
            {
                File.WriteAllText(path, "{ not json");
                var broken = FastLapBook.Load(path);
                Assert.AreEqual(10, broken.tracks.Length);
                Assert.AreEqual(55000u, broken.Track(6).entries[0].timeMs);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void AShortTableIsCompletedFromTheShippedOne()
        {
            string path = Path.Combine(Path.GetTempPath(), "slipstream-records-short-" +
                                                      System.Guid.NewGuid().ToString("N").Substring(0, 8) + ".json");
            try
            {
                File.WriteAllText(path, "{\"allowedTrack\":0,\"tracks\":[{\"entries\":[{\"vehicle\":3," +
                                        "\"name\":\"Only One\",\"timeMs\":41000}]}]}");
                var book = FastLapBook.Load(path);
                Assert.AreEqual(1, book.allowedTrack, "the allowed count is clamped to at least one");
                Assert.AreEqual(10, book.tracks.Length);
                Assert.AreEqual("Only One", book.tracks[0].entries[0].name);
                Assert.AreEqual("Gremlin Interactive", book.tracks[0].entries[1].name,
                                "a missing entry is the shipped one");
                Assert.AreEqual(1, book.tracks[0].entries[1].vehicle);
                Assert.AreEqual(55000u, book.tracks[0].entries[1].timeMs);
                Assert.AreEqual("Slipstream 5000", book.Track(6).entries[0].name,
                                "a missing track is the shipped one");
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}
