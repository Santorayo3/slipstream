// The Championship track introduction (FUN_000573b7) - the screen the Championship mode opens for
// each round before its track preview.  docs/formats/track-intro.md is the design of record.
//
// The screen is the Choose Track screen's globe and starfield with the row list replaced by a
// talking head: FACE.SPR at (182,25) with four expression layers (MOUTH, EYES, LIDS, BROWS) that
// the script's face-animation stream drives, and a wrapped caption in the box below it
// (x 184..308, band y 127..196, SMALL.FNT, drawn at ink 0x84 and again at 0x8d one pixel right).
// The title bar CH_TRACK.SPR carries the track's name ("Arizona" for round 1).
using Slipstream.Content;

namespace Slipstream.Game
{
    /// <summary>The four expression layers on the reporter's face, in the script's own record order.</summary>
    public enum FaceLayer
    {
        Mouth = 0,
        Eyes = 1,
        Lids = 2,
        Brows = 3,
    }

    /// <summary>One expression layer's sprite family and its place relative to FACE.SPR's origin.</summary>
    public struct FaceLayerDef
    {
        public string Prefix;
        public int X;
        public int Y;
        public int Frames;

        public FaceLayerDef(string prefix, int x, int y, int frames)
        {
            Prefix = prefix;
            X = x;
            Y = y;
            Frames = frames;
        }

        /// <summary>The archive id of frame <paramref name="frame"/>: prefix + 'A'.. + ".spr".</summary>
        public string SpriteId(int frame) => Prefix + (char)('a' + frame) + ".spr";
    }

    /// <summary>The track introduction's tables and rules - every number a literal from the code or data.</summary>
    public static class TrackIntro
    {
        public const int ScreenWidth = 320;
        public const int ScreenHeight = 200;

        // ---- the title bar (CH_TRACK.SPR, 176x15 at (72,3), the track name centred at pen row 3) ----

        public const string TitleId = "ch_track.spr";
        public const string TitleFontId = "starfont.fnt";
        public const int TitleX = 72;
        public const int TitleY = 3;
        public const int TitleWidth = 176;
        public const int TitleHeight = 15;
        public const int LabelTop = 3;

        // ---- the starfield and its palette (STARS.SPR, 320x200 at (0,0), the screen's DAC) ----

        public const string BackdropId = "stars.spr";
        public const string GlobeMeshId = "globe.shp";
        public const string GlobeMaterialId = "globe.mat";
        public const string FlagMeshId = "flag.shp";

        // ---- the talking head: FACE.SPR at (182,25), drawn at 0x5763a ----

        public const int FaceX = 182;
        public const int FaceY = 25;

        public const string TalkFaceId = "face.spr";
        public const string ReportFaceId = "fface.spr";

        // At 0x41a82 (the talking face, 0x41c0a(0)) and 0x41ac4 (the F set, 0x41c0a(nonzero)):
        // record order MOUTH, EYES, LIDS, BROWS, each { frame count, x, y } relative to the face.
        static readonly FaceLayerDef[] TalkLayers =
        {
            new FaceLayerDef("mouth_", 26, 45, 15),
            new FaceLayerDef("eyes_", 31, 40, 20),
            new FaceLayerDef("lids_", 31, 40, 4),
            new FaceLayerDef("brows_", 28, 25, 6),
        };

        static readonly FaceLayerDef[] ReportLayers =
        {
            new FaceLayerDef("fmouth_", 32, 51, 15),
            new FaceLayerDef("feyes_", 32, 45, 20),
            new FaceLayerDef("flids_", 32, 45, 4),
            new FaceLayerDef("fbrows_", 31, 30, 6),
        };

        public const int LayerCount = 4;

        public static FaceLayerDef Layer(int layer, bool fSet) =>
            (fSet ? ReportLayers : TalkLayers)[layer < 0 || layer >= LayerCount ? 0 : layer];

        public static string FaceId(bool fSet) => fSet ? ReportFaceId : TalkFaceId;

        /// <summary>The absolute place of layer <paramref name="layer"/>'s picture on the 320x200 screen.</summary>
        public static UnityEngine.Vector2Int LayerPosition(int layer, bool fSet)
        {
            var def = Layer(layer, fSet);
            return new UnityEngine.Vector2Int(FaceX + def.X, FaceY + def.Y);
        }

        // ---- the static idle/blink face program (0x57a29 for the open, 0x57a49 for the blink) ----
        //
        // While the caption script plays, a slot runs the setup program: eyes 7, lids 0, brows 0,
        // mouth 13, then it spawns the blink loop at offset 0x20 and stops.  The blink loop closes the
        // lids 0->1->2->1->0 in 50 ms steps and then waits a random 300..5000 ms before repeating.

        public const int IdleBlinkOffset = 0x20;

        static readonly ushort[] IdleWords =
        {
            // 0x00: the open pose, then spawn the blink loop and stop
            6, 1, 7,
            6, 2, 0,
            6, 3, 0,
            6, 0, 13,
            3, IdleBlinkOffset, 0,
            5,

            // 0x20: the blink loop
            6, 2, 1,
            0, 50,
            4, 2, 1,
            0, 50,
            4, 2, 0xffff,
            0, 50,
            4, 2, 0xffff,
            7, 300, 5000,
            1, IdleBlinkOffset, 0,
        };

        /// <summary>
        /// The idle/blink program as little-endian bytes.  In the image the op-3 and op-1 targets
        /// are the absolute address 0x57a49; here they are the stream offset 0x20, the form
        /// FaceAnimator runs.
        /// </summary>
        public static byte[] IdleProgram()
        {
            var bytes = new byte[IdleWords.Length * 2];
            for (int i = 0; i < IdleWords.Length; i++)
            {
                bytes[i * 2] = (byte)IdleWords[i];
                bytes[i * 2 + 1] = (byte)(IdleWords[i] >> 8);
            }
            return bytes;
        }

        // ---- the caption box (0x2a631 with CX = 0xb8, DX = 0x134; 0x29ea8 with 0x7f..0xc4) ----

        public const int CaptionLeft = 0xb8;
        public const int CaptionRight = 0x134;
        public const int CaptionShadowLeft = 0xb9;
        public const int CaptionShadowRight = 0x135;
        public const int CaptionBandTop = 0x7f;
        public const int CaptionBandBottom = 0xc4;

        /// <summary>Ink 0x84 (the first pass) and ink 0x8d (the second, one pixel right).</summary>
        public const int CaptionInk = 0x84;
        public const int CaptionHighlightInk = 0x8d;

        /// <summary>The archive id of the caption font ([0x54382] = SMALL.FNT).</summary>
        public const string CaptionFontId = "small.fnt";

        /// <summary>
        /// The largest number of wrapped lines across all twenty scripts in the three languages - 9
        /// (NORIN1.ST2, tag EN02; the INT introductions peak at 8: NORINT EN1a, CAVINT EV01,
        /// EGYINT EE1b) - so the scene carries nine TMP lines per pass.  A nine-line block has no
        /// room to centre in the 127..196 band and starts at its top (0x29ea8).
        /// </summary>
        public const int CaptionMaxLines = 9;

        public static string[] WrapCaption(Slipstream.Content.FontFile font, string text) =>
            VehicleView.Wrap(font, text, CaptionLeft, CaptionRight);

        public static int CaptionTop(FontFile font, int lineCount) =>
            VehicleView.BlockTop(font, lineCount, CaptionBandTop, CaptionBandBottom);

        public static int CaptionLineLeft(FontFile font, string line, bool highlight) =>
            highlight
                ? VehicleView.LineLeft(font, line, CaptionShadowLeft, CaptionShadowRight)
                : VehicleView.LineLeft(font, line, CaptionLeft, CaptionRight);

        // ---- the scripts: CHIINT (talking) / CHIIN1 (the after-race report), by track id ----

        static readonly string[] ScriptPrefixes =
        {
            null,
            "CHI", // 1 Chicago
            "HAW", // 2 Hawaii
            "TOK", // 3 Tokyo
            "NOR", // 4 Norway
            "CAV", // 5 France (CAVE)
            "COL", // 6 Arizona (CAN/Colorado)
            "AMA", // 7 Amazon
            "LON", // 8 London
            "EGY", // 9 Egypt
            "NYC", // 10 New York
        };

        /// <summary>The 0x57930 table: the script's archive id, e.g. "colint.ann" for track 6.</summary>
        public static string ScriptId(int trackId, bool report)
        {
            if (trackId < 1 || trackId >= ScriptPrefixes.Length) return null;
            return (ScriptPrefixes[trackId] + (report ? "in1.ann" : "int.ann")).ToLowerInvariant();
        }

        /// <summary>The voice sample 0x5816e loads: the tag with its first letter replaced by E/F/G.</summary>
        public static string VoiceSampleId(string tag, int language)
        {
            if (string.IsNullOrEmpty(tag) || tag.Length < 4) return null;
            char letter = "EFG"[Localisation.Clamp(language)];
            return (letter + tag.Substring(1)).ToLowerInvariant() + ".smp";
        }

        /// <summary>
        /// The original's 0x577c5 spawns the lip-sync slot only in English ([0x492e8] == 0); the port
        /// spawns the language-independent face stream in every language so the reporter moves their
        /// mouth over the localised voice-over too.
        /// </summary>
        public static bool SpawnsLipSync(int language) => true;

        /// <summary>
        /// The Championship round's track: [0x543FE] (1 for the first round) indexes the same
        /// row-to-track table the track list uses, byte[0x54e0f + round] = TrackSelect.TrackOf(round).
        /// Round 1 is track 6 - Arizona.
        /// </summary>
        public static int TrackOfRound(int round) => TrackSelect.TrackOf(round);

        /// <summary>The title bar's text: the track's name from the 0x54e25 table by track id.</summary>
        public static string TitleOfTrack(int trackId) => TrackSelect.LabelOfTrack(trackId);
    }
}
