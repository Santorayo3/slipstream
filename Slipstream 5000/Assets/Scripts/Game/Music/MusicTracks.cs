// The sequences the original starts, by the names the executable .RES entries carry
// (docs/formats/hmp.md): the front end's INTRO.HMP (FUN_00055dfa, string at 0x54092) and the
// race's four INGAME entries (the table at 0x5801a, FUN_00057a79).
namespace Slipstream.Game
{
    public static class MusicTracks
    {
        /// <summary>The front end's sequence (INTRO.HMP, 0x54092).</summary>
        public const string Intro = "intro.hmp";

        /// <summary>The race's four sequences (0x5802a .. 0x5804e: INGAME2, INGAME3, INGAME4, INGAME6).</summary>
        public static readonly string[] Race =
        {
            "ingame2.hmp", "ingame3.hmp", "ingame4.hmp", "ingame6.hmp",
        };

        /// <summary>The results screen's two sequences: 0x5AC56 "WIN.HMP" and 0x5AC5E "LOSE.HMP".</summary>
        public const string Win = "win.hmp";
        public const string Lose = "lose.hmp";

        /// <summary>
        /// One of the race sequences, chosen from the generator at 0x59312 (`FUN_000242c0` over 0..3);
        /// the choice is presentation here, so it does not consume the simulation's random stream.
        /// </summary>
        public static int PickRaceIndex() => UnityEngine.Random.Range(0, Race.Length);

        public static string PickRace() => Race[PickRaceIndex()];
    }
}
