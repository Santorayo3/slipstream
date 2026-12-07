using System;
using System.IO;
using Slipstream.Content;

namespace ContentTests
{
    /// <summary>
    /// Locates the user's original files.  Nothing is copied: the tests read res/game (git-ignored) or
    /// the directory named by SLIP_CONTENT_SOURCE, exactly as the game would.
    /// </summary>
    internal static class TestContent
    {
        public static string RepoRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "PLAN.md")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "docs")))
                    return directory.FullName;
                directory = directory.Parent;
            }
            throw new InvalidOperationException("cannot find the repository root above " + AppContext.BaseDirectory);
        }

        public static string SourceDirectory()
        {
            string overridden = ContentPaths.SourceOverride();
            return string.IsNullOrEmpty(overridden) ? Path.Combine(RepoRoot(), "res", "game") : overridden;
        }

        /// <summary>The archive's path, or null when the user's copy is not on this machine.</summary>
        public static string Archive(string name = "SLIPCD.RES")
        {
            string path = Path.Combine(SourceDirectory(), name);
            return File.Exists(path) ? path : null;
        }

        public static bool Skipped(string archive)
        {
            if (archive != null) return false;
            Console.WriteLine("res/game is not present (or SLIP_CONTENT_SOURCE is unset); skipping the real-data part");
            return true;
        }

        public static byte[] ReadEntry(string archivePath, string name, string extension)
        {
            using (var archive = ResArchive.Open(archivePath).Value)
            {
                var bytes = archive.Read(ContentId.FromEntry(name, extension));
                if (!bytes.Ok) throw new InvalidOperationException(bytes.Problem.ToString());
                return bytes.Value;
            }
        }

        public static string TempDirectory(string prefix)
        {
            string path = Path.Combine(Path.GetTempPath(), "slipstream-tests", prefix + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(path);
            return path;
        }
    }
}
