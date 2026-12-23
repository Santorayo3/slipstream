// The player's first screen (docs/content-pipeline.md section 6): the `game` folder beside the
// executable is the content source, and the boot line names the cache's stages while it extracts.
using System;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Game;

namespace Slipstream.Tests
{
    public class ContentBootTests
    {
        static string TempDirectory(string prefix)
        {
            string path = Path.Combine(Path.GetTempPath(), "slipstream-unity-tests",
                                       prefix + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(path);
            return path;
        }

        [Test]
        public void TheDroppedGameFolderIsTheGameSubfolderOfTheExeFolder()
        {
            string root = TempDirectory("boot");
            try
            {
                Assert.IsNull(ContentPreview.FindDroppedGameFolder(root), "no game folder yet");

                string game = Path.Combine(root, "game");
                Directory.CreateDirectory(game);
                Assert.AreEqual(game, ContentPreview.FindDroppedGameFolder(root));
                Assert.IsNull(ContentPreview.FindDroppedGameFolder(null));
                Assert.IsNull(ContentPreview.FindDroppedGameFolder(""));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void TheBootLineNamesTheStageAndTheEntry()
        {
            Assert.AreEqual("Reading SLIPCD.RES ...", ContentBoot.Describe(new ContentProgress("hash", "SLIPCD.RES", 0, 1)));
            Assert.AreEqual("Checking the extracted data ...",
                            ContentBoot.Describe(new ContentProgress("check", "manifest.txt", 0, 1)));
            Assert.AreEqual("Extracting CAN.TRC   7 / 62",
                            ContentBoot.Describe(new ContentProgress("extract", "CAN.TRC", 7, 62)));
            Assert.AreEqual("Finishing ...", ContentBoot.Describe(new ContentProgress("manifest", "manifest.txt", 0, 1)));
            Assert.AreEqual("Ready", ContentBoot.Describe(new ContentProgress("done", "manifest.txt", 62, 62)));
        }

        [Test]
        public void TheMissingSourceLineNamesTheFolderToDropTheGameInto()
        {
            string text = ContentBoot.MissingSourceText(@"C:\Games\Slipstream\game");
            StringAssert.Contains(@"C:\Games\Slipstream\game", text);
            StringAssert.Contains("Press Space to try again or Escape to quit.", text);
            // the four files the player supplies; the intro cutscene is optional (docs/video.md)
            StringAssert.Contains("SLIPCD.RES", text);
            StringAssert.Contains("SLIPSTRM.EXE", text);
            StringAssert.Contains("HMIDRV.386", text);
            StringAssert.Contains("HMIMDRV.386", text);
            StringAssert.DoesNotContain("INTRO.GDV", text);
            StringAssert.Contains("game", ContentBoot.MissingSourceText(null));
        }

        [Test]
        public void TheMissingDriversLineNamesThemAndTheFolder()
        {
            string both = ContentBoot.MissingDriversText(@"C:\Games\Slipstream\game",
                new[] { "HMIDRV.386", "HMIMDRV.386" });
            StringAssert.Contains("HMIDRV.386 and HMIMDRV.386 are missing", both);
            StringAssert.Contains(@"C:\Games\Slipstream\game", both);
            StringAssert.Contains("Press Space to try again or Escape to quit.", both);

            string one = ContentBoot.MissingDriversText(@"C:\Games\Slipstream\game", new[] { "HMIDRV.386" });
            StringAssert.Contains("HMIDRV.386 is missing", one);
            StringAssert.DoesNotContain("HMIMDRV.386", one);
            StringAssert.Contains("Copy it into", one);
            StringAssert.Contains("game", ContentBoot.MissingDriversText(null, null));
        }

        [Test]
        public void AFailedReadNamesTheFolderAndAShortReason()
        {
            // an empty `game` folder is the state a player sees before dropping the files in: the
            // folder is the source, and the reason is the code's, not the reader's full sentence
            var problem = new ContentProblem(ContentError.SourceUnsupported,
                "the folder holds none of SLIPCD.RES, SLIPSTRM.RES, ... and no MATHS.BIN");
            string reason = ContentBoot.ShortReason(problem);
            Assert.AreEqual("no SLIPCD.RES (the game's data) in that folder", reason);

            string text = ContentBoot.FailureText(@"C:\Games\Slipstream\game", reason);
            StringAssert.Contains(@"C:\Games\Slipstream\game", text);
            StringAssert.Contains(reason, text);
            StringAssert.Contains("Press Space to try again or Escape to quit.", text);

            Assert.AreEqual("the archive is missing CAN.TRD",
                ContentBoot.ShortReason(new ContentProblem(ContentError.MissingEntry, "x", null, "CAN.TRD")));
            Assert.AreEqual("the extraction failed", ContentBoot.ShortReason(null));
        }

        [Test]
        public void TheExecutableIsAHardRequirementBesideTheArchive()
        {
            string folder = TempDirectory("machine");
            try
            {
                Assert.IsFalse(ContentBoot.HasMachineExecutable(folder), "an empty folder holds no machine");
                Assert.IsFalse(ContentBoot.HasMachineExecutable(null));
                Assert.IsFalse(ContentBoot.HasMachineExecutable(""));

                File.WriteAllBytes(Path.Combine(folder, ContentBoot.MachineExecutable), new byte[0]);
                Assert.IsTrue(ContentBoot.HasMachineExecutable(folder));

                // a file path is not a folder that holds the machine
                Assert.IsFalse(ContentBoot.HasMachineExecutable(Path.Combine(folder, ContentBoot.MachineExecutable)));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Test]
        public void TheMissingExecutableLineNamesTheFileTheFolderAndTheKeys()
        {
            string text = ContentBoot.MissingExecutableText(@"C:\Games\Slipstream\game");
            StringAssert.Contains("SLIPSTRM.EXE", text);
            StringAssert.Contains(@"C:\Games\Slipstream\game", text);
            StringAssert.Contains("Press Space to try again or Escape to quit.", text);
            StringAssert.Contains("game", ContentBoot.MissingExecutableText(null));
        }

        [Test]
        public void AnOverlongPathIsBrokenAtASeparator()
        {
            string path = @"E:\Meine Programme\Unity\Projects\slipstream\build\game";
            string broken = ContentBoot.BreakPath(path);
            StringAssert.Contains("\n", broken);
            Assert.AreEqual(path, broken.Replace("\n", ""));
            Assert.LessOrEqual(broken.IndexOf('\n'), 34);
            Assert.AreEqual(@"C:\game", ContentBoot.BreakPath(@"C:\game"));
        }

        [Test]
        public void TheGameRootIsThePortableCacheRootAndSlipContentStillWins()
        {
            // In the Editor there is no portable root: the checkout's cache stays under %LOCALAPPDATA%.
            // A player sets ContentPaths.GameRoot to `content` beside the executable instead, and
            // SLIP_CONTENT (tests, tools) still overrides both.
            Assert.IsNull(ContentPreview.PortableCacheRoot());

            string previousRoot = ContentPaths.GameRoot;
            string previousEnv = Environment.GetEnvironmentVariable(ContentPaths.CacheRootVariable);
            try
            {
                string portable = Path.Combine(Path.GetTempPath(), "slipstream-portable-content");
                ContentPaths.GameRoot = portable;
                Environment.SetEnvironmentVariable(ContentPaths.CacheRootVariable, null);
                Assert.AreEqual(portable, ContentPaths.DefaultRoot());

                string env = Path.Combine(Path.GetTempPath(), "slipstream-env-content");
                Environment.SetEnvironmentVariable(ContentPaths.CacheRootVariable, env);
                Assert.AreEqual(env, ContentPaths.DefaultRoot(), "SLIP_CONTENT overrides the game root");
            }
            finally
            {
                ContentPaths.GameRoot = previousRoot;
                Environment.SetEnvironmentVariable(ContentPaths.CacheRootVariable, previousEnv);
            }
        }

        [Test]
        public void RecompLauncherDataRootsTheCacheUnderItsDataFolder()
        {
            string previousRoot = ContentPaths.GameRoot;
            string previousEnv = Environment.GetEnvironmentVariable(ContentPaths.CacheRootVariable);
            string previousData = Environment.GetEnvironmentVariable(ContentPaths.RecompLauncherDataVariable);
            try
            {
                string data = Path.Combine(Path.GetTempPath(), "slipstream-recompdata-cache");
                ContentPaths.GameRoot = Path.Combine(Path.GetTempPath(), "slipstream-portable-content");
                Environment.SetEnvironmentVariable(ContentPaths.CacheRootVariable, null);
                Environment.SetEnvironmentVariable(ContentPaths.RecompLauncherDataVariable, data);
                Assert.AreEqual(Path.Combine(Path.GetFullPath(data), "cache", "content"),
                                ContentPaths.DefaultRoot(), "RecompLauncher's {data} holds the cache");

                string env = Path.Combine(Path.GetTempPath(), "slipstream-env-content");
                Environment.SetEnvironmentVariable(ContentPaths.CacheRootVariable, env);
                Assert.AreEqual(env, ContentPaths.DefaultRoot(), "SLIP_CONTENT still wins over {data}");
            }
            finally
            {
                ContentPaths.GameRoot = previousRoot;
                Environment.SetEnvironmentVariable(ContentPaths.CacheRootVariable, previousEnv);
                Environment.SetEnvironmentVariable(ContentPaths.RecompLauncherDataVariable, previousData);
            }
        }

        [Test]
        public void TheGameArgumentNamesThePlayersCopy()
        {
            Assert.AreEqual(@"C:\Games\Slipstream", ContentPreview.SourceFromArguments(
                new[] { "Slipstream.exe", @"--game=C:\Games\Slipstream" }));
            Assert.AreEqual(@"C:\Games\Slipstream", ContentPreview.SourceFromArguments(
                new[] { "Slipstream.exe", "--game", @"C:\Games\Slipstream" }));
            Assert.AreEqual(@"C:\Games\Slipstream", ContentPreview.SourceFromArguments(
                new[] { "Slipstream.exe", "--game=", @"--game=C:\Games\Slipstream" }));
            Assert.IsNull(ContentPreview.SourceFromArguments(new[] { "Slipstream.exe" }));
            Assert.IsNull(ContentPreview.SourceFromArguments(new[] { "Slipstream.exe", "--game" }));
            Assert.IsNull(ContentPreview.SourceFromArguments(new[] { "Slipstream.exe", "--game=" }));
            Assert.IsNull(ContentPreview.SourceFromArguments(null));
        }
    }
}
