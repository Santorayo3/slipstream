// The race sequence's own theme selector (docs/formats/hmp.md): the machine keeps the chosen song
// at 0x59312 and, every 0x2710 ms, resolves [0x59306] from the chosen sequence and the player's rank
// (0x590b6..0x5916b), then hands it to the HMI driver as a branch id (FUN_00011038 -> FUN_000624f2,
// which ORs 0x80 before the jump).
using System;

namespace Slipstream.Game
{
    public static class RaceMusic
    {
        /// <summary>The chosen race sequence index, 0..3 into <see cref="MusicTracks.Race"/> (0x59312).</summary>
        public const int SongAddress = 0x59312;

        /// <summary>The theme value last sent to the driver, or -1 before the first 10 s tick (0x5930a).</summary>
        public const int ThemeAddress = 0x5930a;

        /// <summary>The 10 s check interval the race loop loads at 0x58a4e (0x5930e).</summary>
        public const int ThemeIntervalMs = 0x2710;

        /// <summary>
        /// The four theme arrays the song table at 0x59326 points to (0x59366, 0x59376, 0x59386,
        /// 0x59396), one per <see cref="MusicTracks.Race"/> entry, indexed 0..3 by the rank table.
        /// </summary>
        public static readonly int[][] Themes =
        {
            new[] { 0x3E, 0x3C, 0x3B, 0x3D },   // INGAME2.HMP
            new[] { 0x3E, 0x3C, 0x3D, 0x3B },   // INGAME3.HMP
            new[] { 0x3F, 0x3C, 0x3E, 0x3D },   // INGAME4.HMP
            new[] { 0x3E, 0x3D, 0x3C, 0x3B },   // INGAME6.HMP
        };

        /// <summary>
        /// The dwords at 0x59112, indexed by the player's 1-based rank (1..9): each is the index
        /// into the song's theme array; ranks outside 1..9 use the default (finished/rank 0).
        /// </summary>
        public static readonly int[] RankThemes =
        {
            0, 3, 2, 2, 3, 3, 2, 2, 3, 3,
        };

        /// <summary>The default/index-1 theme the original uses when the player has no rank (0x5913e).</summary>
        public const int DefaultThemeIndex = 1;

        /// <summary>The theme value for <paramref name="songIndex"/> at <paramref name="rank"/>; 0 or a finished flag uses the second theme.</summary>
        public static int ThemeFor(int songIndex, int rank, bool finished = false)
        {
            if (songIndex < 0 || songIndex >= Themes.Length) return 0;
            int index = finished || rank <= 0 || rank >= RankThemes.Length
                ? DefaultThemeIndex
                : RankThemes[rank];
            return Themes[songIndex][index];
        }

        /// <summary>The HMI branch id: <c>FUN_000624f2</c> ORs 0x80 into the theme before jumping.</summary>
        public static int BranchId(int theme) => 0x80 | (theme & 0x7F);
    }
}
