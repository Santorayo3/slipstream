// The build audit (docs/unity-plan.md 3.5, docs/content-pipeline.md section 7).
//
// It is a scanner over four pieces of evidence, because each answers a different question:
//   1. what the repository tracks             - no .RES/.EXE/.GDV and no original payload is committed
//   2. what Assets/ holds on disk             - no original payload sits in the import tree
//   3. what the BuildReport packed            - no packed asset came from an original package
//   4. what the built player actually carries - no data file holds an original signature
//
// Every finding names the rule and the path, so a failure is a fix and not an investigation.  The
// EditMode test asserts the list is empty and that a deliberately copied archive is caught.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Slipstream.Content;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Slipstream.Editor
{
    public sealed class BuildAuditFinding
    {
        public BuildAuditFinding(string rule, string path, string detail)
        {
            Rule = rule;
            Path = path;
            Detail = detail;
        }

        public string Rule { get; }
        public string Path { get; }
        public string Detail { get; }

        public override string ToString() => Rule + ": " + Path + " - " + Detail;
    }

    public sealed class BuildAuditReport
    {
        public BuildAuditReport(List<BuildAuditFinding> findings, int filesScanned, bool playerDataScanned)
        {
            Findings = findings;
            FilesScanned = filesScanned;
            PlayerDataScanned = playerDataScanned;
        }

        public List<BuildAuditFinding> Findings { get; }
        public int FilesScanned { get; }
        /// <summary>True when a built player was found and scanned (rule 4 ran).</summary>
        public bool PlayerDataScanned { get; }
        public bool Ok => Findings.Count == 0;

        public string Summary
        {
            get
            {
                if (Ok)
                    return "build audit: clean (" + FilesScanned + " files scanned, player data " +
                           (PlayerDataScanned ? "scanned" : "not present") + ")";
                var sb = new StringBuilder("build audit: " + Findings.Count + " finding(s)");
                foreach (var finding in Findings) sb.Append("\n  ").Append(finding);
                return sb.ToString();
            }
        }
    }

    public static class BuildAudit
    {
        /// <summary>
        /// File extensions the original package uses.  <c>.MAT</c> is deliberately absent: Unity uses it
        /// for materials, so an original .MAT is caught by its content (the signature scan) instead.
        /// </summary>
        public static readonly string[] OriginalExtensions =
        {
            ".RES", ".EXE", ".GDV", ".SHP", ".SPR", ".SMP", ".PAL", ".TRD", ".TRC", ".TRK",
            ".CAM", ".ANN", ".FNT", ".ART", ".HMP", ".ZON", ".BNK", ".ST0", ".ST1", ".ST2",
        };

        /// <summary>ASCII strings that only appear in the original data, upper case as the archive stores them.</summary>
        public static readonly string[] Signatures =
        {
            "SOFTWAREREFINERY", "REFINERY.SMP", "MINEDROP.SMP", "BLASTER .SMP",
            "CAN.TRD", "CAN.TRC", "NORWAY.TRD", "MATHS   .BIN",
        };

        /// <summary>Text files that legitimately quote the names; never scanned as payload.</summary>
        static readonly string[] SourceExtensions = { ".cs", ".md" };

        static readonly string[] IgnoredDirectories =
        {
            ".git", "res", "re", "build", "build32", "build64", "Library", "Temp", "obj", "bin",
            "Logs", "UserSettings", ".vs", ".vscode", "node_modules", "MemoryCaptures", "Recordings",
        };

        [MenuItem("Slipstream/Run build audit")]
        public static void RunFromMenu()
        {
            var report = Run();
            if (report.Ok) Debug.Log(report.Summary);
            else Debug.LogError(report.Summary);
        }

        public static string RepositoryRoot()
        {
            var directory = new DirectoryInfo(Path.GetFullPath(Application.dataPath));
            while (directory != null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "PLAN.md")) &&
                    File.Exists(Path.Combine(directory.FullName, "README.md")))
                    return directory.FullName;
                directory = directory.Parent;
            }
            return Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        }

        public static BuildAuditReport Run(string repositoryRoot = null)
        {
            string root = repositoryRoot ?? RepositoryRoot();
            var findings = new List<BuildAuditFinding>();
            int scanned = 0;

            CheckTrackedFiles(root, findings);
            string assets = Path.Combine(root, "Slipstream 5000", "Assets");
            if (Directory.Exists(assets)) scanned += ScanPayloads(assets, findings, "asset");
            else findings.Add(new BuildAuditFinding("asset-tree", assets, "the asset tree is missing"));

            CheckBuildReport(findings);

            bool playerScanned = false;
            foreach (string dataDirectory in PlayerDataDirectories(root))
            {
                if (!Directory.Exists(dataDirectory)) continue;
                playerScanned = true;
                scanned += ScanPayloads(dataDirectory, findings, "player-data");
            }

            return new BuildAuditReport(findings, scanned, playerScanned);
        }

        static void CheckTrackedFiles(string root, List<BuildAuditFinding> findings)
        {
            var files = GitTrackedFiles(root);
            if (files == null)
            {
                files = new List<string>();
                CollectFiles(root, files);
            }

            foreach (string file in files)
            {
                string extension = Path.GetExtension(file);
                if (HasOriginalExtension(extension))
                    findings.Add(new BuildAuditFinding("tracked-extension", file,
                        "a repository file with the original package's '" + extension + "' extension is tracked"));
                if (IsBakedAssetFile(file))
                    findings.Add(new BuildAuditFinding("tracked-generated", file,
                        "a baked asset under " + ContentPaths.BakedRoot + " is tracked; it is a local derivative"));
            }
        }

        /// <summary>
        /// True for a repository path inside the baked-asset tree (either slash, any project segment).
        /// </summary>
        public static bool IsBakedAssetFile(string repositoryRelativePath)
        {
            if (string.IsNullOrEmpty(repositoryRelativePath)) return false;
            string path = repositoryRelativePath.Replace('\\', '/');
            int index = path.IndexOf("/" + ContentPaths.BakedRoot + "/", StringComparison.OrdinalIgnoreCase);
            return index >= 0;
        }

        /// <summary>
        /// The one baked asset a build may contain: a TextMeshPro font asset with no pixels in it.  It
        /// carries glyph rects and advances so a rebuilt atlas still lines up; its atlas and its material's
        /// texture are what the strip removes.  Everything else under the baked root is still a finding -
        /// the audit's rule is "no pixels, no geometry, no materials from the original data", and a
        /// metrics-only font asset is the narrowest exception that makes a TMP pipeline work
        /// (docs/asset-pipeline.md section 5).
        /// </summary>
        public static bool IsAllowedBakedAsset(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return false;
            if (!ContentPaths.IsBakedAssetPath(assetPath)) return false;
            return GeneratedAssets.IsMetricsOnlyFont(
                UnityEditor.AssetDatabase.LoadAssetAtPath<TMPro.TMP_FontAsset>(assetPath));
        }

        static void CheckBuildReport(List<BuildAuditFinding> findings)
        {
            BuildReport report = BuildReport.GetLatestReport();
            if (report == null) return;

            foreach (var packed in report.packedAssets)
            {
                foreach (var content in packed.contents)
                {
                    string path = content.sourceAssetPath;
                    if (string.IsNullOrEmpty(path)) continue;
                    string extension = Path.GetExtension(path);
                    if (HasOriginalExtension(extension))
                        findings.Add(new BuildAuditFinding("build-report", path,
                            "the build packed an asset with the original package's '" + extension + "' extension"));
                    if (path.IndexOf("/Res/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        path.IndexOf("/OriginalContent/", StringComparison.OrdinalIgnoreCase) >= 0)
                        findings.Add(new BuildAuditFinding("build-report", path,
                            "the build packed an asset from an original-content folder"));
                    if (ContentPaths.IsBakedAssetPath(path) && !IsAllowedBakedAsset(path))
                        findings.Add(new BuildAuditFinding("build-report", path,
                            "the build packed a baked asset; the strip did not remove it from the scene"));
                    if (Path.IsPathRooted(path) || path.Contains(".."))
                        findings.Add(new BuildAuditFinding("build-report", path,
                            "the build packed an asset from outside the project"));
                }
            }
        }

        /// <summary>Where a built player's data lives, most recent first.</summary>
        static IEnumerable<string> PlayerDataDirectories(string root)
        {
            var candidates = new List<string>();
            string output = Path.Combine(root, "build");
            if (Directory.Exists(output))
                foreach (string data in Directory.GetDirectories(output, "*_Data"))
                    candidates.Add(data);

            string project = Path.Combine(root, "Slipstream 5000");
            foreach (string builds in new[] { Path.Combine(project, "Builds"), Path.Combine(project, "Build") })
            {
                if (!Directory.Exists(builds)) continue;
                foreach (string data in Directory.GetDirectories(builds, "*_Data", SearchOption.AllDirectories))
                    candidates.Add(data);
            }
            return candidates;
        }

        static int ScanPayloads(string directory, List<BuildAuditFinding> findings, string rulePrefix)
        {
            int scanned = 0;
            foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            {
                string extension = Path.GetExtension(file);
                if (IsSourceText(extension))
                {
                    scanned++;
                    continue;
                }

                if (HasOriginalExtension(extension))
                {
                    findings.Add(new BuildAuditFinding(rulePrefix + "-extension", file,
                        "a file with the original package's '" + extension + "' extension is inside the build tree"));
                    continue;
                }

                byte[] bytes;
                try { bytes = File.ReadAllBytes(file); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    findings.Add(new BuildAuditFinding(rulePrefix + "-unreadable", file, e.Message));
                    continue;
                }
                scanned++;

                string signature = FindSignature(bytes);
                if (signature != null)
                {
                    findings.Add(new BuildAuditFinding(rulePrefix + "-signature", file,
                        "the file contains the original bytes '" + signature + "'"));
                    continue;
                }

                var detected = ResArchive.Detect(file);
                if (detected.Ok)
                    findings.Add(new BuildAuditFinding(rulePrefix + "-archive", file,
                        "the file parses as a .RES archive with " + detected.Value + " entries"));
            }
            return scanned;
        }

        static bool IsSourceText(string extension) =>
            Array.IndexOf(SourceExtensions, extension.ToLowerInvariant()) >= 0;

        public static bool HasOriginalExtension(string extension)
        {
            if (string.IsNullOrEmpty(extension)) return false;
            foreach (string known in OriginalExtensions)
                if (string.Equals(known, extension, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>The first signature found in the bytes, or null.</summary>
        public static string FindSignature(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return null;
            foreach (string signature in Signatures)
                if (Contains(bytes, Encoding.ASCII.GetBytes(signature))) return signature;
            return null;
        }

        static bool Contains(byte[] haystack, byte[] needle)
        {
            if (needle.Length == 0 || haystack.Length < needle.Length) return false;
            int last = haystack.Length - needle.Length;
            for (int i = 0; i <= last; i++)
            {
                if (haystack[i] != needle[0]) continue;
                int k = 1;
                while (k < needle.Length && haystack[i + k] == needle[k]) k++;
                if (k == needle.Length) return true;
            }
            return false;
        }

        /// <summary>`git ls-files` is the authority on what the repository contains; null when git is absent.</summary>
        static List<string> GitTrackedFiles(string root)
        {
            try
            {
                var start = new ProcessStartInfo("git", "ls-files -z")
                {
                    WorkingDirectory = root,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                };
                using (var process = Process.Start(start))
                {
                    if (process == null) return null;
                    string output = process.StandardOutput.ReadToEnd();
                    process.WaitForExit(60000);
                    if (process.ExitCode != 0) return null;
                    var files = new List<string>();
                    foreach (string entry in output.Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries))
                        files.Add(entry.Replace('/', Path.DirectorySeparatorChar));
                    return files;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        static void CollectFiles(string root, List<string> files)
        {
            var stack = new Stack<string>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                string directory = stack.Pop();
                string name = Path.GetFileName(directory);
                if (name.Length > 0 && Array.IndexOf(IgnoredDirectories, name) >= 0) continue;
                try
                {
                    foreach (string child in Directory.GetDirectories(directory)) stack.Push(child);
                    foreach (string file in Directory.GetFiles(directory))
                        files.Add(Path.GetRelativePath(root, file));
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    // an unreadable directory cannot hold a packed asset; the report names nothing here
                }
            }
        }
    }
}
