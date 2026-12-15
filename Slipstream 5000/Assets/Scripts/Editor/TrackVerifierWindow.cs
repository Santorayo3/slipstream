// The track verifier window: runs TrackMeshVerifier over one track (or all ten) through the runtime
// TrackMeshHydrator build and writes a Markdown report plus the complete panel table for follow-up.
//
//   Slipstream > Track verifier
//
// The report's ground truth is the original game's own material/texture rules (OriginalTrackRules in
// Slipstream.Content, read off the disassembly) compared against what the runtime build actually
// produces - the same hydrator a race uses.  It also runs headless:
//
//   unity command script eval --project-path <proj> --code
//     'Slipstream.Editor.TrackVerifierWindow.Verify(8, @"E:\...\build32\track-verify")'
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Slipstream.Content;
using Slipstream.Game;
using UnityEditor;
using UnityEngine;

namespace Slipstream.Editor
{
    public sealed class TrackVerifierWindow : EditorWindow
    {
        [MenuItem("Slipstream/Track verifier")]
        public static void Open()
        {
            var window = GetWindow<TrackVerifierWindow>("Track verifier");
            window.minSize = new Vector2(560f, 420f);
            window.Show();
        }

        int _trackId = 8;
        string _outputDirectory = "";
        string _status = "";
        string _summary = "";
        Vector2 _scroll;

        void OnEnable()
        {
            if (string.IsNullOrEmpty(_outputDirectory)) _outputDirectory = DefaultOutputDirectory();
        }

        static string DefaultOutputDirectory()
        {
            // Application.dataPath is <repo>/Slipstream 5000/Assets; build32 is git-ignored scratch.
            string repo = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            return Path.Combine(repo, "build32", "track-verify");
        }

        void OnGUI()
        {
            EditorGUILayout.LabelField("Track verifier", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Walks every polygon of a track's placed boxes and checks its material (the .MAT record the " +
                "original's name-table remap picks), its texture (the original LOD loader's detail-3 slot) and " +
                "its fill path (+0x09 mode) against what the runtime TrackMeshHydrator actually builds. " +
                "Every panel not proven OK is listed in the report; a rule that cannot be proven is listed " +
                "as Uncertain with the code site to read next.  Writes <TRACK>.md and <TRACK>.panels.tsv.",
                MessageType.Info);

            string[] names = new string[ContentRequirements.TrackNamesById.Length];
            for (int i = 0; i < names.Length; i++)
                names[i] = (i + 1) + "  " + ContentRequirements.TrackNamesById[i];
            int selected = Mathf.Clamp(_trackId, 1, names.Length) - 1;
            selected = EditorGUILayout.Popup("Track", selected, names);
            _trackId = selected + 1;

            using (new EditorGUILayout.HorizontalScope())
            {
                _outputDirectory = EditorGUILayout.TextField("Report directory", _outputDirectory);
                if (GUILayout.Button("...", GUILayout.Width(30f)))
                {
                    string picked = EditorUtility.OpenFolderPanel("Report directory", _outputDirectory, "");
                    if (!string.IsNullOrEmpty(picked)) _outputDirectory = picked;
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Verify track")) RunOne();
                if (GUILayout.Button("Verify all ten tracks")) RunAll();
                if (GUILayout.Button("Open report folder"))
                {
                    Directory.CreateDirectory(_outputDirectory);
                    EditorUtility.RevealInFinder(_outputDirectory);
                }
            }

            if (!string.IsNullOrEmpty(_status)) EditorGUILayout.LabelField("Status", _status);
            using (var scroll = new EditorGUILayout.ScrollViewScope(_scroll))
            {
                _scroll = scroll.scrollPosition;
                EditorGUILayout.TextArea(_summary, GUILayout.ExpandHeight(true));
            }
        }

        void RunOne()
        {
            _status = "verifying track " + _trackId + "...";
            Repaint();
            try
            {
                _summary = Verify(_trackId, _outputDirectory);
                _status = "done";
            }
            catch (Exception e)
            {
                _status = "failed: " + e.Message;
                _summary = e.ToString();
                Debug.LogException(e);
            }
            Repaint();
        }

        void RunAll()
        {
            var sb = new StringBuilder();
            for (int id = 1; id <= ContentRequirements.TrackNamesById.Length; id++)
            {
                _status = "verifying track " + id + " (" + ContentRequirements.TrackName(id) + ")...";
                Repaint();
                try
                {
                    sb.AppendLine(Verify(id, _outputDirectory));
                    sb.AppendLine();
                }
                catch (Exception e)
                {
                    sb.AppendLine(id + " " + ContentRequirements.TrackName(id) + ": FAILED " + e.Message);
                    Debug.LogException(e);
                }
            }
            _summary = sb.ToString();
            _status = "done";
            Repaint();
        }

        /// <summary>
        /// Verifies track <paramref name="trackId"/> (1..10 according to ContentRequirements.TrackNamesById;
        /// 8 is LONDON), writes the report and panel table to <paramref name="outputDirectory"/>, and returns
        /// a summary string.  Also callable through <c>unity command script eval</c>.
        /// </summary>
        public static string Verify(int trackId, string outputDirectory = null)
        {
            if (trackId < 1 || trackId > ContentRequirements.TrackNamesById.Length)
                return "TrackVerifier: track id " + trackId + " is outside 1.." + ContentRequirements.TrackNamesById.Length;
            if (string.IsNullOrEmpty(outputDirectory)) outputDirectory = DefaultOutputDirectory();
            Directory.CreateDirectory(outputDirectory);

            if (!ContentPreview.EnsureStarted(null))
                return "TrackVerifier: no content source is open (" + ContentRuntime.LastProblem + ")";
            var store = ContentRuntime.Store;
            if (store == null) return "TrackVerifier: ContentRuntime.Store is null";

            string trackName = ContentRequirements.TrackName(trackId);        // e.g. LONDON
            string baseName = trackName.ToLowerInvariant();
            string trdId = baseName + ".trd", trcId = baseName + ".trc", matId = baseName + ".mat";

            byte[] trd, trc, mat;
            ContentProblem problem;
            if (!TryRead(store, trdId, out trd, out problem)) return "TrackVerifier: " + problem;
            if (!TryRead(store, trcId, out trc, out problem)) return "TrackVerifier: " + problem;
            if (!TryRead(store, matId, out mat, out problem)) return "TrackVerifier: " + problem;

            var graph = TrackSlotGraph.Parse(trd, trackName + ".TRD");
            if (!graph.Ok) return "TrackVerifier: " + graph.Problem;
            var scenery = TrackScenery.Parse(trd, trackName + ".TRD");
            if (!scenery.Ok) return "TrackVerifier: " + scenery.Problem;
            var materials = MaterialFile.Parse(mat, trackName + ".MAT");
            if (!materials.Ok) return "TrackVerifier: " + materials.Problem;
            var geometry = TrackGeometry.Parse(trc, TrackMeshBuilder.BoxOffsets(graph.Value, scenery.Value),
                                               trackName + ".TRC", materials.Value);
            if (!geometry.Ok) return "TrackVerifier: " + geometry.Problem;

            GameObject host = null;
            TrackMeshResult built = null;
            Material[] builtMaterials = null;
            try
            {
                host = new GameObject("Track verifier preview");
                host.hideFlags = HideFlags.HideAndDontSave;
                var hydrator = host.AddComponent<TrackMeshHydrator>();
                hydrator.Configure(baseName + ".trd", baseName + ".mat", baseName + ".pal");
                hydrator.ForceRuntimePath = true;
                hydrator.LoadContentAsync().GetAwaiter().GetResult();
                built = hydrator.Built;
                if (built == null || hydrator.Groups == null)
                    return "TrackVerifier: TrackMeshHydrator built nothing for " + trackName +
                           " (" + (hydrator.LastProblem != null ? hydrator.LastProblem.ToString() : "no problem recorded") + ")";
                var renderer = host.GetComponent<MeshRenderer>();
                builtMaterials = renderer != null ? renderer.sharedMaterials : null;

                string source = ContentPreview.ResolveSourcePath();
                var report = TrackMeshVerifier.Verify(
                    trackName, trackId, trd, trc, mat,
                    graph.Value, scenery.Value, geometry.Value, materials.Value,
                    built, hydrator.Groups, builtMaterials, store.Registry,
                    id => ReadEntry(store, id),
                    string.IsNullOrEmpty(source) ? "ContentRuntime" : "ContentRuntime (" + source + ")");

                string mdPath = Path.Combine(outputDirectory, trackName + ".md");
                string tsvPath = Path.Combine(outputDirectory, trackName + ".panels.tsv");
                string markdown = report.ToMarkdown();
                File.WriteAllText(mdPath, markdown);
                File.WriteAllText(tsvPath, report.ToPanelTsv());

                var sb = new StringBuilder();
                sb.Append(trackName).Append(" (track id ").Append(trackId).Append("): ")
                  .Append(report.PanelsTotal).Append(" panels, ").Append(report.PanelsDrawnByOriginal)
                  .Append(" drawn by the original, ").Append(report.PanelsOk).Append(" OK, ")
                  .Append(report.PanelsIssue).Append(" issue, ").Append(report.PanelsUncertain).Append(" uncertain - ")
                  .Append(report.IssueFindings).Append(" issue finding(s), ").Append(report.UncertainFindings)
                  .AppendLine(" uncertain finding(s)");
                for (int i = 0; i < report.Findings.Count; i++)
                {
                    var f = report.Findings[i];
                    sb.Append("  ").Append(f.Id).Append("  [").Append(f.Severity).Append("] ").Append(f.Category)
                      .Append("  ").Append(f.Title).Append("  (").Append(f.Panels.Count).AppendLine(" panel(s))");
                }
                sb.Append("  report: ").AppendLine(mdPath);
                sb.Append("  panels: ").AppendLine(tsvPath);
                return sb.ToString();
            }
            finally
            {
                DestroyPreview(host, built, builtMaterials);
            }
        }

        static void DestroyPreview(GameObject host, TrackMeshResult built, Material[] builtMaterials)
        {
            try
            {
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
            catch { }
            var textures = new HashSet<Texture>();
            if (builtMaterials != null)
            {
                foreach (var material in builtMaterials)
                {
                    if (material == null) continue;
                    try
                    {
                        if (material.HasProperty("_MainTex"))
                        {
                            var texture = material.GetTexture("_MainTex");
                            if (texture != null && textures.Add(texture)) UnityEngine.Object.DestroyImmediate(texture);
                        }
                    }
                    catch { }
                    UnityEngine.Object.DestroyImmediate(material);
                }
            }
            if (built != null && built.Mesh != null)
            {
                try { UnityEngine.Object.DestroyImmediate(built.Mesh); } catch { }
            }
        }

        static bool TryRead(ContentStore store, string file, out byte[] bytes, out ContentProblem problem)
        {
            bytes = null;
            ContentId id;
            if (!ContentId.TryParse(file, out id))
            {
                problem = new ContentProblem(ContentError.BadFormat, "'" + file + "' is not a content id");
                return false;
            }
            return store.TryRead(id, out bytes, out problem);
        }

        static byte[] ReadEntry(ContentStore store, string file)
        {
            ContentId id;
            byte[] bytes;
            ContentProblem problem;
            if (store == null || !ContentId.TryParse(file, out id)) return null;
            return store.TryRead(id, out bytes, out problem) ? bytes : null;
        }
    }
}
