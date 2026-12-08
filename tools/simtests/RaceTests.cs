using System;
using System.IO;
using Slipstream.Content;
using Slipstream.Sim;
using Xunit;

namespace SimTests
{
    /// <summary>
    /// The race's Tier A foundation (docs/unity-plan.md Step 3): the track graph's containment, the
    /// spawn state a Practice race starts from, the lap transition, the countdown, contact damage, and
    /// the simulation-state stream - each pinned to a number measured from the running game
    /// (tools/README.md, docs/formats/records.md, docs/formats/track.md).
    /// </summary>
    public class RaceTests
    {
        // Arizona is the game's track 6 and the data calls it CAN (docs/formats/constants.md avoids
        // the screen label).  Its finish pair is 0x087A / 0x1EB2 (tools/README.md, line 841 table).
        const int FirstSlot = 0x087A;
        const int LastSlot = 0x1EB2;

        static string Root()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "docs", "formats", "track.md"))) return dir.FullName;
                dir = dir.Parent;
            }
            return Directory.GetCurrentDirectory();
        }

        static string ArchivePath() => Path.Combine(Root(), "res", "game", "SLIPCD.RES");

        // The archive is the user's copy and is git-ignored, so the tests that need the real track skip
        // when it is absent; the rule tests that need only a graph build a synthetic track instead.
        static TrackModel ArizonaOrNull()
        {
            string path = ArchivePath();
            if (!File.Exists(path)) return null;

            var opened = ResArchive.Open(path);
            Assert.True(opened.Ok, "cannot open " + path + ": " + opened.Problem);
            using (var archive = opened.Value)
            {
                var trd = archive.Read(ContentId.FromEntry("CAN", ".TRD"));
                var trc = archive.Read(ContentId.FromEntry("CAN", ".TRC"));
                if (!trd.Ok) Assert.Fail("CAN.TRD: " + trd.Problem);
                if (!trc.Ok) Assert.Fail("CAN.TRC: " + trc.Problem);
                return TrackModel.Parse("can", trd.Value, trc.Value);
            }
        }

        [Fact]
        public void TheArizonaGraphHasItsMeasuredFinishPair()
        {
            var track = ArizonaOrNull();
            if (track == null) return;                    // no user copy: nothing to parse

            Assert.Equal(FirstSlot, track.FirstSlot);
            Assert.Equal(LastSlot, track.LastSlot);

            var first = track.SlotAt(FirstSlot);
            var last = track.SlotAt(LastSlot);
            Assert.Equal(0x6543, first.BoxOffset);        // the box named in tools/README.md
            Assert.Equal(0x6120, last.BoxOffset);
            Assert.Equal(69.228f, first.Origin.X, 2);
            Assert.Equal(68.788f, last.Origin.X, 2);
            Assert.Equal(57.5625f, last.Origin.Z, 4);
        }

        [Fact]
        public void TheContainmentTestIsTheBoundsOfTheSlotBox()
        {
            var track = ArizonaOrNull();
            if (track == null) return;

            var last = track.SlotAt(LastSlot);
            Assert.True(track.Contains(LastSlot, last.Origin.RawX, last.Origin.RawY, last.Origin.RawZ));

            // the origin sits inside the box, so a point four world units away on x must be outside a
            // slot box (the widest bound measured on the ten tracks is under two units)
            Assert.True(track.TryGetBox(last.BoxOffset, out var box), "the last slot names no box");
            Assert.True(box.YHi - box.YLo > 0, "the last slot's box has no height");

            Assert.False(track.Contains(LastSlot, last.Origin.RawX + 65536 * 4096, last.Origin.RawY,
                                        last.Origin.RawZ));

            // and a slot whose box has no geometry is never enterable
            foreach (var slot in track.Slots)
                if (slot.BoxOffset != 0 && track.TryGetBox(slot.BoxOffset, out var sb) && sb.PanelOffset == 0)
                {
                    Assert.False(track.Contains(slot.Offset, slot.Origin.RawX, slot.Origin.RawY, slot.Origin.RawZ));
                    break;
                }
        }

        [Fact]
        public void TheSpawnSlotIsTheTracksLastSlot()
        {
            var track = ArizonaOrNull();
            if (track == null) return;

            // the measured driver record at the race load: +0x28 = 0x1EB2, +0x1A = 0xAE
            var record = PracticeSpawn(track).Drivers;
            Assert.Equal<ushort>(0x1EB2, record.Slot(0));
            Assert.Equal(0xAE, record.EntityHandle(0));
            Assert.Equal(7, record.VehicleType(0));
            Assert.Equal(750u, record.Cash(0));
            Assert.Equal<ushort>(1, record.FieldIndex(0));
            Assert.Equal<ushort>(1, record.Rank(0));
            Assert.Equal<ushort>(0xFFFF, record.BestLapWord(0, 0));
        }

        [Fact]
        public void TheSlotStaysPutUntilTheCraftCrossesIntoANeighbour()
        {
            var track = ArizonaOrNull();
            if (track == null) return;

            var last = track.SlotAt(LastSlot);
            Assert.Equal(LastSlot, track.StepSlot(LastSlot, last.Origin.RawX, last.Origin.RawY, last.Origin.RawZ));

            // the last slot's first neighbour is the first slot (their boxes touch at the line)
            Assert.Equal(FirstSlot, track.SlotAt(LastSlot).Neighbour0);
            var first = track.SlotAt(FirstSlot);
            Assert.Equal(FirstSlot,
                         track.StepSlot(LastSlot, first.Origin.RawX, first.Origin.RawY, first.Origin.RawZ));
        }

        [Fact]
        public void TheLapTransitionIsLastToFirst()
        {
            var track = ArizonaOrNull();
            if (track == null) return;

            var drivers = PracticeSpawn(track).Drivers;
            Assert.Equal<ushort>(LastSlot, drivers.Slot(0));

            // a slot that is neither finish slot is just a slot change
            Assert.Equal(LapCrossing.None, RaceRules.ObserveSlot(drivers, 0, track, 0x0858));
            Assert.Equal<ushort>(0x0858, drivers.Slot(0));

            // from the last slot to the first one is the lap
            drivers.SetSlot(0, LastSlot);
            Assert.Equal(LapCrossing.Lap, RaceRules.ObserveSlot(drivers, 0, track, FirstSlot));
            Assert.Equal<ushort>(FirstSlot, drivers.Slot(0));
            Assert.Equal<ushort>(1, drivers.Lap(0));

            // first -> last is the backwards bounce, and a second last -> first is swallowed
            Assert.Equal(LapCrossing.Backwards, RaceRules.ObserveSlot(drivers, 0, track, LastSlot));
            Assert.Equal<ushort>(1, drivers.Backwards(0));
            Assert.Equal(LapCrossing.Swallowed, RaceRules.ObserveSlot(drivers, 0, track, FirstSlot));
            Assert.Equal<ushort>(0, drivers.Backwards(0));
            Assert.Equal<ushort>(1, drivers.Lap(0));
        }

        [Fact]
        public void TheCountdownCountsOneSecondPerStep()
        {
            var state = CountdownState.Start();
            Assert.Equal<ushort>(5, state.Count);
            Assert.Equal<ushort>(1000, state.Timer);

            // a full second of 14 ms frames is 72 frames (71 * 14 = 994, the 72nd underflows)
            int steps = 0;
            while (state.Count == 5 && steps < 200)
            {
                RaceRules.AdvanceCountdown(ref state, 14);
                steps++;
            }
            Assert.Equal(72, steps);
            Assert.Equal<ushort>(4, state.Count);

            // and it stops at zero
            for (int i = 0; i < 1000; i++) RaceRules.AdvanceCountdown(ref state, 1000);
            Assert.Equal<ushort>(0, state.Count);
        }

        [Fact]
        public void ContactsAddAndClampDamage()
        {
            var drivers = new DriverRecordTable();
            drivers.Count = 1;

            RaceRules.ApplyContact(drivers, 0, GameplayConstants.DamageEnginePerContact,
                                   GameplayConstants.DamageControlPerContact);
            Assert.Equal(0x20000, drivers.EngineDamage(0));      // 2.0 after one contact
            Assert.Equal(0x10000, drivers.ControlDamage(0));     // 1.0

            // fifteen contacts measured 30.0 / 15.0 in the HUD
            for (int i = 0; i < 14; i++)
                RaceRules.ApplyContact(drivers, 0, GameplayConstants.DamageEnginePerContact,
                                       GameplayConstants.DamageControlPerContact);
            Assert.Equal(30 << 16, drivers.EngineDamage(0));
            Assert.Equal(15 << 16, drivers.ControlDamage(0));

            for (int i = 0; i < 100; i++)
                RaceRules.ApplyContact(drivers, 0, GameplayConstants.DamageEnginePerContact,
                                       GameplayConstants.DamageControlPerContact);
            Assert.Equal(GameplayConstants.DamageClamp, drivers.EngineDamage(0));
        }

        [Fact]
        public void TheStateRoundTripsThroughTheContract()
        {
            var state = new RaceState
            {
                Phase = GameplayConstants.RaceModePractice,
                Track = 6,
                Laps = 1,
                Countdown = 0,
                Opponents = 10,
                GameClock = 0x157BFF240000UL,
                FrameDelta = 43,
                DeltaScale = 655,
                InverseDelta = 23,
                RngA = 0x5A4A,
                RngB = 0x0248,
                RngC = 0xB753,
                AxisYaw = 0x1234,
                AxisPitch = -0x1234,
                AxisRoll = 7,
            };
            state.Drivers.Count = 1;
            state.Drivers.SetVehicleType(0, 7);
            state.Drivers.SetSlot(0, LastSlot);
            state.Entities.SetHandler(1, 0x5047C);
            state.Entities.SetX(1, 0x442295);

            using (var stream = new MemoryStream())
            {
                SnapshotWriter.WriteHeader(stream);
                SnapshotWriter.Write(stream, state.Snapshot(0));
                var trace = RaceTrace.Parse(stream.ToArray());

                Assert.Equal(1, trace.Count);
                var restored = new RaceState();
                restored.Restore(trace.RecordAt(0));
                Assert.Equal<ushort>(6, restored.Track);
                Assert.Equal(0x157BFF240000UL, restored.GameClock);
                Assert.Equal(1, restored.Drivers.Count);
                Assert.Equal(7, restored.Drivers.VehicleType(0));
                Assert.Equal<ushort>(LastSlot, restored.Drivers.Slot(0));
                Assert.Equal(0x5047Cu, restored.Entities.Handler(1));
                Assert.Equal(0x442295, restored.Entities.X(1));
            }
        }

        [Fact]
        public void TheCapturedPracticeRaceReadsBackWithItsMeasuredSpawn()
        {
            string path = Path.Combine(Root(), "build32", "practice-arizona.simrec");
            if (!File.Exists(path)) return;               // the capture is a measurement, regenerable

            var trace = RaceTrace.Load(path);
            int index = trace.FirstDrivenRaceIndex();
            Assert.True(index >= 0, "the capture holds no driven race record");

            var state = trace.StateAt(index);
            Assert.Equal((uint)GameplayConstants.RaceModePractice, state.Phase);
            Assert.Equal<ushort>(6, state.Track);
            Assert.Equal<ushort>(1, state.Drivers.Count);
            Assert.Equal<ushort>(0x1EB2, state.Drivers.Slot(0));
            Assert.Equal(0xAE, state.Drivers.EntityHandle(0));

            // entity 1 is the player's car at the slot's own origin (the dump in the plan's proof)
            Assert.Equal(0x5047Cu, state.Entities.Handler(1));
            Assert.InRange(state.Entities.X(1) / 65536.0, 68.1, 68.2);
            Assert.InRange(state.Entities.Y(1) / 65536.0, 16.6, 16.7);
            Assert.InRange(state.Entities.Z(1) / 65536.0, 62.2, 62.3);
        }

        [Fact]
        public void AFrameCopiesTheInputAndKeepsTheCraftInItsSlot()
        {
            var track = ArizonaOrNull();
            if (track == null) return;

            var state = PracticeSpawn(track);
            var race = new RaceSimulation(track, state);
            var clock = new SimulationClock();
            uint delta = clock.Advance(1);
            var frame = new SimFrame(clock.Retraces, clock.Milliseconds, delta, clock.DeltaScale,
                                     clock.InverseDelta, clock.Accumulator);

            race.Step(new RaceInput(0x1000, -0x0800, 0x0400, GameplayConstants.ButtonThrottle), frame);

            Assert.Equal(0x1000, state.AxisYaw);
            Assert.Equal(-0x0800, state.AxisPitch);
            Assert.Equal(0x0400, state.AxisRoll);
            Assert.Equal(clock.Accumulator, state.GameClock);
            Assert.Equal(delta, state.FrameDelta);
            Assert.Equal<ushort>(LastSlot, state.Drivers.Slot(0));                     // nothing moved the craft

            // the countdown gate zeroes the axes and clears throttle/fire while it runs
            state.Countdown = 5;
            race.StartCountdown();
            race.Step(new RaceInput(0x1000, -0x0800, 0x0400, 3), frame);
            Assert.Equal(0, state.AxisYaw);
            Assert.Equal(0, race.Input.Buttons & GameplayConstants.ButtonThrottle);
            Assert.Equal(0, race.Input.Buttons & GameplayConstants.ButtonFire);
        }

        static RaceState PracticeSpawn(TrackModel track)
        {
            var state = new RaceState();
            var drivers = state.Drivers;
            drivers.Count = 1;
            drivers.SetVehicleType(0, 7);
            drivers.SetCash(0, 750);
            drivers.SetFieldIndex(0, 1);
            drivers.SetEntityHandle(0, 0xAE);
            drivers.SetRank(0, 1);
            drivers.SetSlot(0, track.LastSlot);
            drivers.SetBestLapWordsAbsent(0);
            return state;
        }
    }
}
