// The race camera, transcribed from the original's view system (docs/race-screen.md section 3).
//
// Three of the nine views are read far enough to implement:
//
//  * Cockpit View (mode 3, FUN_00044AF6): the camera takes the world position of the model node `head`
//    of model `main` (FUN_00011D36 walks the model's node table at [model+0x110], rotates the node's
//    16.16 offset by the model matrix and adds the model's centre) and the craft's own rotation
//    (FUN_000270ED/FUN_00027152).  The player's own craft is not drawn from inside it: the view renders
//    the scene, never the player's model.
//  * The screen's start camera (mode 0, FUN_00044B85): the craft's centre, backed off along -forward by
//    a distance held in 0x42DB4/0x42DB8 (16.16, 0xE000 = 0.875 world units, floor 0x1CCC), with the
//    craft's pitch halved (SAR word [matrix+2],1) before the camera takes its rotation.
//  * The finished-position camera (mode 2, FUN_00044CCC): FUN_000441E2 writes the view index 2 when a
//    human record's finished byte is set.  The camera sits at the track `.CAM` station nearest to the
//    craft and aims at it, drawing "Finished Position %d" (the text is RaceHud's).  The live view
//    index is read from the machine ([0x42DAE] player 1, [0x42DB0] player 2) and wins over the port's
//    own keys while it says 2.
//
// Not implemented, because the routine's parameters are not read yet: Chase (4), Rear (5), TV (6),
// External (7), Dropped (8) and the remaining internal camera (1).  Selecting one keeps the current
// position and says so in the status line; the plan tracks them (docs/unity-plan.md, Step 3).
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

        /// <summary>The table index FUN_000441E2 writes when a human record finishes (mode 2, 0x44CCC).</summary>
        public const int FinishedViewIndex = 2;

        [SerializeField] RaceSession session;

        [Tooltip("Which player's view this camera is: 1 (the full screen in one player) or 2 (the lower half in the split screen).")]
        [SerializeField] int player = 1;

        [Tooltip("Which row of the view table (0x42CAB) is active.  Cockpit is where a race settles.")]
        [SerializeField] RaceViewMode mode = RaceViewMode.Cockpit;

        [Tooltip("Mode 0's back-off, in world units; 0.875 in the original at race start.")]
        [SerializeField] float chaseSpringDistance = StartChaseDistance;

        [Tooltip("Degrees added to the view's pitch; the original adds none (the eye turns with the craft).")]
        [SerializeField] float pitchOffset;

        /// <summary>How many frames the mode's name is drawn (the 2 written at 0x446B5).</summary>
        public int ViewNameFrames { get; private set; }

        /// <summary>The timer the view name lives on afterwards (0x42E04/0x42E06, 0x1770).</summary>
        public int ViewNameTimer { get; private set; }

        /// <summary>The machine's view index word, or -1 when there is no machine.</summary>
        public int MachineViewIndex { get; private set; } = -1;

        readonly byte[] _viewModeRaw = new byte[2];
        bool _machineFinished;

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
        /// The view in effect.  While the machine's word at [0x42DAE]/[0x42DB0] is 2 the
        /// finished-position camera (FUN_000441E2's handover) wins over the port's own selection.
        /// </summary>
        public RaceViewMode Mode => _machineFinished ? RaceViewMode.FinishedPosition : mode;

        /// <summary>The name the screen shows for the current mode (the table's own string).</summary>
        public string ViewName => RaceViews.Name(Mode);

        /// <summary>True when the current mode's camera routine has been transcribed.</summary>
        public bool IsTranscribed => RaceViews.IsTranscribed(Mode);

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
            var cam = GetComponent<Camera>();
            if (cam != null) cam.rect = ViewportRect(split, player);

            var atmosphere = GetComponent<RaceAtmosphere>();
            if (atmosphere == null) atmosphere = gameObject.AddComponent<RaceAtmosphere>();
            if (atmosphere.ViewCamera == null) atmosphere.ViewCamera = cam;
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
        /// One original frame: reads this player's view index word once, the way RaceComments reads
        /// its state.  FUN_000441E2 writes 2 directly (not through FUN_00044054) and clears both
        /// view-name timers; while the word is 2 the finished camera holds the view.
        /// </summary>
        void ReadMachineView()
        {
            OriginalMachine machine = session != null ? session.Machine : null;
            if (machine == null)
            {
                MachineViewIndex = -1;
                _machineFinished = false;
                return;
            }
            uint address = (uint)(player >= 2 ? ViewModeAddressPlayer2 : ViewModeAddressPlayer1);
            if (!machine.Read(address, _viewModeRaw, 2))
            {
                MachineViewIndex = -1;
                _machineFinished = false;
                return;
            }
            int view = _viewModeRaw[0] | (_viewModeRaw[1] << 8);
            MachineViewIndex = view;
            if (view == FinishedViewIndex)
            {
                if (!_machineFinished)
                {
                    _machineFinished = true;
                    ViewNameFrames = 0;
                    ViewNameTimer = 0;
                }
            }
            else
            {
                _machineFinished = false;
            }
        }

        /// <summary>Selects a view exactly as FUN_00044054 / 0x43ED8 do: the mode, then the name for two frames.</summary>
        public void Select(RaceViewMode next)
        {
            if (next == mode) return;
            mode = next;
            if (next == RaceViewMode.ChaseSpring && chaseSpringDistance <= MinimumChaseDistance)
                chaseSpringDistance = StartChaseDistance;
            ViewNameFrames = 2;
            ViewNameTimer = ViewNameTimerLength;
        }

        void Update()
        {
            ViewNameTimer = Mathf.Max(0, ViewNameTimer - 1);
            if (ViewNameFrames > 0) ViewNameFrames--;

            // The table's player-1 keys, which 0x43EA3 feeds to FUN_00044054: ';' is Cockpit View and
            // '<' (comma on a US layout) is the chase camera - the same key is on the Camera Dropped row,
            // and because the loop skips the row that is already current the key cycles the two.  The
            // port toggles the cockpit against the screen's own start camera, because mode 4's routine
            // is not read yet.  Both keys are actions of the input asset (CockpitView / CycleView), so
            // the whole control set lives in one place and stays rebindable.  Player 2 has its own key
            // row in the original (the second view record at 0x42DB0) which is not read yet, so only
            // player 1's camera listens.
            // The finished-position camera wins over the keys while the machine's index is 2.
            if (player != 1 || _machineFinished) return;
            InputRouter input = GameBootstrap.Instance != null ? GameBootstrap.Instance.Input : null;
            if (input == null) return;

            if (input.Pressed(InputRouter.ActionCockpitView)) Select(RaceViewMode.Cockpit);
            else if (input.Pressed(InputRouter.ActionCycleView))
                Select(mode == RaceViewMode.Cockpit ? RaceViewMode.ChaseSpring : RaceViewMode.Cockpit);
        }

        void LateUpdate()
        {
            if (session == null) session = FindFirstObjectByType<RaceSession>();
            if (session == null || session.State == null) return;

            RaceViewMode current = Mode;
            // the cockpit is inside the hull, so the player's own craft is not drawn from it; the
            // finished-position camera is a station looking at the craft, so there it is drawn
            session.SetFinishedView(player, current == RaceViewMode.FinishedPosition);

            // The pose is the *presented* one (RaceSession runs its LateUpdate first): the picture is
            // blended across the two original frames that bracket the render moment, so the view
            // glides instead of stepping at the machine's own 12 Hz frame rate.  Each camera of the
            // split screen reads its own player's craft.
            Quaternion rotation = session.PlayerRotation(player);
            Vector3 position;
            switch (current)
            {
                case RaceViewMode.Cockpit:
                    position = CockpitEye();
                    break;

                case RaceViewMode.ChaseSpring:
                    Vector3 forward = session.PlayerForward(player);
                    if (forward.sqrMagnitude < 1e-6f) forward = Vector3.forward;
                    position = session.PlayerWorld(player) - forward.normalized * chaseSpringDistance;
                    break;

                case RaceViewMode.FinishedPosition:
                    if (!TryFinishedPose(out position, out rotation)) return;
                    break;

                default:
                    // not transcribed: hold the last transcribed pose rather than invent one
                    return;
            }

            transform.position = position;
            transform.rotation = rotation * Quaternion.Euler(pitchOffset, 0f, 0f);
        }

        /// <summary>
        /// FUN_00044CCC's camera: the track `.CAM` station nearest to the craft's 16.16 position
        /// (the 60-record walk at 0x44CE0, ties to the lower index) and the basis FUN_0002260A
        /// builds for the direction craft - station.  The craft is the presented pose, so the station
        /// pick and the aim follow smoothly between the machine's frames.
        /// </summary>
        bool TryFinishedPose(out Vector3 position, out Quaternion rotation)
        {
            position = transform.position;
            rotation = transform.rotation;
            CameraFile cameras = session.Cameras;
            if (cameras == null) return false;

            Vector3 craft = session.PlayerWorld(player);
            int rawX = Mathf.RoundToInt(craft.x * 65536f);
            int rawY = Mathf.RoundToInt(craft.y * 65536f);
            int rawZ = Mathf.RoundToInt(craft.z * 65536f);
            CameraStation station = cameras.Nearest(rawX, rawY, rawZ);

            position = new Vector3(station.X, station.Y, station.Z);
            rotation = FinishedBasis(craft - position);
            return true;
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
