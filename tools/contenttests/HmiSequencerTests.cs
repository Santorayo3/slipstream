using System;
using System.Collections.Generic;
using System.Text;
using Slipstream.Content;
using Slipstream.Game;
using Xunit;

namespace ContentTests
{
    /// <summary>
    /// The HMI sequencer (docs/formats/hmp.md, "The HMI sequencer").  The loop is checked against
    /// the period measured on the translation's own OPL2 write stream (INGAME3 recurs every 6711
    /// ticks), the theme jump against the branch table: a jump to a branch record restarts every
    /// track at that record's offset, whenever it happens.
    /// </summary>
    public class HmiSequencerTests
    {
        static byte[] Read(string name)
        {
            string archive = TestContent.Archive();
            if (TestContent.Skipped(archive)) return null;
            return TestContent.ReadEntry(archive, name, ".HMP");
        }

        static HmpFile Load(string name) => HmpFile.Parse(Read(name), name + ".HMP").Value;

        /// <summary>The tick of every controller 119 trigger, sampled to the tick.</summary>
        static List<long> TriggerTicks(HmpFile hmp, int sampleRate, int seconds)
        {
            var seq = new HmiSequencer(sampleRate);
            var ticks = new List<long>();
            long sample = 0;
            seq.Trigger = value => ticks.Add((long)Math.Round(sample * (double)hmp.TicksPerSecond / sampleRate));
            seq.Play(hmp);
            long total = (long)sampleRate * seconds;
            for (long i = 0; i < total; i++) { seq.Advance(1); sample++; }
            return ticks;
        }

        [Fact]
        public void TheLoopRepeatsAtThePeriodMeasuredOnTheOriginal()
        {
            var source = Read("INGAME3");
            if (source == null) return;

            var hmp = Load("INGAME3");
            var ticks = TriggerTicks(hmp, 44100, 100);

            // The trigger cycle is the loop: the measured OPL2 write stream of the translation
            // recurs every 6711 ticks (55.925 s at 120 ticks a second, docs/formats/hmp.md).
            Assert.True(ticks.Count >= 20, "only " + ticks.Count + " triggers in 100 s");
            for (int i = 0; i + 14 < ticks.Count; i++)
                Assert.Equal(6711, ticks[i + 14] - ticks[i]);
        }

        [Fact]
        public void TheThemeJumpRestartsEveryTrackAtTheBranchRecord()
        {
            var source = Read("INTRO");
            if (source == null) return;

            var hmp = Load("INTRO");
            var branch = 0xB5;   // the last of the ten craft themes, table 0x55F24

            string early = After(hmp, 10, branch);
            string late = After(hmp, 20, branch);
            string none = After(hmp, 10, -1);

            Assert.Equal(early, late);          // the jump is position independent
            Assert.NotEqual(early, none);       // and is what changes the music
            Assert.NotEqual("", early);
        }

        /// <summary>The MIDI events of the six seconds after a jump to <paramref name="branch"/> at <paramref name="atSeconds"/>.</summary>
        static string After(HmpFile hmp, int atSeconds, int branch)
        {
            const int sampleRate = 44100;
            var seq = new HmiSequencer(sampleRate);
            var log = new StringBuilder();
            bool record = false;
            seq.MidiOut = (channel, command, data1, data2) =>
            {
                if (!record) return;
                log.Append(channel).Append('/').Append(command.ToString("X2")).Append('/')
                   .Append(data1.ToString("X2")).Append('/').Append(data2.ToString("X2")).Append(' ');
            };
            seq.Play(hmp);
            for (int s = 0; s < atSeconds; s++) seq.Advance(sampleRate);
            if (branch >= 0) seq.JumpToBranch(branch);
            record = true;
            for (int s = 0; s < 6; s++) seq.Advance(sampleRate);
            return log.ToString();
        }

        [Fact]
        public void TheSequencesWithoutALoopEndOnTheirLastTrack()
        {
            var source = Read("WIN");
            if (source == null) return;

            var hmp = Load("WIN");
            var seq = new HmiSequencer(44100);
            int notes = 0;
            seq.MidiOut = (channel, command, data1, data2) =>
            {
                if (command == 0x90 && data2 > 0) notes++;
            };
            seq.Play(hmp);

            int second = 0;
            while (second < 40 && !seq.EndOfSequence)
            {
                seq.Advance(44100);
                second++;
            }

            Assert.True(seq.EndOfSequence, "WIN.HMP never ended");
            Assert.InRange(second, 15, 20);   // the header's 17 s
            Assert.Equal(318, notes);         // the entry's note-on count
        }
    }
}
