// The results screen's data, FUN_0005A820's table, clock and announcement (docs/formats/results.md).
using NUnit.Framework;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;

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
            Assert.IsTrue(rows[0].Ai, "an AI row (+0x02 == 2) is drawn in RESULTSA");
            Assert.AreEqual(2, rows[0].Record);

            Assert.AreEqual(2, rows[1].Rank);
            Assert.AreEqual("Horst", rows[1].Name);
            Assert.IsTrue(rows[1].Ai);

            Assert.AreEqual(3, rows[2].Rank);
            Assert.AreEqual("Cobra", rows[2].Name);
            Assert.AreEqual("00'54\"00", rows[2].Time);
            Assert.IsFalse(rows[2].Ai, "a human player's row is drawn in RESULTSB");
            Assert.AreEqual(1, rows[2].Record);
        }

        [Test]
        public void TheRowsDissolveStaggeredWithTheOriginalsStep()
        {
            // 0x4256A / 0x4212C / 0x4216A: the three starting levels
            CollectionAssert.AreEqual(new[] { 0, -0x8000, -0x10000 }, BestDriversScreen.DissolveStart);

            // 0x4292A: step = (delta_scale * 0xC000) >> 14, the clock's [0x12D70] scale being
            // ((delta_ms >> 2) << 16) / 1000.  14 ms: 3 << 16 / 1000 = 196, (196 * 0xC000) >> 14 = 588
            Assert.AreEqual(588, BestDriversScreen.DissolveStep(14));
            Assert.AreEqual(0, BestDriversScreen.DissolveStep(3), "(delta >> 2) is zero below 4 ms");
            Assert.AreEqual(588, BestDriversScreen.AdvanceLevel(0, 14));
            Assert.AreEqual(-0x8000 + 588, BestDriversScreen.AdvanceLevel(-0x8000, 14));
            Assert.AreEqual(BestDriversScreen.DissolveOpaque, BestDriversScreen.AdvanceLevel(0xFF00, 14),
                            "clamped at 0xFFFF");
            Assert.AreEqual(BestDriversScreen.DissolveOpaque,
                            BestDriversScreen.AdvanceLevel(BestDriversScreen.DissolveOpaque, 1000));
            Assert.AreEqual(49152, BestDriversScreen.DissolveStep(1000), "a 1000 ms frame is 3 * 16384");

            // 0x4292A runs a row 0 -> 0xFFFF in ~1.33 s
            int level = 0, frames = 0;
            while (level < BestDriversScreen.DissolveOpaque && frames < 1000)
            {
                level = BestDriversScreen.AdvanceLevel(level, 14);
                frames++;
            }
            Assert.AreEqual(BestDriversScreen.DissolveOpaque, level);
            Assert.That(frames, Is.InRange(110, 114), "112 frames of 14 ms");
        }

        [Test]
        public void TheCraftWindowIsTheOriginalsAndItsMeshNamesTheCraft()
        {
            // FUN_000427BE's 0x428D7..0x42921: the window (207, 1)-(254, 44) is 48 x 44 and the craft
            // sits 0xF7D0 distance units down the view axis
            Assert.AreEqual(207, BestDriversModelView.WindowLeft);
            Assert.AreEqual(1, BestDriversModelView.WindowTop);
            Assert.AreEqual(254, BestDriversModelView.WindowRight);
            Assert.AreEqual(44, BestDriversModelView.WindowBottom);
            Assert.AreEqual(48, BestDriversModelView.WindowWidth);
            Assert.AreEqual(44, BestDriversModelView.WindowHeight);
            Assert.AreEqual(230, BestDriversModelView.CentreX);
            Assert.AreEqual(22, BestDriversModelView.CentreY);
            Assert.AreEqual(0x100, BestDriversModelView.FocalPixels);
            Assert.AreEqual(0xF7D0, BestDriversModelView.DepthUnits);

            // RACER0..9.SHP is the table at 0x4200C, and CARS.MAT is the material library
            Assert.AreEqual("racer0.shp", BestDriversModelView.MeshId(0));
            Assert.AreEqual("racer9.shp", BestDriversModelView.MeshId(9));
            Assert.AreEqual("cars.mat", BestDriversModelView.MaterialId);

            // each window has its own layer: all three crafts sit at the same place down their own
            // view axis, so one shared layer made every camera draw all three stacked (three windows,
            // one picture) - measured in Play Mode
            var host = new GameObject("craft slot probe");
            host.SetActive(false);
            try
            {
                var view = host.AddComponent<BestDriversModelView>();
                view.Slot = 0;
                Assert.AreEqual(28, view.ModelLayer);
                view.Slot = 1;
                Assert.AreEqual(29, view.ModelLayer);
                view.Slot = 2;
                Assert.AreEqual(30, view.ModelLayer);
                view.Slot = 7;
                Assert.AreEqual(30, view.ModelLayer, "three windows only");
                Assert.That(BestDriversModelView.FirstModelLayer, Is.GreaterThanOrEqualTo(8),
                            "user layers 8..31 are unused");
                Assert.That(BestDriversModelView.FirstModelLayer + 2, Is.LessThanOrEqualTo(30),
                            "keeps the mask positive");
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void TheCraftBasisTurnsByTheOriginalAnglesAndStaysOrthonormal()
        {
            // 0x4292A: A = ((delta_scale & 0xFFFF) * 0x3000) >> 14 from the clock's own
            // ((delta_ms >> 2) << 16) / 1000 - 0x3000 units a second, 67.5 degrees
            Assert.AreEqual(147, BestDriversScreen.TurnAngle(14), "(196 * 0x3000) >> 14");
            Assert.AreEqual(0x3000, BestDriversScreen.TurnAngle(1000), "67.5 degrees a second");
            Assert.AreEqual(0, BestDriversScreen.TurnAngle(3), "(delta >> 2) is zero below 4 ms");

            var right = Vector3.right;
            var up = Vector3.up;
            var forward = Vector3.forward;
            BestDriversScreen.TurnBasis(0x3000, ref right, ref up, ref forward);

            // 0x22B40 pitches forward towards up by A, 0x22D61 rolls right and up by 2A, and 0x23003
            // leaves up = forward x right: A = 0x3000 is 67.5 degrees and the roll 135
            float pitch = 0x3000 * 2f * Mathf.PI / 65536f;
            float roll = 2f * pitch;
            var expectedForward = new Vector3(0f, Mathf.Sin(pitch), Mathf.Cos(pitch));
            var expectRight = new Vector3(Mathf.Cos(roll), 0f, 0f)
                              - new Vector3(0f, Mathf.Cos(pitch), -Mathf.Sin(pitch)) * Mathf.Sin(roll);
            var expectedUp = new Vector3(1f, 0f, 0f) * Mathf.Sin(roll)
                             + new Vector3(0f, Mathf.Cos(pitch), -Mathf.Sin(pitch)) * Mathf.Cos(roll);

            Assert.AreEqual(expectedForward.x, forward.x, 1e-4f);
            Assert.AreEqual(expectedForward.y, forward.y, 1e-4f);
            Assert.AreEqual(expectedForward.z, forward.z, 1e-4f);
            Assert.AreEqual(expectRight.x, right.x, 1e-4f);
            Assert.AreEqual(expectRight.y, right.y, 1e-4f);
            Assert.AreEqual(expectRight.z, right.z, 1e-4f);
            Assert.AreEqual(expectedUp.x, up.x, 1e-4f);
            Assert.AreEqual(expectedUp.y, up.y, 1e-4f);
            Assert.AreEqual(expectedUp.z, up.z, 1e-4f);

            // the basis is a rotation: unit axes, mutually square, up = forward x right
            Assert.AreEqual(1f, right.magnitude, 1e-4f);
            Assert.AreEqual(1f, up.magnitude, 1e-4f);
            Assert.AreEqual(1f, forward.magnitude, 1e-4f);
            Assert.AreEqual(0f, Vector3.Dot(right, up), 1e-4f);
            Assert.AreEqual(0f, Vector3.Dot(up, forward), 1e-4f);
            Assert.AreEqual(0f, Vector3.Dot(forward, right), 1e-4f);
            Assert.AreEqual(0f, (Vector3.Cross(forward, right) - up).magnitude, 1e-4f);

            // and it is a rotation, not a mirror: right x up = forward
            Assert.AreEqual(0f, (Vector3.Cross(right, up) - forward).magnitude, 1e-4f);
        }

        [Test]
        public void TheCraftBasisIsTurnedEveryFrameAndKeptByTheScreen()
        {
            var host = new GameObject("best drivers probe");
            host.SetActive(false);                        // no Awake: the screen is not set up here
            try
            {
                var screen = host.AddComponent<BestDriversScreen>();
                Assert.AreEqual(Quaternion.identity, screen.BasisRotation, "0x42020 starts as the identity");

                screen.ResetDissolve();
                Assert.AreEqual(Quaternion.identity, screen.BasisRotation,
                                "a track flip resets the levels only - 0x4212C / 0x4216A leave 0x42020");

                screen.AdvanceDissolve(0.014f);
                var turned = screen.BasisRotation;
                Assert.Greater(Quaternion.Angle(Quaternion.identity, turned), 1f, "the craft turned");
                Assert.Less(Quaternion.Angle(Quaternion.identity, turned), 3f,
                            "14 ms is 147 units: 0.81 degrees of pitch and 1.61 of roll");

                screen.AdvanceDissolve(0.014f);
                Assert.Greater(Quaternion.Angle(turned, screen.BasisRotation), 1f,
                               "the basis keeps turning frame on frame, after the levels are clamped too");

                var second = screen.BasisRotation;
                screen.ResetDissolve();
                Assert.AreEqual(second, screen.BasisRotation,
                                "Resetting the dissolve leaves the attitude where it is");
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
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

        [Test]
        public void TheGamepadNameChoiceIsEmptyThenTheAlphabetWithTheFirstSlotCapitalised()
        {
            Assert.AreEqual(27, BestDriversScreen.NameChoices);
            Assert.AreEqual('\0', BestDriversScreen.NameChoice(0, 0));
            Assert.AreEqual('A', BestDriversScreen.NameChoice(0, 1));
            Assert.AreEqual('Z', BestDriversScreen.NameChoice(0, 26));
            Assert.AreEqual('\0', BestDriversScreen.NameChoice(0, 27), "the list wraps round to empty");
            Assert.AreEqual('Z', BestDriversScreen.NameChoice(0, -1), "and steps backwards");
            Assert.AreEqual('\0', BestDriversScreen.NameChoice(1, 0));
            Assert.AreEqual('a', BestDriversScreen.NameChoice(1, 1));
            Assert.AreEqual('z', BestDriversScreen.NameChoice(1, 26));
            Assert.AreEqual('a', BestDriversScreen.NameChoice(1, 28), "wrapped past empty");
        }
    }
}
