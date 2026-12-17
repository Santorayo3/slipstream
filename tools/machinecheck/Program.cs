// machinecheck - proves the Unity player's native machine is the machine the harness
// verified (tools/recomp32/plugin32.c running the translation in re\recomp32).
//
//   1. the image: build it from res\game\SLIPSTRM.EXE with le32.c and compare it byte for
//      byte with re\import\slipstrm.img, the file le-image.ps1 produced and every analysis
//      address in tools\README.md is an offset into;
//   2. the race: boot the plugin through the measured front-end script, then compare every
//      frame's simulation-state record with a harness run of the same script that snapshots
//      at the same retrace boundary (SLIP_SIM_FRAME=1).  A difference is a byte at an
//      address, and the tool names the field and the first record that differs.
//
// Usage (from the repository root):
//   dotnet run --project tools\machinecheck -- --mode single --frames 300
//   dotnet run --project tools\machinecheck -- --print-script --mode single
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Slipstream.Sim;

namespace MachineCheck
{
    static class Program
    {
        static string _root = "";
        static string _exe = "";
        static string _res = "";
        static string _image = "";
        static string _plugin = "";
        static string _harness = "";
        static string _out = "";
        static RaceBootMode _mode = RaceBootMode.SingleRace;
        static int _frames = 300;
        static long _pollBudget = 0x3000000;
        static bool _skipReference;
        static bool _skipImage;
        static bool _dump;
        static string _framePath;
        static bool _pace;
        static int _sessions = 1;
        static bool _printScript;
        static string _fixture = "";
        static int _row;
        static int _trackId;
        static int _vehicle;
        static int _modeWord;
        static bool _twoPlayer;
        static int _secondVehicle;
        static int _field;
        static int _drive;
        static bool _ai;
        static long _finish = -1;

        static int Main(string[] args)
        {
            try
            {
                if (!ParseArgs(args)) { Usage(); return 2; }
                if (_printScript) return PrintScript();
                _root = FindRoot();
                _exe = Default(_exe, Path.Combine(_root, "res", "game", "SLIPSTRM.EXE"));
                _res = Default(_res, Path.Combine(_root, "res", "game"));
                _image = Default(_image, Path.Combine(_root, "re", "import", "slipstrm.img"));
                _plugin = Default(_plugin, Path.Combine(_root, "Slipstream 5000", "Assets", "Plugins", "x86_64"));
                _harness = Default(_harness, Path.Combine(_root, "build32", "slipstrm32.exe"));
                _out = Default(_out, Path.Combine(_root, "build32"));

                Console.WriteLine("machinecheck: " + _mode + ", " + _frames + " frame(s)");
                Console.WriteLine("  exe    : " + _exe);
                Console.WriteLine("  res    : " + _res);

                if (!File.Exists(_exe)) { Console.Error.WriteLine("missing " + _exe); return 2; }
                if (!OriginalMachine.TryLocatePlugin(_plugin, out var loadError))
                {
                    Console.Error.WriteLine("plugin: " + loadError);
                    return 2;
                }

                bool ok = true;
                if (!_skipImage) ok &= CheckImage();

                var reference = _skipReference ? null : RunReference();
                // Several sessions in one process is the game's own life cycle: a Unity play
                // session does not unload this DLL, so the second race opens a machine whose
                // predecessor is still parked in the same statics.  Anything a session leaves
                // behind - the poll clock, the retrace latch, a thread - shows up right here.
                for (int session = 1; session <= _sessions && ok; session++)
                {
                    if (_sessions > 1) Console.WriteLine("session " + session + " of " + _sessions);
                    ok &= CheckRace(reference);
                }

                Console.WriteLine(ok ? "machinecheck: OK" : "machinecheck: FAILED");
                return ok ? 0 : 1;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("machinecheck: " + e);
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
                    case "--exe": _exe = Next(); break;
                    case "--res": _res = Next(); break;
                    case "--image": _image = Next(); break;
                    case "--plugin": _plugin = Next(); break;
                    case "--harness": _harness = Next(); break;
                    case "--out": _out = Next(); break;
                    case "--frames": _frames = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--polls": _pollBudget = long.Parse(Next().Replace("0x", ""), NumberStyles.HexNumber, CultureInfo.InvariantCulture); break;
                    case "--mode":
                        string m = (Next() ?? "").ToLowerInvariant();
                        if (m == "practice") _mode = RaceBootMode.Practice;
                        else if (m == "single" || m == "race") _mode = RaceBootMode.SingleRace;
                        else if (m == "championship" || m == "champ") _mode = RaceBootMode.Championship;
                        else return false;
                        break;
                    case "--no-reference": _skipReference = true; break;
                    case "--no-image": _skipImage = true; break;
                    case "--dump": _dump = true; break;
                    case "--frame": _framePath = Next(); break;
                    case "--pace": _pace = true; break;
            case "--sessions": _sessions = int.Parse(Next(), CultureInfo.InvariantCulture); break;
            case "--print-script": _printScript = true; break;
            case "--fixture": _fixture = Next(); break;
            case "--row": _row = int.Parse(Next(), CultureInfo.InvariantCulture); break;
            case "--track": _trackId = int.Parse(Next(), CultureInfo.InvariantCulture); break;
            case "--vehicle": _vehicle = int.Parse(Next(), CultureInfo.InvariantCulture); break;
            case "--mode-word": _modeWord = int.Parse(Next().Replace("0x", ""), NumberStyles.HexNumber, CultureInfo.InvariantCulture); break;
            case "--two-player": _twoPlayer = true; break;
            case "--second-vehicle": _secondVehicle = int.Parse(Next(), CultureInfo.InvariantCulture); break;
            case "--field": _field = int.Parse(Next(), CultureInfo.InvariantCulture); break;
            case "--drive": _drive = int.Parse(Next(), CultureInfo.InvariantCulture); break;
            case "--ai": _ai = true; break;
            case "--finish": _finish = long.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--help": case "-h": return false;
                    default: Console.Error.WriteLine("unknown argument " + a); return false;
                }
            }
            return true;
        }

        static void Usage()
        {
            Console.WriteLine("usage: machinecheck [--mode practice|single|championship] [--frames N]");
            Console.WriteLine("                     [--exe SLIPSTRM.EXE] [--res DIR] [--image IMG]");
            Console.WriteLine("                     [--plugin DIR] [--harness EXE] [--out DIR]");
            Console.WriteLine("                     [--polls HEX] [--no-reference] [--no-image]");
            Console.WriteLine("                     [--print-script] [--sessions N]");
            Console.WriteLine("                     [--fixture FILE] [--row 1-10] [--track 1-10]");
            Console.WriteLine("                     [--vehicle 1-10] [--mode-word HEX]");
            Console.WriteLine("                     [--two-player] [--second-vehicle 1-10] [--field 2|10] [--drive 1|2]");
            Console.WriteLine("                     [--ai] [--finish POLLS] [--frame FILE]");
        }

        /// <summary>The harness's own SLIP_PRESS / SLIP_MOUSE strings for this mode, so a
        /// capture or a replay can be run by hand exactly as the reference was.</summary>
        static int PrintScript()
        {
            Console.WriteLine("mode=" + _mode + " phase=0x" + ((int)_mode).ToString("x", CultureInfo.InvariantCulture));
            Console.WriteLine("SLIP_PRESS=" + OriginalRaceScript.PressSpec());
            Console.WriteLine("SLIP_MOUSE=" + OriginalRaceScript.MouseSpec(_mode));
            return 0;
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

        // ------------------------------------------------------------------ the image

        static bool CheckImage()
        {
            Console.WriteLine("image: building from " + Path.GetFileName(_exe));
            var built = OriginalMachine.BuildImage(_exe);
            if (built == null) { Console.Error.WriteLine("image: the loader failed"); return false; }
            if (!File.Exists(_image))
            {
                Console.WriteLine("image: " + built.Length + " bytes (no reference file to compare)");
                return true;
            }
            var reference = File.ReadAllBytes(_image);
            if (built.Length != reference.Length)
            {
                Console.Error.WriteLine("image: " + built.Length + " bytes, le-image.ps1 produced " + reference.Length);
                return false;
            }
            for (int i = 0; i < built.Length; i++)
            {
                if (built[i] == reference[i]) continue;
                Console.Error.WriteLine($"image: first difference at 0x{i:x}: {built[i]:x2} != {reference[i]:x2}");
                return false;
            }
            Console.WriteLine("image: " + built.Length + " bytes, identical to " + Path.GetFileName(_image));
            return true;
        }

        // ------------------------------------------------------------------ the reference

        static byte[][] RunReference()
        {
            Directory.CreateDirectory(_out);
            string path = Path.Combine(_out, "reference-" + _mode.ToString().ToLowerInvariant() + ".simrec");
            if (File.Exists(path)) File.Delete(path);
            if (!File.Exists(_harness))
            {
                Console.WriteLine("reference: no harness at " + _harness + " (the plugin is still checked)");
                return null;
            }

            Console.WriteLine("reference: " + Path.GetFileName(_harness) + " -> " + Path.GetFileName(path));
            var psi = new ProcessStartInfo(_harness)
            {
                WorkingDirectory = _root,
                UseShellExecute = false,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add(Path.Combine(_root, "re", "import", "slipstrm.img"));
            psi.ArgumentList.Add("--polls");
            psi.ArgumentList.Add("0x" + _pollBudget.ToString("x", CultureInfo.InvariantCulture));
            var env = psi.Environment;
            env["SLIP_RES"] = _res;
            env["SLIP_PRESS"] = OriginalRaceScript.PressSpec();
            env["SLIP_MOUSE"] = OriginalRaceScript.MouseSpec(_mode);
            env["SLIP_SIM_FRAME"] = "1";
            env["SLIP_SIM_SNAPSHOT"] = path;

            var sw = Stopwatch.StartNew();
            using (var p = Process.Start(psi))
            {
                string err = p.StandardError.ReadToEnd();
                p.WaitForExit();
                sw.Stop();
                foreach (var line in err.Split('\n'))
                    if (line.StartsWith("sim:") || line.StartsWith("guest: stopping"))
                        Console.WriteLine("  " + line.TrimEnd());
            }
            Console.WriteLine("reference: " + sw.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s");
            return File.Exists(path) ? ReadRecords(path) : null;
        }

        /// <summary>The records of a .simrec, without the header (docs/sim-contract.md).</summary>
        static byte[][] ReadRecords(string path)
        {
            var b = File.ReadAllBytes(path);
            uint version = BitConverter.ToUInt32(b, 0x08);
            uint recordSize = BitConverter.ToUInt32(b, 0x0C);
            uint fields = BitConverter.ToUInt32(b, 0x10);
            if (version != SnapshotWriter.Version)
                throw new InvalidDataException("reference version " + version);
            int at = 0x18;
            for (int i = 0; i < fields; i++)
            {
                int nameLength = BitConverter.ToUInt16(b, at + 8);
                at += 12 + nameLength;
                at += (4 - (nameLength & 3)) & 3;
            }
            int count = (b.Length - at) / (int)recordSize;
            var records = new byte[count][];
            for (int i = 0; i < count; i++)
            {
                records[i] = new byte[recordSize];
                Array.Copy(b, at + i * (int)recordSize, records[i], 0, recordSize);
            }
            return records;
        }

        /// <summary>Why the machine refused: the open's answer, or the machine's own.</summary>
        static string Why(OriginalMachine machine) =>
            machine.Status.Length > 0 ? machine.Status : machine.NativeError;

        // ------------------------------------------------------------------ the race

        static bool CheckRace(byte[][] reference)
        {
            using var machine = new OriginalMachine();
            // The plugin sends its own diagnoses (the guest's fault, the setup's faults) to a log
            // file, or to NUL when none is named - a run that stops has to say why somewhere.
            string log = Path.Combine(_out, "machine.log");
            Directory.CreateDirectory(_out);
            OriginalMachine.SetLog(log);
            Console.WriteLine("plugin: opening the machine" + (_fixture.Length > 0 ? " from " + Path.GetFileName(_fixture) : ""));
            var sw = Stopwatch.StartNew();
            bool opened = _fixture.Length > 0 ? machine.OpenState(_exe, _res, _fixture) : machine.Open(_exe, _res);
            /* The plugin redirects the process's stderr to the machine's own log, so from
             * here on a diagnosis has to go to stdout or it is written to NUL. */
            if (!opened) { Console.WriteLine("plugin: " + Why(machine)); return false; }
            if (_fixture.Length > 0)
            {
                if (_twoPlayer)
                {
                    RaceConfig race;
                    try
                    {
                        race = RaceConfig.SplitScreen(
                            _modeWord != 0 ? (RaceBootMode)_modeWord : RaceBootMode.SingleRace,
                            _trackId, _vehicle, _secondVehicle, RaceLoadout.None, RaceLoadout.None,
                            _field != 0 ? _field : 10);
                    }
                    catch (ArgumentException e)
                    {
                        Console.Error.WriteLine("two-player: " + e.Message);
                        return false;
                    }
                    if (!machine.SetRaceConfig(race))
                    {
                        Console.WriteLine("plugin: race config: " + Why(machine));
                        return false;
                    }
                    Console.WriteLine("plugin: race config: two players, track " + race.TrackId +
                                      ", vehicles " + race.Vehicle + "/" + race.SecondVehicle +
                                      ", field " + race.Field);
                }
                else if (_row > 0 || _trackId > 0 || _vehicle > 0 || _modeWord > 0)
                {
                    if (!machine.SetRaceConfig(_modeWord, _vehicle, _row, _trackId))
                    {
                        Console.WriteLine("plugin: race config: " + Why(machine));
                        return false;
                    }
                    Console.WriteLine("plugin: race config: row " + _row + ", track " + _trackId);
                }
            }
            else
            {
                OriginalRaceScript.Enqueue(machine, _mode);
            }
            if (_ai)
            {
                // the test aid: let the program's own controller drive the player's craft
                // ([0x50254] = 1), the poke capture-practice-drive.ps1 sets, so a race runs without
                // a driver at the keyboard
                machine.Poke(0x3200000, 0x50254, 2, 1);
            }
            if (!machine.RunToRace())
            {
                string why = machine.Status.Length > 0 ? machine.Status : machine.NativeError;
                Console.Error.WriteLine("plugin: no race loaded" + (why.Length > 0 ? ": " + why : "") +
                                        " (polls " + machine.Polls + ", ended " + machine.Ended + ")");
                return false;
            }
            sw.Stop();
            Console.WriteLine("plugin: race loaded at " + machine.Polls + " polls, " + sw.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s");
            if (_finish >= 0)
            {
                // Reaching the results screen needs the race to end, and a race ends when every
                // player record is flagged finished ([0x5A7A0] == 0, 0x5A491).  With nobody at the
                // keyboard the player's craft never gets there, so this marks its record finished
                // ([0x54446] + 0x0D) after the given number of polls: everything from the flag
                // onwards - the 5000 ms count-over, FUN_0005A461, the teardown, the results entry -
                // is then the original's own path.
                ulong at = machine.Polls + (ulong)_finish;
                bool queued = machine.Poke(at, 0x54446 + 0x0D, 1, 1);
                Console.WriteLine("plugin: player record finish poke " + (queued ? "queued" : "refused") +
                                  " at poll " + at);
            }

            var mine = new List<SimulationState>();
            var mineRaw = new List<byte[]>();
            for (int i = 0; i < _frames; i++)
            {
                if (_drive == 1) machine.SetControls(MachineControls.Throttle);
                else if (_drive == 2) machine.SetControls2(MachineControls.Throttle);
                else if (_drive == 3) machine.SetControls(MachineControls.Left);
                if (_pace)
                {
                    // The runner's cadence: one 70 Hz tick per step, and the machine runs whole
                    // frames until its own clock has caught up (the race scene's path exactly).
                    long ran = machine.RunUntilMilliseconds(machine.GuestMilliseconds + 14, 8);
                    if (ran < 0) break;
                }
                else if (!machine.Step()) break;
                var raw = machine.ReadRecordBytes();
                if (raw == null) break;
                mineRaw.Add(raw);
                mine.Add(OriginalMachine.Parse(raw));
            }
            // Why a run stopped before its frame budget is part of the result: a machine that
            // ends at a screen which never waits for retrace is a finding, not a short run.
            if (mine.Count < _frames)
            {
                string why = machine.NativeError;
                Console.WriteLine($"plugin: the run ended after {mine.Count} frame(s) at poll {machine.Polls}" +
                                  (why.Length > 0 ? ": " + why : "") + (machine.Ended ? " (ended)" : ""));
            }
            if (mine.Count == 0) { Console.Error.WriteLine("plugin: no frame records"); return false; }
            if (_framePath != null)
            {
                // the 320x200 mode 13h frame the run stopped on (docs/race-screen.md, the viewports)
                byte[] fb = machine.Read(0xa0000, 64000);
                if (fb == null) Console.WriteLine("frame: the framebuffer could not be read");
                else { System.IO.File.WriteAllBytes(_framePath, fb); Console.WriteLine("frame: 64000 bytes -> " + _framePath); }
            }

            bool ok = true;
            var first = new RaceState();
            first.Restore(mine[0]);
            var lastState = new RaceState();
            lastState.Restore(mine[mine.Count - 1]);
            ulong span = lastState.GameClock > first.GameClock ? lastState.GameClock - first.GameClock : 0;
            ulong simMs = span >> 32;
            Console.WriteLine($"race: phase 0x{first.Phase:x}, track {first.Track}, laps {first.Laps}, " +
                              $"records {first.Drivers.Count}, opponents {first.Opponents}, " +
                              $"delta {first.FrameDelta} ms, {simMs} ms of racing over {mine.Count} frame(s), " +
                              $"polls {machine.Polls}");

            // The driver records and their entities, as the original wrote them.
            int drivers = Math.Min((int)first.Drivers.Count, DriverRecordTable.MaxRecords);
            var vehicles = new HashSet<int>();
            int opponents = 0, moving = 0;
            for (int r = 0; r < drivers; r++)
            {
                vehicles.Add(first.Drivers.VehicleType(r));
                int handle = first.Drivers.EntityHandle(r);
                if (handle <= 0 || handle % EntityRecordTable.Stride != 0) continue;
                int entity = handle / EntityRecordTable.Stride;
                if (entity >= EntityRecordTable.Records) continue;
                if (r != 0) opponents++;
                int x0 = first.Entities.X(entity), y0 = first.Entities.Y(entity), z0 = first.Entities.Z(entity);
                int x1 = lastState.Entities.X(entity), y1 = lastState.Entities.Y(entity), z1 = lastState.Entities.Z(entity);
                long d = Math.Abs(x1 - x0) + Math.Abs(y1 - y0) + Math.Abs(z1 - z0);
                if (d > 0) moving++;
                // Does the entity's direction vector (+0x5A/5C/5E) point where the craft goes?  The craft
                // models and the cockpit camera are turned by it, so the sign is asserted, not assumed.
                double along = 0;
                int measured = 0;
                var prev = new RaceState();
                var next = new RaceState();
                for (int i = 1; i < mine.Count; i++)
                {
                    prev.Restore(mine[i - 1]);
                    next.Restore(mine[i]);
                    double mx = next.Entities.X(entity) - prev.Entities.X(entity);
                    double my = next.Entities.Y(entity) - prev.Entities.Y(entity);
                    double mz = next.Entities.Z(entity) - prev.Entities.Z(entity);
                    double fx = next.Entities.DirectionX(entity);
                    double fy = next.Entities.DirectionY(entity);
                    double fz = next.Entities.DirectionZ(entity);
                    double m = Math.Sqrt(mx * mx + my * my + mz * mz);
                    double f = Math.Sqrt(fx * fx + fy * fy + fz * fz);
                    if (m < 1 || f < 1) continue;
                    along += (mx * fx + my * fy + mz * fz) / (m * f);
                    measured++;
                }
                string heading = measured > 0
                    ? ", heading " + (along / measured).ToString("0.00", CultureInfo.InvariantCulture) + " along travel"
                    : "";
                Console.WriteLine($"  record {r}: vehicle {first.Drivers.VehicleType(r)} -> racer{first.Drivers.VehicleType(r) - 1}.art, " +
                                  $"player {first.Drivers.PlayerSlot(r)} (+0x02), entity {entity}, slot 0x{first.Drivers.Slot(r):x}, " +
                                  $"{d} unit(s) of travel over {mine.Count} frame(s){heading}");
            }
            Console.WriteLine($"race: {opponents} opponent(s), {moving} of {drivers} craft moved");
            if (_twoPlayer)
            {
                int field = _field != 0 ? _field : 10;
                bool twoOk = drivers == field &&
                             first.Drivers.PlayerSlot(0) == 0 && first.Drivers.PlayerSlot(1) == 1 &&
                             first.Drivers.VehicleType(0) == _vehicle &&
                             first.Drivers.VehicleType(1) == _secondVehicle;
                for (int r = 2; r < drivers && twoOk; r++)
                {
                    if (first.Drivers.PlayerSlot(r) != 2) twoOk = false;
                    for (int q = 0; q < r; q++)
                        if (first.Drivers.VehicleType(q) == first.Drivers.VehicleType(r)) twoOk = false;
                }
                Console.WriteLine("two-player: " + (twoOk ? "OK" : "FAILED") +
                                  $" - {drivers} record(s), record 0 player {first.Drivers.PlayerSlot(0)} vehicle {first.Drivers.VehicleType(0)}," +
                                  $" record 1 player {first.Drivers.PlayerSlot(1)} vehicle {first.Drivers.VehicleType(1)}");
                if (!twoOk) ok = false;
            }
            // The end of a race is the standings: who finished, in what order, with what time.
            // A run that reaches the screen after the finish says so here rather than only in
            // the phase word.
            int finished = 0;
            var order = new List<string>();
            for (int r = 0; r < drivers; r++)
            {
                if (!first.Drivers.Finished(r) && !lastState.Drivers.Finished(r)) continue;
                finished++;
                order.Add($"record {r} (vehicle {first.Drivers.VehicleType(r)}) at {lastState.Drivers.TotalMs(r)} ms");
            }
            if (finished > 0)
                Console.WriteLine($"race: {finished} of {drivers} driver record(s) finished: " + string.Join(", ", order));

            // The original's results screen (FUN_0005a820) stores the record pointer at 0x5acf0 on
            // entry: its presence is how the port knows the race is over and the table has been built.
            byte[] marker = machine.Read(0x5acf0, 8);
            uint results = marker != null && marker.Length >= 4
                ? (uint)(marker[0] | marker[1] << 8 | marker[2] << 16 | marker[3] << 24) : 0;
            uint resultsTrack = marker != null && marker.Length >= 8
                ? (uint)(marker[4] | marker[5] << 8 | marker[6] << 16 | marker[7] << 24) : 0;
            if (results == 0x54444)
                Console.WriteLine("race: the results screen is up (0x5acf0 = 0x54444, track " + resultsTrack + ")");
            else
                Console.WriteLine("race: no results screen (0x5acf0 = 0x" + results.ToString("x") + ")");

            if (_finish >= 0)
            {
                // what the tail of the race left behind, to tell a run that went through the results
                // screen and the best-lap update from one that never got there
                byte[] tail = machine.Read(0x5a7a0, 4);
                Console.WriteLine("race: after the finish flag: race result [0x592d4] = " + Word(machine, 0x592d4) +
                                  ", race-over count [0x5440c] = " + Word(machine, 0x5440c) +
                                  ", unfinished players [0x5a7a0] = " + Word(machine, 0x5a7a0) +
                                  ", record-book track [0x41ff2] = " + Word(machine, 0x41ff2) +
                                  ", allowed track [0x493e6] = " + Word(machine, 0x493e6) +
                                  ", names [" + Hex(machine, 0x493ea + 5 * 0x78, 0x28 + 0x28) + "]");
                if (tail == null) Console.WriteLine("race: (the tail words could not be read)");
            }
            if (_mode != RaceBootMode.Practice && drivers < 2)
            {
                Console.Error.WriteLine("race: a " + _mode + " has only " + drivers + " driver record(s)");
                ok = false;
            }
            if (_mode != RaceBootMode.Practice && simMs > 6000 && moving < drivers)
                Console.WriteLine("race: warning - " + (drivers - moving) + " craft did not move");

            if (reference != null)
            {
                // Align by the machine's own poll clock: the two runs decide independently
                // which retrace edge is "the race's first frame", so the records are matched
                // by the instant they were taken, not by their index.
                var byPolls = new Dictionary<ulong, int>(reference.Length);
                for (int i = 0; i < reference.Length; i++)
                {
                    ulong polls = BitConverter.ToUInt64(reference[i], 0x08);
                    if (!byPolls.ContainsKey(polls)) byPolls[polls] = i;
                }
                int compared = 0, missing = 0, mismatches = 0;
                for (int i = 0; i < mineRaw.Count; i++)
                {
                    ulong polls = BitConverter.ToUInt64(mineRaw[i], 0x08);
                    if (!byPolls.TryGetValue(polls, out int at))
                    {
                        if (missing++ < 3)
                            Console.WriteLine($"parity: frame {i} at poll {polls} is not in the reference");
                        continue;
                    }
                    compared++;
                    if (mismatches < 5 && Diff(reference[at], mineRaw[i], out int offset, out byte a, out byte b))
                    {
                        mismatches++;
                        Console.WriteLine($"parity: frame {i} (poll {polls}) differs at 0x{offset:x} " +
                                          $"({FieldName(offset)}): {a:x2} != {b:x2} (reference/plugin)");
                    }
                }
                Console.WriteLine($"parity: {compared} frame(s) matched by poll, {missing} not found");
                if (mismatches == 0 && missing == 0 && compared > 0)
                    Console.WriteLine("parity: identical - clock, axes, PRNG, driver and entity records");
                else
                    ok = false;
            }

            if (_dump)
            {
                Console.WriteLine("frame  polls      cd  phase  ent1 x,y,z                          ent10 x,y,z");
                foreach (var raw in mineRaw)
                {
                    var st = new RaceState();
                    st.Restore(OriginalMachine.Parse(raw));
                    Console.WriteLine($"{st.Snapshot(0).Step,5}  {st.GameClock >> 32,8}  {st.Countdown,2}  0x{st.Phase:x2}   " +
                                      $"{st.Entities.X(1),8},{st.Entities.Y(1),8},{st.Entities.Z(1),8}   " +
                                      $"{st.Entities.X(10),8},{st.Entities.Y(10),8},{st.Entities.Z(10),8}");
                }
            }

            return ok;
        }

        static string Word(OriginalMachine machine, uint addr)
        {
            byte[] bytes = machine.Read(addr, 2);
            if (bytes == null) return "?";
            return (bytes[0] | bytes[1] << 8).ToString(CultureInfo.InvariantCulture);
        }

        static string Hex(OriginalMachine machine, uint addr, int length)
        {
            byte[] bytes = machine.Read(addr, length);
            if (bytes == null) return "?";
            var text = new System.Text.StringBuilder(length * 3);
            foreach (byte b in bytes) text.Append(b.ToString("x2")).Append(' ');
            return text.ToString().TrimEnd();
        }

        static bool Diff(byte[] reference, byte[] mine, out int offset, out byte a, out byte b)
        {
            offset = -1; a = 0; b = 0;
            int n = Math.Min(reference.Length, mine.Length);
            for (int i = 4; i < n; i++)         // 0..3 is the capture's own step index
            {
                if (reference[i] == mine[i]) continue;
                offset = i;
                a = reference[i];
                b = mine[i];
                return true;
            }
            return false;
        }

        static string FieldName(int offset)
        {
            SimField best = default;
            bool found = false;
            foreach (var f in SimulationState.Fields)
            {
                if (offset < f.Offset) continue;
                int size = f.Kind == SimKind.Bytes ? f.Count : f.Count * ElementSize(f.Kind);
                if (offset >= f.Offset + size) continue;
                best = f;
                found = true;
            }
            return found ? best.Name + "+" + (offset - best.Offset) : "?";
        }

        static int ElementSize(SimKind kind) => kind switch
        {
            SimKind.U8 => 1,
            SimKind.U16 => 2,
            SimKind.I16 => 2,
            SimKind.U32 => 4,
            SimKind.I32 => 4,
            SimKind.U64 => 8,
            _ => 1,
        };
    }
}
