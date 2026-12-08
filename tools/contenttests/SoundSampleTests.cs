using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using Slipstream.Content;
using Xunit;

namespace ContentTests
{
    /// <summary>
    /// The `.SMP` decode (docs/formats/smp.md).  A .SMP is raw 8-bit unsigned mono PCM: no header, no
    /// length word, no loop point.  The structural proof is that the whole archive obeys that - the
    /// decode of every one of the 980 entries is the entry itself - and that every entry's mean is
    /// near 0x80, the middle of the unsigned range and the value the driver's idle block is made of.
    /// The state proof is the game's own copy in RAM: at 50 M polls of the attract race BLASTER and
    /// MINEDROP sit in the Watcom heap at exactly the length of the archive entries, byte for byte.
    /// </summary>
    public class SoundSampleTests
    {
        static string Archive() => TestContent.Archive();

        static byte[] Sample(string name)
        {
            string archive = Archive();
            return archive == null ? null : TestContent.ReadEntry(archive, name, ".SMP");
        }

        /// <summary>The 8 MiB guest-RAM dump the game's own sample copies live in; see tools/README.md.</summary>
        static string HeapDumpPath()
        {
            string path = Environment.GetEnvironmentVariable("SLIP_SMP_HEAP");
            if (string.IsNullOrEmpty(path))
                path = Path.Combine(TestContent.RepoRoot(), "build32", "smp-proof", "heap.bin");
            return File.Exists(path) ? path : null;
        }

        /// <summary>The decode is the entry, and 8-bit unsigned maps to Unity's -1..1 by (v-0x80)/0x80.</summary>
        [Fact]
        public void TheShortestEntryIsPlainPcm()
        {
            byte[] bytes = Sample("REFINERY");
            if (bytes == null) { TestContent.Skipped(Archive()); return; }

            var parsed = SoundSample.Parse(bytes, "REFINERY.SMP");
            Assert.True(parsed.Ok, parsed.Problem?.ToString());

            var sample = parsed.Value;
            Assert.Equal(108264, sample.Length);
            Assert.True(bytes.Length == sample.Pcm.Length,
                        "the decode is the entry: no header is skipped");
            Assert.Equal(108264 / 11025f, sample.Duration, 3);

            var floats = sample.ToFloatSamples();
            Assert.Equal(sample.Length, floats.Length);
            for (int i = 0; i < floats.Length; i++)
                Assert.Equal((bytes[i] - 128) / 128f, floats[i], 6);
        }

        /// <summary>
        /// Every entry decodes, and the unsigned convention holds across the archive: 0x80 is silence,
        /// so a sample's mean sits near it (measured 115.6..136.8 over the 980 entries).  A signed
        /// stream would average around 0 (or 0xFF after the sign bit wraps), never 128.
        /// </summary>
        [Fact]
        public void EverySampleIsRawUnsignedPcm()
        {
            string archivePath = Archive();
            if (TestContent.Skipped(archivePath)) return;

            int samples = 0, shortest = int.MaxValue, longest = 0;
            long total = 0;
            double lowest = double.MaxValue, highest = double.MinValue;

            using (var archive = ResArchive.Open(archivePath).Value)
            {
                foreach (var entry in archive.Entries)
                {
                    if (!string.Equals(entry.Extension, ".SMP", StringComparison.OrdinalIgnoreCase)) continue;
                    samples++;

                    var read = archive.Read(entry.Id);
                    Assert.True(read.Ok, entry.FileName + ": " + read.Problem);

                    var parsed = SoundSample.Parse(read.Value, entry.FileName);
                    Assert.True(parsed.Ok, entry.FileName + ": " + parsed.Problem);
                    Assert.Equal(read.Value.Length, parsed.Value.Length);

                    long sum = 0;
                    foreach (byte b in parsed.Value.Pcm) sum += b;
                    double mean = sum / (double)parsed.Value.Length;
                    if (mean < lowest) lowest = mean;
                    if (mean > highest) highest = mean;

                    if (read.Value.Length < shortest) shortest = read.Value.Length;
                    if (read.Value.Length > longest) longest = read.Value.Length;
                    total += read.Value.Length;
                }
            }

            Assert.Equal(980, samples);
            Assert.Equal(2439, shortest);
            Assert.Equal(379315, longest);
            Assert.Equal(44639506L, total);
            Assert.InRange(lowest, 100.0, 155.0);
            Assert.InRange(highest, 100.0, 155.0);
        }

        /// <summary>
        /// The decode of four entries, pinned: the entry bytes are the PCM, so a hash of the decode is
        /// a hash of the archive entry and any framing change would move it.
        /// </summary>
        [Theory]
        [InlineData("BLASTER", 9445, "69ca3f4c50ec482e7bcdadaacc903efd46edbffd7ed7d4538add7ba4ba2d37a3")]
        [InlineData("MINEDROP", 8500, "92d4e252e4dcafda7c2593872045b8fe66620129486421c94f0ee33bb0ee5e80")]
        [InlineData("ENGSTART", 50337, "f1ef14ad9b06510253c72148d52dbd29ce932530975dd0cbd26e4327016a305f")]
        [InlineData("REFINERY", 108264, "ae4b294888b0717bb08889894c8b916946a20c0fada5020d4be197f82d53ea93")]
        public void TheDecodeIsTheArchiveEntry(string name, int length, string sha256)
        {
            byte[] bytes = Sample(name);
            if (bytes == null) { TestContent.Skipped(Archive()); return; }

            var sample = SoundSample.Parse(bytes, name + ".SMP").Value;
            Assert.Equal(length, sample.Length);

            using (var sha = SHA256.Create())
                Assert.Equal(sha256, BitConverter.ToString(sha.ComputeHash(sample.Pcm)).Replace("-", "").ToLowerInvariant());
        }

        /// <summary>
        /// The state proof: the game copies the entry into its own heap verbatim.  The dump is
        /// `--dump-mem 800000:800000:heap.bin` at the end of the attract race; a distinctive 32-byte
        /// window locates the copy and the *whole* entry is then compared from that offset, so a
        /// match inside another sample's leading silence cannot pass.
        /// </summary>
        [Theory]
        [InlineData("BLASTER")]
        [InlineData("MINEDROP")]
        [InlineData("MISSILE")]
        public void TheGameOwnCopyIsTheDecodedEntry(string name)
        {
            string dumpPath = HeapDumpPath();
            if (dumpPath == null)
            {
                Console.WriteLine("build32/smp-proof/heap.bin is not present; skipping the guest-RAM proof");
                return;
            }

            byte[] bytes = Sample(name);
            if (bytes == null) { TestContent.Skipped(Archive()); return; }

            byte[] heap = File.ReadAllBytes(dumpPath);
            int window = MostDistinctiveWindow(bytes, 32);
            Span<byte> needle = new Span<byte>(bytes, window, 32);

            int found = heap.AsSpan().IndexOf(needle);
            Assert.True(found >= 0, name + ".SMP's distinctive window is not in the dump at all");

            int start = found - window;
            Assert.True(start >= 0, name + ".SMP's copy starts before the dump window");
            Assert.True(start + bytes.Length <= heap.Length, name + ".SMP's copy runs past the dump");

            int differing = 0, firstDifference = -1;
            for (int i = 0; i < bytes.Length; i++)
            {
                if (heap[start + i] == bytes[i]) continue;
                differing++;
                if (firstDifference < 0) firstDifference = i;
            }
            Assert.True(differing == 0,
                name + ": the guest copy differs from the decoded entry in " + differing + " of " +
                bytes.Length + " bytes (first at +0x" + firstDifference.ToString("x") + ")");
        }

        static int MostDistinctiveWindow(byte[] bytes, int size)
        {
            int best = 0;
            long bestScore = -1;
            for (int at = 0; at + size <= bytes.Length; at++)
            {
                long score = 0;
                for (int i = 0; i < size; i++) score += Math.Abs(bytes[at + i] - 0x80);
                if (score > bestScore) { bestScore = score; best = at; }
            }
            return best;
        }

        [Fact]
        public void ABrokenSampleIsRejectedByName()
        {
            byte[] good = Sample("BLASTER");
            if (good == null) { TestContent.Skipped(Archive()); return; }
            Assert.True(SoundSample.Parse(good, "BLASTER.SMP").Ok);

            var nullBytes = SoundSample.Parse(null, "null.smp");
            Assert.False(nullBytes.Ok);
            Assert.Equal(ContentError.TooShort, nullBytes.Problem.Code);

            var empty = SoundSample.Parse(new byte[0], "empty.smp");
            Assert.False(empty.Ok);
            Assert.Equal(ContentError.TooShort, empty.Problem.Code);

            var shortEntry = SoundSample.Parse(new byte[8], "short.smp");
            Assert.False(shortEntry.Ok);
            Assert.Equal(ContentError.TooShort, shortEntry.Problem.Code);
            Assert.Contains("no header", shortEntry.Problem.Message);
        }
    }
}
