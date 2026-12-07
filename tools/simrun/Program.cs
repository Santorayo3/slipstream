using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Slipstream.Sim;

namespace SimRun
{
    /// <summary>
    /// The headless runner: it replays an input/time tape through the simulation's time base and
    /// writes a simulation-state stream (.simrec), the same artifact the harness writes and
    /// `simdiff` compares.
    ///
    ///   simrun &lt;tape&gt; &lt;out.simrec&gt; [--retraces N] [--steps N]
    ///   simrun --check &lt;tape&gt;
    ///   simrun --verify &lt;tape&gt; &lt;reference.simrec&gt;
    ///
    /// The rule layer is not in this build yet (Steps 3-4 of docs/unity-plan.md), so the records
    /// carry the time base - the clock accumulator, the frame delta, the delta scale, the inverse
    /// delta and the step index - and the memory images stay zero.  The tool says so; it does not
    /// pretend to be a parity artifact.  `--check` validates a tape against the time-base rules
    /// instead of writing.
    /// </summary>
    internal static class Program
    {
        static int Main(string[] args)
        {
            if (args.Length == 0 || args[0] == "-h" || args[0] == "--help")
            {
                Usage();
                return 2;
            }

            bool check = false;
            bool verify = false;
            int retraces = SimulationClock.DefaultStepRetraces;
            long steps = 0;
            var positional = new List<string>();

            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--check": check = true; break;
                    case "--verify": verify = true; break;
                    case "--retraces": retraces = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                    case "--steps": steps = long.Parse(args[++i], CultureInfo.InvariantCulture); break;
                    default: positional.Add(args[i]); break;
                }
            }

            if (positional.Count == 0 || (!check && positional.Count < 2))
            {
                Usage();
                return 2;
            }

            try
            {
                TapeFile tape = TapeFile.Load(positional[0]);
                if (verify) return Verify(tape, positional[1]);
                return check ? Check(tape, positional[0]) : Run(tape, positional[1], retraces, steps);
            }
            catch (TapeFormatException e)
            {
                Console.Error.WriteLine("simrun: " + e.Message);
                return 3;
            }
            catch (IOException e)
            {
                Console.Error.WriteLine("simrun: " + e.Message);
                return 4;
            }
        }

        static int Check(TapeFile tape, string path)
        {
            var deltas = new SortedDictionary<uint, int>();
            int badScale = 0, badInverse = 0, outOfWindow = 0, replayed = 0;

            foreach (TapeStep step in tape.Steps)
            {
                if (step.Delta == 0) continue;          // before the clock runs

                if (SimulationClock.DeltaScaleOf(step.Delta) != step.DeltaScale) badScale++;
                if (SimulationClock.InverseDeltaOf(step.Delta) != step.InverseDelta) badInverse++;
                if (step.Delta < SimulationClock.MinDelta || step.Delta > SimulationClock.MaxDelta) outOfWindow++;

                deltas.TryGetValue(step.Delta, out int n);
                deltas[step.Delta] = n + 1;
                replayed++;
            }

            Console.WriteLine("simrun --check " + Path.GetFileName(path));
            Console.WriteLine("  steps        " + tape.Steps.Count + "  (" + replayed + " with a running clock)");
            Console.WriteLine("  delta window " + SimulationClock.MinDelta + ".." + SimulationClock.MaxDelta
                              + ", outside it: " + outOfWindow);
            Console.WriteLine("  delta_scale  " + (replayed - badScale) + "/" + replayed + " match the rule");
            Console.WriteLine("  inverse      " + (replayed - badInverse) + "/" + replayed + " match the rule");
            foreach (var kv in deltas)
                Console.WriteLine("  delta " + kv.Key.ToString(CultureInfo.InvariantCulture).PadLeft(4)
                                  + " ms x " + kv.Value);

            bool ok = badScale == 0 && badInverse == 0 && outOfWindow == 0 && replayed > 0;
            Console.WriteLine(ok ? "OK" : "MISMATCH");
            return ok ? 0 : 1;
        }

        /// <summary>
        /// Replay the model against a reference stream.  Two things can be proven from a capture:
        /// the accumulator matches exactly (that is the clock), and the recorded delta obeys the
        /// frame rule.  Which frame length *produced* the recorded delta cannot be proven from a
        /// capture, because the capture cadence is not the frame cadence - the run reports how
        /// often the phase happens to line up, as evidence, but does not fail on it.
        /// </summary>
        static int Verify(TapeFile tape, string referencePath)
        {
            SimRecFile reference = SimRecFile.Load(referencePath);
            var clock = new SimulationClock();
            var retraceHistogram = new SortedDictionary<int, int>();
            var frameHistogram = new SortedDictionary<int, int>();
            int compared = 0, clockMismatch = 0, ruleMismatch = 0, phaseExplained = 0;

            int count = Math.Min(reference.RecordCount, tape.Steps.Count);
            for (int i = 0; i < count; i++)
            {
                ulong target = reference.GameClock(i);
                if (target == 0) continue;                  // before the clock starts

                int ticks = 0;
                while (clock.Accumulator != target && ticks < 64)
                {
                    clock.Tick();
                    ticks++;
                }

                if (clock.Accumulator != target)
                {
                    clockMismatch++;
                    if (clockMismatch <= 3)
                        Console.Error.WriteLine("  record " + i + ": model clock 0x" + clock.Accumulator.ToString("x") +
                                                ", reference 0x" + target.ToString("x"));
                    continue;
                }

                retraceHistogram.TryGetValue(ticks, out int n);
                retraceHistogram[ticks] = n + 1;

                uint recorded = reference.FrameDelta(i);
                if (recorded != 0 &&
                    (SimulationClock.DeltaScaleOf(recorded) != reference.DeltaScale(i) ||
                     SimulationClock.InverseDeltaOf(recorded) != reference.InverseDelta(i) ||
                     recorded < SimulationClock.MinDelta || recorded > SimulationClock.MaxDelta))
                {
                    ruleMismatch++;
                    if (ruleMismatch <= 3)
                        Console.Error.WriteLine("  record " + i + ": delta " + recorded + " -> " +
                                                SimulationClock.DeltaScaleOf(recorded) + "/" +
                                                SimulationClock.InverseDeltaOf(recorded) + ", reference " +
                                                reference.DeltaScale(i) + "/" + reference.InverseDelta(i));
                    continue;
                }

                uint ms = SimulationClock.MillisecondsOf(target);
                for (int back = 1; back <= 8; back++)
                {
                    ulong previous = SimulationClock.PreviousAccumulator(target, back);
                    uint delta = ms - SimulationClock.MillisecondsOf(previous);
                    if (delta > SimulationClock.MaxDelta) delta = SimulationClock.MaxDelta;
                    if (delta < SimulationClock.MinDelta) delta = SimulationClock.MinDelta;
                    if (delta != recorded) continue;

                    phaseExplained++;
                    frameHistogram.TryGetValue(back, out int f);
                    frameHistogram[back] = f + 1;
                    break;
                }
                compared++;
            }

            Console.WriteLine("simrun --verify " + Path.GetFileName(referencePath));
            Console.WriteLine("  records      " + reference.RecordCount + " (record size " + reference.RecordSize
                              + ", version " + reference.Version + ")");
            Console.WriteLine("  compared     " + compared + " with a running clock");
            Console.WriteLine("  clock        " + (compared - clockMismatch) + "/" + compared
                              + " accumulators reproduced exactly");
            Console.WriteLine("  frame rule   " + (compared - ruleMismatch) + "/" + compared
                              + " recorded deltas obey the scale and the window");
            Console.WriteLine("  at phase     " + phaseExplained + "/" + compared
                              + " are also the model's delta for the retraces ending at the capture");
            Console.Write("  retraces/capture");
            foreach (var kv in retraceHistogram) Console.Write("  " + kv.Key + "x" + kv.Value);
            Console.WriteLine();
            if (frameHistogram.Count > 0)
            {
                Console.Write("  retraces/frame  ");
                foreach (var kv in frameHistogram) Console.Write("  " + kv.Key + "x" + kv.Value);
                Console.WriteLine();
            }

            bool ok = compared > 0 && clockMismatch == 0 && ruleMismatch == 0;
            Console.WriteLine(ok ? "OK - the time base is identical" : "MISMATCH");
            return ok ? 0 : 1;
        }

        static int Run(TapeFile tape, string outPath, int retracesPerStep, long maxSteps)
        {
            var clock = new SimulationClock();
            var state = new SimulationState();
            int count = 0;

            using (var stream = File.Create(outPath))
            {
                SnapshotWriter.WriteHeader(stream);

                foreach (TapeStep step in tape.Steps)
                {
                    if (maxSteps > 0 && count >= maxSteps) break;

                    clock.Advance(retracesPerStep);

                    state.Step = (uint)count;
                    state.Polls = step.Polls;
                    state.Pc = 0;
                    state.GameClock = clock.Accumulator;
                    state.Phase = 0;
                    state.Track = 0;
                    state.Laps = 0;
                    state.Countdown = 0;
                    state.Drivers = 0;
                    state.Opponents = 0;
                    state.AiPlayer = 0;
                    state.AxisYaw = 0;
                    state.AxisPitch = 0;
                    state.AxisRoll = 0;
                    state.FrameDelta = clock.FrameDelta;
                    state.DeltaScale = clock.DeltaScale;
                    state.InverseDelta = clock.InverseDelta;
                    state.RngA = 0;
                    state.RngB = 0;
                    state.RngC = 0;

                    // The tape's own delta is what the original measured; a run whose step count
                    // matches the tape's should reproduce it.  Report the first divergence by eye.
                    SnapshotWriter.Write(stream, state);
                    count++;
                }
            }

            Console.WriteLine("simrun: " + count + " step(s) -> " + outPath);
            Console.WriteLine("  clock    " + clock.Milliseconds + " ms over " + clock.Retraces + " retrace(s)");
            Console.WriteLine("  last     delta " + clock.FrameDelta + " ms, scale " + clock.DeltaScale
                              + ", inverse " + clock.InverseDelta);
            Console.WriteLine("  note     the memory images are still zero: the rule layer lands in Steps 3-4,");
            Console.WriteLine("           so this record is a time-base stream, not yet a parity artifact.");
            return 0;
        }

        static void Usage()
        {
            Console.WriteLine("usage: simrun <tape> <out.simrec> [--retraces N] [--steps N]");
            Console.WriteLine("       simrun --check <tape>");
            Console.WriteLine("       simrun --verify <tape> <reference.simrec>");
            Console.WriteLine();
            Console.WriteLine("  --retraces N   retraces per simulated frame (default 1, the original's most common frame)");
            Console.WriteLine("  --steps N      stop after N records");
            Console.WriteLine("  --check        validate the tape against the time-base rules instead of writing");
            Console.WriteLine("  --verify       replay the model against a reference stream and compare the time base");
        }
    }
}
