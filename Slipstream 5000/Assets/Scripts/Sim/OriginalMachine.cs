// The original program as a live machine inside the game (docs/unity-plan.md, Tier A):
// the gameplay rules are executed, not re-implemented, so a race the player drives here is
// the same code path the reference build runs.
//
// The native side is tools/recomp32/plugin32.c, built by tools/recomp32/build-plugin.ps1
// into Assets/Plugins/x86_64/slipstream_native.dll.  It boots the user's own SLIPSTRM.EXE
// (the DOS/4GW loader is le32.c) on the machine the translation was verified against, and
// steps one original frame per call: the guest parks at its own retrace boundary
// (FUN_0002CB82), which is the instant this class reads the simulation state.
//
// This file is Unity-free (System + System.Runtime.InteropServices) so tools/machinecheck
// can link it and prove the plugin's records equal the harness's captures.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Slipstream.Sim
{
    /// <summary>The player's controls, as the keys the original binds them to (plugin32.h).</summary>
    [Flags]
    public enum MachineControls
    {
        None = 0,
        Throttle = 1 << 0,
        Fire = 1 << 1,
        Select = 1 << 2,
        Up = 1 << 3,
        Down = 1 << 4,
        Left = 1 << 5,
        Right = 1 << 6,
    }

    /// <summary>One live instance of the original program, stepped one frame at a time.</summary>
    public sealed class OriginalMachine : IDisposable
    {
        const string Dll = "slipstream_native";

        [DllImport(Dll, EntryPoint = "slip_machine_open", CallingConvention = CallingConvention.Cdecl)]
        static extern int MachineOpen([MarshalAs(UnmanagedType.LPStr)] string exePath,
                                      [MarshalAs(UnmanagedType.LPStr)] string resRoot,
                                      byte[] error, int errorLen);

        [DllImport(Dll, EntryPoint = "slip_machine_close", CallingConvention = CallingConvention.Cdecl)]
        static extern void MachineClose();

        [DllImport(Dll, EntryPoint = "slip_machine_open_state", CallingConvention = CallingConvention.Cdecl)]
        static extern int MachineOpenState([MarshalAs(UnmanagedType.LPStr)] string exePath,
                                           [MarshalAs(UnmanagedType.LPStr)] string resRoot,
                                           [MarshalAs(UnmanagedType.LPStr)] string fixture,
                                           byte[] error, int errorLen);

        [DllImport(Dll, EntryPoint = "slip_machine_open_capture", CallingConvention = CallingConvention.Cdecl)]
        static extern int MachineOpenCapture([MarshalAs(UnmanagedType.LPStr)] string exePath,
                                             [MarshalAs(UnmanagedType.LPStr)] string resRoot,
                                             uint entry,
                                             [MarshalAs(UnmanagedType.LPStr)] string fixture,
                                             byte[] error, int errorLen);

        [StructLayout(LayoutKind.Sequential)]
        struct NativeLoadout
        {
            public int LeftWeapon, LeftAmmo, RightWeapon, RightAmmo, Turbo, Systems, Cash;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct NativeRaceConfig
        {
            public int Mode, Vehicle, TrackRow, TrackId, HasLoadout;
            public NativeLoadout Loadout;
            public int TwoPlayer, SecondVehicle, HasSecondLoadout;
            public NativeLoadout SecondLoadout;
            public int Field;
            public int Attract;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct NativeChampRecord
        {
            public int Vehicle, Slot, Cash, Points, Standing, Grid, AiClass;
            public int EngineDamage, ControlDamage;
            public int LeftWeapon, LeftAmmo, RightWeapon, RightAmmo;
            public int Turbo, Systems;
        }

        [DllImport(Dll, EntryPoint = "slip_championship_set", CallingConvention = CallingConvention.Cdecl)]
        static extern int ChampionshipSet([In] NativeChampRecord[] records, int count, int round,
                                          int rosterKnown, byte[] error, int errorLen);

        [DllImport(Dll, EntryPoint = "slip_race_config_set", CallingConvention = CallingConvention.Cdecl)]
        static extern int RaceConfigSet(ref NativeRaceConfig cfg, byte[] error, int errorLen);

        [DllImport(Dll, EntryPoint = "slip_loadout_set", CallingConvention = CallingConvention.Cdecl)]
        static extern int LoadoutSet(ref NativeLoadout loadout, byte[] error, int errorLen);

        [DllImport(Dll, EntryPoint = "slip_set_log", CallingConvention = CallingConvention.Cdecl)]
        static extern void SetLogNative([MarshalAs(UnmanagedType.LPStr)] string path);

        [DllImport(Dll, EntryPoint = "slip_script_press", CallingConvention = CallingConvention.Cdecl)]
        static extern int ScriptPress(ulong at, ulong releaseAt, int scan);

        [DllImport(Dll, EntryPoint = "slip_script_mouse", CallingConvention = CallingConvention.Cdecl)]
        static extern int ScriptMouse(ulong at, int ev, int dx, int dy);

        [DllImport(Dll, EntryPoint = "slip_script_poke", CallingConvention = CallingConvention.Cdecl)]
        static extern int ScriptPoke(ulong at, uint addr, int len, uint value);

        [DllImport(Dll, EntryPoint = "slip_run_to_race", CallingConvention = CallingConvention.Cdecl)]
        static extern long RunToRaceNative(long maxFrames);

        [DllImport(Dll, EntryPoint = "slip_run_until_capture", CallingConvention = CallingConvention.Cdecl)]
        static extern long RunUntilCaptureNative(long maxFrames);

        [DllImport(Dll, EntryPoint = "slip_run_frames", CallingConvention = CallingConvention.Cdecl)]
        static extern long RunFramesNative(int frames);

        [DllImport(Dll, EntryPoint = "slip_run_to_start", CallingConvention = CallingConvention.Cdecl)]
        static extern long RunToStartNative(long maxFrames);

        [DllImport(Dll, EntryPoint = "slip_replay_start", CallingConvention = CallingConvention.Cdecl)]
        static extern int ReplayStartNative(uint trackId, byte[] error, int errorLen);

        [DllImport(Dll, EntryPoint = "slip_replay_save", CallingConvention = CallingConvention.Cdecl)]
        static extern int ReplaySaveNative([MarshalAs(UnmanagedType.LPStr)] string path,
                                           byte[] error, int errorLen);

        [DllImport(Dll, EntryPoint = "slip_replay_load", CallingConvention = CallingConvention.Cdecl)]
        static extern int ReplayLoadNative([MarshalAs(UnmanagedType.LPStr)] string path,
                                           byte[] error, int errorLen);

        [DllImport(Dll, EntryPoint = "slip_write", CallingConvention = CallingConvention.Cdecl)]
        static extern int WriteNative(uint addr, byte[] src, int len);

        [DllImport(Dll, EntryPoint = "slip_step", CallingConvention = CallingConvention.Cdecl)]
        static extern int StepOnce();

        [DllImport(Dll, EntryPoint = "slip_run_until_ms", CallingConvention = CallingConvention.Cdecl)]
        static extern long RunUntilMsNative(ulong targetMs, int maxFrames);

        [DllImport(Dll, EntryPoint = "slip_guest_ms", CallingConvention = CallingConvention.Cdecl)]
        static extern ulong GuestMsNative();

        [DllImport(Dll, EntryPoint = "slip_irq_state", CallingConvention = CallingConvention.Cdecl)]
        static extern int IrqStateNative(int[] state);

        [DllImport(Dll, EntryPoint = "slip_sound_state", CallingConvention = CallingConvention.Cdecl)]
        static extern int SoundStateNative(byte[] destination, int length);

        [DllImport(Dll, EntryPoint = "slip_set_controls", CallingConvention = CallingConvention.Cdecl)]
        static extern void SetControlsNative(uint controls);

        [DllImport(Dll, EntryPoint = "slip_set_controls2", CallingConvention = CallingConvention.Cdecl)]
        static extern void SetControls2Native(uint controls);

        [DllImport(Dll, EntryPoint = "slip_set_axes", CallingConvention = CallingConvention.Cdecl)]
        static extern void SetAxesNative(int yaw1, int pitch1, int yaw2, int pitch2);

        [DllImport(Dll, EntryPoint = "slip_tap_key", CallingConvention = CallingConvention.Cdecl)]
        static extern int TapKeyNative(int scan);

        [DllImport(Dll, EntryPoint = "slip_hold_key", CallingConvention = CallingConvention.Cdecl)]
        static extern int HoldKeyNative(int scan, int down);

        [DllImport(Dll, EntryPoint = "slip_polls", CallingConvention = CallingConvention.Cdecl)]
        static extern ulong PollsNative();

        [DllImport(Dll, EntryPoint = "slip_record", CallingConvention = CallingConvention.Cdecl)]
        static extern int RecordNative(byte[] dst, int len);

        [DllImport(Dll, EntryPoint = "slip_read", CallingConvention = CallingConvention.Cdecl)]
        static extern int ReadNative(uint addr, byte[] dst, int len);

        [DllImport(Dll, EntryPoint = "slip_is_race", CallingConvention = CallingConvention.Cdecl)]
        static extern int IsRaceNative();

        [DllImport(Dll, EntryPoint = "slip_ended", CallingConvention = CallingConvention.Cdecl)]
        static extern int EndedNative();

        [DllImport(Dll, EntryPoint = "slip_error", CallingConvention = CallingConvention.Cdecl)]
        static extern int ErrorNative(byte[] dst, int len);

        [DllImport(Dll, EntryPoint = "slip_frame_count", CallingConvention = CallingConvention.Cdecl)]
        static extern int FrameCountNative();

        [DllImport(Dll, EntryPoint = "slip_build_image", CallingConvention = CallingConvention.Cdecl)]
        static extern int BuildImageNative([MarshalAs(UnmanagedType.LPStr)] string exePath,
                                           byte[] dst, int capacity,
                                           byte[] error, int errorLen);

        readonly byte[] _record = new byte[SimulationState.RecordSize];
        readonly byte[] _error = new byte[512];
        bool _open;

        /// <summary>Why the last call failed, or empty.</summary>
        public string Status { get; private set; } = "";

        /// <summary>True when the native machine is open.</summary>
        public bool IsOpen => _open;

        /// <summary>Original frames stepped since the race was reached.</summary>
        public int Frames => FrameCountNative();

        /// <summary>The machine's poll clock (<c>host_polls</c>).</summary>
        public ulong Polls => PollsNative();

        /// <summary>True when a race is loaded ([0x543F0] is a race mode and records exist).</summary>
        public bool IsRace => IsRaceNative() != 0;

        /// <summary>True when the program ended (returned to DOS or stopped).</summary>
        public bool Ended => EndedNative() != 0;

        /// <summary>
        /// The native machine's own reason for stopping, or why the last call failed - current
        /// after a successful open, unlike <see cref="Status"/>, which is what open answered.
        /// </summary>
        public string NativeError
        {
            get
            {
                if (!_open && Status.Length > 0) return Status;
                Array.Clear(_error, 0, _error.Length);
                int n = ErrorNative(_error, _error.Length);
                return n > 0 ? Ascii(_error) : "";
            }
        }

        /// <summary>
        /// Makes the plugin directory findable by the loader.  Unity loads
        /// Assets/Plugins/x86_64 by itself, so the Editor and a player need no call; a host
        /// outside Unity (tools/machinecheck) passes the directory that holds the DLL.
        /// </summary>
        public static bool TryLocatePlugin(string directory, out string error)
        {
            error = "";
            try
            {
                if (!string.IsNullOrEmpty(directory))
                {
                    string dll = Path.Combine(directory, "slipstream_native.dll");
                    if (File.Exists(dll) && LoadLibraryW(dll) == IntPtr.Zero)
                    {
                        error = "cannot load " + dll + " (error " + Marshal.GetLastWin32Error() + ")";
                        return false;
                    }
                }
                // a call that does no work proves the module loads and exports what we bind
                FrameCountNative();
                return true;
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                return false;
            }
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr LoadLibraryW(string path);

        /// <summary>
        /// Where the machine writes the guest's own progress and fault messages (the
        /// harness's stderr).  Call before <see cref="Open"/>; the file is truncated there.
        /// </summary>
        public static void SetLog(string path) => SetLogNative(path);

        /// <summary>Builds the flat image from an LE executable (the check against le-image.ps1).</summary>
        public static byte[] BuildImage(string exePath)
        {
            var probe = new byte[1 << 20];
            int n = BuildImageNative(exePath, probe, probe.Length, new byte[512], 512);
            if (n <= 0) return null;
            var image = new byte[n];
            Array.Copy(probe, image, n);
            return image;
        }

        /// <summary>Boots the machine on the user's files and waits for the first frame.</summary>
        public bool Open(string exePath, string resRoot)
        {
            if (_open) return true;
            if (!File.Exists(exePath))
            {
                Status = "no SLIPSTRM.EXE at " + exePath;
                return false;
            }
            Array.Clear(_error, 0, _error.Length);
            if (MachineOpen(exePath, resRoot, _error, _error.Length) == 0)
            {
                Status = Ascii(_error);
                return false;
            }
            _open = true;
            Status = "";
            return true;
        }

        /// <summary>
        /// Boots from a recorded machine fixture instead of the program's entry: the fixture
        /// is applied over the booted machine and the guest is entered at the body it was
        /// recorded at, so a race setup runs without the front-end walk.  The guest is not
        /// started yet - <see cref="SetRaceConfig"/> writes the words first and the first
        /// run call starts the thread.
        /// </summary>
        public bool OpenState(string exePath, string resRoot, string fixture)
        {
            if (_open) return true;
            if (!File.Exists(exePath))
            {
                Status = "no SLIPSTRM.EXE at " + exePath;
                return false;
            }
            if (!File.Exists(fixture))
            {
                Status = "no fixture at " + fixture;
                return false;
            }
            Array.Clear(_error, 0, _error.Length);
            if (MachineOpenState(exePath, resRoot, fixture, _error, _error.Length) == 0)
            {
                Status = Ascii(_error);
                return false;
            }
            _open = true;
            Status = "";
            return true;
        }

        /// <summary>
        /// Boots the machine at the program's entry with a fixture capture armed: the first
        /// entry of <paramref name="entry"/> writes the whole machine state to
        /// <paramref name="fixture"/> (the container <see cref="OpenState"/> reads).  The guest
        /// starts lazily on <see cref="RunUntilCapture"/>.
        /// </summary>
        public bool OpenCapture(string exePath, string resRoot, uint entry, string fixture)
        {
            if (_open) return true;
            if (!File.Exists(exePath))
            {
                Status = "no SLIPSTRM.EXE at " + exePath;
                return false;
            }
            if (string.IsNullOrEmpty(fixture))
            {
                Status = "no fixture path";
                return false;
            }
            Array.Clear(_error, 0, _error.Length);
            if (MachineOpenCapture(exePath, resRoot, entry, fixture, _error, _error.Length) == 0)
            {
                Status = Ascii(_error);
                return false;
            }
            _open = true;
            Status = "";
            return true;
        }

        /// <summary>
        /// Writes the measured race words into a machine opened from a fixture
        /// (docs/formats/race-config.md).  A field left 0 keeps the fixture's value; a mode
        /// or vehicle that the fixture cannot honour is refused with the reason, because the
        /// setup has already consumed those words before the recorded entry.
        /// </summary>
        public bool SetRaceConfig(int mode, int vehicle, int trackRow, int trackId) =>
            SetRaceConfig(mode, vehicle, trackRow, trackId, RaceLoadout.None);

        /// <summary>
        /// The same, with the garage's loadout written into the player's driver record
        /// (docs/formats/garage.md): the fields the original's garage writes.  A loadout
        /// not <see cref="RaceLoadout.Supplied"/> leaves the fixture's record alone.
        /// </summary>
        public bool SetRaceConfig(int mode, int vehicle, int trackRow, int trackId, RaceLoadout loadout)
        {
            var cfg = new NativeRaceConfig
            {
                Mode = mode,
                Vehicle = vehicle,
                TrackRow = trackRow,
                TrackId = trackId,
                HasLoadout = loadout.Supplied ? 1 : 0,
                Loadout = ToNative(loadout),
            };
            Array.Clear(_error, 0, _error.Length);
            if (RaceConfigSet(ref cfg, _error, _error.Length) == 0)
            {
                Status = Ascii(_error);
                return false;
            }
            return true;
        }

        /// <summary>
        /// Installs a Championship state into a machine opened from a race-setup fixture
        /// (docs/formats/results.md section 1.4): the mode word, the round and the ten driver
        /// records' persistent words, including each record's damage, weapon, turbo and systems
        /// words (docs/formats/save-game.md).  Call before <see cref="SetRaceConfig(RaceConfig)"/>
        /// and before the guest starts; that call then sees the Championship mode word and writes
        /// the track and the garage loadout.  For a new series (no roster yet) the native side
        /// rebuilds the field from the fixture's FUN_00058448 shuffle order with the showroom's
        /// craft in record 0.
        /// </summary>
        public bool SetChampionship(ChampionshipSeries series)
        {
            if (series == null) return true;
            var records = new NativeChampRecord[ChampionshipSeries.FieldSize];
            records[0].Vehicle = series.PlayerVehicle;
            if (series.RosterKnown && series.Entries != null)
            {
                for (int r = 0; r < records.Length && r < series.Entries.Length; r++)
                {
                    var e = series.Entries[r];
                    if (e == null) continue;
                    records[r] = new NativeChampRecord
                    {
                        Vehicle = e.VehicleType,
                        Slot = e.PlayerSlot,
                        Cash = e.Cash,
                        Points = e.Points,
                        Standing = e.Standing,
                        Grid = e.Grid,
                        AiClass = e.AiClass,
                        EngineDamage = e.EngineDamage,
                        ControlDamage = e.ControlDamage,
                        LeftWeapon = e.LeftWeapon,
                        LeftAmmo = e.LeftAmmo,
                        RightWeapon = e.RightWeapon,
                        RightAmmo = e.RightAmmo,
                        Turbo = e.Turbo,
                        Systems = e.Systems,
                    };
                }
            }
            Array.Clear(_error, 0, _error.Length);
            if (ChampionshipSet(records, records.Length, series.Round, series.RosterKnown ? 1 : 0,
                                _error, _error.Length) == 0)
            {
                Status = Ascii(_error);
                return false;
            }
            return true;
        }

        /// <summary>
        /// The whole configuration, including the two-player split-screen race
        /// (<see cref="RaceConfig.SplitScreen"/>): the plugin rebuilds the driver records for
        /// the two players and their field (docs/formats/race-config.md, "Two players").
        /// </summary>
        public bool SetRaceConfig(RaceConfig race)
        {
            var cfg = new NativeRaceConfig
            {
                Mode = race.ModeWord,
                Vehicle = race.Vehicle,
                TrackRow = race.TrackRow,
                TrackId = race.TrackId,
                HasLoadout = race.Loadout.Supplied ? 1 : 0,
                Loadout = ToNative(race.Loadout),
                TwoPlayer = race.TwoPlayer ? 1 : 0,
                SecondVehicle = race.SecondVehicle,
                HasSecondLoadout = race.SecondLoadout.Supplied ? 1 : 0,
                SecondLoadout = ToNative(race.SecondLoadout),
                Field = race.Field,
                Attract = race.Attract ? 1 : 0,
            };
            Array.Clear(_error, 0, _error.Length);
            if (RaceConfigSet(ref cfg, _error, _error.Length) == 0)
            {
                Status = Ascii(_error);
                return false;
            }
            return true;
        }

        /// <summary>
        /// Writes the garage's loadout into the player's driver record of an open machine.
        /// The machine must be parked; a race reached by the front-end walk uses this when
        /// there is no fixture to write the words before the guest starts.
        /// </summary>
        public bool SetLoadout(RaceLoadout loadout)
        {
            if (!loadout.Supplied) return true;
            var native = ToNative(loadout);
            Array.Clear(_error, 0, _error.Length);
            if (LoadoutSet(ref native, _error, _error.Length) == 0)
            {
                Status = Ascii(_error);
                return false;
            }
            return true;
        }

        static NativeLoadout ToNative(RaceLoadout loadout) => new NativeLoadout
        {
            LeftWeapon = loadout.LeftWeapon,
            LeftAmmo = loadout.LeftAmmo,
            RightWeapon = loadout.RightWeapon,
            RightAmmo = loadout.RightAmmo,
            Turbo = loadout.Turbo,
            Systems = loadout.Systems,
            Cash = loadout.Cash,
        };

        /// <summary>The front-end script, in polls (the harness's SLIP_PRESS / SLIP_MOUSE).</summary>
        public bool Press(ulong at, ulong releaseAt, int scan) => ScriptPress(at, releaseAt, scan) != 0;
        public bool Mouse(ulong at, int ev, int dx, int dy) => ScriptMouse(at, ev, dx, dy) != 0;
        public bool Poke(ulong at, uint addr, int len, uint value) => ScriptPoke(at, addr, len, value) != 0;

        /// <summary>
        /// Runs the program until a race has loaded, then leaves it parked at a frame
        /// boundary.  False on timeout or when the program ended.
        /// </summary>
        public bool RunToRace(long maxFrames = 20000) => RunToRaceNative(maxFrames) >= 0;

        /// <summary>
        /// The same run, with the native answer: the frames stepped when it returned (0 when
        /// the race was already loaded), or -1 when <paramref name="maxFrames"/> ran out -
        /// the caller tells "the budget is spent" from "the program stopped" with
        /// <see cref="Ended"/>.  The check happens after the machine's first park and after
        /// every frame, so a caller that loops on it adopts the race in the frame it appears.
        /// </summary>
        public long RunToRaceFrames(long maxFrames) => RunToRaceNative(maxFrames);

        /// <summary>Runs up to <paramref name="frames"/> whole frames, parked in between.</summary>
        public long RunFrames(int frames = 200) => RunFramesNative(frames);

        /// <summary>
        /// Runs whole frames until the capture armed by <see cref="OpenCapture"/> has passed
        /// its entry: the frames stepped, or -1 when the budget ran out or the machine ended.
        /// </summary>
        public long RunUntilCapture(long maxFrames = 20000) => RunUntilCaptureNative(maxFrames);

        /// <summary>Runs whole frames until the race's countdown is over.</summary>
        public bool RunToStart(long maxFrames = 1200) => RunToStartNative(maxFrames) >= 0;

        /// <summary>
        /// Runs whole original frames until the original's own clock reaches
        /// <paramref name="targetMs"/> (D1: a render frame may see 0, 1 or N frames).  The
        /// machine's clock advances at the original's rate, so the caller only has to supply
        /// the millisecond it wants the simulation to have reached.
        /// </summary>
        public long RunUntilMilliseconds(ulong targetMs, int maxFrames = 16) =>
            RunUntilMsNative(targetMs, maxFrames);

        /// <summary><c>[0x12E54]</c>: the original's millisecond clock.</summary>
        public ulong GuestMilliseconds => GuestMsNative();

        /// <summary>
        /// Why the guest's clock is (or is not) moving - diagnosis only.  Fills
        /// <paramref name="state"/> with <see cref="IrqStateWords"/> words: 0 IF, 1 inside a
        /// handler, 2 the A/B no-interrupt switch, 3 ticks the PIT model reported, 4 ticks the
        /// guest was given, 5 the programmed PIT divisor, 6 its reload count, 7 the clock
        /// <c>[0x12e54]</c>.  The retrace tick is what advances that clock, and it is delivered
        /// only with IF set (docs/formats/clock.md, tools/recomp32/runtime32.c host_poll), so
        /// words 3/4 apart mean a gate is shut and word 3 flat means the model is not running.
        /// </summary>
        public bool TryIrqState(int[] state) =>
            state != null && state.Length >= IrqStateWords && IrqStateNative(state) == IrqStateWords;

        /// <summary>The number of words <see cref="TryIrqState"/> writes.</summary>
        public const int IrqStateWords = 8;

        /// <summary>
        /// The race's one-shot voices and the listener they were played against, as the machine's
        /// own play pass (`FUN_0004b4db`) saw them: 20 voices of 0x14 bytes (the table at
        /// <c>0x4b0f0</c>) followed by the 0x18-byte listener block (<c>0x4b644</c>).  The race loop
        /// registers a frame's sounds earlier in the frame and clears the table right after the
        /// play, so reading guest memory at the parked boundary always shows an empty table - this
        /// snapshot is the only place the frame's sounds can be seen (docs/race-sounds.md).
        /// </summary>
        public bool TrySoundState(byte[] destination) =>
            destination != null && destination.Length >= SoundStateBytes &&
            SoundStateNative(destination, SoundStateBytes) == SoundStateBytes;

        /// <summary>Bytes <see cref="TrySoundState"/> fills: 20 voices then the listener block.</summary>
        public const int SoundStateBytes = 20 * 0x14 + 0x18;

        /// <summary>One original frame.  False when the program ended.</summary>
        public bool Step() => StepOnce() != 0;

        /// <summary>
        /// Replays the race that just ended, the original's Replay (FUN_0005A80C): the race
        /// loop is re-entered on the same machine in its replay mode ([0x543D9] = 1, AX = the
        /// track id), which restores the driver-record snapshot saved at the setup entry and
        /// the RNG state and plays back the controls recorded while the race ran
        /// (docs/formats/results.md).  The machine must have been opened from a race-setup
        /// fixture and its race loop must have returned; on success the guest is parked at
        /// the replay's first frame and <see cref="Step"/> continues the replayed race.
        /// </summary>
        public bool ReplayRace(int trackId)
        {
            if (!_open)
            {
                Status = "no machine is open";
                return false;
            }
            Array.Clear(_error, 0, _error.Length);
            if (ReplayStartNative((uint)trackId, _error, _error.Length) == 0)
            {
                Status = Ascii(_error);
                return false;
            }
            Status = "";
            return true;
        }

        /// <summary>
        /// Saves the race the machine just ran as a debug replay recording
        /// (<c>slip_replay_save</c>, docs/formats/results.md "A recorded replay"): the
        /// recorder's records, the driver-record snapshot and RNG the replay branch restores,
        /// the race's final table, its track, mode, lap limit and AI switch.  The race loop
        /// must have returned.  The file is one the debug replay key can load again.
        /// </summary>
        public bool SaveReplay(string path)
        {
            if (!_open)
            {
                Status = "no machine is open";
                return false;
            }
            Array.Clear(_error, 0, _error.Length);
            if (ReplaySaveNative(path, _error, _error.Length) == 0)
            {
                Status = Ascii(_error);
                return false;
            }
            Status = "";
            return true;
        }

        /// <summary>
        /// Installs a debug replay recording into a machine opened from the race-setup fixture
        /// (<c>slip_replay_load</c>): the recorder's buffer and words, the snapshot and RNG the
        /// replay restores, the race's final table and its lap limit and AI switch, and
        /// <c>[0x543D9] = 1</c> so the race loop enters its replay branch.  Must be called before
        /// the guest starts; the first <see cref="Step"/> (or run call) starts the replayed race.
        /// </summary>
        public bool LoadReplay(string path)
        {
            if (!_open)
            {
                Status = "no machine is open";
                return false;
            }
            Array.Clear(_error, 0, _error.Length);
            if (ReplayLoadNative(path, _error, _error.Length) == 0)
            {
                Status = Ascii(_error);
                return false;
            }
            Status = "";
            return true;
        }

        /// <summary>
        /// Writes guest RAM (<c>slip_write</c>): debug and test use, for the words a race or a
        /// recording is installed with while the machine is parked or not yet started.
        /// </summary>
        public bool Write(uint addr, byte[] data, int length)
        {
            if (!_open || data == null || length <= 0 || length > data.Length) return false;
            return WriteNative(addr, data, length) == length;
        }

        /// <summary>
        /// Writes one little-endian 16-bit word of guest RAM (<see cref="Write"/>), the form
        /// the race's setup words are kept in.
        /// </summary>
        public bool WriteWord(uint addr, ushort value) =>
            Write(addr, new[] { (byte)(value & 0xff), (byte)(value >> 8) }, 2);

        /// <summary>The controls the next frame will see.</summary>
        public void SetControls(MachineControls controls) => SetControlsNative((uint)controls);

        /// <summary>Player 2's controls (the split-screen race), read from the second binding record.</summary>
        public void SetControls2(MachineControls controls) => SetControls2Native((uint)controls);

        /// <summary>
        /// The two sticks' positions for the joystick schemes, ±0x4000 in the host's units
        /// (yaw positive right, pitch positive up): player 1's and player 2's.  The guest reads
        /// them from the gameport (port 0x201) through its own joystick branch; a keyboard-scheme
        /// record ignores them and ramps its direction keys instead.
        /// </summary>
        public void SetAxes(int yaw1, int pitch1, int yaw2, int pitch2) =>
            SetAxesNative(yaw1, pitch1, yaw2, pitch2);

        /// <summary>
        /// Taps one key of the original's own key table (<c>slip_tap_key</c>): the make code goes in
        /// at the next frame boundary and the break one frame later.  The race screen's view keys
        /// are read that way - FUN_00043EA3 tests the scan code with FUN_000204F5, which tests and
        /// clears the table word - so a key the game polls (F1..F5 views, F6..F10 player 2's) has
        /// to go through the machine's keyboard path.  False when the queue is full.
        /// </summary>
        public bool TapKey(int scan) => _open && TapKeyNative(scan) != 0;

        /// <summary>
        /// Holds one key of the original's own key table down or releases it
        /// (<c>slip_hold_key</c>): the make is delivered at the next frame boundary and the break
        /// when the state goes false.  The race screen's external camera reads its movement keys
        /// with FUN_00020514, which tests the held bit (bit 1), so those keys need a held state
        /// rather than a tap.  Any scan code 0..127 may be held at once.
        /// </summary>
        public bool HoldKey(int scan, bool down) => _open && HoldKeyNative(scan, down ? 1 : 0) != 0;

        /// <summary>The simulation state at the parked frame boundary.</summary>
        public SimulationState ReadState()
        {
            var raw = ReadRecordBytes();
            return raw == null ? null : Parse(raw);
        }

        /// <summary>The raw contract record at the parked frame boundary (SimulationState.RecordSize bytes), or null.</summary>
        public byte[] ReadRecordBytes()
        {
            var bytes = new byte[_record.Length];
            return RecordNative(bytes, bytes.Length) > 0 ? bytes : null;
        }

        /// <summary>Guest memory (for a diagnosis or a field the contract does not carry).</summary>
        public byte[] Read(uint addr, int length)
        {
            var bytes = new byte[length];
            return ReadNative(addr, bytes, length) == length ? bytes : null;
        }

        /// <summary>
        /// The same read into a caller's buffer, so a presentation that refreshes a block every frame
        /// does not allocate one.  The machine is parked between steps, which is when this is called.
        /// </summary>
        public bool Read(uint addr, byte[] destination, int length) =>
            destination != null && length > 0 && length <= destination.Length &&
            ReadNative(addr, destination, length) == length;

        /// <summary>The contract record as a state (the same offsets <see cref="RaceTrace"/> reads).</summary>
        public static SimulationState Parse(byte[] b)
        {
            if (b == null) throw new ArgumentNullException(nameof(b));
            if (b.Length < SimulationState.RecordSize)
                throw new ArgumentException("a record is " + SimulationState.RecordSize + " bytes", nameof(b));
            var st = new SimulationState
            {
                Step = U32(b, 0x000),
                Polls = U64(b, 0x008),
                Pc = U32(b, 0x010),
                GameClock = U64(b, 0x018),
                Phase = U32(b, 0x020),
                Track = U16(b, 0x024),
                Laps = U16(b, 0x026),
                Countdown = U16(b, 0x028),
                Drivers = U16(b, 0x02a),
                Opponents = U16(b, 0x02c),
                AiPlayer = U16(b, 0x02e),
                AxisYaw = I32(b, 0x030),
                AxisPitch = I32(b, 0x034),
                AxisRoll = I32(b, 0x038),
                FrameDelta = U32(b, SimulationState.FrameDeltaOffset),
                DeltaScale = U32(b, SimulationState.FrameDeltaOffset + 4),
                InverseDelta = U32(b, SimulationState.FrameDeltaOffset + 8),
                RngA = U16(b, SimulationState.FrameDeltaOffset + 0xc),
                RngB = U16(b, SimulationState.FrameDeltaOffset + 0xe),
                RngC = U16(b, SimulationState.FrameDeltaOffset + 0x10),
            };
            Buffer.BlockCopy(b, 0x040, st.DriverRecords, 0, SimulationState.DriverBytes);
            Buffer.BlockCopy(b, SimulationState.EntitiesRaw, st.EntityRecords, 0, SimulationState.EntityBytes);
            return st;
        }

        public void Close()
        {
            if (!_open) return;
            MachineClose();
            _open = false;
        }

        public void Dispose() => Close();

        static string Ascii(byte[] bytes)
        {
            int n = Array.IndexOf(bytes, (byte)0);
            if (n < 0) n = bytes.Length;
            return System.Text.Encoding.ASCII.GetString(bytes, 0, n);
        }

        static ushort U16(byte[] b, int o) => (ushort)(b[o] | (b[o + 1] << 8));
        static uint U32(byte[] b, int o) => (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
        static int I32(byte[] b, int o) => (int)U32(b, o);
        static ulong U64(byte[] b, int o) => U32(b, o) | ((ulong)U32(b, o + 4) << 32);
    }
}


