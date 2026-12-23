// Opening the content source for a preview scene (docs/content-pipeline.md section 6).
//
// A hydrator would otherwise have to care whether something else started ContentRuntime; this keeps
// the answer in one place.  The settings asset holds paths only, so a scene may reference it without
// putting a byte of original content into a build.
using System;
using System.IO;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    public static class ContentPreview
    {
        public const string SettingsAssetPath = "Assets/Scripts/Content/ContentSettings.asset";

        /// <summary>The player's copy option a launcher passes: <c>--game &lt;path&gt;</c> or <c>--game=&lt;path&gt;</c>.</summary>
        public const string GameArgument = "--game";

        /// <summary>
        /// The path named by <see cref="GameArgument"/> in <paramref name="args"/> (as
        /// <see cref="Environment.GetCommandLineArgs"/> returns them), or null when there is none.
        /// </summary>
        public static string SourceFromArguments(string[] args)
        {
            if (args == null) return null;
            for (int i = 1; i < args.Length; i++)
            {
                string arg = args[i];
                if (arg == null) continue;
                if (arg == GameArgument)
                {
                    if (i + 1 < args.Length && !string.IsNullOrEmpty(args[i + 1])) return args[i + 1];
                }
                else if (arg.StartsWith(GameArgument + "=", StringComparison.Ordinal))
                {
                    string value = arg.Substring(GameArgument.Length + 1);
                    if (!string.IsNullOrEmpty(value)) return value;
                }
            }
            return null;
        }

        static string CommandLineSource()
        {
            try { return SourceFromArguments(Environment.GetCommandLineArgs()); }
            catch (Exception) { return null; }
        }

        /// <summary>Starts ContentRuntime from the given settings (or the project's settings asset).</summary>
        public static bool EnsureStarted(ContentSettings settings) => EnsureStarted(settings, null);

        /// <summary>
        /// Starts ContentRuntime and reports the cache's stages to <paramref name="progress"/> (the
        /// boot screen shows them).  The report comes from the thread that runs
        /// <see cref="ContentRuntime.Initialize"/>, so a caller that leaves the main thread must
        /// marshal it itself.
        /// </summary>
        public static bool EnsureStarted(ContentSettings settings, IProgress<ContentProgress> progress)
        {
            if (ContentRuntime.Ready) return true;

            var resolved = ResolveSettings(settings);
            if (resolved == null)
            {
                Debug.LogError("Slipstream content: no content settings are available (" + SettingsAssetPath + ")");
                return false;
            }

            var opened = ContentRuntime.Initialize(resolved, progress);
            if (!opened.Ok)
            {
                Debug.LogError("Slipstream content: " + opened.Problem);
                return false;
            }
            return true;
        }

        /// <summary>The user's content path as the settings resolve it (a folder, a .RES or an ISO).</summary>
        public static string ResolveSourcePath(ContentSettings settings = null) =>
            ResolveSettings(settings)?.ResolveSourcePath() ?? "";

        /// <summary>
        /// The settings the game opens: explicit, a launcher's <c>--game &lt;path&gt;</c>, the settings
        /// asset, the environment, the folder the original data was dropped into.  Null when none of
        /// them names a source.
        /// </summary>
        public static ContentSettings ResolveSettings(ContentSettings settings = null)
        {
            EnsurePortableCacheRoot();
            var resolved = settings;
#if UNITY_EDITOR
            if (resolved == null)
                resolved = UnityEditor.AssetDatabase.LoadAssetAtPath<ContentSettings>(SettingsAssetPath);
#else
            if (resolved == null)
                resolved = Resources.Load<ContentSettings>("ContentSettings");
#endif
            // SLIP_CONTENT_SOURCE points a headless run (or a test) at the user's copy without a settings
            // asset in the build; ContentSettings falls back to that variable itself, so an empty
            // instance is enough.
            if (resolved == null && !string.IsNullOrEmpty(ContentPaths.SourceOverride()))
                resolved = ScriptableObject.CreateInstance<ContentSettings>();

            // RecompLauncher's Easy Setup passes the player's copy as --game=<folder>; an explicit
            // pick wins over the dropped `game` folder and the environment.
            string game = CommandLineSource();
            if (!string.IsNullOrEmpty(game))
            {
                var picked = ScriptableObject.CreateInstance<ContentSettings>();
                picked.SetPaths(game, resolved != null ? resolved.CacheRootOverride : "");
                return picked;
            }

            if (resolved == null || string.IsNullOrEmpty(resolved.ResolveSourcePath()))
            {
#if UNITY_EDITOR
                // A checkout keeps the user's copy next to the project (res/game, git-ignored).
                string guess = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "res", "game"));
                if (!Directory.Exists(guess) && !File.Exists(guess)) guess = null;
#else
                // A player has no settings asset: the source is the folder the player dropped the
                // original files into, `game` beside the executable (docs/content-pipeline.md section 6).
                string guess = DroppedGameFolder();
#endif
                if (guess != null)
                {
                    // A runtime copy of the settings, so the committed asset is never rewritten.
                    var copy = ScriptableObject.CreateInstance<ContentSettings>();
                    copy.SetPaths(guess, resolved != null ? resolved.CacheRootOverride : "");
                    resolved = copy;
                }
            }
            return resolved;
        }

        /// <summary>
        /// Where a player keeps what it extracted: the <c>content</c> folder beside the executable, next
        /// to the <c>game</c> folder the original files were dropped into, so the whole build stays
        /// portable (ContentPaths.GameRoot).  Under RecompLauncher the cache is <c>{data}/cache/content</c>
        /// instead (ContentPaths.DefaultRoot).  Null in the Editor, which keeps the cache under
        /// %LOCALAPPDATA%, and when the executable's folder is unknown; SLIP_CONTENT still wins over it.
        /// </summary>
        public static string PortableCacheRoot()
        {
#if UNITY_EDITOR
            return null;
#else
            string exeFolder = PlayerFolder();
            if (string.IsNullOrEmpty(exeFolder)) return null;
            try { return Path.Combine(exeFolder, ContentPaths.ContentFolder); }
            catch (ArgumentException) { return null; }
#endif
        }

        /// <summary>The folder the executable is in (Application.dataPath is the _Data folder inside it).</summary>
        static string PlayerFolder()
        {
            try { return Path.GetDirectoryName(Application.dataPath); }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException) { return null; }
        }

        static bool _portableRootSet;

        /// <summary>Hands ContentPaths the player's own cache root, once per process.</summary>
        static void EnsurePortableCacheRoot()
        {
            if (_portableRootSet) return;
            _portableRootSet = true;
            string root = PortableCacheRoot();
            if (!string.IsNullOrEmpty(root)) ContentPaths.GameRoot = root;
        }

        /// <summary>
        /// The folder a player drops the original game into: <c>game</c> beside the executable
        /// (<see cref="Application.dataPath"/> is the <c>_Data</c> folder inside it).  Null in the
        /// Editor, which keeps its checkout's <c>res/game</c>, and when the folder is not there.
        /// </summary>
        public static string DroppedGameFolder()
        {
#if UNITY_EDITOR
            return null;
#else
            return FindDroppedGameFolder(PlayerFolder());
#endif
        }

        /// <summary>The <c>game</c> subfolder of <paramref name="exeFolder"/> when it exists.</summary>
        public static string FindDroppedGameFolder(string exeFolder)
        {
            if (string.IsNullOrEmpty(exeFolder)) return null;
            string game;
            try { game = Path.Combine(exeFolder, "game"); }
            catch (ArgumentException) { return null; }
            return Directory.Exists(game) ? game : null;
        }

        /// <summary>
        /// The <c>game</c> folder beside the executable, created when it is missing, so the boot
        /// screen can point the player at a folder that is actually there.  Null in the Editor.
        /// </summary>
        public static string EnsureDroppedGameFolder()
        {
#if UNITY_EDITOR
            return null;
#else
            try
            {
                string exeFolder = PlayerFolder();
                if (string.IsNullOrEmpty(exeFolder)) return null;
                string game = Path.Combine(exeFolder, "game");
                Directory.CreateDirectory(game);
                return game;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException ||
                                      e is ArgumentException || e is NotSupportedException)
            {
                return null;
            }
#endif
        }
    }
}
