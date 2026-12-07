// The text graphic (docs/unity-plan.md step 2, "fonts on the Canvas"): one quad per glyph, laid out with
// the .FNT's own advance and cell size, tinted by this graphic's colour.
//
// Two ways in, and they are the sprite's two ways:
//   * the Editor authors it with the baked font from Assets/Generated/Fonts/ assigned to
//     <see cref="bakedFont"/>; the build strip nulls that reference like every other baked asset;
//   * the player rebuilds the same BakedFont from the user's .FNT at enable.
// Both go through BakedFont.FromFont, so the Editor's layout and the player's cannot drift.
//
// The text may be authored directly or looked up from a .ST string table by tag, which is how the
// original builds its menus (docs/formats/st.md): one table per language, one entry per screen.
using System.Threading.Tasks;
using Slipstream.Content;
using UnityEngine;
using UnityEngine.UI;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Bitmap text")]
    public sealed class BitmapText : MaskableGraphic
    {
        [Tooltip("The .FNT entry to draw with, e.g. \"menufont.fnt\".")]
        [SerializeField] string fontId = "";

        [Tooltip("The baked font (Assets/Generated/Fonts).  Null in a player: it is rebuilt from the entry.")]
        [SerializeField] BakedFont bakedFont;

        [Tooltip("The text to draw; ignored when a string table id and key are set.")]
        [TextArea] [SerializeField] string text = "";

        [Tooltip("Optional .ST entry to read the text from, e.g. \"mainmenu.st0\".")]
        [SerializeField] string stringTableId = "";

        [Tooltip("The tag inside the string table, e.g. \"OPT1\".")]
        [SerializeField] string stringKey = "";

        [Tooltip("Source pixels per UI unit; 1 keeps the original size on a 320x200 reference canvas.")]
        [SerializeField] float scale = 1f;

        [Tooltip("Rehydrate from the archive even when a baked font is present, i.e. the shipping path.")]
        [SerializeField] bool runtimePath;

        BakedFont _owned;
        BakedFont _resolved;

        public string FontId => fontId;
        public string Text => text;
        public BakedFont Resolved => _resolved;
        public ContentProblem LastProblem { get; private set; }

        /// <summary>The baked font (the scene builder assigns it; the build strip nulls it).</summary>
        public BakedFont BakedFontAsset
        {
            get => bakedFont;
            set => bakedFont = value;
        }

        /// <summary>Forces the shipping path in the Editor - used by the parity test and the probe.</summary>
        public bool ForceRuntimePath
        {
            get => runtimePath;
            set => runtimePath = value;
        }

        /// <summary>The atlas is what the UI shader samples; without this the glyphs would be white.</summary>
        public override Texture mainTexture =>
            _resolved != null && _resolved.atlas != null ? (Texture)_resolved.atlas : base.mainTexture;

        /// <summary>Sets the id and a literal from code (the scene builder and the tests use it).</summary>
        public void Configure(string font, string body)
        {
            fontId = font ?? "";
            text = body ?? "";
            SetVerticesDirty();
            SetMaterialDirty();
        }

        /// <summary>Reads the text from a string-table tag instead of a literal (the .ST path).</summary>
        public void ConfigureStringTable(string tableId, string key)
        {
            stringTableId = tableId ?? "";
            stringKey = key ?? "";
        }

        /// <summary>Installs a decoded font directly - the path the EditMode tests take.</summary>
        public void Configure(BakedFont font, string body)
        {
            _resolved = font;
            text = body ?? "";
            SetVerticesDirty();
            SetMaterialDirty();
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            ContentPreview.EnsureStarted(null);
            var loading = LoadAsync();
        }

        protected override void OnDisable()
        {
            if (_owned != null)
            {
                if (_owned.atlas != null) Destroy(_owned.atlas);
                Destroy(_owned);
                _owned = null;
                _resolved = null;
            }
            base.OnDisable();
        }

        /// <summary>Re-reads the text and the font - after a content source is located or re-extracted.</summary>
        public void Reload()
        {
            var loading = LoadAsync();
        }

        async Task LoadAsync()
        {
            if (!string.IsNullOrEmpty(stringTableId) && !string.IsNullOrEmpty(stringKey))
            {
                text = await ReadStringAsync();
                SetVerticesDirty();
            }

            if (_resolved == null && bakedFont != null) _resolved = bakedFont;
            if (string.IsNullOrEmpty(fontId)) return;

            ContentId id;
            if (!ContentId.TryParse(fontId, out id))
            {
                Debug.LogError("BitmapText: '" + fontId + "' is not a content id on " + name, this);
                return;
            }

            // the baked font is the Editor's copy; the player has none and rebuilds it
            if (!runtimePath && _resolved != null) return;

            if (!ContentRuntime.Ready)
            {
                Debug.LogWarning("BitmapText: no content source, so " + id.FileName + " is not drawn on " + name, this);
                return;
            }

            var bytes = await ContentRuntime.Store.ReadAsync(id);
            if (!bytes.Ok)
            {
                LastProblem = bytes.Problem;
                Debug.LogError("BitmapText: " + bytes.Problem + " on " + name, this);
                return;
            }

            ContentProblem problem;
            var built = BakedFont.FromBytes(bytes.Value, id.FileName, out problem);
            if (built == null)
            {
                LastProblem = problem;
                Debug.LogError("BitmapText: " + problem + " on " + name, this);
                return;
            }

            _owned = built;
            _resolved = built;
            Debug.Log("BitmapText: " + id.FileName + " -> " + built.Width + "x" + built.Height + " atlas (" +
                      built.glyphCount + " glyphs)", this);
            SetVerticesDirty();
            SetMaterialDirty();
        }

        async Task<string> ReadStringAsync()
        {
            ContentId id;
            if (!ContentId.TryParse(stringTableId, out id) || !ContentRuntime.Ready) return text;

            var bytes = await ContentRuntime.Store.ReadAsync(id);
            if (!bytes.Ok)
            {
                LastProblem = bytes.Problem;
                Debug.LogWarning("BitmapText: " + bytes.Problem + " on " + name, this);
                return text;
            }

            var parsed = StringTableFile.Parse(bytes.Value, id.FileName);
            if (!parsed.Ok)
            {
                LastProblem = parsed.Problem;
                Debug.LogWarning("BitmapText: " + parsed.Problem + " on " + name, this);
                return text;
            }

            string found = parsed.Value.Get(stringKey);
            if (found == null)
            {
                LastProblem = new ContentProblem(ContentError.MissingEntry,
                    "the string table has no tag \"" + stringKey + "\"", id.FileName);
                Debug.LogWarning("BitmapText: " + LastProblem + " on " + name, this);
                return text;
            }
            return found;
        }

        /// <summary>Builds the mesh; separate from the callback so a test can call it with no canvas.</summary>
        public void Populate(VertexHelper vh)
        {
            vh.Clear();
            if (_resolved == null || string.IsNullOrEmpty(text)) return;

            Rect area = rectTransform.rect;
            float cellWidth = _resolved.cellWidth * scale;
            float lineHeight = _resolved.cellHeight * scale;

            var vertex = UIVertex.simpleVert;
            vertex.color = color;

            float penX = area.xMin;
            float top = area.yMax;

            foreach (char c in text)
            {
                if (c == '\n')
                {
                    penX = area.xMin;
                    top -= lineHeight;
                    continue;
                }
                if (!_resolved.Contains(c)) continue;

                Rect uv = _resolved.Uv(c);
                var bl = new Vector2(penX, top - lineHeight);
                var tl = new Vector2(penX, top);
                var tr = new Vector2(penX + cellWidth, top);
                var br = new Vector2(penX + cellWidth, top - lineHeight);

                int at = vh.currentVertCount;
                vertex.position = tl; vertex.uv0 = new Vector2(uv.xMin, uv.yMax); vh.AddVert(vertex);
                vertex.position = tr; vertex.uv0 = new Vector2(uv.xMax, uv.yMax); vh.AddVert(vertex);
                vertex.position = br; vertex.uv0 = new Vector2(uv.xMax, uv.yMin); vh.AddVert(vertex);
                vertex.position = bl; vertex.uv0 = new Vector2(uv.xMin, uv.yMin); vh.AddVert(vertex);
                vh.AddTriangle(at, at + 1, at + 2);
                vh.AddTriangle(at, at + 2, at + 3);

                penX += _resolved.Advance(c) * scale;
            }
        }

        protected override void OnPopulateMesh(VertexHelper vh) => Populate(vh);
    }
}
