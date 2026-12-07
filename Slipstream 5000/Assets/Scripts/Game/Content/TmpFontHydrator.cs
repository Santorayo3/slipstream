// The text on a Canvas (docs/unity-plan.md step 2, docs/asset-pipeline.md section 6): a TextMeshProUGUI
// fed by the .FNT-turned-TMP font asset and, when a `.ST` tag is set, by the localised string table.
//
// The split the pipeline relies on:
//   * the *font asset* (glyph rects, advances, material) is baked, ships in the build, and is assigned
//     to the TMP text like any font;
//   * the *atlas texture* is baked too, but only a scene field references it, so the build strip removes
//     it from the player;
//   * at first run the atlas is rebuilt from the user's .FNT and handed to the shipped font asset -
//     no glyph metric is recomputed, so the shipped rects still land on the rebuilt pixels.
//
// In a player without any bake (or with ForceRuntimePath) the font asset itself is built here, through
// the same TmpFontBuilder the bake uses, so the two cannot drift.
using System.Threading.Tasks;
using Slipstream.Content;
using TMPro;
using UnityEngine;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/TMP font hydrator")]
    [RequireComponent(typeof(TMP_Text))]
    public sealed class TmpFontHydrator : MonoBehaviour
    {
        [Tooltip("The .FNT entry whose atlas (and, without a baked font, metrics) this text uses.")]
        [SerializeField] string fontId = "";

        [Tooltip("The baked TMP font asset (metrics only).  The text gets a runtime copy of it.")]
        [SerializeField] TMP_FontAsset bakedFont;

        [Tooltip("The baked glyph atlas.  Null in a player: it is rebuilt from the entry at first run.")]
        [SerializeField] Texture2D bakedAtlas;

        [Tooltip("The text to draw; ignored when a string table id and key are set.")]
        [TextArea] [SerializeField] string text = "";

        [Tooltip("Optional .ST entry to read the text from, e.g. \"mainmenu.st0\".")]
        [SerializeField] string stringTableId = "";

        [Tooltip("The tag inside the string table, e.g. \"OPT1\".")]
        [SerializeField] string stringKey = "";

        [Tooltip("Rebuild the atlas even when the baked one is present, i.e. the shipping path.")]
        [SerializeField] bool runtimePath;

        TMP_Text _text;
        TMP_FontAsset _ownedFont;
        Texture2D _ownedAtlas;

        public string FontId => fontId;
        public string Text => text;
        public Texture2D BakedAtlas
        {
            get => bakedAtlas;
            set => bakedAtlas = value;
        }

        /// <summary>The baked metrics-only font asset; the runtime copy is what the text is given.</summary>
        public TMP_FontAsset BakedFontAsset
        {
            get => bakedFont;
            set => bakedFont = value;
        }

        /// <summary>Forces the shipping path in the Editor - used by the tests and the probe.</summary>
        public bool ForceRuntimePath
        {
            get => runtimePath;
            set => runtimePath = value;
        }

        public ContentProblem LastProblem { get; private set; }

        public void Configure(string font, string body)
        {
            fontId = font ?? "";
            text = body ?? "";
        }

        public void ConfigureStringTable(string tableId, string key)
        {
            stringTableId = tableId ?? "";
            stringKey = key ?? "";
        }

        void OnEnable()
        {
            ContentPreview.EnsureStarted(null);
            var loading = LoadAsync();
        }

        void OnDisable()
        {
            var current = _text != null ? _text.font : null;
            if (current != null && current != bakedFont && current != _ownedFont)
            {
                if (current.material != null) Destroy(current.material);
                Destroy(current);
            }
            if (_text != null && _text.font != null && _text.font != bakedFont) _text.font = null;

            if (_ownedFont != null)
            {
                if (_ownedFont.material != null) Destroy(_ownedFont.material);
                Destroy(_ownedFont);
                _ownedFont = null;
            }
            if (_ownedAtlas != null)
            {
                Destroy(_ownedAtlas);
                _ownedAtlas = null;
            }
        }

        /// <summary>Re-reads the string and the atlas - after a content source is located or re-extracted.</summary>
        public void Reload()
        {
            var loading = LoadAsync();
        }

        /// <summary>The whole job, awaitable so a test can drive it without a frame.</summary>
        public async Task LoadAsync()
        {
            if (_text == null) _text = GetComponent<TMP_Text>();
            if (_text == null)
            {
                Debug.LogError("TmpFontHydrator: " + name + " has no TMP_Text", this);
                return;
            }

            if (!string.IsNullOrEmpty(stringTableId) && !string.IsNullOrEmpty(stringKey))
                text = await ReadStringAsync();

            ContentId id;
            if (!ContentId.TryParse(fontId, out id))
            {
                Debug.LogError("TmpFontHydrator: '" + fontId + "' is not a content id on " + name, this);
                return;
            }

            var source = bakedFont;
            var atlas = runtimePath ? null : bakedAtlas;
            FontFile decoded = null;

            if (atlas == null || source == null)
            {
                if (!ContentRuntime.Ready)
                {
                    Debug.LogWarning("TmpFontHydrator: no content source, so " + id.FileName +
                                     " cannot be rebuilt on " + name, this);
                    _text.SetAllDirty();
                    return;
                }

                var bytes = await ContentRuntime.Store.ReadAsync(id);
                if (!bytes.Ok)
                {
                    LastProblem = bytes.Problem;
                    Debug.LogError("TmpFontHydrator: " + bytes.Problem + " on " + name, this);
                    return;
                }

                var parsed = FontFile.Parse(bytes.Value, id.FileName);
                if (!parsed.Ok)
                {
                    LastProblem = parsed.Problem;
                    Debug.LogError("TmpFontHydrator: " + parsed.Problem + " on " + name, this);
                    return;
                }
                decoded = parsed.Value;

                if (atlas == null)
                {
                    _ownedAtlas = TmpFontBuilder.BuildAtlas(decoded, id.FileName);
                    atlas = _ownedAtlas;
                }

                if (source == null)
                {
                    _ownedFont = TmpFontBuilder.Build(decoded, id.FileName);
                    if (_ownedFont == null)
                    {
                        Debug.LogError("TmpFontHydrator: could not build a font asset for " + id.FileName, this);
                        return;
                    }
                    source = _ownedFont;
                }
            }

            // never touch a baked asset: the text gets a runtime copy whose material is its own, so the
            // asset on disk stays metrics-only and an Editor save can never bake the atlas into it
            var runtime = Instantiate(source);
            runtime.name = source.name + " (runtime)";
            if (source.material != null) runtime.material = new Material(source.material);
            TmpFontBuilder.AssignAtlas(runtime, atlas);
            _text.font = runtime;

            // the string is set once the font is in place, so TMP parses it against real metrics
            _text.text = text;

            _text.SetAllDirty();
            _text.ForceMeshUpdate();
            // an Editor-authored reload has no player loop behind it, so the rebuild is forced here; a
            // player rebuilds the canvas every frame and does not care
            if (!Application.isPlaying) Canvas.ForceUpdateCanvases();
            Debug.Log("TmpFontHydrator: " + id.FileName + " -> " + atlas.width + "x" + atlas.height +
                      " atlas on " + runtime.name, this);
        }

        async Task<string> ReadStringAsync()
        {
            ContentId id;
            if (!ContentId.TryParse(stringTableId, out id) || !ContentRuntime.Ready) return text;

            var bytes = await ContentRuntime.Store.ReadAsync(id);
            if (!bytes.Ok)
            {
                LastProblem = bytes.Problem;
                Debug.LogWarning("TmpFontHydrator: " + bytes.Problem + " on " + name, this);
                return text;
            }

            var parsed = StringTableFile.Parse(bytes.Value, id.FileName);
            if (!parsed.Ok)
            {
                LastProblem = parsed.Problem;
                Debug.LogWarning("TmpFontHydrator: " + parsed.Problem + " on " + name, this);
                return text;
            }

            string found = parsed.Value.Get(stringKey);
            if (found == null)
            {
                LastProblem = new ContentProblem(ContentError.MissingEntry,
                    "the string table has no tag \"" + stringKey + "\"", id.FileName);
                Debug.LogWarning("TmpFontHydrator: " + LastProblem + " on " + name, this);
                return text;
            }
            return found;
        }
    }
}
