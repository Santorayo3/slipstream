// The .TRD scenery object's visibility word (`record+0x36`): `FUN_00037931` skips an object unless
// `word[obj+0x36] & word[0x33EF0]` is non-zero (docs/formats/track.md, "the scenery objects").
using UnityEngine;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Track scenery visibility")]
    public sealed class TrackSceneryVisibility : MonoBehaviour
    {
        [SerializeField] int visibilityMask;

        public int VisibilityMask
        {
            get => visibilityMask;
            set => visibilityMask = value;
        }
    }
}
