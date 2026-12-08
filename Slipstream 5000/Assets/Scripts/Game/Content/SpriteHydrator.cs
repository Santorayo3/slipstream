// The first sprite hydrator (docs/formats/spr.md, docs/asset-pipeline.md section 6): a .SPR entry
// shown as a uGUI Image/Sprite, a RawImage texture or a SpriteRenderer sprite.
//
// In the Editor the baked Sprite is already assigned and the component does nothing; in the player
// the build strip has nulled it and the same component rebuilds the Sprite from the user's archive.
using System;
using Slipstream.Content;
using UnityEngine;
using UnityEngine.UI;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Sprite hydrator")]
    public sealed class SpriteHydrator : ContentHydrator
    {
        [Tooltip("The .SPR entry to show, e.g. \"gremlogo.spr\".")]
        [SerializeField] string spriteId = "";

        [Tooltip("Palette for sprites without one of their own: a .PAL, or a .SPR whose embedded palette to use. Empty leaves them black.")]
        [SerializeField] string paletteId = "";

        [Tooltip("Rehydrate from the archive even when a baked texture is present, i.e. the shipping path.")]
        [SerializeField] bool runtimePath;

        public Texture2D BuiltTexture { get; private set; }
        public Sprite BuiltSprite { get; private set; }
        public ContentProblem LastProblem { get; private set; }

        /// <summary>Forces the shipping path in the Editor - used by AssetPipelineTests and the viewer.</summary>
        public bool ForceRuntimePath
        {
            get => runtimePath;
            set => runtimePath = value;
        }

        void Reset()
        {
            SetAssetId(spriteId);
        }

        protected override void OnEnable()
        {
#if UNITY_EDITOR
            if (!runtimePath && HasBakedPresentation()) return;
#endif
            ContentPreview.EnsureStarted(null);
            base.OnEnable();
        }

        bool HasBakedPresentation()
        {
            var image = GetComponent<Image>();
            if (image != null && image.sprite != null) return true;
            var raw = GetComponent<RawImage>();
            if (raw != null && raw.texture != null) return true;
            var renderer = GetComponent<SpriteRenderer>();
            return renderer != null && renderer.sprite != null;
        }

        /// <summary>The ids, for the Editor script and the tests.</summary>
        public void Configure(string sprite, string palette = "")
        {
            spriteId = sprite;
            paletteId = palette ?? "";
            SetAssetId(sprite);
        }

        protected override void OnContent(ContentId id, byte[] bytes)
        {
            var parsed = SpriteFile.Parse(bytes, id.FileName);
            if (!parsed.Ok)
            {
                LastProblem = parsed.Problem;
                Debug.LogError("SpriteHydrator: " + parsed.Problem + " on " + name, this);
                return;
            }

            var sprite = parsed.Value;
            string paletteSource = string.IsNullOrEmpty(paletteId) ? SpritePaletteTable.SourceFor(id) : paletteId;
            PaletteFile palette = ReadPalette(paletteSource);
            if (palette == null && sprite.Palette == null)
                palette = ReadPalette(SpritePaletteTable.DefaultPalette);
            var texture = SpriteTexture.Build(sprite, palette, id.FileName);
            BuiltTexture = texture;

            var uiImage = GetComponent<Image>();
            if (uiImage != null)
            {
                BuiltSprite = SpriteTexture.ToSprite(texture, id.FileName);
                uiImage.sprite = BuiltSprite;
                Debug.Log("SpriteHydrator: " + id.FileName + " -> " + sprite.Width + "x" + sprite.Height +
                          " Image sprite (" + (sprite.Palette != null ? "own palette" : "fallback palette") + ")",
                          this);
                return;
            }

            var raw = GetComponent<RawImage>();
            if (raw != null)
            {
                raw.texture = texture;
                Debug.Log("SpriteHydrator: " + id.FileName + " -> " + sprite.Width + "x" + sprite.Height +
                          " RawImage texture (" + (sprite.Palette != null ? "own palette" : "fallback palette") + ")",
                          this);
                return;
            }

            var renderer = GetComponent<SpriteRenderer>();
            if (renderer != null)
            {
                BuiltSprite = SpriteTexture.ToSprite(texture, id.FileName);
                renderer.sprite = BuiltSprite;
                Debug.Log("SpriteHydrator: " + id.FileName + " -> " + sprite.Width + "x" + sprite.Height +
                          " SpriteRenderer sprite", this);
                return;
            }

            Debug.LogError("SpriteHydrator: " + name + " has no Image, RawImage or SpriteRenderer", this);
        }

        PaletteFile ReadPalette(string source)
        {
            ContentId id;
            if (string.IsNullOrEmpty(source) || !ContentId.TryParse(source, out id)) return null;
            if (!ContentRuntime.Ready) return null;

            byte[] bytes;
            ContentProblem problem;
            if (!ContentRuntime.Store.TryRead(id, out bytes, out problem))
            {
                LastProblem = problem;
                return null;
            }

            if (string.Equals(id.Extension, ".SPR", StringComparison.OrdinalIgnoreCase))
            {
                var sprite = SpriteFile.Parse(bytes, id.FileName);
                if (!sprite.Ok || sprite.Value.Palette == null)
                {
                    if (!sprite.Ok) LastProblem = sprite.Problem;
                    Debug.LogWarning("SpriteHydrator: " + id.FileName + " carries no embedded palette", this);
                    return null;
                }
                return sprite.Value.Palette;
            }

            var parsed = PaletteFile.ParseTrackPalette(bytes, id.FileName);
            if (!parsed.Ok) parsed = PaletteFile.Parse(bytes, id.FileName);
            if (!parsed.Ok)
            {
                LastProblem = parsed.Problem;
                Debug.LogWarning("SpriteHydrator: " + parsed.Problem + " on " + name, this);
                return null;
            }
            return parsed.Value;
        }
    }
}
