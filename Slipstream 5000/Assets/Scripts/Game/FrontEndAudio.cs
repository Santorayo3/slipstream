// The front end's one-shot samples: the list widget's SELECT.SMP (FUN_0004adfa / FUN_0004ae8b,
// played at 0x4d16b on entry and 0x4d1eb on a confirmed row), the Software Refinery logo's
// REFINERY.SMP (FUN_00056766, 0x56ac9) and the vehicle panel's per-craft sample (table 0x45842,
// played at 0x460b3 through FUN_00011184).  The first two take the Sound Effects gate
// (FUN_00049ddf); the panel sample takes Speech (FUN_00049df0), exactly like the View voice line.
using System.Collections.Generic;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Front-end audio")]
    [DefaultExecutionOrder(110)]
    public sealed class FrontEndAudio : MonoBehaviour
    {
        public const string SelectId = "select.smp";
        public const string StudioLogoId = "refinery.smp";

        readonly Dictionary<string, AudioClip> _clips = new Dictionary<string, AudioClip>();
        readonly HashSet<string> _failed = new HashSet<string>();
        AudioSource _source;
        AudioSource _panelSample;
        AudioSource _studioSource;
        bool _studioPlayed;

        /// <summary>The last sample this component actually started (a test and diagnosis hook).</summary>
        public string LastPlayedId { get; private set; } = "";

        /// <summary>How many samples this component has started.</summary>
        public int PlayCount { get; private set; }

        /// <summary>True once the studio-logo sample has been asked for (it is a boot-time cue).</summary>
        public bool StudioLogoPlayed => _studioPlayed;

        /// <summary>True while the studio-logo sample is still playing.</summary>
        public bool StudioLogoPlaying => _studioSource != null && _studioSource.isPlaying;

        /// <summary>The list widget's entry/confirm sound, gated by General > Sound Effects.</summary>
        public void PlaySelect()
        {
            if (!ConfigurationSettings.EnsureLoaded().soundEffects) return;
            PlayOneShot(SelectId);
        }

        /// <summary>
        /// REFINERY.SMP, the Software Refinery logo screen's sample (FUN_00056766, 0x56AC9), played
        /// once when that screen opens and stopped when the screen leaves (0x56A85..0x56A94).
        /// </summary>
        public void PlayStudioLogoOnce()
        {
            if (_studioPlayed) return;
            _studioPlayed = true;
            if (!ConfigurationSettings.EnsureLoaded().soundEffects) return;
            AudioClip clip = Clip(StudioLogoId);
            if (clip == null) return;

            if (_studioSource == null)
            {
                _studioSource = NewSource("Studio logo sample");
                _studioSource.loop = false;
            }
            _studioSource.clip = clip;
            _studioSource.volume = 1f;
            _studioSource.Play();
            LastPlayedId = StudioLogoId;
            PlayCount++;
        }

        /// <summary>Stops REFINERY.SMP when the refinery screen is skipped or ends.</summary>
        public void StopStudioLogo()
        {
            if (_studioSource != null) _studioSource.Stop();
        }

        /// <summary>
        /// The vehicle panel's own sample for the selected craft (0x45842, 0x460b3), Speech-gated and
        /// at full volume; a new request stops the previous panel sample first (0x460bd).
        /// </summary>
        public void PlayVehiclePanelSample(int zone)
        {
            if (!ConfigurationSettings.EnsureLoaded().speech) return;
            AudioClip clip = Clip(VehicleView.PanelSample(zone));
            if (clip == null) return;

            if (_panelSample == null)
            {
                _panelSample = NewSource("Panel sample");
                _panelSample.loop = false;
            }
            _panelSample.Stop();
            _panelSample.clip = clip;
            _panelSample.volume = 1f;
            _panelSample.Play();
            LastPlayedId = VehicleView.PanelSample(zone);
            PlayCount++;
        }

        public void StopVehiclePanelSample()
        {
            if (_panelSample != null) _panelSample.Stop();
        }

        void PlayOneShot(string id)
        {
            AudioClip clip = Clip(id);
            if (clip == null) return;
            if (_source == null)
            {
                _source = NewSource("Front-end one-shots");
                _source.loop = false;
            }
            _source.PlayOneShot(clip, 1f);
            LastPlayedId = id;
            PlayCount++;
        }

        AudioSource NewSource(string sourceName)
        {
            var child = new GameObject(sourceName);
            child.transform.SetParent(transform, false);
            var source = child.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.dopplerLevel = 0f;
            source.bypassReverbZones = true;
            return source;
        }

        AudioClip Clip(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (_clips.TryGetValue(id, out AudioClip cached)) return cached;
            if (_failed.Contains(id)) return null;

            if (!MenuArt.TryRead(id, out byte[] bytes, out ContentProblem problem))
            {
                _failed.Add(id);
                Debug.LogWarning("FrontEndAudio: cannot read " + id + ": " + problem, this);
                return null;
            }
            var sample = SoundSample.Parse(bytes, id);
            if (!sample.Ok)
            {
                _failed.Add(id);
                Debug.LogWarning("FrontEndAudio: " + id + ": " + sample.Problem, this);
                return null;
            }
            AudioClip clip = SoundClip.Build(sample.Value, id);
            if (clip == null)
            {
                _failed.Add(id);
                return null;
            }
            _clips[id] = clip;
            return clip;
        }
    }
}
