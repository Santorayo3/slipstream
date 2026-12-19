// The Choose Track screen (docs/formats/track-select.md), as FUN_0005ad44 runs it.
//
// The screen is three layers:
//
//   STARS.SPR     320x200 at (0,0), blitted solid every frame (0x5b2a1) - the starfield
//   the globe     the 3D object between the two flag passes of FUN_0005b4d2 - GLOBE.SHP lit by
//                 GLOBE.MAT's seven materials (Earth1..4 = EARTH1..4.SPR, Flagpole, Flag =
//                 eartflag.spr) at 0x1964 = 6500 distance units from the eye, drawn into the window
//                 centred at (0x5b, 0x6d) = (91, 109) with the focal at [0x18108] = 0x100
//   CH_TRACK.SPR  176x15 at (72,3), the title bar, with the .ST0 tag TITL ("Choose Track") stamped
//                 in (0x5ae78..0x5ae95)
//   TRKBT_<n>.SPR the ten rows, 132x15 at (182, 25 + 17n), each with its track's name stamped in
//                 (0x5aec7..0x5af4a); the hovered row uses TRKBTH<n>.SPR instead (0x5b30b)
//
// The rows are drawn through the dissolve at [0x5b35a] (0x3259e) except the chosen one, which is
// drawn solid (0x32748).  Hovering a row resets the globe's level [0x5b4d0] to 0 (0x5b128); it then
// ramps to 0x4000 by (0x3000 * delta) >> 14 per frame (0x5b0d9), and the globe turns to the hovered
// track's place on the earth while it runs.
//
// The globe's orientation is two angles computed from the track's site, 0x54fdc's per-track records
// (the (longitude, latitude) pairs at 0x55008) through 0x5b6d6:
//
//   yaw   = ((lon + 0xb4) * 0x10000 / 0x168 - 0x4000 + 0x600) & 0xffff
//   pitch = ((0x5a - lat) * 0x10000 / 0x168)
//
// with the angle unit 0x10000 per turn, so pitch = 0 is the north pole.  The site is placed at
// (sin(pitch)cos(yaw), cos(pitch), sin(pitch)sin(yaw)) * 0x7d0 = 2000 units - GLOBE.SHP's own radius,
// 31.234375 mesh units at the 64:1 scale the assembler bakes with.  That is where the flag stands.
using UnityEngine;

namespace Slipstream.Game
{
    /// <summary>Where a track sits on the globe: the (longitude, latitude) pair at 0x55008.</summary>
    public struct TrackSite
    {
        public int Longitude;
        public int Latitude;

        public TrackSite(int longitude, int latitude)
        {
            Longitude = longitude;
            Latitude = latitude;
        }
    }

    /// <summary>The Choose Track screen's tables and rules - every number a literal from the code or the data.</summary>
    public static class TrackSelect
    {
        public const int ScreenWidth = 320;
        public const int ScreenHeight = 200;

        /// <summary>Ten rows: one per track (0x5aec7's ECX = 0x14 is the 20 sprites, ten each of two kinds).</summary>
        public const int RowCount = 10;

        // ---- the pictures ---------------------------------------------------------------------

        /// <summary>The starfield, 320x200 opaque at (0,0), blitted solid (0x5b2a1).</summary>
        public const string BackdropId = "stars.spr";

        /// <summary>The title bar, 176x15 at (72,3) (0x5ae5c loads it, 0x5b2e2 blits it at its header).</summary>
        public const string TitleId = "ch_track.spr";

        /// <summary>
        /// The lock overlay: 132x15 (0x5ae45 loads it); its transparent index is 0 and its
        /// checkerboard is index 0x78.  The setup at 0x5af4c stamps it over both sprites of every row
        /// above the gate.
        /// </summary>
        public const string LockOverlayId = "chtrackb.spr";

        /// <summary>The stem of the screen's own string table; TITL is its only tag (CHTRACK.ST&lt;n&gt;).</summary>
        public const string TableStem = "chtrack";

        /// <summary>The English table; the current language's table is <see cref="Localisation.TableId"/>.</summary>
        public const string StringTableId = TableStem + ".st0";

        public const string TitleTag = "TITL";

        /// <summary>The font the title and the row names are stamped with (0x5ae14 selects STARFONT).</summary>
        public const string FontId = "starfont.fnt";

        /// <summary>
        /// The row pictures: the template at 0x5b467 is "TRKBT??.SPR", the two ? bytes patched at
        /// 0x5b46c/0x5b46d ('_' then '0'..'9', then 'H' for the second ten) - so TRKBT_0..9 and
        /// TRKBTH0..9, the lit set being the hovered row's (0x5b30b).
        /// </summary>
        public static string RowId(int row) => "trkbt_" + (row - 1) + ".spr";

        public static string RowHighlightId(int row) => "trkbth" + (row - 1) + ".spr";

        // ---- the layout, read out of the sprite headers by FUN_0005b87f ------------------------

        public const int RowX = 182;
        public const int RowY = 25;
        public const int RowPitch = 17;
        public const int RowWidth = 132;
        public const int RowHeight = 15;

        public const int TitleX = 72;
        public const int TitleY = 3;
        public const int TitleWidth = 176;
        public const int TitleHeight = 15;

        /// <summary>FUN_0005b9a4's pen row: the title's name sits at y=3 of the bar, the row names at y=3.</summary>
        public const int LabelTop = 3;

        // ---- the data -------------------------------------------------------------------------

        /// <summary>
        /// The row-to-track permutation at 0x54e10, rows 1..10.  Row 1 is track 6 ("Arizona"), which is
        /// what the screen shows with no row hovered.
        /// </summary>
        static readonly int[] RowTracks = { 6, 1, 7, 8, 4, 9, 5, 2, 3, 10 };

        /// <summary>The labels by track id - the pointer table at 0x54e21, indexed 1..10.</summary>
        static readonly string[] TrackLabels =
        {
            null,
            "Chicago",   // 1
            "Hawaii",    // 2
            "Tokyo",     // 3
            "Norway",    // 4
            "France",    // 5
            "Arizona",   // 6
            "Amazon",    // 7
            "London",    // 8
            "Egypt",     // 9
            "New York",  // 10
        };

        /// <summary>
        /// The globe's view of each track: the words at 0x55008, reached through 0x54fdc's per-track
        /// pointers.  Longitude in degrees (-180..180), latitude in degrees (-90..90).
        /// </summary>
        static readonly TrackSite[] TrackSites =
        {
            new TrackSite(0, 0),        // unused
            new TrackSite(-90, 43),     // 1  Chicago
            new TrackSite(-160, 25),    // 2  Hawaii
            new TrackSite(152, 44),     // 3  Tokyo
            new TrackSite(14, 66),      // 4  Norway
            new TrackSite(5, 54),       // 5  France
            new TrackSite(-105, 39),    // 6  Arizona
            new TrackSite(-59, 1),      // 7  Amazon
            new TrackSite(0, 59),       // 8  London
            new TrackSite(22, 33),      // 9  Egypt
            new TrackSite(-76, 43),     // 10 New York
        };

        /// <summary>Rows are 1-based; 0 (nothing hovered or chosen) answers 0 (0x5b2c9).</summary>
        public static int TrackOf(int row) =>
            row >= 1 && row <= RowCount ? RowTracks[row - 1] : 0;

        public static string LabelOf(int row)
        {
            int track = TrackOf(row);
            return track > 0 ? TrackLabels[track] : null;
        }

        /// <summary>The label of a track id (1..10), the table at 0x54e25 the track introduction's title uses.</summary>
        public static string LabelOfTrack(int track)
        {
            if (track < 1 || track >= TrackLabels.Length) return null;
            return TrackLabels[track];
        }

        public static TrackSite SiteOfTrack(int track) =>
            track >= 1 && track <= RowCount ? TrackSites[track] : new TrackSite(0, 0);

        public static TrackSite SiteOfRow(int row) => SiteOfTrack(TrackOf(row));

        public static RectInt RowRect(int row) =>
            row >= 1 && row <= RowCount
                ? new RectInt(RowX, RowY + RowPitch * (row - 1), RowWidth, RowHeight)
                : new RectInt();

        /// <summary>
        /// The confirm gate at 0x5b1b6: <c>CMP AX,BX; JG</c> refuses the hovered row when it is
        /// greater than the allowed count, so rows 1..<paramref name="allowedRow"/> are accepted.
        /// <paramref name="allowedRow"/> 0 is the port's no-gate convention (used outside the menus
        /// and by probes); the original always answers a count in 1..10 (FUN_0005b339).
        /// </summary>
        public static bool IsRowAllowed(int row, int allowedRow) =>
            row >= 1 && row <= RowCount && (allowedRow <= 0 || row <= allowedRow);

        /// <summary>True when the setup pass at 0x5af4c stamps CHTRACKB.SPR over the row.</summary>
        public static bool IsRowLocked(int row, int allowedRow) =>
            row >= 1 && row <= RowCount && allowedRow > 0 && row > allowedRow;

        /// <summary>
        /// FUN_0005b84e: the first rectangle that contains the point, 1-based, or 0.  The rectangles are
        /// inclusive on both edges (<c>CX &lt; x1 || x2 &lt; CX</c> fails the match), which is why the
        /// ten rows tile y 25..39, 42..56, ... with two dead rows between them.
        /// </summary>
        public static int RowAt(int x, int y)
        {
            for (int row = 1; row <= RowCount; row++)
            {
                var rect = RowRect(row);
                if (x < rect.xMin || rect.xMin + rect.width - 1 < x) continue;
                if (y < rect.yMin || rect.yMin + rect.height - 1 < y) continue;
                return row;
            }
            return 0;
        }

        // ---- the globe's orientation, 0x5b6d6 -------------------------------------------------

        /// <summary>
        /// The Y angle for a track: <c>((lon + 0xb4) * 0x10000 / 0x168 - 0x4000 + 0x600) &amp; 0xffff</c>.
        /// 0x10000 is one turn, so this is degrees * 65536 / 360 with the texture's own 0x3a00 offset.
        /// </summary>
        public static int YawOf(int track)
        {
            int longitude = SiteOfTrack(track).Longitude;
            int angle = (longitude + 0xb4) * 0x10000 / 0x168;
            return (angle - 0x4000 + 0x600) & 0xffff;
        }

        /// <summary>The X angle for a track: <c>((0x5a - lat) * 0x10000 / 0x168)</c>; 0 is the north pole.</summary>
        public static int PitchOf(int track)
        {
            int latitude = SiteOfTrack(track).Latitude;
            return ((0x5a - latitude) * 0x10000 / 0x168) & 0xffff;
        }

        /// <summary>One turn is 0x10000, so degrees = angle * 360 / 65536.</summary>
        public static float Degrees(int angle) => angle * 360f / 65536f;

        /// <summary>
        /// The site's direction on the globe, in the mesh's own axes:
        /// <c>(sin(pitch)cos(yaw), cos(pitch), sin(pitch)sin(yaw))</c> - 0x5b6d6's own arithmetic.
        /// </summary>
        public static Vector3 SiteDirection(int track)
        {
            float yaw = Degrees(YawOf(track)) * Mathf.Deg2Rad;
            float pitch = Degrees(PitchOf(track)) * Mathf.Deg2Rad;
            float sinPitch = Mathf.Sin(pitch);
            return new Vector3(sinPitch * Mathf.Cos(yaw), Mathf.Cos(pitch), sinPitch * Mathf.Sin(yaw));
        }

        // ---- the 3D window, 0x5b4d2 / 0x5b597 -------------------------------------------------

        /// <summary>0x1964: the globe's centre is 6500 distance units from the eye (0x5b5c2).</summary>
        public const int GlobeDistance = 0x1964;

        /// <summary>0x7d0 = 2000: the radius the flag stands on - GLOBE.SHP's own radius.</summary>
        public const int GlobeRadius = 0x7d0;

        /// <summary>0x5b066: the window's centre, the projection centre of the 3D pass.</summary>
        public const int WindowCentreX = 0x5b;
        public const int WindowCentreY = 0x6d;

        /// <summary>[0x18108]: the 3D library's focal length in pixels.</summary>
        public const int FocalPixels = 0x100;

        /// <summary>The globe's material library and mesh (GLOBE.MAT, GLOBE.SHP).</summary>
        public const string GlobeMeshId = "globe.shp";
        public const string GlobeMaterialId = "globe.mat";

        /// <summary>0x5b04e: the flag's mesh, drawn at the site (FLAG.SHP).</summary>
        public const string FlagMeshId = "flag.shp";

        // ---- the level, 0x5b0c9..0x5b128 ------------------------------------------------------

        /// <summary>The hover level's target (0x5b0c9 compares with 0x4000).</summary>
        public const int LevelTarget = 0x4000;

        /// <summary>
        /// 0x5b0d9: <c>[0x5b4d0] += (0x3000 * delta) &gt;&gt; 14</c> per frame.  The *rate* is measured, not
        /// assumed: dumping [0x5b4d0] every 25 000 polls (~25 ms) across a hover change, the level runs
        /// 0 -> 0x4000 in 53 samples while the screen's dissolve (0x5b35a) runs 0 -> 0xffff over the
        /// same window at its known 0x46 = 70 frames, so the whole ramp is ~1.33 s - about 12.4 units per
        /// millisecond, not the 0.75 the raw per-frame step suggests (the code's <c>delta</c> is evidently
        /// not in plain milliseconds; which unit it is has not been read).  The earlier 21 845 ms figure
        /// came from taking it as milliseconds and made the turn, and the flag's rise, 16x too slow.
        /// </summary>
        public const float LevelPerMillisecond = 0x4000 / 1325f;

        /// <summary>0x29b02/0x29ba8: the screen's own dissolve runs 0..0xffff over 0x46 = 70 frames.</summary>
        public const int DissolveFrames = 0x46;

        /// <summary>
        /// The idle globe's turn: one revolution per 16 384 ms - the object tick's
        /// <c>(0x4000 * delta) &gt;&gt; 14</c>, the same rate the View panel's model turns at.
        /// </summary>
        public const float IdleTurnSeconds = 16.384f;

        /// <summary>The dissolve level the rows are drawn at once the screen is up.</summary>
        public const int DissolveOpaque = 0xffff;

        /// <summary>0x5b0e5's clamp: the level never passes its target.</summary>
        public static int AdvanceLevel(int level, float deltaMilliseconds)
        {
            if (level >= LevelTarget) return LevelTarget;
            int step = (int)(LevelPerMillisecond * deltaMilliseconds);
            int next = level + step;
            return next > LevelTarget ? LevelTarget : next;
        }
    }
}
