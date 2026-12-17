// The General configuration panel's settings (docs/formats/configuration.md).
//
// The original keeps the five values as globals in the loaded image and nowhere else, so nothing
// survives a restart and the values always return to the image's own defaults:
//
//   rearMonitor     [0x492DA]  0 = Off, 1 = On       (FUN_00049f2e / FUN_00049f36)
//   weaponsMonitor  [0x492DC]  0 = Off, 1 = On       (FUN_00049f3f / FUN_00049f47)
//   language        [0x492E8]  0 = English, 1 = Francais, 2 = Deutsch (FUN_00049d78 / FUN_00049dad)
//   trackMap        [0x492FE]  0 = Off, 1 = On       (FUN_00049e78 / 0x49e80)
//   speedDisplay    [0x492DE]  0 = mph, 1 = km/h     (FUN_00049ef3 / FUN_00049efb)
//
// The port's Detail panel replaces the original's six graphics rows with one setting of its own:
//
//   resolution 0 = High (native display), 1 = Medium (480 px high), 2 = Low (240 px high).
//
// This port also writes them to a JSON file.  The file lives beside the executable in a player (the
// parent of Application.dataPath, which is the `_Data` folder inside it), so the whole build folder
// stays portable with the user's settings in it; in the Editor the same rule puts it in the project
// folder.  Every change saves immediately, which is what the original's toggle-and-redraw does
// implicitly in RAM.
using System;
using System.IO;
using UnityEngine;

namespace Slipstream.Game
{
    [Serializable]
    public sealed class ConfigurationSettings
    {
        public const string FileName = "slipstream-config.json";

        // The values the shipped SLIPSTRM.EXE image holds at the five globals (measured from the
        // image bytes: 0x492da = 0, 0x492dc = 1, 0x492de = 1, 0x492e8 = 0, 0x492fe = 1).
        public const bool DefaultRearMonitor = false;
        public const bool DefaultWeaponsMonitor = true;
        public const int DefaultLanguage = 0;
        public const bool DefaultTrackMap = true;
        public const int DefaultSpeedDisplay = 1;
        public const int DefaultResolution = 0;

        public bool rearMonitor = DefaultRearMonitor;
        public bool weaponsMonitor = DefaultWeaponsMonitor;
        public int language = DefaultLanguage;
        public bool trackMap = DefaultTrackMap;
        public int speedDisplay = DefaultSpeedDisplay;
        public int resolution = DefaultResolution;

        /// <summary>The settings the running game reads.  Null until <see cref="EnsureLoaded"/>.</summary>
        public static ConfigurationSettings Current { get; private set; }

        /// <summary>Raised after the screen changed and saved a setting, for live consumers (the speed unit).</summary>
        public static event Action Changed;

        /// <summary>0 = mph, 1 = km/h.</summary>
        public bool Kilometres => speedDisplay != 0;

        /// <summary>The language cycles 0 -> 1 -> 2 -> 0, as FUN_00049dad's INC AX / CMP AX,3 / XOR AX,AX does.</summary>
        public static int NextLanguage(int language) => (language + 1) % 3;

        /// <summary>0 = High, 1 = Medium, 2 = Low; the Detail row cycles in that order.</summary>
        public static int NextResolution(int resolution) => (resolution + 1) % 3;

        /// <summary>
        /// The portable file: beside the executable in a player, in the project folder in the Editor.
        /// Falls back to the platform's persistent folder when there is no data path.
        /// </summary>
        public static string DefaultPath
        {
            get
            {
                string folder = null;
                try
                {
                    string data = Application.dataPath;
                    if (!string.IsNullOrEmpty(data)) folder = Path.GetDirectoryName(data);
                }
                catch (Exception e) when (e is ArgumentException || e is NotSupportedException)
                {
                    folder = null;
                }

                if (string.IsNullOrEmpty(folder)) folder = Application.persistentDataPath;
                return string.IsNullOrEmpty(folder) ? FileName : Path.Combine(folder, FileName);
            }
        }

        public static ConfigurationSettings Defaults() => new ConfigurationSettings();

        /// <summary>Loads the file at <paramref name="path"/>; a missing or unreadable file gives the defaults.</summary>
        public static ConfigurationSettings Load(string path = null)
        {
            var settings = new ConfigurationSettings();
            string file = string.IsNullOrEmpty(path) ? DefaultPath : path;
            try
            {
                if (File.Exists(file))
                {
                    string json = File.ReadAllText(file);
                    JsonUtility.FromJsonOverwrite(json, settings);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException ||
                                      e is ArgumentException || e is NotSupportedException)
            {
                Debug.LogWarning("ConfigurationSettings: could not read " + file + ": " + e.Message);
            }

            settings.Clamp();
            return settings;
        }

        /// <summary>Loads the settings once per session (the original's globals are already there when a screen opens).</summary>
        public static ConfigurationSettings EnsureLoaded()
        {
            if (Current == null) Current = Load();
            return Current;
        }

        /// <summary>Installs a settings object (the tests use one backed by a temporary file).</summary>
        public static void Use(ConfigurationSettings settings)
        {
            Current = settings ?? new ConfigurationSettings();
            Current.Clamp();
        }

        /// <summary>Forgets the session copy and reloads it from disk on the next use.</summary>
        public static void Reload()
        {
            Current = Load();
        }

        /// <summary>Raises <see cref="Changed"/> after a setting was changed and saved.</summary>
        public static void NotifyChanged() => Changed?.Invoke();

        public void ResetToDefaults()
        {
            rearMonitor = DefaultRearMonitor;
            weaponsMonitor = DefaultWeaponsMonitor;
            language = DefaultLanguage;
            trackMap = DefaultTrackMap;
            speedDisplay = DefaultSpeedDisplay;
            resolution = DefaultResolution;
        }

        void Clamp()
        {
            if (language < 0 || language > 2) language = DefaultLanguage;
            if (speedDisplay != 0) speedDisplay = 1;
            if (resolution < 0 || resolution > 2) resolution = DefaultResolution;
        }

        /// <summary>Writes the settings to <paramref name="path"/> (or <see cref="DefaultPath"/>).</summary>
        public bool Save(string path = null)
        {
            string file = string.IsNullOrEmpty(path) ? DefaultPath : path;
            try
            {
                string folder = Path.GetDirectoryName(file);
                if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
                File.WriteAllText(file, JsonUtility.ToJson(this, true) + Environment.NewLine);
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException ||
                                      e is ArgumentException || e is NotSupportedException)
            {
                Debug.LogWarning("ConfigurationSettings: could not save " + file + ": " + e.Message);
                return false;
            }
        }
    }
}
