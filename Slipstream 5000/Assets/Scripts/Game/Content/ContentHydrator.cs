// A presentation object that comes from original data (docs/content-pipeline.md, section 6 and
// docs/unity-plan.md 3.2).  The scene stores only a stable id; the bytes come from ContentRuntime.
//
// In the Editor an extra GUID string names the authored asset for a preview.  It is a *string*, not an
// object field: a string cannot create an asset dependency, so the original asset can never be pulled
// into a build through this component - which is what the audit proves.  Addressables is not
// installed; when it is, an AssetReference can replace the string without changing a scene's ids.
using System.Threading.Tasks;
using Slipstream.Content;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Slipstream.Game
{
    public abstract class ContentHydrator : MonoBehaviour
    {
        [Tooltip("The stable content id, e.g. \"can.trd\" or \"ship.cobra.hull\".")]
        [SerializeField] string assetId = "";

#if UNITY_EDITOR
        [Tooltip("Editor-only preview reference (an asset GUID string).  Never serialised into a player.")]
        [SerializeField] string editorAssetGuid = "";
#endif

        public string AssetId => assetId;

        /// <summary>Sets the content id from code (the scene builder, the wizard and tests use it).</summary>
        public void SetAssetId(string id) => assetId = id ?? "";

        protected virtual void OnEnable()
        {
            // a component added from code is configured right after AddComponent, and OnEnable runs
            // before that - an empty id is "not configured yet", not a broken scene
            if (string.IsNullOrEmpty(assetId)) return;

            var loading = LoadContentAsync();
        }

        /// <summary>
        /// A hydrator that is still without an id by the end of its first frame hydrates nothing - the
        /// object it was meant to fill shows as missing with no other trace.  Said once, so a scene or
        /// a code path that forgot to set the id shows up in the log (the id-less OnEnable above is
        /// normal only until the caller configures the component).
        /// </summary>
        protected virtual void Start()
        {
            if (string.IsNullOrEmpty(assetId))
                Debug.LogWarning("ContentHydrator: " + name + " has no asset id - nothing is hydrated", this);
        }

        /// <summary>
        /// Asks the store for the bytes.  Today the answer is already there; the await keeps the call
        /// shape a later background loader needs, so scenes do not change when it arrives.
        /// </summary>
        public async Task LoadContentAsync()
        {
            ContentId id;
            if (!ContentId.TryParse(assetId, out id))
            {
                Debug.LogError("ContentHydrator: '" + assetId + "' is not a content id on " + name, this);
                return;
            }

            if (!ContentRuntime.Ready)
            {
                Debug.LogError("ContentHydrator: no content source is open" +
                               (ContentRuntime.LastProblem != null ? " (" + ContentRuntime.LastProblem + ")" : "") +
                               " on " + name, this);
                return;
            }

            var bytes = await ContentRuntime.Store.ReadAsync(id);
            if (!bytes.Ok)
            {
                Debug.LogError("ContentHydrator: " + bytes.Problem + " on " + name, this);
                return;
            }
            OnContent(id, bytes.Value);
        }

        /// <summary>Turns the entry's bytes into the presentation object.  The decoders arrive with Tier B.</summary>
        protected abstract void OnContent(ContentId id, byte[] bytes);

#if UNITY_EDITOR
        protected virtual void OnValidate()
        {
            if (string.IsNullOrEmpty(editorAssetGuid)) return;
            string path = AssetDatabase.GUIDToAssetPath(editorAssetGuid);
            if (string.IsNullOrEmpty(path))
                Debug.LogWarning("ContentHydrator: the editor asset GUID on " + name + " does not resolve", this);
        }
#endif
    }
}
