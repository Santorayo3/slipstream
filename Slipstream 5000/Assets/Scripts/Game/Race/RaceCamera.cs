// The race camera, the original's nine views (docs/race-screen.md section 3).
//
// The view is **the machine's**: the table at 0x42CAB holds each entry's two keys (F1..F5 = scan
// codes 0x3B..0x3F for player 1, F6..F10 = 0x40..0x44 for player 2), its name string and the routine
// that places the camera.  FUN_00043EA3 polls the keys out of the guest's own key table (FUN_000204F5
// tests and clears the table word), writes the index to [0x42DAE] (player 1) or [0x42DB0] (player 2),
// sets the view-name timer [0x42E04]/[0x42E06] to 0x1770 and calls the entry's activate routine.  So
// the port only delivers the key taps (OriginalMachine.TapKey) and reads the index and the timer back;
// the 4 <-> 8 toggle of F2 and the two-player column are the machine's own rules, not copied here.
//
// Not in entity 0: what the port reads instead.  A view routine writes its camera into entity record
// 0 (FUN_000270ED position, FUN_00027152 matrix), but that record at the frame boundary is not the
// view's camera - the rear-view mirror (0x44A25) and the console pass write it after the render -
// and the routines' own state blocks are carried across frames (a damped basis, a distance spring,
// a stale position from the last time the mode ran), which is what made the first cut of the port
// jitter and dive into the hull.  So each mode is placed from what the original's *rule* is, on the
// presented craft pose:
//
//  * mode 3 Cockpit (0x44AF6): the `head` node of model `main` (FUN_00011D36) and the craft's own
//    matrix (0x2723A -> 0x27254); the port's own anchor and the presented craft rotation.
//  * mode 4 Chase (0x44DFE): the damped basis 0x42DD8/0x42DEA (activation 0x44DD2 copies the
//    craft matrix), stepped by 0x212F8/0x219AC with the 0x2000*[0x12D70]>>14 angle budget, turned
//    by the fixed 0xFC00 pitch (0x22B40) and clamped by the 0x34CED track-clearance ray; the camera
//    sits min(clearance, 0x5000 + speed>>4)/2 behind the craft along that turned forward row.
//  * mode 5 Rear (0x44F64): the cockpit eye looking back: the craft's matrix with its right and
//    forward rows negated (0x44F7E..0x44F91), a 180-degree turn about the camera's up axis.
//  * mode 6 TV (0x45196): a track `.CAM` station aimed at the craft - the station FUN_00045196
//    chose, with its cell test (FUN_00036669), line-of-sight test (0x140B2 -> FUN_00035642),
//    previous-station fallback and the [0x430EC]/[0x430F0]/[0x45340] hysteresis, is left in
//    [0x430F4] and read from there; the 0x2260A basis is the same as mode 2's.  In the split
//    screen the original keeps that word for both players, so player 1 falls back to the nearest
//    station when player 2 is also in TV view.
//  * mode 7 External (0x44FB4): the craft backed off along the basis [0x4516B]'s forward row by the
//    distance [0x4517D] (0x4501E..0x45043: M * (0,0,-d) added to the craft, the multiply at 0x221ED
//    with 0x4000 = 1.0) - the one camera the machine's own state still drives (its basis is turned
//    by the player's keys), read as an offset from the presented craft so it rides it smoothly.
//    The keys are held keys delivered into the guest key table (OriginalMachine.HoldKey).
//  * mode 8 Dropped (0x45356): the position the chase camera last saved ([0x42DC0]/[0x42DCC]) with
//    the aim basis the routine writes to [0x453A6] (0x21F5C = 0x223B0 + 0x2260A from craft - camera).
//  * mode 0 ChaseSpring (0x44B85) and mode 2 FinishedPosition (0x44CCC): the port's transcribed start
//    and station cameras (docs/race-screen.md sections 3 and 14).
using Slipstream.Content;
using Slipstream.Sim;
using UnityEngine;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Race camera")]
    [DisallowMultipleComponent]
    public sealed class RaceCamera : MonoBehaviour
    {
        /// <summary>0x42DB4/0x42DB8 after the race screen's initialisation (0x43C31).</summary>
        public const float StartChaseDistance = 0xE000 / 65536f;

        /// <summary>The floor at 0x44C13; reaching it is what hands the view over to the cockpit.</summary>
        public const float MinimumChaseDistance = 0x1CCC / 65536f;

        /// <summary>0x1770, the value 0x446B7 writes into the view-name timer.</summary>
        public const int ViewNameTimerLength = 0x1770;

        /// <summary>The view-mode word FUN_00044654 reads: [0x42DAE] player 1, [0x42DB0] player 2.</summary>
        public const int ViewModeAddressPlayer1 = 0x42DAE;
        public const int ViewModeAddressPlayer2 = 0x42DB0;

        /// <summary>The view-name message timers: [0x42E04] player 1, [0x42E06] player 2.</summary>
        public const int ViewNameTimerAddressPlayer1 = 0x42E04;
        public const int ViewNameTimerAddressPlayer2 = 0x42E06;

        /// <summary>The chase camera's position, written at 0x44EDC (16.16 per axis).</summary>
        public const int ChasePositionAddressPlayer1 = 0x42DC0;
        public const int ChasePositionAddressPlayer2 = 0x42DCC;

        /// <summary>The chase camera's rendered basis: 0x42DD8/0x42DEA copied to 0x44F52 and turned by 0x22B40.</summary>
        public const int ChaseBasisAddress = 0x44F52;

        /// <summary>0x2000 in the damping step: angle budget = (0x2000 * [0x12D70]) >> 14.</summary>
        public const int ChaseDampingScale = 0x2000;

        /// <summary>The damping step cap in 16-bit angle units (0x8000 = a half turn).</summary>
        public const int ChaseDampingMaximum = 0x8000;

        /// <summary>
        /// 0x44E45's fixed turn of the damped basis, `MOV AX,0xFC00; CALL 0x22B40`: -0x400 angle
        /// units, 5.625 degrees of down pitch about the camera's local right axis.
        /// </summary>
        public const float ChasePitchDegrees = 5.625f;

        /// <summary>0x42DBC / 0x42DBE: the damage/impact viewport-centre jitter timers (milliseconds).</summary>
        public const int ViewportJitterAddressPlayer1 = 0x42DBC;
        public const int ViewportJitterAddressPlayer2 = 0x42DBE;
        public const int ViewportJitterMilliseconds = 0x12C;

        /// <summary>0x1814C / 0x18150: FUN_00018B71's projection centre (320x200 pixels).</summary>
        public const int ViewportCentreXAddress = 0x1814C;
        public const int ViewportCentreYAddress = 0x18150;
        public const int ViewportCentreNominalX = 0xA0;

        /// <summary>The external camera's state: craft position 0x4515D, basis 0x4516B, distance 0x4517D (16.16).</summary>
        public const int ExternalCraftAddress = 0x4515D;
        public const int ExternalBasisAddress = 0x4516B;
        public const int ExternalDistanceAddress = 0x4517D;

        /// <summary>
        /// [0x430F4]: the TV camera's chosen station record pointer (an address inside the .CAM
        /// array at 0x42E1C), written by FUN_00045196 at 0x45270.  The selection - the nearest
        /// walk, the cell test (FUN_00036669), the line-of-sight callback (0x140B2 -> FUN_00035642),
        /// the previous-station fallback ([0x430F4] itself) and the hysteresis state
        /// [0x430EC]/[0x430F0]/[0x45340] - runs in the machine; the port reads its result.
        /// </summary>
        public const int TvStationAddress = 0x430F4;

        /// <summary>0x42E1C: the track's 60 .CAM station records (12 bytes each), copied by 0x43B4A.</summary>
        public const int StationArrayAddress = 0x42E1C;

        /// <summary>The station index a [0x430F4]-style pointer names, or -1 when it is not one of the 60 records.</summary>
        public static int StationIndexFromPointer(int pointer)
        {
            int offset = pointer - StationArrayAddress;
            if (offset < 0 || offset >= CameraFile.Bytes || offset % CameraFile.StationBytes != 0) return -1;
            return offset / CameraFile.StationBytes;
        }

        /// <summary>The camera-dropped aim basis, written by 0x21F5C at 0x4538C.</summary>
        public const int DroppedBasisAddress = 0x453A6;

        /// <summary>The table index FUN_000441E2 writes when a human record finishes (mode 2, 0x44CCC).</summary>
        public const int FinishedViewIndex = 2;

        /// <summary>A basis word is 14-bit fixed point: 0x4000 = 1.0 (docs/formats/records.md +0x48).</summary>
        public const float BasisUnit = 16384f;

        [SerializeField] RaceSession session;

        [Tooltip("Which player's view this camera is: 1 (the full screen in one player) or 2 (the lower half in the split screen).")]
        [SerializeField] int player = 1;

        [Tooltip("The view in effect before a machine is running.  With a machine the view is the machine's: [0x42DAE] / [0x42DB0].")]
        [SerializeField] RaceViewMode mode = RaceViewMode.Cockpit;

        [Tooltip("Mode 0's back-off, in world units; 0.875 in the original at race start.")]
        [SerializeField] float chaseSpringDistance = StartChaseDistance;

        [Tooltip("Degrees added to the view's pitch; the original adds none (the eye turns with the craft).")]
        [SerializeField] float pitchOffset;

        /// <summary>The machine's view index (0x42DAE / 0x42DB0), or -1 when there is no machine.</summary>
        public int MachineViewIndex { get; private set; } = -1;

        /// <summary>
        /// The view-name timer the machine keeps (0x42E04 / 0x42E06): set to 0x1770 by a view selection
        /// (0x446B7, 0x44079) and counted down by the frame delta in FUN_00044654 (0x446DE); the name
        /// is drawn while it is non-zero (docs/race-screen.md section 3).  The port draws its own HUD
        /// text, so it reads the word instead of the guest's framebuffer.
        /// </summary>
        public int ViewNameTimer { get; private set; }

        readonly byte[] _viewWord = new byte[2];        // view index word
        readonly byte[] _otherViewWord = new byte[2];   // the other player's view index (split screen)
        readonly byte[] _viewTimer = new byte[2];       // view-name timer word
        readonly byte[] _distanceWord = new byte[4];    // the external camera's distance
        readonly byte[] _stationWord = new byte[4];     // the TV camera's chosen station pointer
        readonly byte[] _poseWord = new byte[18];
        readonly byte[] _positionWord = new byte[12];
        readonly byte[] _jitterWord = new byte[2];

        bool _machinePose;
        RaceViewMode _poseMode;
        Vector3 _offsetPrev, _offsetNow;    // camera offset from the craft (external)
        Vector3 _absPrev, _absNow;          // absolute camera position (dropped)
        Quaternion _rotPrev = Quaternion.identity, _rotNow = Quaternion.identity;

        bool _chaseActive;
        bool _chasePending;
        Quaternion _chasePendingCraft = Quaternion.identity;
        uint _chasePendingScale;
        Quaternion _chaseBasis = Quaternion.identity;
        readonly System.Collections.Generic.List<ChaseSample> _chaseSamples =
            new System.Collections.Generic.List<ChaseSample>();
        Camera _camera;
        bool _jitterApplied;
        readonly JitterRandom _jitterRandom = new JitterRandom();

        /// <summary>The live damage/impact jitter timer read from the machine ([0x42DBC]/[0x42DBE]).</summary>
        public int ViewportJitterTimer { get; private set; }

        /// <summary>
        /// The TV camera station the machine chose for this player's last original frame
        /// ([0x430F4], mapped into the 60 .CAM records), or -1 when it is not observable (the
        /// machine is not running, the view is not TV, or player 2's TV call overwrote the shared
        /// pointer in the split screen).  In that case the camera falls back to the nearest station.
        /// </summary>
        public int TvStationIndex { get; private set; } = -1;

        /// <summary>The viewport-centre offset in the original's pixels, each axis in -3..+4.</summary>
        public Vector2Int ViewportJitterPixels { get; private set; }

        public RaceSession Session
        {
            get => session;
            set
            {
                if (session == value) return;
                if (isActiveAndEnabled && session != null)
                    session.OriginalFrameAdvanced -= ReadMachineView;
                session = value;
                if (isActiveAndEnabled && session != null)
                    session.OriginalFrameAdvanced += ReadMachineView;
            }
        }

        /// <summary>1 = player 1's view, 2 = player 2's (the split screen's lower camera).</summary>
        public int Player
        {
            get => player;
            set => player = value;
        }

        /// <summary>
        /// FUN_00044812's viewport in the original's 320x200 pixels (docs/race-screen.md
        /// section 4): x 4..0x13B for every race; rows 0..0x57 (player 1) and 0x65..0xBB
        /// (player 2) in the split screen (one player: rows 8..0xA6, which the port draws with
        /// the full-screen camera and the HUD anchored to it).  y is measured from the bottom.
        /// The port's cameras fill the screen instead (<see cref="ViewportRect"/>); the HUD keeps
        /// these rows, so each console sits at the bottom of its half.
        /// </summary>
        public const int ViewLeft = 4, ViewRight = 0x13B;
        public const int SplitTopY0 = 0, SplitTopY1 = 0x57;         // player 1: rows 0..87
        public const int SplitBottomY0 = 0x65, SplitBottomY1 = 0xBB; // player 2: rows 101..187

        /// <summary>
        /// The camera's viewport rect for player <paramref name="player"/>: the whole screen in one
        /// player, the upper half (player 1) or the lower half (player 2) of the split screen.  The
        /// original insets the two views into FUN_00044812's rectangles (columns 4..0x13B, rows
        /// 0..0x57 and 0x65..0xBB, the rows and columns outside them left at palette index 0); the port
        /// fills the screen with them instead.  The HUD keeps the original's rows, which put each
        /// console at the bottom of its half.
        /// </summary>
        public static Rect ViewportRect(bool splitScreen, int player)
        {
            if (!splitScreen) return new Rect(0f, 0f, 1f, 1f);
            return player >= 2 ? new Rect(0f, 0f, 1f, 0.5f) : new Rect(0f, 0.5f, 1f, 0.5f);
        }

        /// <summary>
        /// The view in effect: the machine's index while it is a table row (the whole table, so the
        /// finished-position camera FUN_000441E2 sets to 2 and the keys' rows are all the machine's),
        /// the serialized fallback before a machine runs.
        /// </summary>
        public RaceViewMode Mode =>
            MachineViewIndex >= 0 && MachineViewIndex < RaceViews.Count
                ? (RaceViewMode)MachineViewIndex
                : mode;

        /// <summary>The name the screen shows for the current mode (the table's own string).</summary>
        public string ViewName => RaceViews.Name(Mode);

        /// <summary>True when the current mode's camera routine has been transcribed into this port.</summary>
        public bool IsTranscribed => RaceViews.IsTranscribed(Mode);

        /// <summary>True while the name should be on the screen: the machine's timer has not run out.</summary>
        public bool ShowViewName => ViewNameTimer > 0 && ViewName.Length > 0;

        public float ChaseSpringDistance
        {
            get => chaseSpringDistance;
            set => chaseSpringDistance = value;
        }

        void Awake()
        {
            if (session == null) session = FindFirstObjectByType<RaceSession>();
            bool split = session != null && session.IsSplitScreen;
            if (player >= 2 && !split)
            {
                // the second camera belongs to the split-screen race only
                gameObject.SetActive(false);
                return;
            }
            _camera = GetComponent<Camera>();
            if (_camera != null) _camera.rect = ViewportRect(split, player);

            var atmosphere = GetComponent<RaceAtmosphere>();
            if (atmosphere == null) atmosphere = gameObject.AddComponent<RaceAtmosphere>();
            if (atmosphere.ViewCamera == null) atmosphere.ViewCamera = _camera;
            if (atmosphere.Session == null) atmosphere.Session = session;
        }

        void OnEnable()
        {
            if (session != null) session.OriginalFrameAdvanced += ReadMachineView;
        }

        void OnDisable()
        {
            if (session != null) session.OriginalFrameAdvanced -= ReadMachineView;
        }

        /// <summary>
        /// One original frame: reads this player's view index and view-name timer, and - for the modes
        /// whose routine keeps its camera in its own words (chase, external, dropped) - the pose the
        /// machine just rendered with.  Called from OriginalFrameAdvanced, so the values are the ones
        /// the frame's view dispatch (FUN_00044654) wrote.
        /// </summary>
        void ReadMachineView()
        {
            OriginalMachine machine = session != null ? session.Machine : null;
            if (machine == null)
            {
                MachineViewIndex = -1;
                ViewNameTimer = 0;
                ViewportJitterTimer = 0;
                ViewportJitterPixels = Vector2Int.zero;
                TvStationIndex = -1;
                _machinePose = false;
                _chaseActive = false;
                _chasePending = false;
                return;
            }

            uint modeAddress = (uint)(player >= 2 ? ViewModeAddressPlayer2 : ViewModeAddressPlayer1);
            uint timerAddress = (uint)(player >= 2 ? ViewNameTimerAddressPlayer2 : ViewNameTimerAddressPlayer1);
            if (!machine.Read(modeAddress, _viewWord, 2) || !machine.Read(timerAddress, _viewTimer, 2))
            {
                MachineViewIndex = -1;
                ViewNameTimer = 0;
                ViewportJitterTimer = 0;
                ViewportJitterPixels = Vector2Int.zero;
                TvStationIndex = -1;
                _machinePose = false;
                _chaseActive = false;
                _chasePending = false;
                return;
            }
            MachineViewIndex = _viewWord[0] | (_viewWord[1] << 8);
            ViewNameTimer = _viewTimer[0] | (_viewTimer[1] << 8);
            TvStationIndex = (RaceViewMode)MachineViewIndex == RaceViewMode.Television
                ? ReadTvStationIndex(machine)
                : -1;
            ReadViewportJitter(machine);

            RaceViewMode mode = (RaceViewMode)MachineViewIndex;
            UpdateChaseBasis(mode, machine.GuestMilliseconds);

            bool posed = false;
            bool offset = false;
            Vector3 value = Vector3.zero;
            Quaternion rotation = Quaternion.identity;
            switch ((RaceViewMode)MachineViewIndex)
            {
                case RaceViewMode.Dropped:
                    // 0x45356: the chase camera's last position [0x42DC0]/[0x42DCC] - it stays put
                    posed = ReadMachineBasis(machine, (uint)DroppedBasisAddress,
                        player >= 2 ? (uint)ChasePositionAddressPlayer2 : (uint)ChasePositionAddressPlayer1,
                        out value, out rotation);
                    break;

                case RaceViewMode.External:
                    posed = ReadExternalCamera(machine, out value, out rotation);
                    offset = true;
                    break;
            }

            if (!posed)
            {
                _machinePose = false;
                return;
            }
            // a change of mode snaps; otherwise the pose is blended between this frame and the last,
            // the way the craft pose is (RaceSession.PresentedFrames)
            bool same = _machinePose && _poseMode == (RaceViewMode)MachineViewIndex;
            if (offset)
            {
                _offsetPrev = same ? _offsetNow : value;
                _offsetNow = value;
            }
            else
            {
                _absPrev = same ? _absNow : value;
                _absNow = value;
            }
            _rotPrev = same ? _rotNow : rotation;
            _rotNow = rotation;
            _poseMode = (RaceViewMode)MachineViewIndex;
            _machinePose = true;
        }

        void ReadViewportJitter(OriginalMachine machine)
        {
            uint address = (uint)(player >= 2 ? ViewportJitterAddressPlayer2 : ViewportJitterAddressPlayer1);
            if (!machine.Read(address, _jitterWord, 2))
            {
                ViewportJitterTimer = 0;
                ViewportJitterPixels = Vector2Int.zero;
                return;
            }
            ViewportJitterTimer = _jitterWord[0] | (_jitterWord[1] << 8);
            ViewportJitterPixels = ViewportJitterTimer != 0
                ? new Vector2Int(_jitterRandom.NextOffset(), _jitterRandom.NextOffset())
                : Vector2Int.zero;
        }

        /// <summary>
        /// Maintains the mode-4 damped basis across original frames.  Activation (0x44DD2) copies
        /// the craft matrix; a frame renders with the basis left by the previous frame's 0x44EEF
        /// step, and the craft pose of that frame is pending for the next one.
        /// </summary>
        void UpdateChaseBasis(RaceViewMode mode, ulong frameMs)
        {
            if (mode != RaceViewMode.Chase)
            {
                _chaseActive = false;
                _chasePending = false;
                _chaseSamples.Clear();
                return;
            }

            Quaternion craft = Quaternion.identity;
            uint scale = 0;
            if (session != null && session.State != null)
            {
                int entity = session.PlayerEntityOf(player);
                if (entity >= 0) craft = RaceSession.HeadingOf(session.State, entity);
                scale = session.State.DeltaScale;
            }

            if (!_chaseActive)
            {
                _chaseActive = true;
                _chaseBasis = craft;
                _chasePending = false;
                _chaseSamples.Clear();
            }
            else if (_chasePending)
            {
                _chaseBasis = StepChaseBasis(_chaseBasis, _chasePendingCraft, _chasePendingScale);
            }
            _chasePendingCraft = craft;
            _chasePendingScale = scale;
            _chasePending = true;

            // The basis in force for this original frame; presentation picks the two samples
            // bracketing its render moment, so the basis moves on the same clock as the craft.
            double timeMs = frameMs;
            if (_chaseSamples.Count > 0 &&
                _chaseSamples[_chaseSamples.Count - 1].TimeMs == timeMs)
                _chaseSamples[_chaseSamples.Count - 1] = new ChaseSample(timeMs, _chaseBasis);
            else
                _chaseSamples.Add(new ChaseSample(timeMs, _chaseBasis));
            int keep = FrameTimeline.Capacity + 2;
            if (_chaseSamples.Count > keep)
                _chaseSamples.RemoveRange(0, _chaseSamples.Count - keep);
        }

        struct ChaseSample
        {
            public ChaseSample(double timeMs, Quaternion basis)
            {
                TimeMs = timeMs;
                Basis = basis;
            }

            public double TimeMs;
            public Quaternion Basis;
        }

        bool TryChaseBasis(double timeMs, out Quaternion basis)
        {
            for (int i = _chaseSamples.Count - 1; i >= 0; i--)
            {
                if (_chaseSamples[i].TimeMs != timeMs) continue;
                basis = _chaseSamples[i].Basis;
                return true;
            }
            basis = Quaternion.identity;
            return false;
        }

        /// <summary>
        /// `0x44EFC..0x44F37`: the angle budget is `(0x2000 * [0x12D70]) >> 14` in 16-bit angle
        /// units (0x10000 = one turn), capped at 0x8000.  A frame rotates the damped basis's forward
        /// row towards the craft's forward by at most that angle (0x212F8), then its right row
        /// towards the craft's right (0x219AC), and orthonormalises keeping the forward row (0x23003).
        /// </summary>
        public static float ChaseDampingAngle(uint deltaScale)
        {
            int product = ChaseDampingScale * (int)(deltaScale & 0xFFFF);
            int units = product >> 14;
            if (units > ChaseDampingMaximum) units = ChaseDampingMaximum;
            return units * (360f / 65536f);
        }

        public static Quaternion StepChaseBasis(Quaternion basis, Quaternion craft, uint deltaScale)
        {
            float budget = ChaseDampingAngle(deltaScale);
            if (budget <= 0f) return basis;

            Vector3 forward = (basis * Vector3.forward).normalized;
            Vector3 targetForward = (craft * Vector3.forward).normalized;
            StepRow(ref basis, forward, targetForward, budget, preserveForward: true);

            Vector3 right = (basis * Vector3.right).normalized;
            Vector3 targetRight = (craft * Vector3.right).normalized;
            StepRow(ref basis, right, targetRight, budget, preserveForward: false);

            return OrthonormaliseForward(basis);
        }

        static void StepRow(ref Quaternion basis, Vector3 current, Vector3 target, float budgetDegrees,
                            bool preserveForward)
        {
            float dot = Mathf.Clamp(Vector3.Dot(current, target), -1f, 1f);
            // 0x212F8/0x219AC's snap test: CMP AX,0x3FFE; JG snaps the target row outright.
            if (dot > 0x3FFE / 16384f)
            {
                basis = preserveForward ? ReplaceForward(basis, target) : ReplaceRight(basis, target);
                return;
            }

            float angle = Mathf.Acos(dot) * Mathf.Rad2Deg;
            if (angle > 1e-4f)
            {
                Vector3 axis = Vector3.Cross(current, target);
                if (axis.sqrMagnitude < 1e-10f) axis = Perpendicular(current);
                float step = Mathf.Min(angle, budgetDegrees);
                if (step > 0f) basis = Quaternion.AngleAxis(step, axis.normalized) * basis;
                if (step >= angle - 1e-4f)
                {
                    basis = preserveForward ? ReplaceForward(basis, target) : ReplaceRight(basis, target);
                    return;
                }
            }
        }

        static Vector3 Perpendicular(Vector3 v)
        {
            Vector3 axis = Vector3.Cross(v, Mathf.Abs(v.y) < 0.9f ? Vector3.up : Vector3.right);
            return axis.sqrMagnitude < 1e-10f ? Vector3.right : axis.normalized;
        }

        static Quaternion ReplaceForward(Quaternion basis, Vector3 forward)
        {
            forward.Normalize();
            Vector3 right = basis * Vector3.right;
            right -= forward * Vector3.Dot(right, forward);
            if (right.sqrMagnitude < 1e-10f) right = Perpendicular(forward);
            right.Normalize();
            return Quaternion.LookRotation(forward, Vector3.Cross(forward, right));
        }

        static Quaternion ReplaceRight(Quaternion basis, Vector3 right)
        {
            right.Normalize();
            Vector3 forward = basis * Vector3.forward;
            forward -= right * Vector3.Dot(forward, right);
            if (forward.sqrMagnitude < 1e-10f) forward = Perpendicular(right);
            forward.Normalize();
            return Quaternion.LookRotation(forward, Vector3.Cross(forward, right));
        }

        static Quaternion OrthonormaliseForward(Quaternion basis)
        {
            Vector3 forward = (basis * Vector3.forward).normalized;
            Vector3 right = basis * Vector3.right;
            right -= forward * Vector3.Dot(right, forward);
            if (right.sqrMagnitude < 1e-10f) right = Perpendicular(forward);
            right.Normalize();
            return Quaternion.LookRotation(forward, Vector3.Cross(forward, right));
        }

        /// <summary>
        /// `0x44E45..0x44E4E`: the rendered chase basis is the damped basis turned by the fixed
        /// 0xFC00 (-5.625 degrees) pitch about its right row, then orthonormalised.  0xFC00 is a
        /// negative game angle, pitching the forward row down; Unity's positive X rotation pitches
        /// forward down as well, so the port applies +<see cref="ChasePitchDegrees"/> about +X.
        /// </summary>
        public static Quaternion ChaseViewRotation(Quaternion damped)
        {
            return OrthonormaliseForward(damped * Quaternion.AngleAxis(ChasePitchDegrees, Vector3.right));
        }

        /// <summary>
        /// `0x44E84..0x44E93`: d = 0x5000 + (speed >> 4), lowered to the clearance when the ray
        /// behind the craft reaches a track panel first; the camera then backs off by d/2.
        /// </summary>
        public static int ChaseDistance(int speed, int clearance)
        {
            int distance = 0x5000 + (speed >> 4);
            return clearance < distance ? clearance : distance;
        }

        /// <summary>
        /// The random step `FUN_0002428D`'s `(AX &amp; 7) - 3`: X and Y are drawn in that order by
        /// `FUN_000448E6` whenever the jitter timer is non-zero.
        /// </summary>
        public static int JitterOffsetOf(int randomWord) => (randomWord & 7) - 3;

        /// <summary>
        /// The original projection dimensions of one player's viewport: columns 4..0x13B (312) and
        /// rows 8..0xA6 (159), the cockpit rows 0x20..0xA6 (135), or the split halves 0..0x57 (88)
        /// and 0x65..0xBB (87).
        /// </summary>
        public static Vector2Int ViewportPixels(bool splitScreen, int player, RaceViewMode mode)
        {
            int width = ViewRight - ViewLeft + 1;
            if (splitScreen)
            {
                return player >= 2
                    ? new Vector2Int(width, SplitBottomY1 - SplitBottomY0 + 1)
                    : new Vector2Int(width, SplitTopY1 - SplitTopY0 + 1);
            }
            return mode == RaceViewMode.Cockpit
                ? new Vector2Int(width, 0xA6 - 0x20 + 1)
                : new Vector2Int(width, 0xA6 - 0x08 + 1);
        }

        /// <summary>
        /// Applies a viewport-centre jitter (up to &plusmn;4 original pixels) to a projection matrix.
        /// Screen x is right and y is down; Unity's projection clip axes are right and up, so the x
        /// offset enters m02 with a negative sign and the y offset enters m12 positively.
        /// </summary>
        public static Matrix4x4 WithViewportJitter(Matrix4x4 projection, Vector2Int pixels,
                                                   bool splitScreen, int player, RaceViewMode mode)
        {
            Vector2Int viewport = ViewportPixels(splitScreen, player, mode);
            if (viewport.x <= 0 || viewport.y <= 0) return projection;
            projection.m02 -= 2f * pixels.x / viewport.x;
            projection.m12 += 2f * pixels.y / viewport.y;
            return projection;
        }

        void OnPreCull()
        {
            if (_camera == null) _camera = GetComponent<Camera>();
            if (_camera == null) return;
            if (_jitterApplied)
            {
                _camera.ResetProjectionMatrix();
                _jitterApplied = false;
            }
            if (ViewportJitterPixels.x == 0 && ViewportJitterPixels.y == 0) return;
            bool split = session != null && session.IsSplitScreen;
            _camera.projectionMatrix = WithViewportJitter(_camera.projectionMatrix, ViewportJitterPixels,
                                                           split, player, Mode);
            _jitterApplied = true;
        }

        /// <summary>The three-word additive recurrence of `FUN_0002428D`, returning its third word.</summary>
        sealed class JitterRandom
        {
            ushort _a = 0x2C1B, _b = 0x1F3D, _c = 0x5A71;
            ushort _last;

            public ushort Next()
            {
                ushort nextA = (ushort)(_a + _b);
                _a = _b;
                _b = nextA;
                ushort nextC = (ushort)(nextA + _c);
                _c = nextC;
                _last = nextC;
                return _last;
            }

            public int NextOffset() => JitterOffsetOf(Next());
        }

        /// <summary>
        /// A pose the machine wrote: a 16.16 position and a nine-word basis (rows: right, up, forward,
        /// 0x4000 = 1.0).  The basis becomes a Unity rotation as the craft records' attitude does
        /// (RaceSession.HeadingOf: forward row, up row).
        /// </summary>
        bool ReadMachineBasis(OriginalMachine machine, uint basisAddress, uint positionAddress,
                              out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            if (!machine.Read(positionAddress, _positionWord, 12) ||
                !machine.Read(basisAddress, _poseWord, 18))
                return false;
            position = RawPosition(_positionWord);
            rotation = RawBasis(_poseWord);
            return true;
        }

        /// <summary>
        /// FUN_00044FB4's camera, as an offset from the craft: the basis at [0x4516B] applied to
        /// (0, 0, -d), d = [0x4517D] - the multiply at 0x45024 is 0x221ED's row-wise dot
        /// (row * vector) &gt;&gt; 14, so the offset is -d * the basis's forward row.  The craft
        /// position the routine adds it to ([0x4515D]) is the living craft, so the port adds the
        /// offset to the presented craft instead of to the machine's snapshot of it.
        /// </summary>
        bool ReadExternalCamera(OriginalMachine machine, out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            if (!machine.Read((uint)ExternalBasisAddress, _poseWord, 18) ||
                !machine.Read((uint)ExternalDistanceAddress, _distanceWord, 4))
                return false;

            rotation = RawBasis(_poseWord);
            int distance = RawInt32(_distanceWord, 0);
            Vector3 forward = new Vector3(RawWord(_poseWord, 6), RawWord(_poseWord, 7), RawWord(_poseWord, 8)) / BasisUnit;
            position = -forward * (distance / 65536f);
            return true;
        }

        static Vector3 RawPosition(byte[] b) =>
            new Vector3(RawInt32(b, 0) / 65536f, RawInt32(b, 4) / 65536f, RawInt32(b, 8) / 65536f);

        static Quaternion RawBasis(byte[] b)
        {
            var forward = new Vector3(RawWord(b, 6), RawWord(b, 7), RawWord(b, 8));
            var up = new Vector3(RawWord(b, 3), RawWord(b, 4), RawWord(b, 5));
            if (forward.sqrMagnitude < 1e-6f || up.sqrMagnitude < 1e-6f) return Quaternion.identity;
            return Quaternion.LookRotation(forward, up);
        }

        static int RawInt32(byte[] b, int at) =>
            b[at] | (b[at + 1] << 8) | (b[at + 2] << 16) | (b[at + 3] << 24);

        static short RawWord(byte[] b, int index) =>
            (short)(b[index * 2] | (b[index * 2 + 1] << 8));

        /// <summary>
        /// The view keys: every table row's key of this player's column is an action of the input
        /// asset (F1..F5 for player 1, F6..F10 for player 2), and a press is delivered to the machine
        /// as that scan code's tap.  The machine's own poll (FUN_00043EA3) then selects the row,
        /// which is why F2 toggles 4 and 8 and why player 2's column only exists in the split screen.
        /// </summary>
        void Update()
        {
            if (session == null) session = FindFirstObjectByType<RaceSession>();
            OriginalMachine machine = session != null ? session.Machine : null;
            InputRouter input = GameBootstrap.Instance != null ? GameBootstrap.Instance.Input : null;
            if (machine == null || input == null) return;

            int column = player >= 2 ? RaceViews.Player2FirstScan : RaceViews.Player1FirstScan;
            Tap(machine, input, RaceViewMode.Cockpit, column);
            Tap(machine, input, RaceViewMode.Chase, column);
            Tap(machine, input, RaceViewMode.Rear, column);
            Tap(machine, input, RaceViewMode.Television, column);
            Tap(machine, input, RaceViewMode.External, column);
        }

        void Tap(OriginalMachine machine, InputRouter input, RaceViewMode row, int column)
        {
            string action = RaceViews.ActionFor(player, row);
            if (action == null || !input.Pressed(action)) return;
            machine.TapKey(column + ((int)row - (int)RaceViewMode.Cockpit));
        }

        void LateUpdate()
        {
            if (session == null) session = FindFirstObjectByType<RaceSession>();
            if (session == null || session.State == null) return;

            RaceViewMode current = Mode;
            // FUN_00026A75 sets the entity's +0x02 bit 1 for the views that look out from inside the
            // hull - the cockpit (0x44AF6) and the rear view (0x44F64) are its only callers - so those
            // two do not draw the player's own craft; every other view does
            session.SetOwnCraftShown(player,
                current != RaceViewMode.Cockpit && current != RaceViewMode.Rear);

            // The cockpit and the rear view ride the *presented* craft pose (RaceSession runs its
            // LateUpdate first): the picture is blended across the two original frames that bracket
            // the render moment, so the view glides instead of stepping at the machine's own 12 Hz
            // frame rate.  Each camera of the split screen reads its own player's craft.
            Quaternion rotation = session.PlayerRotation(player);
            Vector3 position;
            switch (current)
            {
                case RaceViewMode.Cockpit:
                    position = CockpitEye();
                    break;

                case RaceViewMode.Rear:
                    // 0x44F64: the head node, the craft's matrix with its right and forward rows
                    // negated (0x44F7E..0x44F91) = a 180-degree turn about the camera's up axis
                    position = CockpitEye();
                    rotation = rotation * Quaternion.Euler(0f, 180f, 0f);
                    break;

                case RaceViewMode.ChaseSpring:
                    Vector3 forward = session.PlayerForward(player);
                    if (forward.sqrMagnitude < 1e-6f) forward = Vector3.forward;
                    position = session.PlayerWorld(player) - forward.normalized * chaseSpringDistance;
                    break;

                case RaceViewMode.Chase:
                    // 0x44DFE: the damped, pitched basis; d = min(clearance 0x34CED, 0x5000 +
                    // speed>>4), and the camera d/2 behind the craft along that basis's -forward.
                    // The damped basis is blended over the same presented frame bracket as the
                    // craft; taking the rolling pair directly would advance it a frame early and
                    // jump at every original frame.
                    Quaternion damped;
                    if (_chaseActive)
                    {
                        session.PresentedFrameTimes(out double olderMs, out double newerMs,
                                                    out float alpha);
                        bool hasOlder = TryChaseBasis(olderMs, out Quaternion olderBasis);
                        bool hasNewer = TryChaseBasis(newerMs, out Quaternion newerBasis);
                        if (hasOlder && hasNewer)
                            damped = Quaternion.Slerp(olderBasis, newerBasis, alpha);
                        else if (hasNewer)
                            damped = newerBasis;
                        else if (hasOlder)
                            damped = olderBasis;
                        else
                            damped = _chaseBasis;
                    }
                    else
                    {
                        damped = session.PlayerRotation(player);
                    }
                    rotation = ChaseViewRotation(damped);
                    Vector3 chaseForward = (rotation * Vector3.forward).normalized;
                    int clearance = 0x7FFFFFFF;
                    if (session.Track != null)
                    {
                        Vector3 craft = session.PlayerWorld(player);
                        clearance = session.Track.ChaseClearance(
                            Mathf.RoundToInt(craft.x * 65536f), Mathf.RoundToInt(craft.y * 65536f),
                            Mathf.RoundToInt(craft.z * 65536f),
                            Mathf.RoundToInt(-chaseForward.x * 16384f),
                            Mathf.RoundToInt(-chaseForward.y * 16384f),
                            Mathf.RoundToInt(-chaseForward.z * 16384f));
                    }
                    int chaseDistance = ChaseDistance(session.PlayerSpeedOf(player), clearance);
                    position = session.PlayerWorld(player) - chaseForward * (chaseDistance * 0.5f / 65536f);
                    break;

                case RaceViewMode.FinishedPosition:
                    if (!TryStationPose(false, out position, out rotation)) return;
                    break;

                case RaceViewMode.Television:
                    if (!TryStationPose(true, out position, out rotation)) return;
                    break;

                case RaceViewMode.External:
                    if (!_machinePose) return;
                    session.PresentedFrames(out _, out _, out float externalAlpha);
                    position = session.PlayerWorld(player) + Vector3.Lerp(_offsetPrev, _offsetNow, externalAlpha);
                    rotation = Quaternion.Slerp(_rotPrev, _rotNow, externalAlpha);
                    break;

                case RaceViewMode.Dropped:
                    if (!_machinePose) return;
                    session.PresentedFrames(out _, out _, out float droppedAlpha);
                    position = Vector3.Lerp(_absPrev, _absNow, droppedAlpha);
                    rotation = Quaternion.Slerp(_rotPrev, _rotNow, droppedAlpha);
                    break;

                default:
                    // a mode with no camera of its own: hold the last pose rather than invent one
                    return;
            }

            transform.position = position;
            transform.rotation = rotation * Quaternion.Euler(pitchOffset, 0f, 0f);
        }

        /// <summary>
        /// The station cameras (mode 2, FUN_00044CCC, and mode 6, FUN_00045196): a track `.CAM`
        /// station and the basis FUN_0002260A builds for the direction craft - station.  Mode 2
        /// takes the station nearest to the craft's 16.16 position (the 60-record walk at 0x44CE0,
        /// ties to the lower index).  Mode 6 takes the station FUN_00045196 chose - with its cell
        /// test, line-of-sight test, previous-station fallback and the [0x430EC]/[0x430F0]/[0x45340]
        /// hysteresis the machine ran on the frame - from [0x430F4]; when that pointer is not
        /// observable (split screen, where player 2's TV call overwrote it) the nearest station is
        /// used.  The craft is the presented pose, so the aim follows smoothly between the
        /// machine's frames.
        /// </summary>
        bool TryStationPose(bool machineStation, out Vector3 position, out Quaternion rotation)
        {
            position = transform.position;
            rotation = transform.rotation;
            CameraFile cameras = session.Cameras;
            if (cameras == null) return false;

            Vector3 craft = session.PlayerWorld(player);
            CameraStation station;
            if (machineStation && TvStationIndex >= 0 && TvStationIndex < cameras.Stations.Count)
            {
                station = cameras.Stations[TvStationIndex];
            }
            else
            {
                int rawX = Mathf.RoundToInt(craft.x * 65536f);
                int rawY = Mathf.RoundToInt(craft.y * 65536f);
                int rawZ = Mathf.RoundToInt(craft.z * 65536f);
                station = cameras.Nearest(rawX, rawY, rawZ);
            }

            position = new Vector3(station.X, station.Y, station.Z);
            rotation = FinishedBasis(craft - position);
            return true;
        }

        /// <summary>
        /// The station pointer FUN_00045196 left in [0x430F4] (an address into the 0x42E1C .CAM
        /// array, -1 before the first TV frame), mapped to a station index.  The original keeps
        /// that word for the whole machine, so in the split screen it belongs to the last TV
        /// caller - player 2's view (0x58CA1) runs after player 1's (0x58C89).  When player 2 is
        /// in TV view, player 1's pick is not observable and -1 asks for the nearest station.
        /// </summary>
        int ReadTvStationIndex(OriginalMachine machine)
        {
            if (player < 2 && session != null && session.IsSplitScreen
                && ((int)RaceViewMode.Television == ReadOtherPlayerView(machine)))
            {
                return -1;
            }
            if (!machine.Read((uint)TvStationAddress, _stationWord, 4)) return -1;
            int pointer = _stationWord[0] | (_stationWord[1] << 8) | (_stationWord[2] << 16) | (_stationWord[3] << 24);
            return StationIndexFromPointer(pointer);
        }

        int ReadOtherPlayerView(OriginalMachine machine)
        {
            uint address = (uint)(player >= 2 ? ViewModeAddressPlayer1 : ViewModeAddressPlayer2);
            if (!machine.Read(address, _otherViewWord, 2)) return -1;
            return _otherViewWord[0] | (_otherViewWord[1] << 8);
        }

        /// <summary>
        /// FUN_0002260A's basis from a direction: column 2 is the direction, column 0 the horizontal
        /// right `(z, 0, -x)` normalised (FUN_00022826 called with AX = z, BX = -x), column 1 the
        /// normalised `dir x right` (FUN_00022407 with BP = 0, then FUN_00022314 / FUN_00022734).
        /// The constants at 0x22690 / 0x226a4 are the bases for a direction straight up or down.
        /// </summary>
        public static Quaternion FinishedBasis(Vector3 direction)
        {
            if (direction.sqrMagnitude < 1e-12f) return Quaternion.identity;
            direction.Normalize();

            const float pole = 1f - 1e-6f;
            if (direction.y >= pole) return Quaternion.LookRotation(Vector3.up, Vector3.back);
            if (direction.y <= -pole) return Quaternion.LookRotation(Vector3.down, Vector3.forward);

            Vector3 right = new Vector3(direction.z, 0f, -direction.x);
            if (right.sqrMagnitude < 1e-12f)
                return direction.y >= 0f
                    ? Quaternion.LookRotation(Vector3.up, Vector3.back)
                    : Quaternion.LookRotation(Vector3.down, Vector3.forward);
            right.Normalize();
            Vector3 up = Vector3.Cross(direction, right).normalized;
            return Quaternion.LookRotation(direction, up);
        }

        /// <summary>
        /// FUN_00011D36('head','main') + FUN_000270ED: the `head` node of the craft's model, in world
        /// space.  The craft prefab carries that node and the session turns the prefab with the craft's
        /// heading, so the anchor's world position is the original's computation.
        /// </summary>
        Vector3 CockpitEye()
        {
            var anchor = session.CockpitAnchorFor(player);
            if (anchor != null) return anchor.position;
            return session.PlayerWorld(player);
        }
    }
}
