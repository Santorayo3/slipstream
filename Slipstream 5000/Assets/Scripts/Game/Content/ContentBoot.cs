// The first thing a built game does (docs/content-pipeline.md section 6): the player drops the
// original game into the `game` folder beside Slipstream.exe (ContentPreview.DroppedGameFolder) and
// this extracts what the game needs from it - SLIPCD.RES is hashed, the required entries are written
// to the cache - while a line of text says what is happening.  The extraction runs off the main
// thread so the text can be redrawn: the cache reports a stage and an entry from the worker, the
// coroutine takes the reports over a queue and updates the label.  A first run has work to do; on
// later runs the manifest is current and the screen is gone in a frame.
//
// With no source at all (no `game` folder and no SLIP_CONTENT_SOURCE) the screen says where the files
// belong and waits for Space (look again) or Escape (quit) - the player can copy them in without
// restarting, or leave without a working install.
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Slipstream.Content;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Content boot")]
    [DefaultExecutionOrder(-100)]
    public sealed class ContentBoot : MonoBehaviour
    {
        /// <summary>The scene the front end starts on after the startup sequence - the main menu.</summary>
        public const string NextScene = "11_Menus";

        /// <summary>The overlay's design box: the same 320x240 the menus lay out in.</summary>
        public const float ReferenceWidth = 320f;
        public const float ReferenceHeight = 240f;

        /// <summary>The line both messages end with: Space looks again, Escape leaves the game.</summary>
        public const string RetryLine = "Press Space to try again or Escape to quit.";

        /// <summary>
        /// What the screen says when there is no source to open at all.  Four files are all a
        /// player has to supply: `SLIPCD.RES` (all the data), `SLIPSTRM.EXE` (the machine the
        /// races run on) and its two SOS sound drivers `HMIDRV.386`/`HMIMDRV.386` (loaded and run
        /// by the machine, <see cref="MachineRoot"/>); the intro cutscene `INTRO.GDV` is optional
        /// and skipped when it is absent.
        /// </summary>
        public static string MissingSourceText(string gameFolder) =>
            "Slipstream 5000 needs four files from the original game:\nSLIPCD.RES, SLIPSTRM.EXE,\n" +
            "HMIDRV.386 and HMIMDRV.386.\n\n" +
            "Copy them into\n" +
            (string.IsNullOrEmpty(gameFolder) ? "the \"game\" folder next to Slipstream.exe"
                                              : BreakPath(gameFolder)) +
            "\n\n" + RetryLine;

        /// <summary>What the screen says when a source was found but could not be opened.</summary>
        public static string FailureText(string source, string reason) =>
            "The original game files could not be read.\n\n" +
            (string.IsNullOrEmpty(source) ? "" : BreakPath(source) + "\n") +
            reason + "\n\n" + RetryLine;

        /// <summary>The original machine executable the races and the previews boot.</summary>
        public const string MachineExecutable = MachineRoot.ExecutableFile;

        /// <summary>
        /// True when the content folder holds <see cref="MachineExecutable"/>.  It is a hard
        /// requirement beside the archive: a source with only SLIPCD.RES would extract and open the
        /// front end, but no race or track preview can boot the machine without it.
        /// </summary>
        public static bool HasMachineExecutable(string source) =>
            !string.IsNullOrEmpty(source) && Directory.Exists(source) &&
            File.Exists(Path.Combine(source, MachineExecutable));

        /// <summary>
        /// What the screen says when the archive is there but its machine executable is not.
        /// </summary>
        public static string MissingExecutableText(string gameFolder) =>
            "SLIPSTRM.EXE is missing from the original game files.\n\n" +
            "Slipstream 5000 needs it as well: it is the machine the races and track previews run on.\n\n" +
            "Copy it into\n" +
            (string.IsNullOrEmpty(gameFolder) ? "the \"game\" folder next to Slipstream.exe"
                                              : BreakPath(gameFolder)) +
            "\n\n" + RetryLine;

        /// <summary>
        /// What the screen says when the SOS sound drivers the original machine loads at start
        /// (HMIDRV.386 and HMIMDRV.386) are missing from the source folder.  They are the
        /// original's own binaries the machine runs, so the player has to supply them; CONFIG.INI
        /// and the installed archive are the port's own to make (<see cref="MachineRoot"/>).
        /// </summary>
        public static string MissingDriversText(string gameFolder, IList<string> missing)
        {
            int count = missing == null ? 0 : missing.Count;
            string names = count == 1 ? missing[0]
                         : count > 1 ? string.Join(" and ", missing)
                         : "HMIDRV.386 and HMIMDRV.386";
            string which = count == 1 ? " is" : " are";
            string it = count == 1 ? "it" : "them";
            return names + which + " missing from the original game files.\n\n" +
                   "Slipstream 5000 needs the sound drivers the original machine loads at start.\n\n" +
                   "Copy " + it + " into\n" +
                   (string.IsNullOrEmpty(gameFolder) ? "the \"game\" folder next to Slipstream.exe"
                                                     : BreakPath(gameFolder)) +
                   "\n\n" + RetryLine;
        }

        /// <summary>The folder a boot message should name for a content source: the folder itself or a file's folder.</summary>
        static string ContentFolderOf(string source)
        {
            try
            {
                if (Directory.Exists(source)) return source;
                return Path.GetDirectoryName(source);
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException)
            {
                return null;
            }
        }

        /// <summary>A path broken at a separator when it is too long for one line of the boot screen.</summary>
        public static string BreakPath(string path, int width = 34)
        {
            if (string.IsNullOrEmpty(path)) return path ?? "";
            if (path.Length <= width) return path;
            int cut = path.LastIndexOf('\\', Math.Min(path.Length - 1, width));
            if (cut <= 0) cut = path.LastIndexOf('/', Math.Min(path.Length - 1, width));
            if (cut <= 0) return path;
            return path.Substring(0, cut + 1) + "\n" + path.Substring(cut + 1);
        }

        /// <summary>The short, player-facing reason for a failure (the code, not the full message).</summary>
        public static string ShortReason(ContentProblem problem)
        {
            if (problem == null) return "the extraction failed";
            switch (problem.Code)
            {
                case ContentError.NotFound: return "no game files were found there";
                case ContentError.SourceUnsupported: return "no SLIPCD.RES (the game's data) in that folder";
                case ContentError.MissingEntry: return "the archive is missing " + problem.EntryName;
                case ContentError.IsoEntryMissing: return "the disc image holds no SLIPCD.RES";
                case ContentError.CacheWriteFailed: return "the extracted data could not be written to the cache";
                default: return problem.Message;
            }
        }

        Canvas _canvas;
        TextMeshProUGUI _status;

        /// <summary>Stages reported from the extraction thread, drained by the coroutine.</summary>
        sealed class ProgressQueue : IProgress<ContentProgress>
        {
            readonly ConcurrentQueue<ContentProgress> _reports = new ConcurrentQueue<ContentProgress>();

            public void Report(ContentProgress value) => _reports.Enqueue(value);

            public bool TryTake(out ContentProgress value) => _reports.TryDequeue(out value);
        }

        void Start()
        {
            ShowOverlay("Reading the original game ...");
            StartCoroutine(Run());
        }

        /// <summary>The status line for one of <see cref="ContentCache.Extract"/>'s reports.</summary>
        public static string Describe(ContentProgress progress)
        {
            switch (progress.Stage)
            {
                case "hash": return "Reading " + progress.Entry + " ...";
                case "check": return "Checking the extracted data ...";
                case "extract": return "Extracting " + progress.Entry + "   " + progress.Done + " / " + progress.Total;
                case "manifest": return "Finishing ...";
                case "done": return "Ready";
                default: return progress.Stage + " " + progress.Entry;
            }
        }

        IEnumerator Run()
        {
            string source = "";
            while (true)
            {
                // The settings are resolved on the main thread (Resources.Load, ScriptableObject); the
                // extraction itself has no Unity API in it and runs on a worker.
                ContentSettings settings = ContentPreview.ResolveSettings();
                source = settings != null ? settings.ResolveSourcePath() : "";
                if (string.IsNullOrEmpty(source))
                {
                    _status.text = MissingSourceText(ContentPreview.EnsureDroppedGameFolder());
                    yield return WaitForRetry();
                    continue;
                }

                // SLIPSTRM.EXE is a hard requirement beside the archive: the folder would extract
                // and the front end would open, but the races and the track previews boot the
                // original machine from it, so the boot screen asks for it instead of carrying on.
                // Only when the archive itself is there: an empty folder is the extraction
                // failure's "no SLIPCD.RES" message, which names the folder too.
                if (ContentSource.Locate(source).Ok)
                {
                    string folder = ContentFolderOf(source);
                    if (!HasMachineExecutable(source))
                    {
                        Debug.LogWarning("ContentBoot: " + MachineExecutable + " is missing from " + folder);
                        _status.text = MissingExecutableText(folder);
                        yield return WaitForRetry();
                        continue;
                    }

                    // The machine also loads the two SOS sound drivers at start (MachineRoot);
                    // they are the original's own binaries, so the player has to supply them.
                    var missingDrivers = MachineRoot.MissingDrivers(source);
                    if (missingDrivers.Count > 0)
                    {
                        Debug.LogWarning("ContentBoot: missing " + string.Join(", ", missingDrivers) +
                                         " in " + folder);
                        _status.text = MissingDriversText(folder, missingDrivers);
                        yield return WaitForRetry();
                        continue;
                    }
                }

                var queue = new ProgressQueue();
                Task<bool> task = Task.Run(() => ContentPreview.EnsureStarted(settings, queue));
                while (!task.IsCompleted)
                {
                    ContentProgress report;
                    while (queue.TryTake(out report)) _status.text = Describe(report);
                    yield return null;
                }
                ContentProgress last;
                while (queue.TryTake(out last)) _status.text = Describe(last);

                if (task.Status == TaskStatus.RanToCompletion && task.Result) break;

                string reason = task.Status == TaskStatus.RanToCompletion
                    ? ShortReason(ContentRuntime.LastProblem)
                    : task.Exception?.GetBaseException().Message ?? "the extraction failed";
                Debug.LogError("ContentBoot: " + reason + " (" + source + ") " + ContentRuntime.LastProblem);
                _status.text = FailureText(source, reason);
                yield return WaitForRetry();
            }

            // one line in Player.log saying what was opened, from where and where the cache went
            var manifest = ContentRuntime.Store != null ? ContentRuntime.Store.Manifest : null;
            Debug.Log("ContentBoot: " + source + " -> " +
                      (manifest != null ? manifest.ArchiveName + ", " + manifest.Extracted.Count + " entries" : "no manifest") +
                      " in " + ContentPaths.DefaultRoot());

            _status.text = "Ready";
            Destroy(_canvas.gameObject);
            // The extracted archive is now open: play the intro cutscene, the static Gremlin logo and
            // the Software Refinery screen before loading the menu (FUN_000565FE -> FUN_00056766).
            var startup = gameObject.GetComponent<StartupSequence>();
            if (startup == null) startup = gameObject.AddComponent<StartupSequence>();
            startup.Begin();
        }

        /// <summary>
        /// Waits for the retry keys the message names: Space looks at the folder again, Escape leaves
        /// the game (the boot screen is the only way out of a missing-source start otherwise).
        /// </summary>
        static IEnumerator WaitForRetry()
        {
            yield return null;
            while (true)
            {
                Keyboard keyboard = Keyboard.current;
                if (keyboard != null)
                {
                    if (keyboard.escapeKey.wasPressedThisFrame)
                    {
                        Debug.Log("ContentBoot: Escape, quitting");
                        Quit();
                        yield break;
                    }
                    if (keyboard.spaceKey.wasPressedThisFrame) yield break;
                }
                yield return null;
            }
        }

        static void Quit()
        {
            Application.Quit();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#endif
        }

        void ShowOverlay(string status)
        {
            var canvasGo = new GameObject("Boot Canvas", typeof(Canvas), typeof(CanvasScaler));
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(ReferenceWidth, ReferenceHeight);
            scaler.matchWidthOrHeight = 0f;

            var backgroundGo = new GameObject("Background", typeof(RectTransform), typeof(Image));
            backgroundGo.transform.SetParent(canvasGo.transform, false);
            var background = backgroundGo.GetComponent<Image>();
            background.color = Color.black;
            background.raycastTarget = false;
            var backgroundRect = backgroundGo.GetComponent<RectTransform>();
            backgroundRect.anchorMin = Vector2.zero;
            backgroundRect.anchorMax = Vector2.one;
            backgroundRect.offsetMin = Vector2.zero;
            backgroundRect.offsetMax = Vector2.zero;

            // about half the former sizes: 18/8 made the message fill the 320x240 boot frame
            AddLabel(canvasGo.transform, "Title", "SLIPSTREAM 5000", 44f, 9f, 14f);
            _status = AddLabel(canvasGo.transform, "Status", status, -22f, 4f, 108f);
        }

        static TextMeshProUGUI AddLabel(Transform parent, string name, string text, float y, float size,
                                        float height)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var label = go.GetComponent<TextMeshProUGUI>();
            // The menu font comes out of the archive, which is exactly what is being extracted here:
            // the boot line stays on TMP's own default face.
            var font = TMP_Settings.defaultFontAsset;
            if (font != null) label.font = font;
            label.fontSize = size;
            label.color = Color.white;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.Normal;
            label.overflowMode = TextOverflowModes.Overflow;
            label.raycastTarget = false;
            label.text = text;

            var rect = go.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(ReferenceWidth - 24f, height);
            rect.anchoredPosition = new Vector2(0f, y);
            return label;
        }
    }
}
