// The Configuration panels' settings (docs/formats/configuration.md).
//
// The original keeps the values as globals in the loaded image and nowhere else, so nothing
// survives a restart and the values always return to the image's own defaults:
//
//   rearMonitor     [0x492DA]  0 = Off, 1 = On       (FUN_00049f2e / FUN_00049f36)
//   weaponsMonitor  [0x492DC]  0 = Off, 1 = On       (FUN_00049f3f / FUN_00049f47)
//   language        [0x492E8]  0 = English, 1 = Francais, 2 = Deutsch (FUN_00049d78 / FUN_00049dad)
//   trackMap        [0x492FE]  0 = Off, 1 = On       (FUN_00049e78 / 0x49e80)
//   speedDisplay    [0x492DE]  0 = mph, 1 = km/h     (FUN_00049ef3 / FUN_00049efb)
//   damage          [0x492EE]  0 = Off, 1 = On       (FUN_00049dc7 / FUN_00049dd7)
//   difficulty      [0x492EA]  0 = Easy, 1 = Normal, 2 = Hard (FUN_00049f04 / FUN_00049f14)
//   soundEffects    [0x492E0]  0 = Off, 1 = On       (FUN_00049ddf / FUN_00049de7)
//   engineSounds    [0x492E2]  0 = Off, 1 = Quiet, 2 = Normal (FUN_00049e01 / FUN_00049e09)
//   speech          [0x492E4]  0 = Off, 1 = On       (FUN_00049df0 / FUN_00049df8)
//   music           [0x492E6]  0 = Off, 1 = Quiet, 2 = Normal (FUN_00049e44 / FUN_00049e4c)
//   controls        [0x492BA]  player 1's eight-word record (ControlBinding)
//                   [0x492CA]  player 2's eight-word record
//   reverseAccel    [0x493E8]  0 = Off, 1 = On       (FUN_00049a40, toggled in FUN_0004827E)
//   joystick cal.   [0x493CE]  [0x493DA]  the two calibrated device records (FUN_00020546)
//
// The port's Detail panel replaces the original's six graphics rows with three settings of its own:
//
//   resolution   0 = High (native display), 1 = Medium (480 px high), 2 = Low (240 px high)
//   reflections  0 = Off, 1 = On (the water reflection experiment, CAN's river surface)
//   aspectRatio  0 = Wide, 1 = 4:3 (letterbox the race view and HUD to the original 4:3 frame)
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

        // The values the shipped SLIPSTRM.EXE image holds at the globals (measured from the
        // image bytes: 0x492da = 0, 0x492dc = 1, 0x492de = 1, 0x492e0 = 1, 0x492e2 = 1,
        // 0x492e4 = 1, 0x492e6 = 1, 0x492e8 = 0, 0x492ea = 1, 0x492ee = 1, 0x492fe = 1).
        public const bool DefaultRearMonitor = false;
        public const bool DefaultWeaponsMonitor = true;
        public const int DefaultLanguage = 0;
        public const bool DefaultTrackMap = true;
        public const int DefaultSpeedDisplay = 1;
        public const int DefaultResolution = 0;
        public const bool DefaultReflections = true;
        public const int DefaultAspectRatio = 0;
        public const int AspectWide = 0;
        public const int AspectFourThree = 1;
        public const int DefaultDifficulty = 1;
        public const bool DefaultDamage = true;
        public const bool DefaultSoundEffects = true;
        public const int DefaultEngineSounds = 1;
        public const bool DefaultSpeech = true;
        public const int DefaultMusic = 1;
        public const bool DefaultReverseAccelerator = false;

        public bool rearMonitor = DefaultRearMonitor;
        public bool weaponsMonitor = DefaultWeaponsMonitor;
        public int language = DefaultLanguage;
        public bool trackMap = DefaultTrackMap;
        public int speedDisplay = DefaultSpeedDisplay;
        public int resolution = DefaultResolution;
        public bool reflections = DefaultReflections;
        public int aspectRatio = DefaultAspectRatio;
        public int difficulty = DefaultDifficulty;
        public bool damage = DefaultDamage;
        public bool soundEffects = DefaultSoundEffects;
        public int engineSounds = DefaultEngineSounds;
        public bool speech = DefaultSpeech;
        public int music = DefaultMusic;
        public ControlBinding controls1 = ControlBinding.Player1Default();
        public ControlBinding controls2 = ControlBinding.Player2Default();
        public bool reverseAccelerator = DefaultReverseAccelerator;
        public JoystickCalibration joystick1 = new JoystickCalibration();
        public JoystickCalibration joystick2 = new JoystickCalibration();

        /// <summary>Aliases for the two control records (the original's 0x492BA / 0x492CA).</summary>
        public ControlBinding player1Controls
        {
            get => controls1;
            set => controls1 = value ?? ControlBinding.Player1Default();
        }

        public ControlBinding player2Controls
        {
            get => controls2;
            set => controls2 = value ?? ControlBinding.Player2Default();
        }

        public bool joystick1Calibrated
        {
            get => joystick1 != null && joystick1.calibrated;
            set
            {
                if (joystick1 == null) joystick1 = new JoystickCalibration();
                joystick1.calibrated = value;
            }
        }

        public bool joystick2Calibrated
        {
            get => joystick2 != null && joystick2.calibrated;
            set
            {
                if (joystick2 == null) joystick2 = new JoystickCalibration();
                joystick2.calibrated = value;
            }
        }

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

        /// <summary>0 = Wide, 1 = 4:3; the Detail row toggles between them.</summary>
        public static int NextAspectRatio(int aspectRatio) => (aspectRatio + 1) % 2;

        /// <summary>0 = Easy, 1 = Normal, 2 = Hard; FUN_00049f14 increments and wraps past 2 to 0.</summary>
        public static int NextDifficulty(int difficulty) => (difficulty + 1) % 3;

        /// <summary>
        /// 0 = Off, 1 = Quiet, 2 = Normal; FUN_00049e09 and FUN_00049e4c increment and wrap past
        /// 2 to 0 (the two sound levels use the SAME eng0..eng2 strings).
        /// </summary>
        public static int NextSoundLevel(int level) => (level + 1) % 3;

        /// <summary>
        /// The portable file: beside the executable in a player, in the project folder in the Editor.
        /// Falls back to the platform's persistent folder when there is no data path.
        /// </summary>
        public static string DefaultPath
        {
            get
            {
                // RecompLauncher's {data} folder holds everything the game writes.
                string data = DataPaths.Root;
                if (!string.IsNullOrEmpty(data)) return Path.Combine(data, FileName);

                string folder = null;
                try
                {
                    string dataPath = Application.dataPath;
                    if (!string.IsNullOrEmpty(dataPath)) folder = Path.GetDirectoryName(dataPath);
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
            reflections = DefaultReflections;
            aspectRatio = DefaultAspectRatio;
            difficulty = DefaultDifficulty;
            damage = DefaultDamage;
            soundEffects = DefaultSoundEffects;
            engineSounds = DefaultEngineSounds;
            speech = DefaultSpeech;
            music = DefaultMusic;
            controls1 = ControlBinding.Player1Default();
            controls2 = ControlBinding.Player2Default();
            reverseAccelerator = DefaultReverseAccelerator;
            joystick1 = new JoystickCalibration();
            joystick2 = new JoystickCalibration();
        }

        /// <summary>
        /// Applies the startup device check (FUN_0004989C) to the two in-memory records.  The
        /// screen calls this before editing so a record naming a missing joystick shows the same
        /// keyboard fallback the original stores at startup.
        /// </summary>
        public void ApplyDeviceFallback(bool joystick1Present, bool joystick2Present, bool mousePresent)
        {
            controls1?.ApplyDeviceFallback(joystick1Present, joystick2Present, mousePresent);
            controls2?.ApplyDeviceFallback(joystick1Present, joystick2Present, mousePresent);
        }

        public ControlBinding EffectiveControl(int player, bool joystick1Present, bool joystick2Present,
                                               bool mousePresent)
        {
            var binding = player == 2 ? controls2 : controls1;
            return binding == null ? null :
                binding.WithDeviceFallback(joystick1Present, joystick2Present, mousePresent);
        }

        void Clamp()
        {
            if (language < 0 || language > 2) language = DefaultLanguage;
            if (speedDisplay != 0) speedDisplay = 1;
            if (resolution < 0 || resolution > 2) resolution = DefaultResolution;
            if (aspectRatio != AspectFourThree) aspectRatio = DefaultAspectRatio;
            if (difficulty < 0 || difficulty > 2) difficulty = DefaultDifficulty;
            if (engineSounds < 0 || engineSounds > 2) engineSounds = DefaultEngineSounds;
            if (music < 0 || music > 2) music = DefaultMusic;
            if (controls1 == null) controls1 = ControlBinding.Player1Default();
            if (controls2 == null) controls2 = ControlBinding.Player2Default();
            controls1.Clamp();
            controls2.Clamp();
            if (joystick1 == null) joystick1 = new JoystickCalibration();
            if (joystick2 == null) joystick2 = new JoystickCalibration();
            joystick1.Clamp();
            joystick2.Clamp();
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
