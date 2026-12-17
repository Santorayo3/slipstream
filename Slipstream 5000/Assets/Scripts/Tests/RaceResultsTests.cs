// The results screen's data, FUN_0005A820's table, clock and announcement (docs/formats/results.md).
using NUnit.Framework;
using Slipstream.Game;
using Slipstream.Sim;

namespace Slipstream.Tests
{
    public class RaceResultsTests
    {
        static DriverRecordTable Drivers(params (int slot, int vehicle, int rank, uint total, uint bestLap)[] records)
        {
            var table = new DriverRecordTable { Count = (ushort)records.Length };
            for (int r = 0; r < records.Length; r++)
            {
                table.SetVehicleType(r, records[r].vehicle);
                table.SetRank(r, (ushort)records[r].rank);
                table.SetTotalMs(r, records[r].total);
                table.SetBestLapMs(r, (ushort)records[r].bestLap);
                table.SetFinished(r, true);
                table.Raw[table.OffsetOf(r) + 2] = (byte)records[r].slot;
                table.Raw[table.OffsetOf(r) + 3] = 0;
            }
            return table;
        }

        [Test]
        public void TheClockIsTheOriginalBufferWithItsTwoSeparators()
        {
            Assert.AreEqual("00'48\"00", RaceResultsModel.FormatClock(48000));
            Assert.AreEqual("01'48\"98", RaceResultsModel.FormatClock(108980));
            Assert.AreEqual("59'59\"99", RaceResultsModel.FormatClock(3599999));
            // the hours are dropped: FUN_00017DB4's buffer is printed from +3, past "HH:"
            Assert.AreEqual("00'00\"00", RaceResultsModel.FormatClock(3600000));
        }

        [Test]
        public void TheNamesComeFromTheTableAt0x54E98()
        {
            Assert.AreEqual(10, RaceResultsModel.RacerNames.Length);
            Assert.AreEqual("Charles Edward-Royce", RaceResultsModel.RacerName(1));
            Assert.AreEqual("Cobra", RaceResultsModel.RacerName(7));
            Assert.AreEqual("Ted 'Malibu' Beech", RaceResultsModel.RacerName(10));
            Assert.AreEqual("", RaceResultsModel.RacerName(0));
            Assert.AreEqual("", RaceResultsModel.RacerName(11));
        }

        [Test]
        public void TheTableIsOrderedByFinishingPlaceAndNamesTheRacersNotTheRecords()
        {
            var drivers = Drivers(
                (2, 3, 2, 60000, 14000),      // an AI driver, second
                (0, 7, 3, 54000, 12000),      // the player, third
                (2, 1, 1, 48500, 11000));     // an AI driver, the winner

            var rows = RaceResultsModel.Rows(drivers);
            Assert.AreEqual(3, rows.Count);

            Assert.AreEqual(1, rows[0].Rank);
            Assert.AreEqual("Charles Edward-Royce", rows[0].Name);
            Assert.AreEqual("00'48\"50", rows[0].Time);
            Assert.IsTrue(rows[0].Ai, "an AI row (+0x02 == 2) is drawn in RESULTSB");
            Assert.AreEqual(2, rows[0].Record);

            Assert.AreEqual(2, rows[1].Rank);
            Assert.AreEqual("Horst", rows[1].Name);
            Assert.IsTrue(rows[1].Ai);

            Assert.AreEqual(3, rows[2].Rank);
            Assert.AreEqual("Cobra", rows[2].Name);
            Assert.AreEqual("00'54\"00", rows[2].Time);
            Assert.IsFalse(rows[2].Ai, "a human player's row is drawn in RESULTSA");
            Assert.AreEqual(1, rows[2].Record);
        }

        [Test]
        public void TheRankLineIsTheOriginalPercentDTemplate()
        {
            Assert.AreEqual("1.", RaceResultsModel.RankLabel(1));
            Assert.AreEqual("10.", RaceResultsModel.RankLabel(10));
        }

        [Test]
        public void TheTitleTagIsTitPlusTrackIdMinusOne()
        {
            Assert.AreEqual("TIT0", RaceResultsModel.TitleTag(1));
            Assert.AreEqual("TIT5", RaceResultsModel.TitleTag(6));
            Assert.AreEqual("TIT9", RaceResultsModel.TitleTag(10));
            Assert.AreEqual("Race Results - Arizona", RaceResultsModel.TitleFallback(6));
            Assert.AreEqual("Race Results - New York", RaceResultsModel.TitleFallback(10));
        }

        [Test]
        public void TheButtonsAndTitleAreTheOriginalHitTable()
        {
            CollectionAssert.AreEqual(new[] { "BUT1", "BUT2" }, RaceResultsModel.ButtonTags);
            CollectionAssert.AreEqual(new[] { "Replay", "Continue" }, RaceResultsModel.FallbackButtons);
            CollectionAssert.AreEqual(new[] { 40, 175, 127, 191 }, RaceResultsModel.ButtonRects[0]);
            CollectionAssert.AreEqual(new[] { 190, 175, 277, 191 }, RaceResultsModel.ButtonRects[1]);
            CollectionAssert.AreEqual(new[] { 59, 10, 258, 26 }, RaceResultsModel.TitleRect);

            Assert.AreEqual(1, RacePauseMenu.RowAt(RaceResultsModel.ButtonRects, 40, 175));
            Assert.AreEqual(2, RacePauseMenu.RowAt(RaceResultsModel.ButtonRects, 277, 191));
            Assert.AreEqual(0, RacePauseMenu.RowAt(RaceResultsModel.ButtonRects, 128, 175),
                            "the gap between the two buttons hits nothing");

            Assert.AreEqual(40, RaceResultsModel.RowTop);
            Assert.AreEqual(13, RaceResultsModel.RowStep);
            Assert.AreEqual(20, RaceResultsModel.RankColumn);
            Assert.AreEqual(40, RaceResultsModel.NameColumn);
            Assert.AreEqual(240, RaceResultsModel.TimeColumn);
        }

        [Test]
        public void TheWinnerGetsOneOfTwoLinesAndEveryOtherPlaceItsOwn()
        {
            Assert.AreEqual(0, RaceResultsModel.AnnounceId(1, 0));
            Assert.AreEqual(1, RaceResultsModel.AnnounceId(1, 1));
            Assert.AreEqual(3, RaceResultsModel.AnnounceId(2, 0), "rank 2 is the table's 0x5ACBC entry, EM29");
            Assert.AreEqual(11, RaceResultsModel.AnnounceId(10, 0), "rank 10 is EM37");
            Assert.AreEqual(-1, RaceResultsModel.AnnounceId(11, 0));
            Assert.AreEqual(-1, RaceResultsModel.AnnounceId(0, 0));

            Assert.AreEqual("em28a.smp", RaceResultsModel.AnnounceSample(0));
            Assert.AreEqual("em37.smp", RaceResultsModel.AnnounceSample(11));
            Assert.IsNull(RaceResultsModel.AnnounceSample(-1));
            Assert.AreEqual(12, RaceResultsModel.AnnounceSamples.Length);
        }

        [Test]
        public void ThePodiumFinisherGetsWinHmpAndAnyoneElseLoseHmp()
        {
            Assert.AreEqual("win.hmp", RaceResultsModel.MusicFor(true));
            Assert.AreEqual("lose.hmp", RaceResultsModel.MusicFor(false));
        }

        [Test]
        public void ThePlayersPlaceIsTheRankOfTheirOwnRecord()
        {
            var drivers = Drivers((2, 3, 1, 48000, 11000), (0, 7, 2, 50000, 12000), (1, 4, 3, 51000, 13000));
            Assert.AreEqual(2, RaceResultsModel.PlayerRank(drivers));
            Assert.AreEqual(0, RaceResultsModel.PlayerRank(Drivers((2, 3, 1, 48000, 11000))));
            Assert.AreEqual(0, RaceResultsModel.PlayerRank(null));
        }

        [Test]
        public void ARowNoRecordClaimsDrawsNothing()
        {
            // the loop is over the places 1..count (0x5AAD4: BP = 1, LOOP count), so a place no
            // record claims leaves its row out while the places after it are not reached at all
            var drivers = Drivers((0, 7, 1, 50000, 12000), (2, 3, 3, 60000, 14000));
            var rows = RaceResultsModel.Rows(drivers);
            Assert.AreEqual(1, rows.Count);
            Assert.AreEqual(1, rows[0].Rank);
        }

        [Test]
        public void TheButtonFramesAndTheTrailingRowAreTheOriginals()
        {
            Assert.AreEqual(0x25, RaceResults.EdgeLeftIndex);
            Assert.AreEqual(0x2B, RaceResults.EdgeTopIndex);
            Assert.AreEqual(0x0A, RaceResults.EdgeDarkIndex);
            Assert.AreEqual(11, RaceResults.GlyphHeight);
            Assert.AreEqual(4, RaceResults.LabelTop, "FUN_00056137 puts the text four rows below the top");
        }

        [Test]
        public void TheBestDriversTitleTagStepsWithTheTrackIndex()
        {
            Assert.AreEqual("BU01", BestDriversScreen.TitleTag(0));
            Assert.AreEqual("BU51", BestDriversScreen.TitleTag(5));
            Assert.AreEqual("BU91", BestDriversScreen.TitleTag(9));
            Assert.AreEqual("Fastest Laps - Chicago", BestDriversScreen.TitleFallback(0));

            CollectionAssert.AreEqual(new[] { 40, 5, 278, 23 }, BestDriversScreen.Rects[0]);
            CollectionAssert.AreEqual(new[] { 88, 177, 109, 195 }, BestDriversScreen.Rects[1]);
            CollectionAssert.AreEqual(new[] { 206, 177, 227, 195 }, BestDriversScreen.Rects[2]);
            CollectionAssert.AreEqual(new[] { 115, 177, 200, 195 }, BestDriversScreen.Rects[3]);
            Assert.AreEqual(5, BestDriversScreen.LabelTop, "FUN_0005609F puts the text five rows below the top");
        }
    }
}
