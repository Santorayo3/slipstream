// The scenery objects that face the eye: `word[obj+0x38] != 0` in `FUN_00037931` - HAWAII's palms
// (docs/formats/track.md, "the scenery a group draws").  NEWYORK names none.
//
// The original builds the object's matrix from the vector from the eye to the object: 0x227c4 produces
// the normalised `(x, z)` and the record's matrix becomes `[BX, 0, -AX; 0, 1, 0; AX, 0, BX]` - a yaw
// billboard, so the shape keeps the world's up and turns about it.  A model's +Z is its front
// (docs/formats/shp.md "The Unity side") and that matrix sends +Z along `object - eye`, i.e. the shape
// faces away from the viewer exactly as the record's static rotation would; `LookRotation` on that
// vector with the world's up is the same rotation.
using UnityEngine;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Track scenery billboard")]
    public sealed class TrackSceneryBillboard : MonoBehaviour
    {
        [Tooltip("The eye the object turns to.  Null finds the scene's camera.")]
        [SerializeField] Camera viewCamera;

        public Camera ViewCamera
        {
            get => viewCamera;
            set => viewCamera = value;
        }

        void OnEnable()
        {
            if (viewCamera == null) viewCamera = Find();
        }

        void LateUpdate()
        {
            if (viewCamera == null)
            {
                viewCamera = Find();
                if (viewCamera == null) return;
            }

            Vector3 eye = viewCamera.transform.position;
            Vector3 at = transform.position;
            var away = new Vector3(at.x - eye.x, 0f, at.z - eye.z);
            if (away.sqrMagnitude < 1e-12f) return;
            transform.rotation = Quaternion.LookRotation(away, Vector3.up);
        }

        static Camera Find() => Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();
    }
}
