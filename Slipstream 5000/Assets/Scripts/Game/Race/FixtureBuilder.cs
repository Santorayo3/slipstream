// The machine-state fixtures the port boots from (docs/formats/race-config.md,
// docs/formats/track-preview.md).  They are snapshots of the recompiled original at the
// first entry of a body, not authored data: the game produces them from the user's own
// SLIPSTRM.EXE the first time a missing one is needed.
using System;
using System.IO;
using Slipstream.Sim;

namespace Slipstream.Game
{
    /// <summary>Captures the race-setup and track-preview fixtures with the native machine.</summary>
    public static class FixtureBuilder
    {
        /// <summary>FUN_000586F2, where every race path enters its setup (mode 0x11/0x12/0x13).</summary>
        public const uint RaceSetupEntry = 0x586F2;

        /// <summary>FUN_00057A79, the track preview setup/loop.</summary>
        public const uint PreviewEntry = 0x57A79;

        // The measured es_champr route (tools/README.md): the single-race front-end walk
        // reaches the race setup quickly; forcing the mode words there produces its 0x13
        // state without the Championship pre-race sequence that waits on sound voices.
        const ulong ChampionshipModePoll = 0x1800000;
        const uint ModeGlobal = 0x543F0;
        const uint ModeHandlerByte = 0x543EF;
        const uint ChampionshipRoundGlobal = 0x543FE;
        const long MaxCaptureFrames = 20000;

        /// <summary>
        /// Ensures the fixture for <paramref name="mode"/> exists at <paramref name="fixture"/>,
        /// capturing it from the program's entry when the file is missing.
        /// </summary>
        public static bool EnsureRaceFixture(string exePath, string resRoot, RaceBootMode mode,
                                             string fixture, out string error)
        {
            if (File.Exists(fixture) && new FileInfo(fixture).Length > 0)
            {
                error = "";
                return true;
            }
            return Capture(exePath, resRoot, fixture, RaceSetupEntry,
                           machine => ScheduleRace(machine, mode), out error);
        }

        /// <summary>
        /// The same for the track-preview fixture (captured on the Championship front-end
        /// route at FUN_00057A79's entry, before the selected track is loaded).
        /// </summary>
        public static bool EnsurePreviewFixture(string exePath, string resRoot, string fixture,
                                                out string error)
        {
            if (File.Exists(fixture) && new FileInfo(fixture).Length > 0)
            {
                error = "";
                return true;
            }
            return Capture(exePath, resRoot, fixture, PreviewEntry,
                           machine => OriginalRaceScript.Enqueue(machine, RaceBootMode.Championship),
                           out error);
        }

        static bool Capture(string exePath, string resRoot, string fixture, uint entry,
                            Action<OriginalMachine> schedule, out string error)
        {
            error = "";
            if (string.IsNullOrEmpty(fixture))
            {
                error = "no fixture path";
                return false;
            }

            string temp = fixture + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
            try
            {
                string directory = Path.GetDirectoryName(fixture);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

                using (var machine = new OriginalMachine())
                {
                    if (!machine.OpenCapture(exePath, resRoot, entry, temp))
                    {
                        error = "fixture capture: " +
                                (machine.Status.Length > 0 ? machine.Status : "cannot open the machine");
                        return false;
                    }
                    schedule(machine);
                    if (machine.RunUntilCapture(MaxCaptureFrames) < 0)
                    {
                        string why = machine.NativeError;
                        error = "fixture capture: the machine did not reach 0x" + entry.ToString("x") +
                                (why.Length > 0 ? " (" + why + ")" : "");
                        return false;
                    }
                }

                if (!File.Exists(temp) || new FileInfo(temp).Length == 0)
                {
                    error = "fixture capture: the machine did not write " + Path.GetFileName(fixture);
                    return false;
                }
                if (File.Exists(fixture)) File.Delete(fixture);
                File.Move(temp, fixture);
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException ||
                                      e is ArgumentException || e is NotSupportedException)
            {
                error = "fixture capture: " + e.Message;
                return false;
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (Exception) { }
            }
        }

        static void ScheduleRace(OriginalMachine machine, RaceBootMode mode)
        {
            RaceBootMode route = mode == RaceBootMode.Championship
                ? RaceBootMode.SingleRace
                : mode;
            OriginalRaceScript.Enqueue(machine, route);
            if (mode != RaceBootMode.Championship) return;

            machine.Poke(ChampionshipModePoll, ModeGlobal, 4, 0x13);
            machine.Poke(ChampionshipModePoll, ModeHandlerByte, 1, 0x13);
            machine.Poke(ChampionshipModePoll, ChampionshipRoundGlobal, 4, 1);
        }
    }
}
