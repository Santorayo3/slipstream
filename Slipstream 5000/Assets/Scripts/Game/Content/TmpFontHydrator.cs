// The text of a Canvas screen (docs/unity-plan.md step 2, docs/asset-pipeline.md section 6).
//
// In the Editor there is nothing to do about the font: the baked TMP font asset is a *complete* asset -
// glyph table, atlas and material - so it is assigned to the TMP_Text like any other font, previews in
// the scene view and obeys every TMP setting.  This component then only fills in the string when it
// comes from a localised `.ST` table.
//
// In a player there is no baked asset at all: the strip removes it with the same folder rule it applies
// to meshes and sprites, so `TMP_Text.font` arrives null and this component rebuilds the font from the
// user's `.FNT` through `TmpFontBuilder` - the same call the bake makes, so the two cannot drift.
using System;
using System.Threading.Tasks;
using Slipstream.Content;
using TMPro;
using UnityEngine;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/TMP text hydrator")]
    [RequireComponent(typeof(TMP_Text))]
    public sealed class TmpFontHydrator : MonoBehaviour
    {
        [Tooltip("The .FNT entry to rebuild the font from when the scene has none, e.g. \"menufont.fnt\".")]
        [SerializeField] string fontId = "";

        [Tooltip("Palette for a font whose glyphs are palette indices: a .PAL, or a .SPR carrying one. " +
                 "Empty falls back to FontPaletteTable, then to white ink.")]
        [SerializeField] string paletteId = "";

        [Tooltip("The text to draw; ignored when a string table id and key are set.")]
        [TextArea] [SerializeField] string text = "";

        [Tooltip("Optional .ST entry to read the text from, e.g. \"mainmenu.st0\".")]
        [SerializeField] string stringTableId = "";

        [Tooltip("The tag inside the string table, e.g. \"OPT1\".")]
        [SerializeField] string stringKey = "";

        [Tooltip("Rebuild the font from the entry even when the scene has a baked one, i.e. the shipping path.")]
        [SerializeField] bool runtimePath;

        [Tooltip("Draw the glyph mask as one colour (the text's tint) - the variant blitter's solid ink, " +
                 "e.g. the vehicle screen's title and its three slot labels.")]
        [SerializeField] bool solidInk;

        TMP_Text _text;
        TMP_FontAsset _builtFont;
        Texture2D _builtAtlas;

        public string FontId => fontId;
        public string Text => text;

        /// <summary>Forces the shipping path in the Editor - used by the tests and for a quick check.</summary>
        public bool ForceRuntimePath
        {
            get => runtimePath;
            set => runtimePath = value;
        }

        /// <summary>
        /// One-colour glyphs: the blitter's variant path (FUN_00032b94) fills the mask with a single ink
        /// index instead of the font's own, so the atlas must stay white and the label's tint be the ink.
        /// </summary>
        public bool SolidInk
        {
            get => solidInk;
            set => solidInk = value;
        }

        public ContentProblem LastProblem { get; private set; }

        /// <summary>What the last load saw - for probes and the tests.</summary>
        public string LastOutcome { get; private set; }

        public void Configure(string font, string body)
        {
            fontId = font ?? "";
            text = body ?? "";
        }

        /// <summary>For a font whose glyphs are palette indices: the .PAL (.SPR) they resolve through.</summary>
        public void ConfigurePalette(string palette)
        {
            paletteId = palette ?? "";
        }

        public void ConfigureStringTable(string tableId, string key)
        {
            stringTableId = tableId ?? "";
            stringKey = key ?? "";
        }

        void OnEnable()
        {
            var loading = LoadAsync();
        }

        void OnDisable()
        {
            if (_text != null && _builtFont != null && _text.font == _builtFont) _text.font = null;
            if (_builtFont != null)
            {
                if (_builtFont.material != null) Destroy(_builtFont.material);
                Destroy(_builtFont);
                _builtFont = null;
            }
            if (_builtAtlas != null)
            {
                Destroy(_builtAtlas);
                _builtAtlas = null;
            }
        }

        /// <summary>Re-reads the string and, when it owns the font, rebuilds it.</summary>
        public void Reload()
        {
            var loading = LoadAsync();
        }

        /// <summary>The whole job, awaitable so a test can drive it without a frame.</summary>
        public async Task LoadAsync()
        {
            try
            {
                await LoadCoreAsync();
            }
            catch (System.Exception error)
            {
                // OnEnable starts this without awaiting, so an exception would otherwise vanish
                Debug.LogError("TmpFontHydrator: " + name + " failed: " + error, this);
            }
        }

        async Task LoadCoreAsync()
        {
            if (_text == null) _text = GetComponent<TMP_Text>();
            if (_text == null)
            {
                Debug.LogError("TmpFontHydrator: " + name + " has no TMP_Text", this);
                return;
            }

            if (!string.IsNullOrEmpty(stringTableId) && !string.IsNullOrEmpty(stringKey))
                text = await ReadStringAsync();
            LastOutcome = "tag=" + stringTableId + "/" + stringKey + " ready=" + ContentRuntime.Ready +
                          " text='" + text + "' font=" + (_text.font == null ? "null" : _text.font.name);

            // the shipping path: the strip removed the font, and TMP then substitutes its own default - so
            // "no baked font" is "null or TMP_Settings.defaultFontAsset", never just null
            if (runtimePath || HasNoBakedFont(_text))
            {
                if (!await BuildFontAsync()) return;
            }

            // the hydrator owns only the string it was given: a label built in code sets its own text
            // after its hydrator started, and an empty body must not wipe that
            if (!string.IsNullOrEmpty(text)) _text.text = text;
            _text.ForceMeshUpdate();            // an Editor-authored reload has no player loop behind it, so the rebuild is forced here; a
            // player rebuilds the canvas every frame and does not care
            if (!Application.isPlaying) Canvas.ForceUpdateCanvases();
        }

        static bool HasNoBakedFont(TMP_Text text)
        {
            var font = text.font;
            if (font == null) return true;
            // TMP points a text with no font at its project default; that is the stripped-player state
            var fallback = TMP_Settings.defaultFontAsset;
            return fallback != null && font == fallback;
        }

        async Task<bool> BuildFontAsync()
        {            ContentId id;
            if (!ContentId.TryParse(fontId, out id))
            {
                Debug.LogError("TmpFontHydrator: '" + fontId + "' is not a content id on " + name, this);
                return false;
            }

            if (!ContentRuntime.Ready && !ContentPreview.EnsureStarted(null))
            {
                Debug.LogWarning("TmpFontHydrator: no content source, so " + id.FileName +
                                 " cannot be built on " + name, this);
                return false;
            }

            var bytes = await ContentRuntime.Store.ReadAsync(id);
            if (!bytes.Ok)
            {
                LastProblem = bytes.Problem;
                Debug.LogError("TmpFontHydrator: " + bytes.Problem + " on " + name, this);
                return false;
            }

            var parsed = FontFile.Parse(bytes.Value, id.FileName);
            if (!parsed.Ok)
            {
                LastProblem = parsed.Problem;
                Debug.LogError("TmpFontHydrator: " + parsed.Problem + " on " + name, this);
                return false;
            }

            var font = TmpFontBuilder.BuildComplete(parsed.Value, await ReadFontPaletteAsync(id), id.FileName,
                                                    out var atlas);
            if (font == null)
            {
                Debug.LogError("TmpFontHydrator: could not build a font asset for " + id.FileName, this);
                return false;
            }

            _text.font = font;
            _builtFont = font;
            _builtAtlas = atlas;
            Debug.Log("TmpFontHydrator: " + id.FileName + " -> " + atlas.width + "x" + atlas.height +
                      " atlas on " + font.name, this);
            return true;
        }

        /// <summary>
        /// The palette the bake resolved this font through, so the rebuilt atlas has the same colours:
        /// <see cref="paletteId"/> when the scene sets one (the race HUD's SMALLEST text resolves
        /// through the track palette), else the screen named in <see cref="FontPaletteTable"/> - a
        /// .SPR with an embedded palette or a .PAL.  Null - ink only - when neither applies.
        /// </summary>
        async Task<PaletteFile> ReadFontPaletteAsync(ContentId fontId)
        {
            if (solidInk) return null;   // the mask is filled with the label's tint, not the font's indices

            string screen = string.IsNullOrEmpty(paletteId) ? FontPaletteTable.ScreenFor(fontId.Value) : paletteId;
            if (string.IsNullOrEmpty(screen)) return null;

            ContentId screenId;
            if (!ContentId.TryParse(screen, out screenId)) return null;

            var bytes = await ContentRuntime.Store.ReadAsync(screenId);
            if (!bytes.Ok)
            {
                Debug.LogWarning("TmpFontHydrator: no palette " + screen + " (" + bytes.Problem +
                                 ") - " + fontId.FileName + " draws as white ink", this);
                return null;
            }

            if (string.Equals(screenId.Extension, ".SPR", StringComparison.OrdinalIgnoreCase))
            {
                var parsed = SpriteFile.Parse(bytes.Value, screenId.FileName);
                if (!parsed.Ok || parsed.Value.Palette == null)
                {
                    Debug.LogWarning("TmpFontHydrator: " + screen + " carries no palette - " +
                                     fontId.FileName + " draws as white ink", this);
                    return null;
                }
                return parsed.Value.Palette;
            }

            var palette = PaletteFile.ParseTrackPalette(bytes.Value, screenId.FileName);
            if (!palette.Ok) palette = PaletteFile.Parse(bytes.Value, screenId.FileName);
            if (palette.Ok) return palette.Value;
            Debug.LogWarning("TmpFontHydrator: " + palette.Problem + " - " + fontId.FileName +
                             " draws as white ink", this);
            return null;
        }

        async Task<string> ReadStringAsync()
        {
            string idText = Localisation.ResolveTableId(stringTableId);
            ContentId id;
            if (!ContentId.TryParse(idText, out id)) return text;
            if (!ContentRuntime.Ready && !ContentPreview.EnsureStarted(null)) return text;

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
