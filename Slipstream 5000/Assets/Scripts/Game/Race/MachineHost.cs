// One machine per process, and one owner of its lifetime.
//
// The recompiled program runs on a thread of its own (tools/recomp32/plugin32.c).  Unity does
// not stop managed threads when play mode ends and a domain reload discards the objects that
// started them, so a single static host owns both the thread and the machine: starting a
// session parks and closes whatever came before it, and nothing else touches the machine.
// (Without that, a boot thread from an earlier play session keeps stepping the guest while a
// new session rebuilds its memory - and the two run the same program on the same RAM.)
//
// The boot itself runs in chunks of whole frames, parked in between, so stopping it is a
// matter of one frame and never leaves the guest mid-frame.
using System;
using System.IO;
using System.Threading;
using Slipstream.Sim;

namespace Slipstream.Game
{
    public static class MachineHost
    {
        static readonly object Gate = new object();
        static OriginalMachine _machine;
        static Thread _thread;
        static volatile bool _abort;
        static volatile bool _ready;
        static string _error = "";
        static string _log = "";
        static string _plugin = "";
        static string _exe = "";
        static string _res = "";
        static string _fixture = "";
        static RaceConfig _config;
        static ChampionshipSeries _championship;
        static RaceLoadout _loadout;
        static RaceBootMode _mode;
        static bool _aiPlayer;
        static string _replay = "";
        static int _difficulty = ConfigurationSettings.DefaultDifficulty;
        static bool _damage = ConfigurationSettings.DefaultDamage;
        static ControlBinding _controls1;
        static ControlBinding _controls2;

        static OriginalMachine _preview;
        static Thread _previewThread;
        static volatile bool _previewAbort;
        static volatile bool _previewReady;
        static int _previewTrack;
        static string _previewError = "";
        static string _previewTemp = "";

        /// <summary>First instruction of the preview body (FUN_00057a79), where the preview fixture is taken.</summary>
        public const int PreviewEntry = 0x57A79;
        /// <summary>[0x543FC]: the track the setup's sound bank (0x4b298) and minimap (0x57cc4) read.</summary>
        public const uint PreviewTrackGlobal = 0x543FC;
        /// <summary>[0x5441C]: dword set while FUN_00057a79's preview is running (0x57a9d/0x57fdc).</summary>
        public const uint PreviewActiveFlag = 0x5441C;
        /// <summary>The fixture container's g_regs[0] (EAX): magic 8 + version/entry/target/esp 16 + polls/vt 16 + four 32-bit lengths 16.</summary>
        public const int PreviewFixtureEaxOffset = 56;

        /// <summary>The poll build32/capture-practice-drive.ps1 sets [0x50254] at (SLIP_POKE's hex).</summary>
        public const ulong AiPlayerPokeAt = 0x3200000;

        /// <summary>The program's own AI switch: with it set, FUN_000512d9 hands FUN_0005135e's control
        /// triple to the vehicle update instead of reading the keyboard (0x512E2).</summary>
        public const uint AiPlayerAddress = 0x50254;

        /// <summary>[0x492EA]: Difficulty, 0 Easy, 1 Normal, 2 Hard (FUN_00049f04, FUN_00051b0a).</summary>
        public const uint DifficultyGlobal = 0x492EA;
        /// <summary>[0x492EE]: Damage, 0 Off, 1 On (FUN_00049dc7, FUN_00052035).</summary>
        public const uint DamageGlobal = 0x492EE;
        /// <summary>[0x47234]: Difficulty override; -1 reads <see cref="DifficultyGlobal"/>.</summary>
        public const uint DifficultyOverride = 0x47234;
        /// <summary>[0x47238]: Damage override; -1 reads <see cref="DamageGlobal"/>.</summary>
        public const uint DamageOverride = 0x47238;
        /// <summary>[0x492BA]: player 1's control record (8 words, scheme first) - FUN_00059869 reads it every frame.</summary>
        public const uint Player1ControlRecord = 0x492BA;
        /// <summary>[0x492CA]: player 2's control record.</summary>
        public const uint Player2ControlRecord = 0x492CA;

        static readonly byte[] MinusOne = { 0xff, 0xff, 0xff, 0xff };

        /// <summary>The machine once a race is loaded, or null.</summary>
        public static OriginalMachine Current
        {
            get { lock (Gate) return _ready ? _machine : null; }
        }

        /// <summary>The machine once the track preview is up (at the first preview frame), or null.</summary>
        public static OriginalMachine CurrentPreview
        {
            get { lock (Gate) return _previewReady ? _preview : null; }
        }

        /// <summary>True when the preview machine is parked at the preview, waiting to be stepped.</summary>
        public static bool PreviewReady => CurrentPreview != null;

        /// <summary>True while the preview boot thread is loading the fixture and running the preview setup.</summary>
        public static bool PreviewBooting
        {
            get { lock (Gate) return _previewThread != null && !_previewReady && _previewError.Length == 0; }
        }

        /// <summary>Why the preview boot failed, or empty.</summary>
        public static string PreviewError
        {
            get { lock (Gate) return _previewError; }
        }

        public static int PreviewTrack
        {
            get { lock (Gate) return _previewTrack; }
        }

        /// <summary>True when a race is running on the machine.</summary>
        public static bool Ready => Current != null;

        /// <summary>True while the boot thread is still walking the front end.</summary>
        public static bool Booting
        {
            get { lock (Gate) return _thread != null && !_ready && _error.Length == 0; }
        }

        /// <summary>Why the boot failed, or empty.</summary>
        public static string Error
        {
            get { lock (Gate) return _error; }
        }

        /// <summary>The plugin directory this session uses (see PluginPath).</summary>
        public static string PluginSource
        {
            get { lock (Gate) return _plugin; }
        }

        /// <summary>
        /// Boots a machine on the user's copy and walks the measured front end into a race.
        /// Any previous machine is stopped first.  False when the files are missing.
        /// </summary>
        /// <param name="aiPlayer">
        /// Test aid: set <see cref="AiPlayerAddress"/> at <see cref="AiPlayerPokeAt"/>, the poke the
        /// capture scripts use so the program's own AI drives the player's craft and a race can reach
        /// its standings.  Off for anything a person plays.
        /// </param>
        public static bool Start(string exePath, string resRoot, RaceBootMode mode, bool aiPlayer = false) =>
            Start(exePath, resRoot, mode, aiPlayer, RaceLoadout.None);

        /// <summary>
        /// The front-end walk with a loadout: no fixture writes the words before the guest
        /// starts, so the host applies the loadout once the race has been reached (the player's
        /// driver record then exists and the guest is parked before the spawn pass).
        /// </summary>
        public static bool Start(string exePath, string resRoot, RaceBootMode mode, bool aiPlayer,
                                 RaceLoadout loadout)
        {
            return Start(exePath, resRoot, "", default, mode, aiPlayer, loadout);
        }

        /// <summary>
        /// Boots from a recorded machine fixture instead of walking the front end: the fixture
        /// is applied over the booted machine and the guest enters the race setup directly, so
        /// a race starts in about two seconds and without a click script
        /// (docs/unity-plan.md section 0c).  The words of <paramref name="config"/> are
        /// written between the two, before anything has run.
        /// </summary>
        public static bool StartFromFixture(string exePath, string resRoot, string fixture,
                                            RaceConfig config, bool aiPlayer = false,
                                            ChampionshipSeries championship = null)
        {
            if (string.IsNullOrEmpty(fixture)) return false;
            return Start(exePath, resRoot, fixture, config, config.Mode, aiPlayer, config.Loadout, "",
                         championship);
        }

        /// <summary>
        /// The same, with a debug replay recording installed before the guest starts
        /// (<see cref="OriginalMachine.LoadReplay"/>): the machine boots from the race-setup
        /// fixture with the recorded recorder buffer, snapshot, RNG state, final table and race
        /// words and <c>[0x543D9] = 1</c>, so the race loop's replay branch plays the recorded
        /// race (docs/formats/results.md, "A recorded replay").  The config's track and mode
        /// must be the recording's.
        /// </summary>
        public static bool StartFromFixture(string exePath, string resRoot, string fixture,
                                            RaceConfig config, bool aiPlayer, string replayPath,
                                            ChampionshipSeries championship = null)
        {
            if (string.IsNullOrEmpty(fixture)) return false;
            if (!string.IsNullOrEmpty(replayPath) && !File.Exists(replayPath))
            {
                lock (Gate) _error = "machine: no replay recording at " + replayPath;
                return false;
            }
            return Start(exePath, resRoot, fixture, config, config.Mode, aiPlayer, config.Loadout, replayPath,
                         championship);
        }

        static bool Start(string exePath, string resRoot, string fixture, RaceConfig config,
                          RaceBootMode mode, bool aiPlayer, RaceLoadout loadout,
                          string replayPath = "", ChampionshipSeries championship = null)
        {
            Stop();
            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath)) return false;

            var settings = ConfigurationSettings.EnsureLoaded();
            lock (Gate)
            {
                _abort = false;
                _ready = false;
                _error = "";
                _exe = exePath;
                _res = resRoot;
                _fixture = fixture ?? "";
                _config = config;
                _championship = championship;
                _loadout = loadout;
                _mode = mode;
                _aiPlayer = aiPlayer;
                _replay = replayPath ?? "";
                _difficulty = settings.difficulty;
                _damage = settings.damage;
                _controls1 = InputRouter.ResolveControl(settings.controls1);
                _controls2 = InputRouter.ResolveControl(settings.controls2);
                _log = LogPath();
                _plugin = PluginPath();
                var thread = new Thread(Boot) { IsBackground = true, Name = "slipstream machine" };
                _thread = thread;
                thread.Start();
                return true;
            }
        }

        /// <summary>
        /// Where the fixture for a mode is looked for: <c>SLIP_RACE_FIXTURE</c> when the
        /// environment names one (the tools' override), otherwise one file per mode in the
        /// player's data folder, named by the mode word the fixture was recorded in - the mode
        /// is part of a fixture, not a word a boot can change.
        /// </summary>
        public static string FixturePath(RaceBootMode mode)
        {
            string named = Environment.GetEnvironmentVariable("SLIP_RACE_FIXTURE");
            if (!string.IsNullOrEmpty(named)) return named;
            try
            {
                return Path.Combine(UnityEngine.Application.persistentDataPath,
                                    "race-0x" + ((int)mode).ToString("x") + ".slips32");
            }
            catch (Exception)
            {
                return "";
            }
        }

        /// <summary>
        /// The preview fixture taken at the first entry of FUN_00057a79 (see
        /// docs/formats/track-preview.md): <c>SLIP_PREVIEW_FIXTURE</c> when the environment names
        /// one, otherwise <c>preview.slips32</c> in the player's data folder.  Its saved EAX is the
        /// track the walk was on, so one capture serves all ten tracks.
        /// </summary>
        public static string PreviewFixturePath()
        {
            string named = Environment.GetEnvironmentVariable("SLIP_PREVIEW_FIXTURE");
            if (!string.IsNullOrEmpty(named)) return named;
            try
            {
                string data = DataPaths.PreviewFixturePath;
                if (!string.IsNullOrEmpty(data)) return data;
                return Path.Combine(UnityEngine.Application.persistentDataPath, "preview.slips32");
            }
            catch (Exception)
            {
                return "";
            }
        }

        /// <summary>
        /// One file per session for the guest's own diagnoses.  The paths here are read on the
        /// main thread: Application.persistentDataPath cannot be touched from the boot thread.
        /// Under RecompLauncher it goes in its {data} folder.
        /// </summary>
        static string LogPath()
        {
            try
            {
                string data = DataPaths.MachineLogPath;
                if (!string.IsNullOrEmpty(data)) return data;
                return Path.Combine(UnityEngine.Application.persistentDataPath, "slipstream-machine.log");
            }
            catch (Exception)
            {
                return "";
            }
        }

        /// <summary>
        /// The plugin Unity loaded at startup.  The loader maps that file for the life of the
        /// process, so a rebuilt DLL only takes effect after the editor is restarted; managed
        /// changes need no restart.  (Copying the DLL elsewhere does not work: Unity's Mono
        /// resolves a DllImport only against the plugins it registered, not against the
        /// loader's search path.)
        /// </summary>
        static string PluginPath()
        {
            try
            {
                return Path.Combine(UnityEngine.Application.dataPath, "Plugins", "x86_64");
            }
            catch (Exception)
            {
                return "";
            }
        }

        static bool ApplyConfigurationWords(OriginalMachine machine, out string error)
        {
            error = "";
            int difficulty = _difficulty < 0 ? 0 : _difficulty > 2 ? 2 : _difficulty;
            bool written = machine.WriteWord(DifficultyGlobal, (ushort)difficulty) &&
                           machine.WriteWord(DamageGlobal, (ushort)(_damage ? 1 : 0)) &&
                           machine.Write(DifficultyOverride, MinusOne, 4) &&
                           machine.Write(DamageOverride, MinusOne, 4) &&
                           machine.Write(Player1ControlRecord,
                                         ControlBinding.MachineRecord(_controls1, 1).ToRecordBytes(), 16) &&
                           machine.Write(Player2ControlRecord,
                                         ControlBinding.MachineRecord(_controls2, 2).ToRecordBytes(), 16);
            if (!written)
            {
                error = "machine: cannot write Difficulty/Damage and the control records into guest RAM";
                return false;
            }
            return true;
        }

        /// <summary>
        /// The effective binding this session started with (device fallback applied): the
        /// scheme the guest's control records carry, and the record the race loop samples.
        /// </summary>
        public static ControlBinding Player1Controls
        {
            get { lock (Gate) return _controls1; }
        }

        public static ControlBinding Player2Controls
        {
            get { lock (Gate) return _controls2; }
        }

        static void Boot()
        {
            OriginalMachine machine = null;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                // The guest's own diagnoses (progress, faults) go to one file per session;
                // without it they would be invisible once the machine runs inside a player.
                if (_log.Length > 0) OriginalMachine.SetLog(_log);
                if (!OriginalMachine.TryLocatePlugin(_plugin, out string loadError))
                {
                    lock (Gate) _error = "machine: " + loadError;
                    return;
                }
                if (_fixture.Length > 0 && !File.Exists(_fixture))
                {
                    if (!FixtureBuilder.EnsureRaceFixture(_exe, _res, _mode, _fixture,
                                                          out string captureError))
                    {
                        lock (Gate) _error = "machine: " + captureError;
                        return;
                    }
                    UnityEngine.Debug.Log("machine: captured " + Path.GetFileName(_fixture) +
                                          " from the original program");
                }
                machine = new OriginalMachine();
                if (_fixture.Length > 0)
                {
                    if (!machine.OpenState(_exe, _res, _fixture))
                    {
                        lock (Gate) _error = "machine: " + machine.Status;
                        return;
                    }
                    if (_championship != null && !machine.SetChampionship(_championship))
                    {
                        string why = machine.Status.Length > 0 ? machine.Status : machine.NativeError;
                        lock (Gate) _error = "machine: championship: " + why;
                        return;
                    }
                    if (!machine.SetRaceConfig(_config))
                    {
                        string why = machine.Status.Length > 0 ? machine.Status : machine.NativeError;
                        lock (Gate) _error = "machine: race config: " + why;
                        return;
                    }
                    if (_replay.Length > 0 && !machine.LoadReplay(_replay))
                    {
                        string why = machine.Status.Length > 0 ? machine.Status : machine.NativeError;
                        lock (Gate) _error = "machine: replay: " + why;
                        return;
                    }
                    if (!ApplyConfigurationWords(machine, out string wordError))
                    {
                        lock (Gate) _error = wordError;
                        return;
                    }
                }
                else
                {
                    if (!machine.Open(_exe, _res))
                    {
                        lock (Gate) _error = "machine: " + machine.Status;
                        return;
                    }
                    OriginalRaceScript.Enqueue(machine, _mode);
                    if (!ApplyConfigurationWords(machine, out string wordError))
                    {
                        lock (Gate) _error = wordError;
                        return;
                    }
                }
                // A boot that takes seconds should say which part is the machine: the open
                // (image + fixture + devices) and the run to the race are separate costs, and
                // only the second one is the original's own work.
                UnityEngine.Debug.Log("machine: opened " +
                                      (_fixture.Length > 0 ? Path.GetFileName(_fixture) : "at the program entry") +
                                      " in " + clock.ElapsedMilliseconds + " ms, entry poll " + machine.Polls);
                if (_aiPlayer) machine.Poke(AiPlayerPokeAt, AiPlayerAddress, 2, 1);
                // RunToRace, not a frame count: the native side checks for the race after the
                // machine's *first* park and after every frame, so the adoption is never later
                // than the frame the race appeared in.  (A `RunFrames(1)` loop steps past that
                // first park before the host looks - measured: the race at poll 37 223 520,
                // noticed at 42 671 040, one 5.4 M-poll frame later.)  Rounds of 200 frames
                // keep Stop() bounded; the budget is 40 000 frames.
                for (long budget = 0; budget < 40000 && !_abort; budget += 200)
                {
                    machine.RunToRaceFrames(200);
                    if (machine.IsRace) break;
                    if (!machine.Ended) continue;
                    // The native side keeps its own reason after a successful open - a guest
                    // fault, the DOS exit, a budget - so report that instead of "stopped".
                    string why = machine.Status.Length > 0 ? machine.Status : machine.NativeError;
                    lock (Gate) _error = "machine: " + (why.Length > 0 ? why : "stopped");
                    return;
                }
                if (!_abort && machine != null && machine.IsRace)
                {
                    if (!ApplyConfigurationWords(machine, out string wordError))
                    {
                        lock (Gate) _error = wordError;
                        return;
                    }
                    // A fixture boot already wrote the loadout before the guest started; the
                    // front-end walk has no fixture, so its player record exists only now (and
                    // the guest is parked before the spawn pass, so the record is still the
                    // setup's input).
                    if (_loadout.Supplied && _fixture.Length == 0 && !machine.SetLoadout(_loadout))
                    {
                        string why = machine.Status.Length > 0 ? machine.Status : machine.NativeError;
                        lock (Gate) _error = "machine: loadout: " + why;
                        return;
                    }
                    ulong polls = machine.Polls;
                    bool adopted = false;
                    lock (Gate)
                    {
                        if (!_abort)
                        {
                            _machine = machine;
                            _ready = true;
                            machine = null;           // ownership passes to the host
                            adopted = true;
                        }
                    }
                    if (adopted)
                    {
                        UnityEngine.Debug.Log("machine: race reached at poll " + polls + " in " +
                                              (int)clock.ElapsedMilliseconds + " ms");
                        return;
                    }
                }
                if (!_abort && machine != null)
                    lock (Gate) { if (_error.Length == 0) _error = "machine: no race loaded"; }
            }
            catch (Exception e)
            {
                lock (Gate) _error = "machine: " + e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                machine?.Close();
            }
        }

        /// <summary>
        /// Loads the preview fixture on its own thread and runs FUN_00057a79's setup and first
        /// frame, leaving the machine parked at the first preview frame.  The fixture's saved EAX
        /// is patched to <paramref name="trackId"/> (the preview body's argument) and [0x543FC] is
        /// written before the first step (the setup's sound bank and minimap read that word).
        /// Any previous machine is stopped first.
        /// </summary>
        public static bool StartPreview(string exePath, string resRoot, int trackId)
        {
            Stop();
            if (trackId < 1 || trackId > 10)
            {
                lock (Gate) _previewError = "preview: no track id " + trackId;
                return false;
            }
            string fixture = PreviewFixturePath();
            if (fixture.Length == 0)
            {
                lock (Gate) _previewError = "preview: no fixture path";
                return false;
            }
            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
            {
                lock (Gate) _previewError = "preview: no SLIPSTRM.EXE at " + exePath;
                return false;
            }
            lock (Gate)
            {
                _previewAbort = false;
                _previewReady = false;
                _previewError = "";
                _previewTrack = trackId;
                _log = LogPath();
                _plugin = PluginPath();
                var thread = new Thread(() => PreviewBoot(exePath, resRoot, fixture, trackId))
                {
                    IsBackground = true,
                    Name = "slipstream preview",
                };
                _previewThread = thread;
                thread.Start();
            }
            return true;
        }

        /// <summary>Stops the preview machine and its boot thread and removes the patched fixture copy.</summary>
        public static void StopPreview()
        {
            Thread thread;
            OriginalMachine machine;
            string temp;
            lock (Gate)
            {
                _previewAbort = true;
                thread = _previewThread;
                _previewThread = null;
                machine = _preview;
                _preview = null;
                temp = _previewTemp;
                _previewTemp = "";
                _previewReady = false;
                _previewTrack = 0;
            }
            if (thread != null && thread.IsAlive && !thread.Join(15000))
                System.Diagnostics.Debug.WriteLine("MachineHost: the preview boot thread did not end");
            machine?.Close();
            if (temp.Length > 0)
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (Exception) { }
            }
        }

        static void PreviewBoot(string exePath, string resRoot, string fixture, int trackId)
        {
            OriginalMachine machine = null;
            string temp = "";
            try
            {
                string log, plugin;
                lock (Gate)
                {
                    log = _log;
                    plugin = _plugin;
                }
                if (log.Length > 0) OriginalMachine.SetLog(log);
                if (!OriginalMachine.TryLocatePlugin(plugin, out string loadError))
                {
                    lock (Gate) _previewError = "preview: " + loadError;
                    return;
                }
                if (!FixtureBuilder.EnsurePreviewFixture(exePath, resRoot, fixture, out string captureError))
                {
                    lock (Gate) _previewError = "preview: " + captureError;
                    return;
                }
                UnityEngine.Debug.Log("preview: fixture " + Path.GetFileName(fixture) + " ready");
                byte[] bytes = File.ReadAllBytes(fixture);
                if (!PatchPreviewFixture(bytes, trackId, out string patchError))
                {
                    lock (Gate) _previewError = "preview: " + patchError;
                    return;
                }
                temp = Path.Combine(Path.GetTempPath(), "slipstream-preview-" + trackId + "-" +
                                    Guid.NewGuid().ToString("N").Substring(0, 8) + ".slips32");
                File.WriteAllBytes(temp, bytes);
                machine = new OriginalMachine();
                if (!machine.OpenState(exePath, resRoot, temp))
                {
                    string why = machine.Status.Length > 0 ? machine.Status : machine.NativeError;
                    lock (Gate) _previewError = "preview: " + why;
                    return;
                }
                if (!machine.WriteWord(PreviewTrackGlobal, (ushort)trackId))
                {
                    lock (Gate) _previewError = "preview: cannot write the track word";
                    return;
                }
                if (!machine.Step())
                {
                    string why = machine.Status.Length > 0 ? machine.Status : machine.NativeError;
                    lock (Gate) _previewError = "preview: " + (why.Length > 0 ? why : "the preview stopped");
                    return;
                }
                byte[] flag = machine.Read(PreviewActiveFlag, 4);
                if (flag == null || (flag[0] | (flag[1] << 8) | (flag[2] << 16) | (flag[3] << 24)) == 0)
                {
                    lock (Gate) _previewError = "preview: the fixture did not enter the preview (0x5441c = 0)";
                    return;
                }
                ulong polls = machine.Polls;
                lock (Gate)
                {
                    if (_previewAbort) return;
                    _preview = machine;
                    _previewTemp = temp;
                    temp = "";
                    _previewReady = true;
                    machine = null;
                }
                UnityEngine.Debug.Log("preview: machine ready at poll " + polls + " for track " + trackId);
            }
            catch (Exception e)
            {
                lock (Gate) _previewError = "preview: " + e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                if (machine != null) machine.Close();
                if (temp.Length > 0)
                {
                    try { if (File.Exists(temp)) File.Delete(temp); }
                    catch (Exception) { }
                }
            }
        }

        /// <summary>
        /// Patches the preview fixture's saved EAX (g_regs[0]) to <paramref name="trackId"/>: the
        /// preview body takes the track as EAX and stores it into [0x5806b] on entry, and its
        /// track data (.PAL, .TRD/.TRC, PREV script) is loaded from that argument after entry, so
        /// one captured state serves every track.  The fixture must enter at the preview body.
        /// </summary>
        public static bool PatchPreviewFixture(byte[] bytes, int trackId, out string error)
        {
            error = null;
            if (bytes == null || bytes.Length < PreviewFixtureEaxOffset + 4)
            {
                error = "the fixture is too short";
                return false;
            }
            if (bytes[0] != (byte)'S' || bytes[1] != (byte)'L' || bytes[2] != (byte)'I' || bytes[3] != (byte)'P')
            {
                error = "not a fixture container";
                return false;
            }
            int entry = bytes[12] | (bytes[13] << 8) | (bytes[14] << 16) | (bytes[15] << 24);
            if (entry != PreviewEntry)
            {
                error = "the fixture enters at 0x" + entry.ToString("x") + ", not the preview entry 0x" +
                        PreviewEntry.ToString("x");
                return false;
            }
            bytes[PreviewFixtureEaxOffset] = (byte)trackId;
            bytes[PreviewFixtureEaxOffset + 1] = (byte)(trackId >> 8);
            bytes[PreviewFixtureEaxOffset + 2] = (byte)(trackId >> 16);
            bytes[PreviewFixtureEaxOffset + 3] = (byte)(trackId >> 24);
            return true;
        }

        /// <summary>Parks and closes the machine, and waits for its thread to end.</summary>
        public static void Stop()
        {
            StopPreview();
            Thread thread;
            OriginalMachine machine;
            lock (Gate)
            {
                _abort = true;
                thread = _thread;
                _thread = null;
                machine = _machine;
                _machine = null;
                _ready = false;
                _championship = null;
            }
            if (thread != null && thread.IsAlive && !thread.Join(10000))
                System.Diagnostics.Debug.WriteLine("MachineHost: the boot thread did not end");
            machine?.Close();
        }

        /// <summary>Forgets the last error (a new race, a retry).</summary>
        public static void ClearError()
        {
            lock (Gate) _error = "";
        }
    }
}
