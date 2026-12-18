// The race screen's nine views, transcribed from the table at 0x42CAB (docs/race-screen.md section 3).
//
// Each entry of the original's table is 20 bytes: a name string, the player-1 key, the player-2 key and
// the address of the routine that places the camera.  The names below are the table's own strings; the
// keys are its own key codes.  Modes 0..2 have an empty name because the game never shows one for them -
// they are the cameras the race screen itself selects, not the player.
namespace Slipstream.Game
{
    /// <summary>One row of the view table, by table index.</summary>
    public enum RaceViewMode
    {
        /// <summary>0x44B85 — the camera the screen starts in: it drops back with speed and then hands over to the cockpit.</summary>
        ChaseSpring = 0,

        /// <summary>0x44DCC → 0x44FB4 — unnamed external camera.</summary>
        ExternalNear = 1,

        /// <summary>
        /// 0x44CCC — the finished-position camera: FUN_000441E2 sets the index to 2 when a human
        /// record's finished byte is written (0x5A69A), and the routine sits at the track's .CAM
        /// station nearest to the craft aimed at it, drawing "Finished Position %d".
        /// </summary>
        FinishedPosition = 2,

        /// <summary>0x44AF6 — "Cockpit View", the camera on the model's `head` node.</summary>
        Cockpit = 3,

        /// <summary>0x44DFE — "Chase Camera".</summary>
        Chase = 4,

        /// <summary>0x44F64 — "Rear View", the mirrored scene in the mirror box.</summary>
        Rear = 5,

        /// <summary>0x45196 — "TV Camera", the track's own camera stations.</summary>
        Television = 6,

        /// <summary>0x44FB4 — "External Camera".</summary>
        External = 7,

        /// <summary>0x45356 — "Camera Dropped", the other half of the `&lt;` cycle with Chase.</summary>
        Dropped = 8,
    }

    /// <summary>The table's fields, so the port reads them from one place.</summary>
    public static class RaceViews
    {
        public const int Count = 9;

        /// <summary>The name string at table offset +0x00; empty for the first three entries.</summary>
        public static string Name(RaceViewMode mode)
        {
            switch (mode)
            {
                case RaceViewMode.Cockpit: return "Cockpit View";
                case RaceViewMode.Chase: return "Chase Camera";
                case RaceViewMode.Rear: return "Rear View";
                case RaceViewMode.Television: return "TV Camera";
                case RaceViewMode.External: return "External Camera";
                case RaceViewMode.Dropped: return "Camera Dropped";
                default: return string.Empty;
            }
        }

        /// <summary>The key code at +0x04 (';' '&lt;' '=' '&gt;' '?').</summary>
        public static char Player1Key(RaceViewMode mode)
        {
            switch (mode)
            {
                case RaceViewMode.Cockpit: return ';';
                case RaceViewMode.Chase: return '<';
                case RaceViewMode.Rear: return '=';
                case RaceViewMode.Television: return '>';
                case RaceViewMode.External: return '?';
                case RaceViewMode.Dropped: return '<';
                default: return '\0';
            }
        }

        /// <summary>The key code at +0x06 ('@' 'A' 'B' 'C' 'D').</summary>
        public static char Player2Key(RaceViewMode mode)
        {
            switch (mode)
            {
                case RaceViewMode.Cockpit: return '@';
                case RaceViewMode.Chase: return 'A';
                case RaceViewMode.Rear: return 'B';
                case RaceViewMode.Television: return 'C';
                case RaceViewMode.External: return 'D';
                case RaceViewMode.Dropped: return 'A';
                default: return '\0';
            }
        }

        /// <summary>The mode the `&lt;` key cycles to, which is how the table produces 4 ⇄ 8.</summary>
        public static RaceViewMode Cycle(RaceViewMode current)
        {
            if (current == RaceViewMode.Chase) return RaceViewMode.Dropped;
            return RaceViewMode.Chase;
        }

        /// <summary>True once the routine behind the mode has been transcribed into this port.</summary>
        public static bool IsTranscribed(RaceViewMode mode) =>
            mode == RaceViewMode.Cockpit || mode == RaceViewMode.ChaseSpring ||
            mode == RaceViewMode.FinishedPosition;
    }
}
