using System;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using UnityEditor;
using UnityEngine;

namespace Slipstream.Tests
{
    /// <summary>
    /// The build audit, both directions (docs/unity-plan.md 3.5).  The first test is the gate: the
    /// repository, Assets/ and any built player must contain no original bytes.  The second plants a
    /// real archive in Assets/ and requires the audit to name it, so "clean" is a capability and not
    /// an accident.
    /// </summary>
    public class BuildAuditTests
    {
        static string RepositoryRoot => BuildAudit.RepositoryRoot();

        static string OriginalArchive()
        {
            string path = Path.Combine(RepositoryRoot, "res", "game", "SLIPMIN.RES");
            return File.Exists(path) ? path : null;
        }

        [Test]
        public void AuditIsCleanOnThisRepository()
        {
            var report = BuildAudit.Run(RepositoryRoot);
            Assert.IsTrue(report.Ok, report.Summary);
            Debug.Log(report.Summary);
        }

        [Test]
        public void AuditDetectsACopiedArchive()
        {
            string archive = OriginalArchive();
            if (archive == null)
                Assert.Ignore("res/game/SLIPMIN.RES is not present; the planting half cannot run");

            string probeFolder = Path.Combine(Application.dataPath, "__AuditProbe");
            string probe = Path.Combine(probeFolder, "SLIPMIN.RES");
            string disguised = Path.Combine(probeFolder, "disguised.bin");
            try
            {
                Directory.CreateDirectory(probeFolder);
                File.Copy(archive, probe, true);
                File.Copy(archive, disguised, true);

                var report = BuildAudit.Run(RepositoryRoot);
                Assert.IsFalse(report.Ok, "the audit did not notice " + probe);

                bool extensionRule = false, contentRule = false;
                foreach (var finding in report.Findings)
                {
                    string path = finding.Path.Replace('\\', '/');
                    if (path.EndsWith("Assets/__AuditProbe/SLIPMIN.RES", StringComparison.OrdinalIgnoreCase) &&
                        finding.Rule == "asset-extension")
                        extensionRule = true;
                    if (path.EndsWith("Assets/__AuditProbe/disguised.bin", StringComparison.OrdinalIgnoreCase) &&
                        finding.Rule != "asset-extension")
                        contentRule = true;
                }
                Assert.IsTrue(extensionRule, "the copied .RES was not caught by its extension:\n" + report.Summary);
                Assert.IsTrue(contentRule, "the renamed archive was not caught by its content:\n" + report.Summary);
                Assert.IsTrue(ResArchive.Detect(disguised).Ok, "the renamed archive does not parse as a .RES");
                Debug.Log(report.Summary);
            }
            finally
            {
                if (AssetDatabase.IsValidFolder("Assets/__AuditProbe"))
                    AssetDatabase.DeleteAsset("Assets/__AuditProbe");
                if (Directory.Exists(probeFolder)) Directory.Delete(probeFolder, true);
                AssetDatabase.Refresh();
            }

            var clean = BuildAudit.Run(RepositoryRoot);
            Assert.IsTrue(clean.Ok, "the audit is not clean after the probe was removed:\n" + clean.Summary);
        }

        [Test]
        public void SignatureScanFindsTheLoaderKey()
        {
            Assert.AreEqual("SOFTWAREREFINERY", BuildAudit.FindSignature(System.Text.Encoding.ASCII.GetBytes(
                "....SOFTWAREREFINERY....")));
            Assert.IsNull(BuildAudit.FindSignature(System.Text.Encoding.ASCII.GetBytes("can.trd sofwarer")));
        }
    }
}
