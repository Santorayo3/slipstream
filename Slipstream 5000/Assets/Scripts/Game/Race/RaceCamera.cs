// The race camera, transcribed from the original's view system (docs/race-screen.md section 3).
//
// Two of the nine views are read far enough to implement:
//
//  * Cockpit View (mode 3, FUN_00044AF6): the camera takes the world position of the model node `head`
//    of model `main` (FUN_00011D36 walks the model's node table at [model+0x110], rotates the node's
//    16.16 offset by the model matrix and adds the model's centre) and the craft's own rotation
//    (FUN_000270ED/FUN_00027152).  The player's own craft is not drawn from inside it: the view renders
//    the scene, never the player's model.
//  * The screen's start camera (mode 0, FUN_00044B85): the craft's centre, backed off along -forward by
//    a distance held in 0x42DB4/0x42DB8 (16.16, 0xE000 = 0.875 world units, floor 0x1CCC), with the
//    craft's pitch halved (SAR word [matrix+2],1) before the camera takes its rotation.
//
// Not implemented, because the routine's parameters are not read yet: Chase (4), Rear (5), TV (6),
// External (7), Dropped (8) and the two internal cameras (1, 2).  Selecting one keeps the current
// position and says so in the status line; the plan tracks them (docs/unity-plan.md, Step 3).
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

        [SerializeField] RaceSession session;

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

        public RaceSession Session
        {
            get => session;
            set => session = value;
        }

        public RaceViewMode Mode => mode;

        /// <summary>The name the screen shows for the current mode (the table's own string).</summary>
        public string ViewName => RaceViews.Name(mode);

        /// <summary>True when the current mode's camera routine has been transcribed.</summary>
        public bool IsTranscribed => RaceViews.IsTranscribed(mode);

        public float ChaseSpringDistance
        {
            get => chaseSpringDistance;
            set => chaseSpringDistance = value;
        }

        void Awake()
        {
            var atmosphere = GetComponent<RaceAtmosphere>();
            if (atmosphere == null) atmosphere = gameObject.AddComponent<RaceAtmosphere>();
            if (atmosphere.ViewCamera == null) atmosphere.ViewCamera = GetComponent<Camera>();
            if (atmosphere.Session == null) atmosphere.Session = session;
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
            // the whole control set lives in one place and stays rebindable.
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

            // the cockpit is inside the hull, so the player's own craft is not drawn from it
            session.ShowOwnCraft = false;

            // The pose is the *presented* one (RaceSession runs its LateUpdate first): the picture is
            // blended across the two original frames that bracket the render moment, so the view
            // glides instead of stepping at the machine's own 12 Hz frame rate.
            Quaternion rotation = session.PresentedRotation;
            Vector3 position;
            switch (mode)
            {
                case RaceViewMode.Cockpit:
                    position = CockpitEye();
                    break;

                case RaceViewMode.ChaseSpring:
                    Vector3 forward = session.PresentedForward;
                    if (forward.sqrMagnitude < 1e-6f) forward = Vector3.forward;
                    position = session.PresentedWorld - forward.normalized * chaseSpringDistance;
                    break;

                default:
                    // not transcribed: hold the last transcribed pose rather than invent one
                    return;
            }

            transform.position = position;
            transform.rotation = rotation * Quaternion.Euler(pitchOffset, 0f, 0f);
        }

        /// <summary>
        /// FUN_00011D36('head','main') + FUN_000270ED: the `head` node of the craft's model, in world
        /// space.  The craft prefab carries that node and the session turns the prefab with the craft's
        /// heading, so the anchor's world position is the original's computation.
        /// </summary>
        Vector3 CockpitEye()
        {
            var anchor = session.CockpitAnchor;
            if (anchor != null) return anchor.position;
            return session.PresentedWorld;
        }
    }
}
