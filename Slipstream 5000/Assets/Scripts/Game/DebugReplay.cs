// Developer aid: watch a recorded race play back without having had to drive it
// (docs/formats/results.md, "A recorded replay").
//
// The original's Replay (FUN_0005A80C) re-enters the race loop with [0x543D9] = 1 and the
// loop's replay branch restores the driver-record snapshot and RNG state the race saved at its
// entry and plays back the controls the key recorder captured while the race ran.  A recording
// written ahead of time (tools/replayrec records one with the program's own AI at the
// controls) is those same pieces in a file: the recorder's records, the snapshot and RNG, the
// race's final driver table, and the words the race ran with (track, mode, lap limit, AI
// switch, recorder layout).  slip_replay_load installs them into a machine opened from the
// race fixture, and the race loop's own replay branch does the rest.
//
// F9 in the Editor starts it: the race scene is opened for the recording's track and mode and
// the machine boots from the fixture with the recording installed, so the recorded race plays
// back in the normal presentation - the track, the craft, the HUD, the cameras and the sounds
// all driven by the replayed machine state.  When the recording runs out the results screen
// comes up with the recorded race's final table, exactly as it does after the results screen's
// own Replay; its Replay button plays the race again and Continue leaves for the front end
// (and, like after a real race, writes the laps into the best-lap book).
//
// Where the recording is looked for: SLIP_DEBUG_REPLAY, then debug-replay.slipreplay in the
// player's data folder (Application.persistentDataPath), then build32/debug-replay.slipreplay
// in the repository next to the Unity project (where tools/replayrec writes).
using System;
using System.IO;
using System.Text;
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Slipstream.Game
{
    public static class DebugReplay
    {
        /// <summary>The key that starts the recorded race.</summary>
        public const string KeyName = "F9";

        /// <summary>The recording's file name (plugin32.h has the layout).</summary>
        public const string FileName = "debug-replay.slipreplay";

        /// <summary>Where the record tool in the checkout writes it, relative to the repository root.</summary>
        public const string RepoPath = "build32/" + FileName;

        /// <summary>The recording's fixed header: 64 bytes, little-endian.</summary>
        public const int HeaderBytes = 64;

        const string Magic = "SLIPRPL1";

        static string _pending;

        /// <summary>The recording a race scene that is loading is booted from, or null.</summary>
        public static string TakePending()
        {
            string path = _pending;
            _pending = null;
            return path;
        }

        /// <summary>The recording's header (the fields <c>slip_replay_save</c> writes).</summary>
        public struct Header
        {
            /// <summary>[0x543FC] the game's track id, 1..10.</summary>
            public int Track;
            /// <summary>[0x543F0] the race mode: 0x11 Practice, 0x12 Single Race, 0x13 Championship.</summary>
            public int Mode;
            /// <summary>[0x5440E] the race's lap limit.</summary>
            public int Laps;
            /// <summary>[0x50254] the program's own AI switch, which drove the player's craft.</summary>
            public int AiPlayer;
            /// <summary>[0x20DAC] bytes per record: 6, or 12 in the split screen.</summary>
            public int RecordSize;
            /// <summary>[0x20DA4] where the recorder's buffer lives in guest RAM.</summary>
            public uint BufferBase;
            /// <summary>[0x20DA0] one past the buffer.</summary>
            public uint BufferEnd;
            /// <summary>[0x20D98] the buffer's size.</summary>
            public uint BufferSize;
            /// <summary>The recorded bytes: the write cursor minus the base.</summary>
            public uint RecordBytes;
            /// <summary>The driver-record snapshot: 0x30E (a count word and ten 0x4E-byte records).</summary>
            public uint SnapshotBytes;
            /// <summary>The race's final driver table: 0x30E.</summary>
            public uint TableBytes;
            /// <summary>[0x54752] and [0x54756]: the RNG state the replay restores.</summary>
            public uint RngA, RngB;

            /// <summary>How many records the recording holds.</summary>
            public int Frames => RecordSize > 0 ? (int)(RecordBytes / (uint)(2 + RecordSize)) : 0;
        }

        /// <summary>
        /// Where the recording is: SLIP_DEBUG_REPLAY when set, otherwise the player's data
        /// folder, otherwise the checkout's build32 folder.  The last is returned even when no
        /// file exists there, so a failure names where to put one.
        /// </summary>
        public static string ResolvePath()
        {
            string named = Environment.GetEnvironmentVariable("SLIP_DEBUG_REPLAY");
            if (!string.IsNullOrEmpty(named)) return named;
            try
            {
                string local = Path.Combine(Application.persistentDataPath, FileName);
                if (File.Exists(local)) return local;
            }
            catch (Exception) { }
            try
            {
                string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                string inProject = Path.GetFullPath(Path.Combine(project, RepoPath));
                if (File.Exists(inProject)) return inProject;
                string inRepo = Path.GetFullPath(Path.Combine(project, "..", RepoPath));
                return inRepo;
            }
            catch (Exception)
            {
                return "";
            }
        }

        /// <summary>Reads and checks a recording's header.  False with the reason in
        /// <paramref name="problem"/> when the file is not a recording this build can play.</summary>
        public static bool TryReadHeader(string path, out Header header, out string problem)
        {
            header = default;
            problem = "";
            byte[] file;
            try { file = File.ReadAllBytes(path); }
            catch (Exception e) { problem = e.GetType().Name + ": " + e.Message; return false; }
            if (file.Length < HeaderBytes || Encoding.ASCII.GetString(file, 0, 8) != Magic)
            {
                problem = "not a replay recording (no " + Magic + " magic)";
                return false;
            }
            header.Track = (int)BitConverter.ToUInt32(file, 8);
            header.Mode = (int)BitConverter.ToUInt32(file, 12);
            header.Laps = (int)BitConverter.ToUInt32(file, 16);
            header.AiPlayer = (int)BitConverter.ToUInt32(file, 20);
            header.RecordSize = (int)BitConverter.ToUInt32(file, 24);
            header.BufferBase = BitConverter.ToUInt32(file, 28);
            header.BufferEnd = BitConverter.ToUInt32(file, 32);
            header.BufferSize = BitConverter.ToUInt32(file, 36);
            header.RecordBytes = BitConverter.ToUInt32(file, 40);
            header.SnapshotBytes = BitConverter.ToUInt32(file, 44);
            header.TableBytes = BitConverter.ToUInt32(file, 48);
            header.RngA = BitConverter.ToUInt32(file, 52);
            header.RngB = BitConverter.ToUInt32(file, 56);

            if (header.Track < 1 || header.Track > 10) { problem = "track id " + header.Track + " is not 1..10"; return false; }
            if (header.Mode != (int)RaceBootMode.Practice && header.Mode != (int)RaceBootMode.SingleRace &&
                header.Mode != (int)RaceBootMode.Championship)
            {
                problem = "mode 0x" + header.Mode.ToString("x") + " is not a race mode";
                return false;
            }
            if (header.RecordSize != 6 && header.RecordSize != 12)
            {
                problem = "record size " + header.RecordSize + " is neither 6 nor 12";
                return false;
            }
            if (header.SnapshotBytes != 0x30E || header.TableBytes != 0x30E)
            {
                problem = "the record blocks are not 0x30E bytes";
                return false;
            }
            if (header.RecordBytes % (uint)(2 + header.RecordSize) != 0)
            {
                problem = "the record bytes are not whole records";
                return false;
            }
            long need = (long)HeaderBytes + header.SnapshotBytes + header.TableBytes + header.RecordBytes;
            if (file.Length < need) { problem = "the file is " + file.Length + " bytes, the header needs " + need; return false; }
            return true;
        }

        /// <summary>The recording's final driver table: the count word and ten 0x4E-byte records
        /// (0x30E bytes) the results screen shows after the replay.</summary>
        public static byte[] ReadFinalTable(string path, out int count)
        {
            count = 0;
            byte[] file;
            try { file = File.ReadAllBytes(path); }
            catch (Exception) { return null; }
            if (file.Length < HeaderBytes + 0x30E + 0x30E) return null;
            var table = new byte[0x30E];
            Buffer.BlockCopy(file, HeaderBytes + 0x30E, table, 0, table.Length);
            count = table[0] | (table[1] << 8);
            return table;
        }

        /// <summary>
        /// Starts the recorded race: publishes the recording's race (its mode, track) to the
        /// bootstrap and loads the race scene, which boots the machine from the race fixture with
        /// the recording installed.  <paramref name="path"/> null = <see cref="ResolvePath"/>.
        /// False, with the reason logged, when there is no usable recording.
        /// </summary>
        public static bool Begin(string path = null)
        {
            path = string.IsNullOrEmpty(path) ? ResolvePath() : path;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                Debug.LogWarning("debug replay: no recording at " + path +
                                 " - record one with tools/replayrec (it writes " + RepoPath + ")");
                return false;
            }
            if (!TryReadHeader(path, out Header header, out string problem))
            {
                Debug.LogWarning("debug replay: " + path + ": " + problem);
                return false;
            }
            var bootstrap = GameBootstrap.Instance != null ? GameBootstrap.Instance
                                                           : UnityEngine.Object.FindFirstObjectByType<GameBootstrap>();
            if (bootstrap == null)
            {
                Debug.LogWarning("debug replay: there is no GameBootstrap to start the race with");
                return false;
            }
            _pending = path;
            Debug.Log("debug replay: track " + header.Track + ", mode 0x" + header.Mode.ToString("x") +
                      ", " + header.Frames + " recorded frame(s), " + header.RecordSize + "-byte records, from " +
                      path);
            bootstrap.StartRace(MenuController.RaceSceneName,
                                RaceConfig.Track((RaceBootMode)header.Mode, header.Track));
            return true;
        }
    }

    /// <summary>
    /// The debug replay key on the persistent bootstrap: F9 starts the recorded race
    /// (<see cref="DebugReplay.Begin"/>).  Editor and development builds only - a player build
    /// never reacts to the key, and the game itself has no other debug keys.
    /// </summary>
    [AddComponentMenu("")]
    [DefaultExecutionOrder(-150)]
    public sealed class DebugReplayKey : MonoBehaviour
    {
        void Update()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.f9Key.wasPressedThisFrame) DebugReplay.Begin();
#endif
        }
    }
}
