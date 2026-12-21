// The DOS folder the original machine runs in (docs/content-pipeline.md section 6): the guest
// opens CONFIG.INI, HMIDRV.386, HMIMDRV.386, SLIPSTRM.RES and SLIPCD.RES there; a player supplies
// the archive, the executable and the two drivers, and the port makes CONFIG.INI and the installed
// archive name itself.
using System;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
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

        static string SourceFolder(string name, bool installedArchive, bool drivers = true)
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
            return folder;
        }

        [Test]
        public void TheMachineFolderIsBuiltFromThePlayersFiles()
        {
            string source = SourceFolder("machine-source", installedArchive: false);
            try
            {
                CollectionAssert.IsEmpty(MachineRoot.MissingDrivers(source));

                string root = MachineRoot.Prepare(source);
                Assert.AreEqual(Path.Combine(_gameRoot, MachineRoot.FolderName), root);

                // CONFIG.INI is the reference install's parameter file: the sound card the
                // machine models (SB16 at 0x220/IRQ7/DMA1) and the AdLib music card at 0x388
                string config = File.ReadAllText(Path.Combine(root, MachineRoot.ConfigFile));
                Assert.AreEqual(MachineRoot.ConfigText, config);
                StringAssert.Contains("SoundCard=0xe015", config);
                StringAssert.Contains("SoundPort=0x220", config);
                StringAssert.Contains("SoundIRQ=7", config);
                StringAssert.Contains("SoundDMA=1", config);
                StringAssert.Contains("MusicCard=0xa002", config);
                StringAssert.Contains("MusicPort=0x388", config);

                // the player's files are carried under the names the guest opens; with no installed
                // archive supplied the CD archive serves as the installed one
                byte[] archive = new byte[] { 1, 2, 3, 4 };
                CollectionAssert.AreEqual(archive, File.ReadAllBytes(Path.Combine(root, MachineRoot.CdArchiveFile)));
                CollectionAssert.AreEqual(archive, File.ReadAllBytes(Path.Combine(root, MachineRoot.InstalledArchiveFile)));
                CollectionAssert.AreEqual(new byte[] { 5, 6 },
                    File.ReadAllBytes(Path.Combine(root, MachineRoot.SoundDriverFile)));
                CollectionAssert.AreEqual(new byte[] { 7, 8 },
                    File.ReadAllBytes(Path.Combine(root, MachineRoot.MusicDriverFile)));

                // the player's folder is not written to
                string[] names = Array.ConvertAll(Directory.GetFiles(source), Path.GetFileName);
                CollectionAssert.AreEquivalent(
                    new[] { MachineRoot.CdArchiveFile, MachineRoot.SoundDriverFile, MachineRoot.MusicDriverFile },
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
    }
}
