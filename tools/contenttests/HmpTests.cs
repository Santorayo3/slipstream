using System;
using System.Security.Cryptography;
using Slipstream.Content;
using Xunit;

namespace ContentTests
{
    /// <summary>
    /// The HMI "HMIMIDIP" music entries (docs/formats/hmp.md).  The structural proof is the file:
    /// every track tiles the header's end pointer and its event stream ends on its own end-of-track
    /// meta.  The conversion proof is an independent implementation: the MIT hmi2mid converter with
    /// its track base moved to this release's 0x388, whose seven outputs are pinned by SHA-256 below.
    /// </summary>
    public class HmpTests
    {
        static byte[] Read(string name)
        {
            string archive = TestContent.Archive();
            if (TestContent.Skipped(archive)) return null;
            return TestContent.ReadEntry(archive, name, ".HMP");
        }

        [Theory]
        [InlineData("INTRO", 10, 69835, "84a92eae7292a18cc2bf4c326f8ffcb808563aa4cb62be65fd81d6644d4f3c05")]
        [InlineData("INGAME2", 8, 27700, "ec838830951b0387ad96939e3b2a1c411f2940018e9a0e5f3727abfa988d202b")]
        [InlineData("INGAME3", 14, 115706, "14bd09e3d03984484235d0dde419e3e18d1bd77b74b8e1ef1d0d70e03c4b0cf0")]
        [InlineData("INGAME4", 11, 29957, "36640538061867387ea3692009710a4bd1536f1d82b770b574feb35b0adc13b6")]
        [InlineData("INGAME6", 7, 19234, "bce7a1e078c47b7079604a2882bdb508176d16c804b2e195338783d0ec600521")]
        [InlineData("WIN", 6, 2846, "cca961630909b387dcf9675bd08b008a5c4086d7d4536dd68ead5bdf852568a4")]
        [InlineData("LOSE", 6, 1903, "5ba4fab3ec9749a5fc6d7ad3811645ae31c320fdeabd4e6cfff68b60db519067")]
        public void TheSevenSequencesConvertToTheReferenceGeneralMidi(string name, int tracks, int bytes,
                                                                      string sha256)
        {
            var source = Read(name);
            if (source == null) return;

            var parsed = HmpFile.Parse(source, name + ".HMP");
            Assert.True(parsed.Ok, parsed.Problem?.ToString());
            var hmp = parsed.Value;

            Assert.Equal(tracks, hmp.TrackCount);
            Assert.Equal(384, hmp.TimeBase);
            Assert.Equal(120, hmp.TicksPerSecond);
            Assert.Equal(tracks, hmp.GeneralMidiTrackCount);
            Assert.True(hmp.HasGeneralMidiArrangement);

            for (int i = 0; i < hmp.Tracks.Count; i++)
            {
                var track = hmp.Tracks[i];
                Assert.Equal(i, track.Number);
                Assert.InRange(track.Channel, 0, 15);
                Assert.True(track.ByteLength >= HmpFile.TrackHeaderBytes);
                if (i > 0) Assert.Contains(0, track.Devices);   // every shipped part lists General MIDI
                Assert.True(track.EventCount > 0);
            }

            var midi = hmp.ToStandardMidi();
            Assert.Equal(bytes, midi.Length);
            Assert.Equal(sha256, Sha256(midi));

            // MThd: format 1, one MTrk per included track, the HMI time base as the division.
            Assert.Equal("MThd", System.Text.Encoding.ASCII.GetString(midi, 0, 4));
            Assert.Equal(6, BigEndian32(midi, 4));
            Assert.Equal(1, BigEndian16(midi, 8));
            Assert.Equal(tracks, BigEndian16(midi, 10));
            Assert.Equal(384, BigEndian16(midi, 12));

            // the chunks tile the file exactly and every MTrk ends on its own end-of-track meta
            int at = 14;
            int chunks = 0;
            while (at < midi.Length)
            {
                Assert.Equal("MTrk", System.Text.Encoding.ASCII.GetString(midi, at, 4));
                int length = BigEndian32(midi, at + 4);
                int end = at + 8 + length;
                Assert.True(end <= midi.Length, "MTrk runs past the file");
                Assert.Equal(0xFF, midi[end - 3]);
                Assert.Equal(0x2F, midi[end - 2]);
                Assert.Equal(0x00, midi[end - 1]);
                at = end;
                chunks++;
            }
            Assert.Equal(tracks, chunks);
        }

        [Fact]
        public void TheConductorCarriesTheTempoAndThePartsCarryTheirDevices()
        {
            var source = Read("WIN");
            if (source == null) return;

            var hmp = HmpFile.Parse(source, "WIN.HMP").Value;
            var midi = hmp.ToStandardMidi();

            // The conductor chunk is first: delta 0, the 120 BPM tempo, then its own end-of-track.
            Assert.Equal("MTrk", System.Text.Encoding.ASCII.GetString(midi, 14, 4));
            Assert.Equal(0x00, midi[22]);
            Assert.Equal(0xFF, midi[23]);
            Assert.Equal(0x51, midi[24]);
            Assert.Equal(0x03, midi[25]);
            Assert.Equal(0x07, midi[26]);
            Assert.Equal(0xA1, midi[27]);
            Assert.Equal(0x20, midi[28]);

            // The device lists become track names; the channel's priority is appended for part tracks.
            Assert.Contains("[GUFW]", System.Text.Encoding.ASCII.GetString(midi));
            Assert.Contains("[GUMF9]", System.Text.Encoding.ASCII.GetString(midi));
        }

        [Fact]
        public void CorruptHeadersAndTruncatedTracksAreRejected()
        {
            var source = Read("WIN");
            if (source == null) return;

            var bad = (byte[])source.Clone();
            bad[0] = (byte)'X';
            AssertProblem(bad, ContentError.BadFormat);

            bad = (byte[])source.Clone();
            SyntheticContent.PutU32(bad, 0x30, 0);
            AssertProblem(bad, ContentError.BadHeader);

            bad = (byte[])source.Clone();
            SyntheticContent.PutU32(bad, 0x38, 0);
            AssertProblem(bad, ContentError.BadHeader);

            bad = (byte[])source.Clone();
            SyntheticContent.PutU32(bad, 0x20, (uint)bad.Length + 1);
            AssertProblem(bad, ContentError.BadHeader);

            // A track number that disagrees with its table position is a header problem.
            bad = (byte[])source.Clone();
            int second = HmpFile.HeaderBytes + (int)BitConverter.ToUInt32(source, HmpFile.HeaderBytes + 4);
            SyntheticContent.PutU32(bad, second, 7);
            AssertProblem(bad, ContentError.BadHeader);

            // One byte added to a track's length cuts its event stream short of its end-of-track.
            bad = (byte[])source.Clone();
            SyntheticContent.PutU32(bad, second + 4,
                BitConverter.ToUInt32(bad, second + 4) + 1);
            AssertProblem(bad, ContentError.BadFormat);

            // No end-of-track meta: the last track's 0x2F becomes an unknown meta type.
            bad = (byte[])source.Clone();
            int dataEnd = (int)BitConverter.ToUInt32(source, 0x20);
            bad[dataEnd - 2] ^= 0x01;
            AssertProblem(bad, ContentError.BadFormat);
        }

        [Theory]
        [InlineData("INTRO", 22)]
        [InlineData("INGAME2", 8)]
        [InlineData("INGAME3", 7)]
        [InlineData("INGAME4", 8)]
        [InlineData("INGAME6", 8)]
        [InlineData("WIN", 0)]
        [InlineData("LOSE", 0)]
        public void TheRuntimeArrangementKeepsTheLoopControllersAsEvents(string name, int markers)
        {
            var source = Read(name);
            if (source == null) return;

            var hmp = HmpFile.Parse(source, name + ".HMP").Value;
            byte[] text = hmp.ToStandardMidi();
            byte[] runtime = hmp.ToStandardMidi(true);

            int found = 0;
            for (int track = 0; track < hmp.GeneralMidiTrackCount; track++)
            {
                var exported = Events(text, track);
                var kept = Events(runtime, track);

                int keptAt = 0;
                for (int i = 0; i < exported.Count; i++)
                {
                    var e = exported[i];
                    if (e.Text == "Loop start" || e.Text == "Loop end")
                    {
                        var cc = kept[keptAt++];
                        Assert.Equal(0xB0, cc.Status);
                        Assert.Equal(e.Text == "Loop start" ? 110 : 111, cc.Data1);
                        Assert.Equal(e.Tick, cc.Tick);
                        if (cc.Data1 == 110) Assert.Equal(255, cc.Data2);   // the driver's loop count
                        found++;
                        continue;
                    }
                    Assert.Equal(e.Tick, kept[keptAt].Tick);
                    Assert.Equal(e.Status, kept[keptAt].Status);
                    Assert.Equal(e.Data1, kept[keptAt].Data1);
                    Assert.Equal(e.Data2, kept[keptAt].Data2);
                    keptAt++;
                }
                Assert.Equal(kept.Count, keptAt);
            }

            // the loop controllers each entry carries: INGAME3 ends on a CC110 loop start with no
            // CC111 after it, so its controllers do not pair up
            Assert.Equal(markers, found);
            if (markers > 0) Assert.NotEqual(text.Length, runtime.Length);
        }

        [Theory]
        [InlineData("INTRO", "BF 81 BE 83 BD 85 BC 87 BB 89 BA 8B B9 8D B8 8F B7 91 B6 93 B5 95")]
        [InlineData("INGAME2", "BE 81 BD 83 BC 85 BB 87")]
        [InlineData("INGAME3", "BE 81 BD 83 BC 85 BB 87")]
        [InlineData("INGAME4", "BF 81 BE 83 BD 85 BC 87")]
        [InlineData("INGAME6", "BE 81 BD 83 BC 85 BB 87")]
        [InlineData("WIN", "")]
        [InlineData("LOSE", "")]
        public void TheBranchTableCarriesTheLoopAndThemeRecords(string name, string expectedIds)
        {
            var source = Read(name);
            if (source == null) return;

            var hmp = HmpFile.Parse(source, name + ".HMP").Value;

            // the conductor has no branches; every part carries the same ids in the same order:
            // the loop ids (0x81, 0x83, ..) and the themes - INTRO's ten craft themes 0xB5..0xBE
            // plus the default 0xBF, a race's four
            var ids = new System.Text.StringBuilder();
            foreach (var record in hmp.Branches(1))
            {
                if (ids.Length > 0) ids.Append(' ');
                ids.Append(record.Id.ToString("X2"));
            }
            Assert.Equal(expectedIds, ids.ToString());

            int perTrack = expectedIds.Length == 0 ? 0 : expectedIds.Split(' ').Length;
            Assert.Empty(hmp.Branches(0));
            for (int track = 1; track < hmp.TrackCount; track++)
            {
                var other = hmp.Branches(track);
                Assert.Equal(perTrack, other.Count);
                for (int i = 0; i < perTrack; i++) Assert.Equal(hmp.Branches(1)[i].Id, other[i].Id);
            }
            if (perTrack == 0) return;

            // a record's fields: the offset is inside the track, the loop count starts at 0 (CC109
            // writes it at run time) and the controller list is controller 119 pairs
            foreach (var record in hmp.Branches(1))
            {
                Assert.InRange(record.Offset, 0, hmp.Tracks[1].ByteLength - HmpFile.TrackHeaderBytes);
                Assert.Equal(0, record.LoopCount);
                Assert.Equal(0, record.Cc.Count % 2);
                for (int i = 0; i < record.Cc.Count; i += 2) Assert.Equal(0x77, record.Cc[i]);
            }

            // the default theme's record opens on the entry's first section marker
            if (name == "INTRO")
            {
                HmpBranch first = hmp.Branches(1)[0];
                Assert.Equal(0xBF, first.Id);
                Assert.Equal(0x4F, first.Offset);
                Assert.Equal(2, first.Cc.Count);
                Assert.Equal(0, first.Cc[1]);
            }
        }

        readonly struct SmfEvent
        {
            public SmfEvent(long tick, int status, int data1, int data2, string text)
            {
                Tick = tick; Status = status; Data1 = data1; Data2 = data2; Text = text;
            }

            public long Tick { get; }
            public int Status { get; }
            public int Data1 { get; }
            public int Data2 { get; }
            public string Text { get; }
        }

        /// <summary>One MTrk chunk of a Standard MIDI File, as events in the order they are written.</summary>
        static System.Collections.Generic.List<SmfEvent> Events(byte[] smf, int track)
        {
            int at = 14;
            for (int i = 0; i < track; i++) at += 8 + BigEndian32(smf, at + 4);
            int end = at + 8 + BigEndian32(smf, at + 4);
            int p = at + 8;
            long tick = 0;
            int running = 0;
            var list = new System.Collections.Generic.List<SmfEvent>();

            while (p < end)
            {
                long delta = 0;
                int shift = 0;
                while (true)
                {
                    byte b = smf[p++];
                    delta |= (long)(b & 0x7F) << shift;
                    shift += 7;
                    if ((b & 0x80) == 0) break;
                }
                tick += delta;

                int status = smf[p];
                if (status >= 0x80) { p++; running = status; }
                else status = running;

                if (status == 0xFF)
                {
                    int type = smf[p++];
                    int length = smf[p++];
                    string text = type == 0x01
                        ? System.Text.Encoding.ASCII.GetString(smf, p, length)
                        : null;
                    p += length;
                    list.Add(new SmfEvent(tick, status, type, 0, text));
                }
                else
                {
                    int count = ((status & 0xF0) == 0xC0 || (status & 0xF0) == 0xD0) ? 1 : 2;
                    int data1 = smf[p++];
                    int data2 = count == 2 ? smf[p++] : 0;
                    list.Add(new SmfEvent(tick, status, data1, data2, null));
                }
            }
            return list;
        }

        static void AssertProblem(byte[] bytes, ContentError expected)
        {
            var parsed = HmpFile.Parse(bytes);
            Assert.False(parsed.Ok, "the corrupt entry was accepted");
            Assert.Equal(expected, parsed.Problem.Code);
        }

        static string Sha256(byte[] bytes)
        {
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(bytes);
                var text = new System.Text.StringBuilder(hash.Length * 2);
                foreach (byte b in hash) text.Append(b.ToString("x2"));
                return text.ToString();
            }
        }

        static int BigEndian16(byte[] bytes, int at) => (bytes[at] << 8) | bytes[at + 1];

        static int BigEndian32(byte[] bytes, int at) =>
            (bytes[at] << 24) | (bytes[at + 1] << 16) | (bytes[at + 2] << 8) | bytes[at + 3];
    }
}


