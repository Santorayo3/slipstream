using System;
using System.Collections.Generic;
using System.IO;
using Slipstream.Content;
using Xunit;

namespace ContentTests
{
    /// <summary>
    /// The `.ST0/.ST1/.ST2` decode (docs/formats/st.md).  They are not screens: they are the localised
    /// UI string tables, English/French/German.  The structural proof is the chunk chain - tag, u16
    /// length, NUL-terminated CP437 text - which closes exactly on the FF FF FF FF terminator in all 156
    /// entries, and the three languages of one screen carry the same tags.
    /// </summary>
    public class StringTableTests
    {
        static string Archive() => TestContent.Archive();

        static byte[] Table(string name, int language)
        {
            string archive = Archive();
            return archive == null ? null : TestContent.ReadEntry(archive, name, ".ST" + language);
        }

        [Fact]
        public void EveryScreenIsAParsedTableOfStrings()
        {
            string archivePath = Archive();
            if (TestContent.Skipped(archivePath)) return;

            int screens = 0, entries = 0, filled = 0;
            using (var archive = ResArchive.Open(archivePath).Value)
            {
                foreach (var entry in archive.Entries)
                {
                    string extension = entry.Extension;
                    if (extension != ".ST0" && extension != ".ST1" && extension != ".ST2") continue;

                    var read = archive.Read(entry.Id);
                    Assert.True(read.Ok, entry.FileName + ": " + read.Problem);

                    var parsed = StringTableFile.Parse(read.Value, entry.FileName);
                    Assert.True(parsed.Ok, entry.FileName + ": " + parsed.Problem);

                    var table = parsed.Value;
                    Assert.True(table.Count > 0, entry.FileName + " has no strings");
                    foreach (var item in table.Entries)
                    {
                        Assert.Equal(4, item.Tag.Length);
                        Assert.NotNull(item.Text);
                        Assert.DoesNotContain('\0', item.Text);
                        if (item.Text.Length != 0) filled++;
                    }

                    // the chunks plus the four-byte terminator are the whole entry
                    int consumed = 4;
                    foreach (var item in table.Entries) consumed += 6 + item.Bytes;
                    Assert.Equal(read.Value.Length, consumed);

                    screens++;
                    entries += table.Count;
                }
            }

            Assert.Equal(156, screens);
            Assert.True(entries > 700, "expected the whole UI vocabulary, found " + entries + " strings");
        }

        /// <summary>
        /// A translation may be shorter or longer, but it must cover the same keys - that is what makes
        /// "switch the language" a lookup and not a rebuild.
        /// </summary>
        [Fact]
        public void EachScreensThreeLanguagesShareTheirTags()
        {
            string archivePath = Archive();
            if (TestContent.Skipped(archivePath)) return;

            var byScreen = new Dictionary<string, HashSet<string>[]>();
            using (var archive = ResArchive.Open(archivePath).Value)
            {
                foreach (var entry in archive.Entries)
                {
                    if (!entry.Extension.StartsWith(".ST", StringComparison.Ordinal)) continue;
                    int language = entry.Extension[3] - '0';
                    if (language < 0 || language > 2) continue;

                    var table = StringTableFile.Parse(archive.Read(entry.Id).Value, entry.FileName).Value;
                    string screen = Path.GetFileNameWithoutExtension(entry.FileName);
                    if (!byScreen.TryGetValue(screen, out var perLanguage))
                        byScreen[screen] = perLanguage = new HashSet<string>[3];

                    var tags = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var item in table.Entries) tags.Add(item.Tag);
                    perLanguage[language] = tags;
                }
            }

            Assert.Equal(52, byScreen.Count);
            foreach (var pair in byScreen)
            {
                for (int language = 1; language < 3; language++)
                {
                    Assert.True(pair.Value[language] != null, pair.Key + " has no ST" + language);
                    Assert.True(pair.Value[0].SetEquals(pair.Value[language]),
                                pair.Key + ".ST" + language + " does not cover the same tags as .ST0");
                }
            }
        }

        [Fact]
        public void TheTextIsCp437NotUtf8()
        {
            byte[] english = Table("2PLAYER", 0);
            byte[] french = Table("2PLAYER", 1);
            byte[] german = Table("2PLAYER", 2);
            if (english == null) { TestContent.Skipped(Archive()); return; }

            var en = StringTableFile.Parse(english, "2PLAYER.ST0").Value;
            var fr = StringTableFile.Parse(french, "2PLAYER.ST1").Value;
            var de = StringTableFile.Parse(german, "2PLAYER.ST2").Value;

            Assert.Equal("Split-Screen", en.Get("MOD1"));
            Assert.Equal("\u00C9cran divis\u00E9", fr.Get("MOD1"));   // 0x90 inside the entry
            Assert.Equal("Geteilter Bildschirm", de.Get("MOD1"));
            Assert.Equal("One Player", en.Get("MOD0"));
            Assert.Equal("Ein Spieler", de.Get("MOD0"));
            Assert.Equal("Baudrate:", de.Get("BAUD"));

            // a key that is not there is a miss, not an exception
            Assert.False(en.TryGet("NOPE", out _));
            Assert.Null(en.Get("NOPE"));
        }

        [Fact]
        public void ABrokenTableIsRejectedByName()
        {
            byte[] good = Table("2PLAYER", 0);
            if (good == null) { TestContent.Skipped(Archive()); return; }
            Assert.True(StringTableFile.Parse(good, "2PLAYER.ST0").Ok);

            var noTerminator = (byte[])good.Clone();
            noTerminator[noTerminator.Length - 1] = 0;
            var trailer = StringTableFile.Parse(noTerminator, "noterm.sst");
            Assert.False(trailer.Ok);
            Assert.Equal(ContentError.BadTrailer, trailer.Problem.Code);

            var badTag = (byte[])good.Clone();
            badTag[0] = 0x01;
            var tag = StringTableFile.Parse(badTag, "badtag.sst");
            Assert.False(tag.Ok);
            Assert.Equal(ContentError.BadHeader, tag.Problem.Code);

            var noNul = (byte[])good.Clone();
            noNul[6 + 10] = (byte)'x';                    // the last byte of the first string
            var nul = StringTableFile.Parse(noNul, "nonul.sst");
            Assert.False(nul.Ok);
            Assert.Equal(ContentError.BadFormat, nul.Problem.Code);

            var overrun = (byte[])good.Clone();
            overrun[4] = 0xFF; overrun[5] = 0xFF;         // the first chunk claims 65535 bytes
            var size = StringTableFile.Parse(overrun, "overrun.sst");
            Assert.False(size.Ok);
            Assert.Equal(ContentError.SizeMismatch, size.Problem.Code);

            var shortEntry = StringTableFile.Parse(new byte[2], "tiny.sst");
            Assert.False(shortEntry.Ok);
            Assert.Equal(ContentError.TooShort, shortEntry.Problem.Code);
        }
    }
}
