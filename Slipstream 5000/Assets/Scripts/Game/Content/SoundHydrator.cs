// The .SMP hydrator (docs/formats/smp.md, docs/asset-pipeline.md section 6): a sound entry played
// by an AudioSource.
//
// In the Editor the baked AudioClip is already assigned and the component does nothing; in the
// player the build strip has nulled it and this rebuilds the clip from the user's archive through
// the same SoundClip.Build the bake uses.
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Sound hydrator")]
    [RequireComponent(typeof(AudioSource))]
    public sealed class SoundHydrator : ContentHydrator
    {
        [Tooltip("The .SMP entry to play, e.g. \"engstart.smp\".")]
        [SerializeField] string soundId = "";

        [Tooltip("Rehydrate from the archive even when a baked clip is present, i.e. the shipping path.")]
        [SerializeField] bool runtimePath;

        [Tooltip("Play on enable once the clip exists.")]
        [SerializeField] bool playOnEnable;

        public AudioClip BuiltClip { get; private set; }
        public ContentProblem LastProblem { get; private set; }

        /// <summary>Forces the shipping path in the Editor - used by AssetPipelineTests and the viewer.</summary>
        public bool ForceRuntimePath
        {
            get => runtimePath;
            set => runtimePath = value;
        }

        void Reset()
        {
            SetAssetId(soundId);
        }

        protected override void OnEnable()
        {
#if UNITY_EDITOR
            if (!runtimePath && HasBakedClip()) return;
#endif
            ContentPreview.EnsureStarted(null);
            base.OnEnable();
        }

        bool HasBakedClip()
        {
            var source = GetComponent<AudioSource>();
            return source != null && source.clip != null;
        }

        /// <summary>The id, for the Editor script and the tests.</summary>
        public void Configure(string sound)
        {
            soundId = sound ?? "";
            SetAssetId(soundId);
        }

        protected override void OnContent(ContentId id, byte[] bytes)
        {
            var parsed = SoundSample.Parse(bytes, id.FileName);
            if (!parsed.Ok)
            {
                LastProblem = parsed.Problem;
                Debug.LogError("SoundHydrator: " + parsed.Problem + " on " + name, this);
                return;
            }

            var clip = SoundClip.Build(parsed.Value, id.FileName);
            if (clip == null)
            {
                LastProblem = new ContentProblem(ContentError.BadFormat, "the entry produced no clip", id.Value);
                Debug.LogError("SoundHydrator: " + LastProblem + " on " + name, this);
                return;
            }

            BuiltClip = clip;
            var source = GetComponent<AudioSource>();
            if (source != null)
            {
                source.clip = clip;
                if (playOnEnable) source.Play();
            }
            Debug.Log("SoundHydrator: " + id.FileName + " -> " + parsed.Value.Length + " samples, " +
                      parsed.Value.Duration.ToString("0.###") + " s at " + SoundSample.GameSampleRate + " Hz", this);
        }
    }
}
