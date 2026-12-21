// The DOS folder the original machine runs in (docs/content-pipeline.md section 6): the guest
// opens CONFIG.INI, HMIDRV.386, HMIMDRV.386, SLIPSTRM.RES, SLIPCD.RES and SLIPSTRM.CFG there; a
// player supplies the archive, the executable and the two drivers, and the port makes CONFIG.INI,
// the installed archive name and the saved configuration itself.
using System;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Game;

namespace Slipstream.Tests
{
    public class MachineRootTests
    {
        static string TempDirectory(string prefix)
        {
            string path = Path.Combine(Path.GetTempPath(), "slipstream-unity-tests",
                                       prefix + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(path);
            return path;
        }

        static string RealExecutable()
        {
            string path = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game", "SLIPSTRM.EXE");
            return File.Exists(path) ? path : null;
        }

        string _gameRoot;
        string _oldGameRoot;
        string _oldContent;

        [SetUp]
        public void UseATempCacheRoot()
        {
            _oldGameRoot = ContentPaths.GameRoot;
            _oldContent = Environment.GetEnvironmentVariable(ContentPaths.CacheRootVariable);
            _gameRoot = TempDirectory("machine-root");
            ContentPaths.GameRoot = _gameRoot;
            Environment.SetEnvironmentVariable(ContentPaths.CacheRootVariable, null);
        }

        [TearDown]
        public void RestoreCacheRoot()
        {
            ContentPaths.GameRoot = _oldGameRoot;
            Environment.SetEnvironmentVariable(ContentPaths.CacheRootVariable, _oldContent);
            if (Directory.Exists(_gameRoot)) Directory.Delete(_gameRoot, true);
        }

        static string SourceFolder(string name, bool installedArchive, bool drivers = true, bool executable = true)
        {
            string folder = TempDirectory(name);
            File.WriteAllBytes(Path.Combine(folder, MachineRoot.CdArchiveFile), new byte[] { 1, 2, 3, 4 });
            if (installedArchive)
                File.WriteAllBytes(Path.Combine(folder, MachineRoot.InstalledArchiveFile), new byte[] { 9, 9 });
            if (drivers)
            {
                File.WriteAllBytes(Path.Combine(folder, MachineRoot.SoundDriverFile), new byte[] { 5, 6 });
                File.WriteAllBytes(Path.Combine(folder, MachineRoot.MusicDriverFile), new byte[] { 7, 8 });
            }
            string exe = executable ? RealExecutable() : null;
            if (exe != null) File.Copy(exe, Path.Combine(folder, MachineRoot.ExecutableFile));
            else File.WriteAllBytes(Path.Combine(folder, MachineRoot.ExecutableFile), new byte[] { 0 });
            return folder;
        }

        [Test]
        public void TheMachineFolderIsBuiltFromThePlayersFiles()
        {
            if (RealExecutable() == null) Assert.Ignore("res/game/SLIPSTRM.EXE is not present");
            string source = SourceFolder("machine-source", installedArchive: false);
            try
            {
                CollectionAssert.IsEmpty(MachineRoot.MissingDrivers(source));

                string root = MachineRoot.Prepare(source);
                Assert.AreEqual(Path.Combine(_gameRoot, MachineRoot.FolderName), root);

                // CONFIG.INI is the reference install's parameter file, CRLF and the shipped 230
                // bytes: the sound card the machine models (SB16 at 0x220/IRQ7/DMA1) and the AdLib
                // music card at 0x388.  The guest's reader takes bare LF as no settings at all.
                byte[] config = File.ReadAllBytes(Path.Combine(root, MachineRoot.ConfigFile));
                Assert.AreEqual(230, config.Length);
                CollectionAssert.AreEqual(System.Text.Encoding.ASCII.GetBytes(MachineRoot.ConfigText), config);
                StringAssert.Contains("SoundCard=0xe015\r\n", MachineRoot.ConfigText);
                StringAssert.Contains("SoundPort=0x220\r\n", MachineRoot.ConfigText);
                StringAssert.Contains("SoundIRQ=7\r\n", MachineRoot.ConfigText);
                StringAssert.Contains("SoundDMA=1\r\n", MachineRoot.ConfigText);
                StringAssert.Contains("MusicCard=0xa002\r\n", MachineRoot.ConfigText);
                StringAssert.Contains("MusicPort=0x388\r\n", MachineRoot.ConfigText);

                // the player's files are carried under the names the guest opens; with no installed
                // archive supplied the CD archive serves as the installed one
                byte[] archive = new byte[] { 1, 2, 3, 4 };
                CollectionAssert.AreEqual(archive, File.ReadAllBytes(Path.Combine(root, MachineRoot.CdArchiveFile)));
                CollectionAssert.AreEqual(archive, File.ReadAllBytes(Path.Combine(root, MachineRoot.InstalledArchiveFile)));
                CollectionAssert.AreEqual(new byte[] { 5, 6 },
                    File.ReadAllBytes(Path.Combine(root, MachineRoot.SoundDriverFile)));
                CollectionAssert.AreEqual(new byte[] { 7, 8 },
                    File.ReadAllBytes(Path.Combine(root, MachineRoot.MusicDriverFile)));

                // SLIPSTRM.CFG: the image's block with the keyboard records and a valid CRC
                byte[] cfg = File.ReadAllBytes(Path.Combine(root, MachineRoot.MachineConfigFile));
                Assert.AreEqual(MachineRoot.ConfigBlockLength + 2, cfg.Length);
                int crc = cfg[MachineRoot.ConfigBlockLength] | (cfg[MachineRoot.ConfigBlockLength + 1] << 8);
                Assert.AreEqual(MachineRoot.Crc16(cfg, MachineRoot.ConfigBlockLength), crc);
                CollectionAssert.AreEqual(
                    new byte[] { 0, 0, 0x4B, 0, 0x4D, 0, 0x48, 0, 0x50, 0, 0x39, 0, 0x38, 0, 0x1D, 0 },
                    Slice(cfg, MachineRoot.Player1RecordOffset, 16));
                CollectionAssert.AreEqual(
                    new byte[] { 0, 0, 0x18, 0, 0x19, 0, 0x10, 0, 0x1E, 0, 0x32, 0, 0x2D, 0, 0x2C, 0 },
                    Slice(cfg, MachineRoot.Player2RecordOffset, 16));

                // the player's folder is not written to
                string[] names = Array.ConvertAll(Directory.GetFiles(source), Path.GetFileName);
                CollectionAssert.AreEquivalent(
                    new[]
                    {
                        MachineRoot.CdArchiveFile, MachineRoot.ExecutableFile,
                        MachineRoot.SoundDriverFile, MachineRoot.MusicDriverFile,
                    },
                    names);
            }
            finally
            {
                if (Directory.Exists(source)) Directory.Delete(source, true);
            }
        }

        [Test]
        public void AnInstalledArchiveIsUsedWhenThePlayerSuppliedOne()
        {
            if (RealExecutable() == null) Assert.Ignore("res/game/SLIPSTRM.EXE is not present");
            string source = SourceFolder("machine-installed", installedArchive: true);
            try
            {
                string root = MachineRoot.Prepare(source);
                Assert.IsNotNull(root);
                CollectionAssert.AreEqual(new byte[] { 9, 9 },
                    File.ReadAllBytes(Path.Combine(root, MachineRoot.InstalledArchiveFile)));
                CollectionAssert.AreEqual(new byte[] { 1, 2, 3, 4 },
                    File.ReadAllBytes(Path.Combine(root, MachineRoot.CdArchiveFile)));
            }
            finally
            {
                if (Directory.Exists(source)) Directory.Delete(source, true);
            }
        }

        [Test]
        public void MissingDriversNamesTheAbsentOnes()
        {
            string folder = TempDirectory("machine-drivers");
            try
            {
                CollectionAssert.AreEqual(
                    new[] { MachineRoot.SoundDriverFile, MachineRoot.MusicDriverFile },
                    MachineRoot.MissingDrivers(folder));

                File.WriteAllBytes(Path.Combine(folder, MachineRoot.SoundDriverFile), new byte[] { 5 });
                CollectionAssert.AreEqual(
                    new[] { MachineRoot.MusicDriverFile }, MachineRoot.MissingDrivers(folder));

                // no source at all means neither driver is there
                CollectionAssert.AreEqual(
                    new[] { MachineRoot.SoundDriverFile, MachineRoot.MusicDriverFile },
                    MachineRoot.MissingDrivers(null));

                // without the sound driver the machine folder cannot be prepared
                Assert.IsNull(MachineRoot.Prepare(folder));
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Test]
        public void TheMachineConfigCopiesTheImageBlockAndRewritesTheControlRecords()
        {
            // a synthetic image: only the block region matters, with a recognisable pattern
            int size = MachineRoot.ConfigBlockOffset + MachineRoot.ConfigBlockLength + 0x100;
            var image = new byte[size];
            for (int i = 0; i < MachineRoot.ConfigBlockLength; i++)
                image[MachineRoot.ConfigBlockOffset + i] = (byte)((i * 7 + 3) & 0xFF);

            byte[] cfg = MachineRoot.BuildMachineConfig(image);
            Assert.AreEqual(MachineRoot.ConfigBlockLength + 2, cfg.Length);

            // the block is the image's own, apart from the two 16-byte records
            for (int i = 0; i < MachineRoot.ConfigBlockLength; i++)
            {
                if (i >= MachineRoot.Player1RecordOffset && i < MachineRoot.Player1RecordOffset + 16) continue;
                if (i >= MachineRoot.Player2RecordOffset && i < MachineRoot.Player2RecordOffset + 16) continue;
                Assert.AreEqual(image[MachineRoot.ConfigBlockOffset + i], cfg[i], "block byte " + i);
            }
            CollectionAssert.AreEqual(
                new byte[] { 0, 0, 0x4B, 0, 0x4D, 0, 0x48, 0, 0x50, 0, 0x39, 0, 0x38, 0, 0x1D, 0 },
                Slice(cfg, MachineRoot.Player1RecordOffset, 16));
            CollectionAssert.AreEqual(
                new byte[] { 0, 0, 0x18, 0, 0x19, 0, 0x10, 0, 0x1E, 0, 0x32, 0, 0x2D, 0, 0x2C, 0 },
                Slice(cfg, MachineRoot.Player2RecordOffset, 16));

            // the trailing word is the guest's CRC-16 of the block, low byte first
            ushort crc = MachineRoot.Crc16(cfg, MachineRoot.ConfigBlockLength);
            Assert.AreEqual(crc, (ushort)(cfg[MachineRoot.ConfigBlockLength] | (cfg[MachineRoot.ConfigBlockLength + 1] << 8)));
            cfg[MachineRoot.Player1RecordOffset] ^= 1;
            Assert.AreNotEqual(crc, MachineRoot.Crc16(cfg, MachineRoot.ConfigBlockLength),
                "a changed block no longer matches the CRC");

            Assert.IsNull(MachineRoot.BuildMachineConfig(null));
            Assert.IsNull(MachineRoot.BuildMachineConfig(new byte[100]));
        }

        static byte[] Slice(byte[] data, int offset, int count)
        {
            var result = new byte[count];
            Array.Copy(data, offset, result, 0, count);
            return result;
        }
    }
}
