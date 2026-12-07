// simstub - the worked example of the simulation-state contract (docs/sim-contract.md).
//
// It is a *stub*, not a simulation: it emits one record holding the values the translation
// produced at a named point of the run (the front end, 6 000 000 polls, one Enter pressed), so
// that the C# writer and the harness writer can be proven to produce the same bytes.  The
// values below are the ones the harness recorded - they are constants of this example.
//
//   dotnet run --project tools/simstub -- <out.simrec> [--break <field>]
//
// --break perturbs one field, which is how simdiff's per-field report is demonstrated.
using System;
using System.IO;
using Slipstream.Sim;

static class Program
{
    static int Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.Error.WriteLine("usage: simstub <out.simrec> [--break <field>]");
            return 2;
        }

        var st = new SimulationState
        {
            Step = 0,
            Polls = 6000000,
            Pc = 0x0002cbb3,
            GameClock = 23622305710080UL,
            Phase = 0,            // front end: no race mode written yet
            Track = 0,
            Laps = 6,             // the default the race-type menu offers
            Countdown = 0,
            Drivers = 0,          // no driver records exist before a track is built
            Opponents = 10,
            AiPlayer = 0,
            AxisYaw = 0,
            AxisPitch = 0,
            AxisRoll = 0,
            FrameDelta = 43,      // [0x12d6c] at this poll
            DeltaScale = 655,     // ((43 >> 2) << 16) / 1000
            InverseDelta = 23,    // 1000 / 43
            RngA = 0x5a4a,
            RngB = 0x0248,
            RngC = 0xb753,
        };                        // both raw record arrays stay zero at this point of the run

        for (int i = 1; i + 1 < args.Length; i++)
        {
            if (args[i] != "--break") continue;
            switch (args[i + 1])
            {
                case "track": st.Track = (ushort)(st.Track + 1); break;
                case "laps": st.Laps = (ushort)(st.Laps + 1); break;
                case "game_clock": st.GameClock += 1; break;
                case "driver_records": st.DriverRecords[0x2e] = 1; break;
                case "frame_delta": st.FrameDelta += 1; break;
                case "delta_scale": st.DeltaScale += 1; break;
                case "rng_a": st.RngA += 1; break;
                default:
                    Console.Error.WriteLine($"simstub: no field '{args[i + 1]}' to break");
                    return 2;
            }
        }

        using (var fs = File.Create(args[0]))
        {
            SnapshotWriter.WriteHeader(fs);
            SnapshotWriter.Write(fs, st);
        }
        Console.WriteLine($"simstub: wrote {args[0]} ({SimulationState.RecordSize} bytes + header)");
        return 0;
    }
}
