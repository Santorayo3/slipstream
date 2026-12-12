using NUnit.Framework;
using Slipstream.Game;
using Slipstream.Sim;

namespace Slipstream.Tests
{
    /// <summary>
    /// The race's opponent comments (docs/race-screen.md section 16).  Every expectation is the
    /// original's own: the record bank's layout, the 1-based speaker index the race loop reads from
    /// `0x55719`, the caption FUN_0005842C's search and 0x58C55's finished test give, and the drawing
    /// constants the loop passes to the blit and the text routine.
    /// </summary>
    public class CommentTests
    {
        /// <summary>
        /// `0x58BEB` reads `word[0x55719 + 2*speaker]`, and the loader (0x589A7) filled that array with
        /// GAMEF0..9, so the speaker is the 1-based vehicle type: 1 is gamef0.spr.
        /// </summary>
        [Test]
        public void TheFaceIsTheSpeakersVehicleType()
        {
            Assert.AreEqual("gamef0.spr", RaceComments.FaceSpriteIdFor(1));
            Assert.AreEqual("gamef4.spr", RaceComments.FaceSpriteIdFor(5));
            Assert.AreEqual("gamef9.spr", RaceComments.FaceSpriteIdFor(10));

            // 0 is "no comment", and the array has ten entries (0x531/count 0xA at 0x589A2)
            Assert.IsNull(RaceComments.FaceSpriteIdFor(0));
            Assert.IsNull(RaceComments.FaceSpriteIdFor(11));
        }

        /// <summary>
        /// The caption: FUN_0005842C finds the driver record whose +0x00 equals the speaker, then
        /// 0x58C55 prints "FINISHED" when +0x0D is set and the `%d` of +0x24 otherwise.  The original
        /// prints nothing when the search fails - the carry skips only the text.
        /// </summary>
        [Test]
        public void TheCaptionIsTheSpeakersRankOrFinished()
        {
            var drivers = new DriverRecordTable { Count = 3 };
            drivers.SetVehicleType(0, 1);
            drivers.SetRank(0, 10);
            drivers.SetVehicleType(1, 4);
            drivers.SetRank(1, 2);
            drivers.SetVehicleType(2, 7);
            drivers.SetRank(2, 1);
            drivers.SetFinished(2, true);

            Assert.AreEqual("10", RaceComments.CaptionFor(drivers, 1));
            Assert.AreEqual("2", RaceComments.CaptionFor(drivers, 4));
            Assert.AreEqual("FINISHED", RaceComments.CaptionFor(drivers, 7));

            // no record of that vehicle type: the face is drawn alone
            Assert.AreEqual("", RaceComments.CaptionFor(drivers, 5));
            Assert.AreEqual("", RaceComments.CaptionFor(null, 1));
        }

        /// <summary>The record's +0x00 is the .SMP name FUN_00024B4E resolves; 14 bytes, NUL padded.</summary>
        [Test]
        public void TheRecordNamesItsSample()
        {
            var record = new byte[RaceComments.RecordBytes];
            System.Text.Encoding.ASCII.GetBytes("EM56.SMP", 0, 8, record, 0);
            Assert.AreEqual("EM56.SMP", RaceComments.SampleNameOf(record));

            // the loader writes 'E' over the first byte (FUN_00049D67), so an empty record is "no name"
            Assert.IsNull(RaceComments.SampleNameOf(new byte[RaceComments.RecordBytes]));
            Assert.IsNull(RaceComments.SampleNameOf(null));
        }

        /// <summary>
        /// The four words the port reads: [0x54084] gates every message body, [0x52EDC] is the bank,
        /// [0x52EF4] the speaker (0x53061's return value) and [0x52EF8] the record being played.
        /// </summary>
        [Test]
        public void TheMessageStateIsTheMachinesWords()
        {
            var state = new byte[RaceComments.StateBytes];
            Write32(state, RaceComments.StateBank, 3);
            Write32(state, RaceComments.StateSpeaker, 7);
            Write32(state, RaceComments.StateRecord, 0x525E4);

            RaceComments.Snapshot snapshot = RaceComments.Parse(state, 1);
            Assert.IsTrue(snapshot.Enabled);
            Assert.AreEqual(7, snapshot.Speaker);
            Assert.AreEqual(0x525E4, snapshot.RecordPointer);

            // no bank loaded, or digital audio off, is "no comment" whatever the speaker word says
            state = new byte[RaceComments.StateBytes];
            Write32(state, RaceComments.StateSpeaker, 7);
            Assert.IsFalse(RaceComments.Parse(state, 1).Enabled);
            Assert.AreEqual(7, RaceComments.Parse(state, 1).Speaker);      // the caller gates on Enabled

            var loaded = new byte[RaceComments.StateBytes];
            Write32(loaded, RaceComments.StateBank, 3);
            Write32(loaded, RaceComments.StateSpeaker, 7);
            Assert.IsFalse(RaceComments.Parse(loaded, 0).Enabled);
        }

        /// <summary>
        /// The drawing constants, straight from the race loop: the blit at CX = 0x104, DX = 0x28 (52x48
        /// GAMEF), the caption 0x27 rows lower, centred in columns 0x104..0x137 in ink 0xFE.
        /// </summary>
        [Test]
        public void TheLayoutIsTheLoopsConstants()
        {
            Assert.AreEqual(260, RaceComments.FaceScreenX);
            Assert.AreEqual(40, RaceComments.FaceScreenY);
            Assert.AreEqual(52, RaceComments.FaceWidth);
            Assert.AreEqual(48, RaceComments.FaceHeight);
            Assert.AreEqual(79, RaceComments.CaptionRow);
            Assert.AreEqual(0xFE, RaceComments.CaptionColour);
            Assert.AreEqual(0x104, RaceComments.CaptionLeft);
            Assert.AreEqual(0x137, RaceComments.CaptionRight);

            // the HUD's own copy of them, against the screen's right edge
            Assert.AreEqual(8f, RaceHud.CommentFaceRight);
            Assert.AreEqual(320f - (260f + 26f), RaceHud.CommentCaptionCentre);
            Assert.AreEqual(79f, RaceHud.CommentCaptionTop);
        }

        /// <summary>
        /// Both pictures of a comment are drawn during a race, so they resolve through the track
        /// palette like the rest of the HUD - not through the archive's preceding Best Drivers screen.
        /// </summary>
        [Test]
        public void TheCommentPicturesUseTheTrackPalette()
        {
            Assert.AreEqual(SpritePaletteTable.TrackPalette,
                            SpritePaletteTable.SourceFor(Slipstream.Content.ContentId.Parse("gamef0.spr")));
            Assert.AreEqual(SpritePaletteTable.TrackPalette,
                            SpritePaletteTable.SourceFor(Slipstream.Content.ContentId.Parse("gamef9.spr")));
            Assert.AreEqual(SpritePaletteTable.TrackPalette, FontPaletteTable.ScreenFor("small.fnt"));
        }

        static void Write32(byte[] target, int offset, int value)
        {
            target[offset] = (byte)value;
            target[offset + 1] = (byte)(value >> 8);
            target[offset + 2] = (byte)(value >> 16);
            target[offset + 3] = (byte)(value >> 24);
        }
    }
}
