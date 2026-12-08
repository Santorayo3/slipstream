// The cockpit camera (docs/unity-plan.md, Tier B): it samples the race state and never feeds
// anything back.
//
// PROTOTYPE (docs/unity-plan.md Step 3 table): the game is first person, but how the original places
// and orients its view - the camera transform per frame, the cockpit/nose geometry it draws, the field
// of view - has not been read out of the code yet.  Until it is, the eye sits at the craft's `head`
// mount and looks along the direction the session publishes (the slot's own forward at the spawn, the
// movement direction while a trace plays).
using UnityEngine;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Race camera")]
    [DisallowMultipleComponent]
    public sealed class RaceCamera : MonoBehaviour
    {
        [SerializeField] RaceSession session;

        [Tooltip("Eye height above the craft's origin, in world units.")]
        [SerializeField] float eyeHeight = 0.9f;

        [Tooltip("How far ahead of the craft origin the eye sits, in world units.")]
        [SerializeField] float eyeForward = 0.2f;

        [Tooltip("Degrees of pitch, negative looks down.")]
        [SerializeField] float pitch = -2f;

        [Tooltip("Follow instead of sitting in the cockpit.")]
        [SerializeField] bool chase;

        [SerializeField] float chaseDistance = 4.5f;
        [SerializeField] float chaseHeight = 1.6f;

        public RaceSession Session
        {
            get => session;
            set => session = value;
        }

        /// <summary>Follow the craft instead of sitting in the cockpit (debug; a race is first person).</summary>
        public bool Chase
        {
            get => chase;
            set => chase = value;
        }

        public float ChaseDistance
        {
            get => chaseDistance;
            set => chaseDistance = value;
        }

        public float ChaseHeight
        {
            get => chaseHeight;
            set => chaseHeight = value;
        }

        void LateUpdate()
        {
            if (session == null) session = FindFirstObjectByType<RaceSession>();
            if (session == null || session.State == null) return;

            // the cockpit is inside the hull, so the player's own craft is not drawn from it
            session.ShowOwnCraft = chase;

            Vector3 position = session.PlayerWorld(session.State);
            Vector3 forward = session.PlayerForward;
            if (forward.sqrMagnitude < 1e-6f) forward = Vector3.forward;
            forward.Normalize();

            if (chase)
            {
                transform.position = position - forward * chaseDistance + Vector3.up * chaseHeight;
                transform.rotation = Quaternion.LookRotation(forward, Vector3.up);
                return;
            }

            // First person (the game's own view): the eye is the craft's `head` mount when the model has
            // one - that is where the cockpit sits in the assembly - otherwise a driver's height above
            // the craft origin.  The player's own hull is not drawn, as the original does not draw it.
            var anchor = session.CockpitAnchor;
            Vector3 eye = anchor != null ? anchor.position : position + Vector3.up * eyeHeight;
            transform.position = eye + forward * eyeForward;
            transform.rotation = Quaternion.LookRotation(forward, Vector3.up) *
                                 Quaternion.Euler(pitch, 0f, 0f);
        }
    }
}
