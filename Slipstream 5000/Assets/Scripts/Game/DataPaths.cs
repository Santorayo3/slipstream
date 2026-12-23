// Where RecompLauncher tells the game to keep what it writes (RECOMPLAUNCHER_DATA, the launcher's
// {data} folder).  Everything the launcher backs up, moves and keeps through updates is there:
// saves, settings, the extracted content cache, logs and input overrides.  Outside the launcher
// (Root null) the game keeps its portable layout beside the executable.
using System;
using System.IO;
using Slipstream.Content;

namespace Slipstream.Game
{
    public static class DataPaths
    {
        /// <summary>The variable RecompLauncher sets to its {data} folder.</summary>
        public const string Variable = ContentPaths.RecompLauncherDataVariable;

        public const string CacheFolder = ContentPaths.CacheFolder;
        public const string MachineLogFile = "slipstream-machine.log";
        public const string PreviewFixtureFile = "preview.slips32";
        public const string InputOverridesFile = "input-overrides.json";

        /// <summary>The launcher's {data} folder made absolute, or null when not started by RecompLauncher.</summary>
        public static string Root
        {
            get
            {
                string value = Environment.GetEnvironmentVariable(Variable);
                if (string.IsNullOrEmpty(value)) return null;
                try { return Path.GetFullPath(value); }
                catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException)
                {
                    return null;
                }
            }
        }

        /// <summary>The guest machine's own log under {data}, or null outside the launcher.</summary>
        public static string MachineLogPath => UnderRoot(MachineLogFile);

        /// <summary>The preview fixture kept under {data}/cache, or null outside the launcher.</summary>
        public static string PreviewFixturePath => UnderRoot(CacheFolder, PreviewFixtureFile);

        /// <summary>Where input overrides go under the launcher, instead of PlayerPrefs' registry.</summary>
        public static string InputOverridesPath => UnderRoot(InputOverridesFile);

        static string UnderRoot(params string[] parts)
        {
            string root = Root;
            if (string.IsNullOrEmpty(root)) return null;
            try
            {
                string path = root;
                foreach (string part in parts) path = Path.Combine(path, part);
                return path;
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException)
            {
                return null;
            }
        }
    }
}
