// replayrec - records the debug replay and proves it replays (docs/formats/results.md,
// "A recorded replay").
//
// The original's Replay (FUN_0005A80C) replays the race that has just run on the same
// machine: the race loop's key recorder (0x21100) captured the controls, and the replay
// branch restores the driver-record snapshot and the RNG state the first run saved at its
// entry and plays the records back.  This tool makes such a replay from a race nobody has to
// fly and writes it to a file the Unity side can load:
//
//   1. it boots a machine from the race-setup fixture, writes the race's own words - the lap
//      limit ([0x5440E] = 1, a short race) and the program's own AI switch ([0x50254] = 1, so
//      the original's controller flies the player's craft) - and runs the race to its end;
//   2. slip_replay_save writes the recording: the records the recorder captured, the snapshot
//      and RNG the replay restores, the race's final driver table, and the words the race ran
//      with (track, mode, lap limit, AI switch, recorder layout);
//   3. it opens a second machine from the same fixture, installs the recording with
//      slip_replay_load - which sets [0x543D9] = 1 so the race loop enters its replay branch -
//      and compares the replayed race with the recorded one frame for frame.
//
// The Unity Editor's F9 (Slipstream.Game.DebugReplay) boots 20_Race with the same file
// installed, so the replay is watched in the real presentation without playing a race first.
//
// Usage (from the repository root):
//   dotnet run --project tools\replayrec
//   dotnet run --project tools\replayrec -- --track 6 --laps 1 --out build32\debug-replay.slipreplay
//   dotnet run --project tools\replayrec -- --baseline
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Slipstream.Sim;

namespace ReplayRec
{
    static class Program
    {
        // The race words the recording runs with (docs/formats/records.md): [0x5440E] is
        // RaceState.Laps (the lap limit the finish rule compares against), [0x50254] is
        // RaceState.AiPlayer (the program's own controller at the player's controls).
        const uint LapLimitAddress = 0x5440Eu;
        const uint AiPlayerAddress = 0x50254u;

        // The contract's own first fields - step, polls, pc and the 64-bit clock - belong to
        // each run; everything the race is (phase, records, axes, delta, RNG) starts here.
        const int CompareFrom = 0x20;

        // The two things a replay moves by construction (see Compare).
        const int EntityDriverPointer = 0x80;                    // u32: the entity's driver record
        const int TableCopyDelta = 0x54A68 - 0x54444;            // the race's table -> the copy

        // The results table the replay restores into and the words the end of a replay leaves.
        const uint ReplayTableAddress = 0x592D0u;                // [0x592D0] the live table
        const uint ReplayReturnedAddress = 0x592D4u;             // [0x592D4] 1 = ended on the recording
        const uint PlayCursorAddress = 0x20DC8u;
        const uint WriteCursorAddress = 0x20DA8u;

        static string _root = "", _exe = "", _res = "", _fixture = "", _plugin = "", _out = "";
        static int _track = 6;
        static int _laps = 1;
        static int _ai = 1;
        static int _maxFrames = 20000;
        static bool _record = true, _verify = true, _baseline;

        static int Main(string[] args)
        {
            try
            {
                if (!ParseArgs(args)) { Usage(); return 2; }
                _root = FindRoot();
                _exe = Default(_exe, Path.Combine(_root, "res", "game", "SLIPSTRM.EXE"));
                _res = Default(_res, Path.Combine(_root, "res", "game"));
                _fixture = Default(_fixture, Path.Combine(_root, "build32", "race.slips32"));
                _plugin = Default(_plugin, Path.Combine(_root, "Slipstream 5000", "Assets", "Plugins", "x86_64"));
                _out = Default(_out, Path.Combine(_root, "build32", "debug-replay.slipreplay"));

                Console.WriteLine("replayrec: track " + _track + ", lap limit " + _laps +
                                  ", AI switch " + _ai + " (" + _fixture + ")");
                if (!File.Exists(_exe)) { Console.Error.WriteLine("missing " + _exe); return 2; }
                if (!File.Exists(_fixture)) { Console.Error.WriteLine("missing " + _fixture); return 2; }
                if (!OriginalMachine.TryLocatePlugin(_plugin, out string loadError))
                {
                    Console.Error.WriteLine("plugin: " + loadError);
                    return 2;
                }
                string log = Path.Combine(_root, "build32", "replayrec-machine.log");
                Directory.CreateDirectory(Path.GetDirectoryName(log));
                OriginalMachine.SetLog(log);

                List<byte[]> raced = null;
                if (_record)
                {
                    raced = RecordRace();
                    if (raced == null) { Console.WriteLine("replayrec: FAILED"); return 1; }
                }
                bool ok = true;
                if (_verify) ok = VerifyReplay(raced);
                Console.WriteLine(ok ? "replayrec: OK" : "replayrec: FAILED");
                return ok ? 0 : 1;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("replayrec: " + e);
                return 1;
            }
        }

        static string Default(string value, string fallback) =>
            string.IsNullOrEmpty(value) ? fallback : Path.GetFullPath(value);

        static bool ParseArgs(string[] args)
        {
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                string Next() => i + 1 < args.Length ? args[++i] : null;
                switch (a)
                {
                    case "--track": _track = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--laps": _laps = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--ai": _ai = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--max-frames": _maxFrames = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--exe": _exe = Next(); break;
                    case "--res": _res = Next(); break;
                    case "--fixture": _fixture = Next(); break;
                    case "--plugin": _plugin = Next(); break;
                    case "--out": _out = Next(); break;
                    case "--record-only": _verify = false; break;
                    case "--verify-only": _record = false; break;
                    case "--baseline": _baseline = true; break;
                    case "--help": case "-h": return false;
                    default: Console.Error.WriteLine("unknown argument " + a); return false;
                }
            }
            return true;
        }

        static void Usage()
        {
            Console.WriteLine("usage: replayrec [--track 1-10] [--laps N] [--ai 0|1] [--max-frames N]");
            Console.WriteLine("                 [--exe SLIPSTRM.EXE] [--res DIR] [--fixture FILE]");
            Console.WriteLine("                 [--plugin DIR] [--out FILE] [--record-only]");
            Console.WriteLine("                 [--verify-only] [--baseline]");
        }

        static string FindRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "res", "game")) ||
                    Directory.Exists(Path.Combine(dir.FullName, "tools", "recomp32")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            return Directory.GetCurrentDirectory();
        }

        static string Why(OriginalMachine machine) =>
            machine.Status.Length > 0 ? machine.Status : machine.NativeError;

        // ------------------------------------------------------------------ recording

        /// <summary>Steps the machine frame by frame until its race loop returns, keeping every
        /// frame's contract record.</summary>
        static List<byte[]> RunToEnd(OriginalMachine machine, string label, out bool ended)
        {
            var frames = new List<byte[]>();
            int calls = 0;
            ended = false;
            for (; calls < _maxFrames; calls++)
            {
                if (!machine.Step()) { ended = true; break; }
                var raw = machine.ReadRecordBytes();
                if (raw == null) break;
                frames.Add(raw);
            }
            Console.WriteLine(label + ": " + calls + " step(s), " + frames.Count + " frame state(s), ended " +
                              ended + ", polls " + machine.Polls +
                              (machine.NativeError.Length > 0 ? " (" + machine.NativeError + ")" : ""));
            return frames;
        }

        static List<byte[]> RecordRace()
        {
            using var machine = new OriginalMachine();
            Console.WriteLine("record: opening " + Path.GetFileName(_fixture) + " at the race setup's entry");
            if (!machine.OpenState(_exe, _res, _fixture))
            {
                Console.WriteLine("record: " + Why(machine));
                return null;
            }
            if (!machine.SetRaceConfig(RaceConfig.Track(RaceBootMode.SingleRace, _track)))
            {
                Console.WriteLine("record: race config: " + Why(machine));
                return null;
            }
            // the race's own words, written before the setup runs: the lap limit and the
            // program's AI switch.  They are what the race is recorded with, and the file carries
            // them back so the replayed race runs with the same ones.
            if (!machine.WriteWord(LapLimitAddress, (ushort)_laps))
            {
                Console.WriteLine("record: the lap limit [0x5440E] did not write");
                return null;
            }
            if (!machine.WriteWord(AiPlayerAddress, (ushort)_ai))
            {
                Console.WriteLine("record: the AI switch [0x50254] did not write");
                return null;
            }

            var frames = RunToEnd(machine, "record", out bool ended);
            if (!ended || frames.Count == 0)
            {
                Console.WriteLine("record: the race did not run to its end");
                return null;
            }
            var final = machine.ReadRecordBytes();
            Console.WriteLine("record: " + Describe(frames[0], final));
            Console.WriteLine("record: " + DescribeTable(final));
            if (!machine.SaveReplay(_out))
            {
                Console.WriteLine("record: save: " + Why(machine));
                return null;
            }
            Console.WriteLine("record: wrote " + _out + " (" + new FileInfo(_out).Length + " bytes)");

            if (_baseline) Baseline(machine, frames);
            return frames;
        }

        /// <summary>
        /// The baseline for comparison: the results screen's own Replay (0x5A80C) on the machine
        /// that ran the race - slip_replay_start, the path the Replay button takes.  Its driver
        /// records are compared with the race's; its entity records are re-allocated by the
        /// replayed setup, so their raw bytes (list links, picture handles) are new addresses.
        /// </summary>
        static void Baseline(OriginalMachine machine, List<byte[]> raced)
        {
            Console.WriteLine("baseline: Replay on the machine that ran the race (0x5A80C -> the race loop again)");
            if (!machine.ReplayRace(_track))
            {
                Console.WriteLine("baseline: " + Why(machine));
                return;
            }
            var back = RunToEnd(machine, "baseline", out bool ended);
            if (back.Count == 0) { Console.WriteLine("baseline: the replayed race ran no frame"); return; }
            var final = machine.ReadRecordBytes();
            Console.WriteLine("baseline: " + Describe(back[0], final));
            Console.WriteLine("baseline: " + DescribeTable(final));
            Console.WriteLine("baseline: " + EndWords(machine));
            if (raced == null) return;
            int n = Math.Min(raced.Count, back.Count);
            int driverOk = 0, rawSame = 0;
            for (int i = 0; i < n; i++)
            {
                bool same = true, drivers = true;
                for (int o = CompareFrom; o < raced[i].Length; o++)
                {
                    if (raced[i][o] == back[i][o]) continue;
                    same = false;
                    if (o >= 0x040 && o < 0x040 + SimulationState.DriverBytes) drivers = false;
                }
                if (same) rawSame++;
                if (drivers) driverOk++;
            }
            Console.WriteLine("baseline: " + driverOk + " of " + n + " frame(s) with the driver records identical; " +
                              rawSame + " frame(s) with the whole record byte-identical (the replay's entity " +
                              "objects are newly allocated, so their raw records carry new addresses)");
        }

        // ------------------------------------------------------------------ the replay from the file

        static bool VerifyReplay(List<byte[]> raced)
        {
            using var machine = new OriginalMachine();
            Console.WriteLine("replay: opening " + Path.GetFileName(_fixture) + " and installing " +
                              Path.GetFileName(_out));
            if (!machine.OpenState(_exe, _res, _fixture))
            {
                Console.WriteLine("replay: " + Why(machine));
                return false;
            }
            // the race config the debug replay key publishes: the recorded race's track and mode
            if (!machine.SetRaceConfig(RaceConfig.Track(RaceBootMode.SingleRace, _track)))
            {
                Console.WriteLine("replay: race config: " + Why(machine));
                return false;
            }
            if (!machine.LoadReplay(_out))
            {
                Console.WriteLine("replay: load: " + Why(machine));
                return false;
            }

            var frames = RunToEnd(machine, "replay", out bool ended);
            if (frames.Count == 0) { Console.WriteLine("replay: the replayed race ran no frame"); return false; }
            var final = machine.ReadRecordBytes();
            Console.WriteLine("replay: " + Describe(frames[0], final));
            Console.WriteLine("replay: " + DescribeTable(final));
            Console.WriteLine("replay: " + EndWords(machine));
            bool ok = ended && Word(machine, ReplayReturnedAddress) == 1 &&
                      Dword(machine, PlayCursorAddress) == Dword(machine, WriteCursorAddress) &&
                      Dword(machine, ReplayTableAddress) == 0x00054A68u;
            if (!ok) Console.WriteLine("replay: the replay did not end the way the playback does ([0x592D4] = 1, " +
                                       "the play cursor at the write cursor, the table at 0x54A68)");
            if (raced == null) return ok;
            return Compare("the recording on a fresh fixture", raced, frames) && ok;
        }

        // ------------------------------------------------------------------ the comparison

        /// <summary>
        /// Compares the recorded race with the replayed one, frame for frame, from the contract's
        /// first simulated field (step, polls, pc and the clock are each run's own; the clock
        /// additionally runs longer in a replay, whose playback waits each record's delta out in
        /// emulated time).  Two fields are moved by a replay by construction:
        ///
        ///   * <c>entity_records[i] + 0x80</c> is the entity's pointer to its driver record
        ///     (docs/formats/records.md).  The recorded race's records are the array at 0x54444;
        ///     a replay's live table is the restored copy at 0x54A68 ([0x592D0]), so its
        ///     pointers name that copy - exactly +0x624 on the ten vehicles, every frame.
        ///   * <c>frame_delta</c>, <c>delta_scale</c> and <c>inverse_delta</c> (the timer's
        ///     [0x12D6C] and its two derived words) are set from the record by the playback
        ///     (0x21158 -> 0x12F1C) and then again by the timer's own tick (0x12E7B -> 0x12F2C),
        ///     whose emulated ticks land a few milliseconds differently around the playback's
        ///     wait, so at the parked boundary the word may hold the tick's value.  The frames
        ///     themselves ran on the record's delta: every simulation field is identical.
        ///
        /// Anything else that differs fails the comparison and is named.
        /// </summary>
        static bool Compare(string label, List<byte[]> recorded, List<byte[]> replayed)
        {
            int n = Math.Min(recorded.Count, replayed.Count);
            bool sameCount = recorded.Count == replayed.Count;
            int strictFrames = 0, otherFrames = 0, translatedFrames = 0, timerFrames = 0, badPointerFrames = 0;
            var others = new SortedDictionary<int, int>();
            var firstOther = new SortedDictionary<int, int>();
            for (int i = 0; i < n; i++)
            {
                byte[] a = recorded[i], b = replayed[i];
                bool differs = false, other = false, timer = false;
                for (int o = CompareFrom; o < a.Length; o++)
                {
                    if (a[o] == b[o]) continue;
                    differs = true;
                    if (IsTimerWord(o)) { timer = true; continue; }
                    if (IsEntityPointer(o)) continue;
                    other = true;
                    others.TryGetValue(o, out int c);
                    others[o] = c + 1;
                    if (!firstOther.ContainsKey(o)) firstOther[o] = i;
                }
                if (!differs) strictFrames++;
                if (timer) timerFrames++;
                if (other) otherFrames++;

                int moved = 0;
                bool badPointer = false;
                for (int rec = 0; rec < SimulationState.EntityCount; rec++)
                {
                    int at = SimulationState.EntitiesRaw + rec * SimulationState.EntityStride + EntityDriverPointer;
                    uint pa = BitConverter.ToUInt32(a, at), pb = BitConverter.ToUInt32(b, at);
                    if (pa == pb) continue;
                    if (pb == pa + (uint)TableCopyDelta) moved++;
                    else badPointer = true;
                }
                if (moved > 0) translatedFrames++;
                if (badPointer) badPointerFrames++;
            }

            Console.WriteLine("parity (" + label + "): " + n + " frame(s) compared (recorded " + recorded.Count +
                              ", replayed " + replayed.Count + "), from record offset 0x" + CompareFrom.ToString("x"));
            if (translatedFrames > 0)
                Console.WriteLine("parity (" + label + "):   entity_records[*] + 0x80, the driver-record pointer: the " +
                                  "replay's live table is the restored copy at 0x54A68, so the pointers are +0x" +
                                  TableCopyDelta.ToString("x") + " on " + translatedFrames + " frame(s)");
            if (timerFrames > 0)
                Console.WriteLine("parity (" + label + "):   frame_delta, delta_scale, inverse_delta (0x" +
                                  SimulationState.FrameDeltaOffset.ToString("x") + "): the timer's own value at the " +
                                  "parked boundary differs on " + timerFrames + " frame(s)");
            foreach (var kv in others)
            {
                int at = kv.Key & ~3;
                int frame = firstOther[kv.Key];
                Console.WriteLine("parity (" + label + "):   " + Where(kv.Key) + " (record offset 0x" +
                                  kv.Key.ToString("x") + "): " + kv.Value + " frame(s) from " + frame +
                                  ", recorded 0x" + BitConverter.ToUInt32(recorded[frame], at).ToString("x8") +
                                  ", replayed 0x" + BitConverter.ToUInt32(replayed[frame], at).ToString("x8"));
            }
            if (badPointerFrames > 0)
                Console.WriteLine("parity (" + label + "):   an entity's driver-record pointer is not the copy's " +
                                  "address on " + badPointerFrames + " frame(s)");
            if (sameCount && otherFrames == 0 && badPointerFrames == 0)
            {
                Console.WriteLine("parity (" + label + "): OK - every other field of the contract is identical on all " +
                                  (strictFrames == n ? "frames (byte for byte)" : "frames"));
                return true;
            }
            Console.WriteLine("parity (" + label + "): FAILED");
            return false;
        }

        static bool IsTimerWord(int offset) =>
            offset >= SimulationState.FrameDeltaOffset &&
            offset < SimulationState.FrameDeltaOffset + 0x0C;     // the three dwords, not the RNG

        static bool IsEntityPointer(int offset)
        {
            if (offset < SimulationState.EntitiesRaw ||
                offset >= SimulationState.EntitiesRaw + SimulationState.EntityBytes) return false;
            int rel = offset - SimulationState.EntitiesRaw;
            int at = rel % SimulationState.EntityStride;
            return at >= EntityDriverPointer && at < EntityDriverPointer + 4;
        }

        /// <summary>Which field of the contract a record offset falls in, for a difference report.</summary>
        static string Where(int offset)
        {
            if (offset >= 0x020 && offset < 0x040) return "the race's words (phase .. axes)";
            if (offset >= 0x040 && offset < 0x040 + SimulationState.DriverBytes)
                return "driver_records[" + ((offset - 0x040) / SimulationState.DriverStride) + "] + 0x" +
                       ((offset - 0x040) % SimulationState.DriverStride).ToString("x2");
            if (offset >= SimulationState.EntitiesRaw && offset < SimulationState.EntitiesRaw + SimulationState.EntityBytes)
                return "entity_records[" + ((offset - SimulationState.EntitiesRaw) / SimulationState.EntityStride) + "] + 0x" +
                       ((offset - SimulationState.EntitiesRaw) % SimulationState.EntityStride).ToString("x2");
            return "offset 0x" + offset.ToString("x");
        }

        // ------------------------------------------------------------------ reporting

        static uint Dword(OriginalMachine machine, uint address)
        {
            var b = machine.Read(address, 4);
            return b == null ? 0u : BitConverter.ToUInt32(b, 0);
        }

        static ushort Word(OriginalMachine machine, uint address)
        {
            var b = machine.Read(address, 2);
            return b == null ? (ushort)0 : BitConverter.ToUInt16(b, 0);
        }

        static string EndWords(OriginalMachine machine) =>
            "[0x592D4] = " + Word(machine, ReplayReturnedAddress) +
            ", play cursor " + Dword(machine, PlayCursorAddress).ToString("x") +
            " / write cursor " + Dword(machine, WriteCursorAddress).ToString("x") +
            ", [0x592D0] = " + Dword(machine, ReplayTableAddress).ToString("x");

        static string Describe(byte[] firstRaw, byte[] lastRaw)
        {
            var first = OriginalMachine.Parse(firstRaw);
            var last = OriginalMachine.Parse(lastRaw ?? firstRaw);
            return "phase 0x" + first.Phase.ToString("x") + ", track " + first.Track + ", laps " + first.Laps +
                   ", AI " + first.AiPlayer + ", records " + first.Drivers + ", opponents " + first.Opponents +
                   ", delta " + first.FrameDelta + " ms, clock " + (first.GameClock >> 32) + " -> " +
                   (last.GameClock >> 32) + " ms";
        }

        static string DescribeTable(byte[] raw)
        {
            if (raw == null) return "no final state";
            var st = OriginalMachine.Parse(raw);
            int count = Math.Min((int)st.Drivers, SimulationState.DriverCount);
            int finished = 0;
            string player = "";
            for (int r = 0; r < count; r++)
            {
                int o = r * SimulationState.DriverStride;
                ushort vehicle = (ushort)(st.DriverRecords[o] | (st.DriverRecords[o + 1] << 8));
                byte slot = st.DriverRecords[o + 2];
                byte fin = st.DriverRecords[o + 0x0D];
                ushort lapMs = (ushort)(st.DriverRecords[o + 0x0E] | (st.DriverRecords[o + 0x0F] << 8));
                uint total = BitConverter.ToUInt32(st.DriverRecords, o + 0x12);
                ushort laps = (ushort)(st.DriverRecords[o + 0x20] | (st.DriverRecords[o + 0x21] << 8));
                ushort rank = (ushort)(st.DriverRecords[o + 0x24] | (st.DriverRecords[o + 0x25] << 8));
                if (fin != 0) finished++;
                if (slot == 0)
                    player = "the player's record " + r + ": vehicle " + vehicle + ", rank " + (rank & 0x7fff) +
                             ", laps " + laps + ", finished " + fin + ", lap " + lapMs + " ms, total " + total + " ms";
            }
            return "final table: " + finished + " of " + count + " finished; " + player;
        }
    }
}
