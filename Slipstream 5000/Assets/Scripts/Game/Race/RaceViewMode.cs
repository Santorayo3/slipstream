// The race screen's nine views, transcribed from the table at 0x42CAB (docs/race-screen.md section 3).
//
// Each entry of the original's table is 20 bytes: a name string, the player-1 key, the player-2 key and
// the address of the routine that places the camera.  The names below are the table's own strings; the
// keys are its own **scan codes**: 0x3B..0x3F are F1..F5 (player 1's column, +0x04) and 0x40..0x44 are
// F6..F10 (player 2's, +0x06).  The table's keys are tested with FUN_000204F5, which tests and clears
// the guest's key table word [[0x1FC0C] + scan], so the port's function keys are delivered to the
// machine as taps (OriginalMachine.TapKey) and the machine selects the view itself (FUN_00043EA3 /
// FUN_00044054).  Modes 0..2 have an empty name because the game never shows one for them - they are
// the cameras the race screen itself selects, not the player.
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

        /// <summary>0x44DFE — "Chase Camera", behind the craft on a damped basis (activate 0x44DD2).</summary>
        Chase = 4,

        /// <summary>0x44F64 — "Rear View", the cockpit eye turned 180 degrees about its up axis.</summary>
        Rear = 5,

        /// <summary>0x45196 — "TV Camera", the track's own camera stations (activate 0x45181).</summary>
        Television = 6,

        /// <summary>0x44FB4 — "External Camera", outside the craft, steerable with the zoom keys.</summary>
        External = 7,

        /// <summary>0x45356 — "Camera Dropped", the camera left where the chase camera last was, aimed at the craft.</summary>
        Dropped = 8,
    }

    /// <summary>The table's fields, so the port reads them from one place.</summary>
    public static class RaceViews
    {
        public const int Count = 9;

        /// <summary>Player 1's column (+0x04): F1..F5, the scan codes 0x3B..0x3F.</summary>
        public const int Player1FirstScan = 0x3B;

        /// <summary>Player 2's column (+0x06): F6..F10, the scan codes 0x40..0x44.</summary>
        public const int Player2FirstScan = 0x40;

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

        /// <summary>The table's own name for a mode index (0..8), or null when the index is not one.</summary>
        public static string NameOf(int mode) =>
            mode >= 0 && mode < Count ? Name((RaceViewMode)mode) : null;

        // The external camera's movement keys (FUN_00044FB4 at 0x45061..0x45155): the scan codes
        // the original's key table carries, read with FUN_00020514 (the held bit, bit 1).
        /// <summary>Numpad + (0x4E): the camera moves closer (distance -= step).</summary>
        public const int FreeZoomInScan = 0x4E;
        /// <summary>Numpad - (0x4A): the camera moves away (distance += step).</summary>
        public const int FreeZoomOutScan = 0x4A;
        /// <summary>Left Shift (0x2A): the fine step - selects the 0x400 angle step instead of the code's default 0x4000.</summary>
        public const int FreeFastScan = 0x2A;
        /// <summary>Insert (0x52): turn the basis one way about its up row.</summary>
        public const int FreeRotateLeftScan = 0x52;
        /// <summary>Delete (0x53): turn the basis the other way.</summary>
        public const int FreeRotateRightScan = 0x53;
        /// <summary>Page Up (0x49): pitch the basis up (word [0x45179] > -0x3C00).</summary>
        public const int FreePitchUpScan = 0x49;
        /// <summary>Page Down (0x51): pitch the basis down (word [0x45179] &lt; 0x3C00).</summary>
        public const int FreePitchDownScan = 0x51;

        /// <summary>One held movement key: its scan code and the input action that carries it.</summary>
        public readonly struct FreeCameraKey
        {
            public FreeCameraKey(int scan, string action)
            {
                Scan = scan;
                Action = action;
            }

            public int Scan { get; }
            public string Action { get; }
        }

        /// <summary>The seven keys FUN_00044FB4 reads, in the order the input asset binds them.</summary>
        public static readonly FreeCameraKey[] FreeCameraKeys =
        {
            new FreeCameraKey(FreeZoomInScan, InputRouter.ActionFreeZoomIn),
            new FreeCameraKey(FreeZoomOutScan, InputRouter.ActionFreeZoomOut),
            new FreeCameraKey(FreeRotateLeftScan, InputRouter.ActionFreeRotateLeft),
            new FreeCameraKey(FreeRotateRightScan, InputRouter.ActionFreeRotateRight),
            new FreeCameraKey(FreePitchUpScan, InputRouter.ActionFreePitchUp),
            new FreeCameraKey(FreePitchDownScan, InputRouter.ActionFreePitchDown),
            new FreeCameraKey(FreeFastScan, InputRouter.ActionFreeFast),
        };

        /// <summary>Player 1's key at +0x04: scan code 0x3B..0x3F for modes 3..7, 0 for the rest; F2 (0x3C) is on both 4 and 8.</summary>
        public static int Player1Scan(RaceViewMode mode) => ScanOf(mode, Player1FirstScan);

        /// <summary>Player 2's key at +0x06: scan code 0x40..0x44 for modes 3..7, 0 for the rest; F7 (0x41) is on both 4 and 8.</summary>
        public static int Player2Scan(RaceViewMode mode) => ScanOf(mode, Player2FirstScan);

        static int ScanOf(RaceViewMode mode, int first)
        {
            switch (mode)
            {
                case RaceViewMode.Cockpit: return first;
                case RaceViewMode.Chase: return first + 1;
                case RaceViewMode.Rear: return first + 2;
                case RaceViewMode.Television: return first + 3;
                case RaceViewMode.External: return first + 4;
                case RaceViewMode.Dropped: return first + 1;     // the table's second row with the F2/F7 key
                default: return 0;
            }
        }

        /// <summary>The input action that carries the key of <paramref name="mode"/> for <paramref name="player"/> (1 or 2).</summary>
        public static string ActionFor(int player, RaceViewMode mode)
        {
            bool two = player >= 2;
            switch (mode)
            {
                case RaceViewMode.Cockpit: return two ? InputRouter.ActionP2ViewCockpit : InputRouter.ActionViewCockpit;
                case RaceViewMode.Chase: return two ? InputRouter.ActionP2ViewChase : InputRouter.ActionViewChase;
                case RaceViewMode.Rear: return two ? InputRouter.ActionP2ViewRear : InputRouter.ActionViewRear;
                case RaceViewMode.Television: return two ? InputRouter.ActionP2ViewTV : InputRouter.ActionViewTV;
                case RaceViewMode.External: return two ? InputRouter.ActionP2ViewExternal : InputRouter.ActionViewExternal;
                default: return null;
            }
        }

        /// <summary>True once the routine behind the mode has been transcribed into this port.</summary>
        public static bool IsTranscribed(RaceViewMode mode) =>
            mode >= RaceViewMode.ChaseSpring && mode <= RaceViewMode.Dropped;
    }
}
