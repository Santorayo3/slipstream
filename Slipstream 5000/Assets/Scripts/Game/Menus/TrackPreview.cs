//
// The Championship track preview after the first introduction (FUN_00057a79): the race world
// with one RACER0 craft and the TV camera, while the track's *PREV.ANN script drives captions
// and voice-over and a music sequence from INGAME2/3/4 plays.  docs/formats/track-preview.md is
// the design of record.
//
// Captions: FUN_00044511 selects SHADE.FNT, stored palette indices (FUN_0002a62a(-1)), centred
// mode with the box x 8..311, and FUN_00029ea8 centres the block in the band y 170..197.  The
// glyphs are palette indices resolved through the selected track's palette, not a solid ink.
using Slipstream.Content;

namespace Slipstream.Game
{
    /// <summary>The preview's tables and layout numbers - literals from the code and data.</summary>
    public static class TrackPreview
    {
        public const int ScreenWidth = 320;
        public const int ScreenHeight = 200;

        // ---- the PREV script table (0x580d4, indexed by track id 1..10) --------------------------

        static readonly string[] ScriptNames =
        {
            null,
            "chicago.ann",  // 1 Chicago
            "hawaii.ann",   // 2 Hawaii
            "tokyo.ann",    // 3 Tokyo
            "norway.ann",   // 4 Norway
            "cave.ann",     // 5 France (CAVE)
            "colorado.ann", // 6 Arizona (CAN gameplay data)
            "amazon.ann",   // 7 Amazon
            "london.ann",   // 8 London
            "egypt.ann",    // 9 Egypt
            "newyork.ann",  // 10 New York
        };

        /// <summary>The archive id of track <paramref name="trackId"/>'s preview script.</summary>
        public static string ScriptId(int trackId) =>
            trackId >= 1 && trackId < ScriptNames.Length ? ScriptNames[trackId] : null;

        /// <summary>
        /// FUN_00057a79 passes EAX = 3 to FUN_000242c0; that helper increments its argument and
        /// multiplies the random word, so it returns 0..3 over the four entries of the pointer
        /// table at 0x5801a (INGAME2, INGAME3, INGAME4, INGAME6).
        /// </summary>
        public static readonly string[] Music =
        {
            "ingame2.hmp", "ingame3.hmp", "ingame4.hmp", "ingame6.hmp",
        };

        public static string PickMusic() => Music[UnityEngine.Random.Range(0, Music.Length)];

        // ---- the preview camera and craft (0x57a79's setup) --------------------------------------

        public const string CraftModelId = "racer0.art";
        public const string CraftMaterialId = "cars.mat";

        /// <summary>0x57a79 loads the craft at RACER0.ART and starts it in the AI slot 2.</summary>
        public const int CraftSlot = 2;

        // ---- the caption (0x44511, 0x2a631, 0x29ea8) ----------------------------------------------

        public const string CaptionFontId = "shade.fnt";
        public const int CaptionLeft = 8;
        public const int CaptionRight = 311;      // 0x137
        public const int CaptionBandTop = 170;    // 0xaa
        public const int CaptionBandBottom = 197; // 0xc5

        /// <summary>
        /// The largest wrapped line count over the ten preview scripts in the three languages - 5
        /// (TOKPREV.ST1, tag EJ14).  The band is 28 rows and the five lines start at 170, which
        /// overflows below 197 exactly as FUN_00029ea8's "does not fit, start at the top" branch does.
        /// </summary>
        public const int CaptionMaxLines = 5;

        public static string[] WrapCaption(FontFile font, string text) =>
            VehicleView.Wrap(font, text, CaptionLeft, CaptionRight);

        public static int CaptionTop(FontFile font, int lineCount) =>
            VehicleView.BlockTop(font, lineCount, CaptionBandTop, CaptionBandBottom);

        public static int CaptionLineLeft(FontFile font, string line) =>
            VehicleView.LineLeft(font, line, CaptionLeft, CaptionRight);

        // ---- the console frame FUN_0004429D paints (0x44458..0x4450F) -----------------------------

        /// <summary>
        /// 0x4426A (the caption reset every kind-2 and kind-5 record calls) sets [0x4322F] = 2, and
        /// 0x4429D then paints the frame for its next two frames - so a caption change repaints the
        /// screen's border twice.
        /// </summary>
        public const int ConsoleFrames = 2;

        /// <summary>0x4448B: the top bar is rows 0..7 (EDX = 7) unless the cockpit overlay is on (0x1F).</summary>
        public const int ConsoleTopRow = 7;

        /// <summary>0x444B7/0x444C6: columns 0..3 and 316..319 ([0x13C..0x13F]) between rows 8 and 0xC0.</summary>
        public const int ConsoleSideLeft = 3;
        public const int ConsoleSideRight = 0x13C;
        public const int ConsoleSideTop = 8;
        public const int ConsoleSideBottom = 0xC0;

        /// <summary>
        /// The bottom bar the frame paints only without the no-HUD flag (0x444A3: rows 0xC1..0xC7).
        /// The preview always runs with [0x43233] bit 0 set, so this never shows there.
        /// </summary>
        public const int ConsoleBottomTop = 0xC1;
        public const int ConsoleBottomBottom = 0xC7;
    }
}
