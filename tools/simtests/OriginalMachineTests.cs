using System;
using Slipstream.Sim;
using Xunit;

namespace SimTests
{
    /// <summary>
    /// The pieces the race scene needs to run the original program (docs/unity-plan.md §0b): the
    /// contract record read back from the machine, the measured front-end script the harness and the
    /// plugin must agree on, and the entity fields the ships are placed with.
    /// </summary>
    public class OriginalMachineTests
    {
        /// <summary>A record with a known value in every field the parser reads.</summary>
        static byte[] Record()
        {
            var b = new byte[SimulationState.RecordSize];
            Put32(b, 0x000, 7);                 // step
            Put64(b, 0x008, 0x1122334455667788);
            Put32(b, 0x010, 0x0002cb8d);        // pc
            Put64(b, 0x018, 0x0000003200001c92); // game clock
            Put32(b, 0x020, GameplayConstants.RaceModeSingleRace);
            Put16(b, 0x024, 6);
            Put16(b, 0x026, 6);
            Put16(b, 0x028, 5);
            Put16(b, 0x02a, 10);
            Put16(b, 0x02c, 10);
            Put16(b, 0x02e, 0);
            Put32(b, 0x030, -0x4000);
            Put32(b, 0x034, 0x2000);
            Put32(b, 0x038, 1);
            b[0x040 + 0x00] = 7;                // driver 0's vehicle type
            Put16(b, 0x040 + 0x1a, 0x06cc);     // ... and its entity handle (entity 10)
            Put32(b, 0x34c + 0xae + 0x14, 0x00400000);   // entity 1's x
            Put16(b, 0x34c + 0xae + 0x5a, -0x1F20);      // ... and its direction: -0x1F20, 0x2000, 1
            Put16(b, 0x34c + 0xae + 0x5c, 0x2000);
            Put16(b, 0x34c + 0xae + 0x5e, 1);
            Put32(b, 0x10e4, 87);
            Put32(b, 0x10e8, 1425);
            Put32(b, 0x10ec, 11);
            Put16(b, 0x10f0, 0x1234);
            Put16(b, 0x10f2, 0x5678);
            Put16(b, 0x10f4, 0x9abc);
            return b;
        }

        static void Put16(byte[] b, int o, int v)
        {
            b[o] = (byte)v;
            b[o + 1] = (byte)(v >> 8);
        }

        static void Put32(byte[] b, int o, int v)
        {
            Put16(b, o, v & 0xffff);
            Put16(b, o + 2, (v >> 16) & 0xffff);
        }

        static void Put64(byte[] b, int o, ulong v)
        {
            Put32(b, o, (int)(uint)v);
            Put32(b, o + 4, (int)(uint)(v >> 32));
        }

        [Fact]
        public void ARecordParsesIntoTheContractFields()
        {
            var st = OriginalMachine.Parse(Record());

            Assert.Equal(7u, st.Step);
            Assert.Equal(0x1122334455667788ul, st.Polls);
            Assert.Equal(0x0002cb8du, st.Pc);
            Assert.Equal(0x0000003200001c92ul, st.GameClock);
            Assert.Equal((uint)GameplayConstants.RaceModeSingleRace, st.Phase);
            Assert.Equal(6, st.Track);
            Assert.Equal(6, st.Laps);
            Assert.Equal(5, st.Countdown);
            Assert.Equal(10, st.Drivers);
            Assert.Equal(10, st.Opponents);
            Assert.Equal(-0x4000, st.AxisYaw);
            Assert.Equal(0x2000, st.AxisPitch);
            Assert.Equal(87u, st.FrameDelta);
            Assert.Equal(1425u, st.DeltaScale);
            Assert.Equal(11u, st.InverseDelta);
            Assert.Equal(0x1234, st.RngA);
            Assert.Equal(0x5678, st.RngB);
            Assert.Equal(0x9abc, st.RngC);
        }

        /// <summary>The two record arrays keep the game's own byte offsets after a round trip.</summary>
        [Fact]
        public void TheRecordArraysKeepTheirOffsets()
        {
            var raw = Record();
            var st = OriginalMachine.Parse(raw);

            var race = new RaceState();
            race.Restore(st);

            Assert.Equal(10, race.Drivers.Count);
            Assert.Equal(7, race.Drivers.VehicleType(0));
            Assert.Equal(0x06cc, race.Drivers.EntityHandle(0));
            Assert.Equal(10, RaceSimulation.EntityIndexOf(race.Drivers.EntityHandle(0)));
            Assert.Equal(0x00400000, race.Entities.X(1));
            Assert.Equal(-0x1F20, race.Entities.DirectionX(1));
            Assert.Equal(0x2000, race.Entities.DirectionY(1));
            Assert.Equal(1, race.Entities.DirectionZ(1));
        }

        /// <summary>
        /// The front-end walk is measured data (tools/README.md "A real Single Race through the
        /// menus"); the strings here are what the harness is given, so a change to the script is a
        /// deliberate change to this test.
        /// </summary>
        [Fact]
        public void TheFrontEndScriptIsTheMeasuredOne()
        {
            Assert.Equal(
                "400000:1c:100000,600000:39:100000,800000:1c:100000,e00000:1c:100000," +
                "1100000:1c:100000,1600000:1c:100000,1d00000:1c:100000,2200000:1c:100000",
                OriginalRaceScript.PressSpec());

            // One Player (60,33), the Single Race row (60,55), the vehicle, Accept, Arizona, Start.
            Assert.StartsWith("c90000:1:-100:-67,cb0000:2:0:0,cd0000:4:0:0,d00000:1:0:22,",
                              OriginalRaceScript.MouseSpec(RaceBootMode.SingleRace));
            Assert.StartsWith("c90000:1:-100:-67,cb0000:2:0:0,cd0000:4:0:0,d00000:1:0:5,",
                              OriginalRaceScript.MouseSpec(RaceBootMode.Practice));
            Assert.Contains("1a00000:1:213:60", OriginalRaceScript.MouseSpec(RaceBootMode.SingleRace));
            Assert.EndsWith("2100000:1:-173:143,2110000:2:0:0,2120000:4:0:0",
                            OriginalRaceScript.MouseSpec(RaceBootMode.SingleRace));
        }

        /// <summary>The eight screen confirmations are Enter and Space, 100 000 polls apart.</summary>
        [Fact]
        public void EveryScriptedPressHoldsItsKey()
        {
            foreach (var p in OriginalRaceScript.Presses)
            {
                Assert.True(p.ReleaseAt > p.At);
                Assert.Equal(0x100000ul, p.ReleaseAt - p.At);
                Assert.True(p.Scan == 0x1c || p.Scan == 0x39);
            }
            Assert.Equal(8, OriginalRaceScript.Presses.Count);
            Assert.Equal(18, OriginalRaceScript.Clicks(RaceBootMode.SingleRace).Count);
        }

        /// <summary>
        /// The entity's direction is three signed 16-bit components with 0x4000 = 1.0; measured against
        /// the movement of every AI car in a Single Race (dot 0.99..1.00).  The scene turns it into a
        /// rotation, the record keeps the units.
        /// </summary>
        [Fact]
        public void TheEntityDirectionIsSixteenBitUnits()
        {
            var st = OriginalMachine.Parse(Record());
            var race = new RaceState();
            race.Restore(st);

            Assert.Equal(-0x1F20 / 16384f, race.Entities.DirectionX(1) / 16384f, 5);
            Assert.Equal(0x2000 / 16384f, race.Entities.DirectionY(1) / 16384f, 5);
            Assert.Equal(1 / 16384f, race.Entities.DirectionZ(1) / 16384f, 5);
        }
    }
}
