// The original's music, played from the user's own files.
//
// The seven .HMP entries in the CD archive are HMI sequences of General MIDI events
// (docs/formats/hmp.md).  The port reads the entry out of the content store, plays it with
// HmiSequencer - a transcription of the original driver's song handler: HMI waits, the branch
// table's loop counts and branch jumps, the game's controller 119 trigger - and renders what it
// emits with MeltySynth, a GM SoundFont synthesizer, so the soundtrack plays on whatever bank the
// player's build carries instead of the OPL2 chip's FM voices.  The compositions are still the
// original's and stay in the user's archive; only the SoundFont (MuseScore_General.sf2, MIT) is
// shipped, in StreamingAssets/Music.
//
// The front end's eight themes are sections of INTRO.HMP, not separate files: the vehicle panel
// names its craft's branch id (VehicleThemes, table 0x55F24) with SetTheme, the driver holds it
// until the next controller 119 trigger and then jumps every track to the branch record of that
// id.  ClearTheme is the same call with the default id (0x3F).
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using MeltySynth;
using Slipstream.Content;
using UnityEngine;
using UnityEngine.Audio;

namespace Slipstream.Game
{
    /// <summary>
    /// Plays an original HMI sequence (.HMP) through MeltySynth and a General MIDI SoundFont,
    /// routed into the mixer's Music group.  Lives on the persistent game bootstrap object.
    /// </summary>
    [AddComponentMenu("Slipstream/Music player")]
    [DefaultExecutionOrder(110)]
    public sealed class MusicPlayer : MonoBehaviour
    {
        /// <summary>The SoundFont file, under StreamingAssets.</summary>
        public const string SoundFontFolder = "Music";
        public const string SoundFontFile = "MuseScore_General.sf2";

        /// <summary>MeltySynth's render block (samples per voice update).</summary>
        const int BlockSize = 64;

        /// <summary>The music volume words `0x49e24` writes: 0 Off, 0x3f Quiet, 0x7f Normal.</summary>
        public const int QuietVolumeWord = 0x3F;

        public const int NormalVolumeWord = 0x7F;

        /// <summary>The normalized Music volume for level 0 Off, 1 Quiet, 2 Normal.</summary>
        public static float VolumeFor(int musicLevel) =>
            musicLevel <= 0 ? 0f
            : musicLevel == 1 ? QuietVolumeWord / (float)NormalVolumeWord
            : 1f;

        /// <summary>The streaming clip's nominal length in seconds; the callback ignores it.</summary>
        const int ClipSeconds = 2;

        [Tooltip("The Music group of Assets/Audio/MainMixer; empty plays straight into the master.")]
        [SerializeField] AudioMixerGroup musicGroup;

        public AudioMixerGroup MusicGroup
        {
            get => musicGroup;
            set
            {
                musicGroup = value;
                if (_source != null) _source.outputAudioMixerGroup = value;
            }
        }

        /// <summary>The last line logged (what is playing, or why it is not).</summary>
        public string Status { get; private set; } = "";

        /// <summary>True once the SoundFont is loaded and the synthesizer can play.</summary>
        public bool Ready => _sequencer != null;

        readonly object _gate = new object();
        HmiSequencer _sequencer;
        Synthesizer _synth;
        AudioClip _clip;
        AudioSource _source;
        float[] _left;
        float[] _right;
        bool _playing;

        string _wanted;
        int _pendingTheme = -1;
        Task<Engine> _load;
        string _loadError;

        sealed class Engine
        {
            public Synthesizer Synthesizer;
        }

        void OnEnable()
        {
            ConfigurationSettings.Changed += OnConfigurationChanged;
        }

        void OnDisable()
        {
            ConfigurationSettings.Changed -= OnConfigurationChanged;
        }

        void OnConfigurationChanged()
        {
            int level = ConfigurationSettings.EnsureLoaded().music;
            if (level <= 0)
            {
                SilenceOutput();
                Status = "music: off";
                return;
            }

            ApplyVolume(level);
            if (_sequencer == null)
            {
                if (!string.IsNullOrEmpty(_wanted)) EnsureLoaded();
                return;
            }
            if (!string.IsNullOrEmpty(_wanted) && (!_playing || _source == null || !_source.isPlaying))
                ApplyWanted();
        }

        void ApplyVolume(int musicLevel)
        {
            if (_source != null) _source.volume = VolumeFor(musicLevel);
        }

        void SilenceOutput()
        {
            lock (_gate)
            {
                _playing = false;
                _sequencer?.Stop();
            }
            if (_source != null && _source.isPlaying) _source.Stop();
        }

        /// <summary>
        /// Plays the sequence named by a content id ("intro.hmp", "ingame2.hmp", ...).  The
        /// SoundFont is loaded on first use, so a scene with no music pays nothing.  Music Off
        /// (`FUN_00010f44` returns before starting) keeps the request but starts nothing.
        /// </summary>
        public void Play(string hmpId)
        {
            _wanted = hmpId;
            _pendingTheme = -1;

            if (ConfigurationSettings.EnsureLoaded().music <= 0)
            {
                SilenceOutput();
                return;
            }
            if (_sequencer != null) { ApplyWanted(); return; }
            EnsureLoaded();
        }

        /// <summary>
        /// Names the HMI branch the sequence should jump to at its next controller 119 trigger
        /// (the original's FUN_00055EFC: the vehicle panel's theme select).
        /// </summary>
        public void SetTheme(int branchId)
        {
            lock (_gate) { _pendingTheme = branchId; }
        }

        /// <summary>The default theme: the branch id 0x55EFC passes when the panel closes (0x3F).</summary>
        public void ClearTheme() => SetTheme(VehicleThemes.Default);

        /// <summary>Stops whatever plays, and forgets what was asked for.</summary>
        public void Stop()
        {
            _wanted = null;
            _pendingTheme = -1;
            SilenceOutput();
        }

        void EnsureLoaded()
        {
            if (_load != null) return;

            string path = Path.Combine(Application.streamingAssetsPath, SoundFontFolder, SoundFontFile);
            int sampleRate = AudioSettings.outputSampleRate;
            if (sampleRate < 16000) sampleRate = 44100;
            _load = Task.Run(() => Load(path, sampleRate));
        }

        static Engine Load(string path, int sampleRate)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException("the SoundFont " + path + " is missing", path);

            var settings = new SynthesizerSettings(sampleRate)
            {
                BlockSize = BlockSize,
                MaximumPolyphony = 128,
                EnableReverbAndChorus = true,
            };
            using (var stream = File.OpenRead(path))
            {
                var font = new SoundFont(stream);
                return new Engine { Synthesizer = new Synthesizer(font, settings) };
            }
        }

        void Update()
        {
            if (_load == null) return;
            if (!_load.IsCompleted) return;

            var engine = _load.IsFaulted || _load.IsCanceled ? null : _load.Result;
            if (engine == null)
            {
                _loadError = _load.Exception != null
                    ? _load.Exception.GetBaseException().Message
                    : "the SoundFont load was cancelled";
                Debug.LogError("Slipstream music: " + _loadError);
                Status = _loadError;
                _load = null;
                _wanted = null;
                return;
            }

            _load = null;
            _synth = engine.Synthesizer;
            _sequencer = new HmiSequencer(_synth.SampleRate);
            _sequencer.MidiOut = OnMidiOut;
            _sequencer.Trigger = OnTrigger;
            EnsureAudio();
            if (_wanted != null) ApplyWanted();
        }

        void OnMidiOut(int channel, int command, int data1, int data2)
        {
            _synth.ProcessMidiMessage(channel, command, data1, data2);
        }

        /// <summary>
        /// The driver's trigger callback (0x10F08): a controller 119 value below 4 applies the
        /// pending theme - the jump every track takes to that branch record.
        /// </summary>
        void OnTrigger(int value)
        {
            if (value >= HmiSequencer.TriggerValueLimit) return;
            int id = _pendingTheme;
            if (id < 0) return;
            _pendingTheme = -1;
            _sequencer.JumpToBranch(id);
        }

        void EnsureAudio()
        {
            if (_clip != null) return;
            int sampleRate = AudioSettings.outputSampleRate;
            if (sampleRate < 16000) sampleRate = 44100;

            _clip = AudioClip.Create("Slipstream music", sampleRate * ClipSeconds, 2, sampleRate, true, OnAudioRead);
            _source = GetComponent<AudioSource>();
            if (_source == null) _source = gameObject.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.loop = true;
            _source.spatialBlend = 0f;
            _source.volume = VolumeFor(ConfigurationSettings.EnsureLoaded().music);
            _source.clip = _clip;
            _source.outputAudioMixerGroup = musicGroup;
        }

        void ApplyWanted()
        {
            string id = _wanted;
            if (string.IsNullOrEmpty(id)) { Stop(); return; }

            int level = ConfigurationSettings.EnsureLoaded().music;
            if (level <= 0)
            {
                SilenceOutput();
                Status = "music: off";
                return;
            }

            HmpFile hmp = LoadHmp(id);
            if (hmp == null) { Stop(); return; }

            lock (_gate)
            {
                _pendingTheme = -1;
                _synth.Reset();
                _sequencer.Play(hmp);
                _playing = true;
            }

            ApplyVolume(level);
            if (_source != null && !_source.isPlaying) _source.Play();
            Status = "playing " + id;
        }

        /// <summary>The .HMP entry out of the content store.</summary>
        HmpFile LoadHmp(string id)
        {
            if (!ContentRuntime.Ready)
            {
                Status = "music: no content source";
                return null;
            }

            ContentId contentId;
            if (!ContentId.TryParse(id, out contentId))
            {
                Debug.LogError("Slipstream music: '" + id + "' is not a content id");
                Status = "music: bad id " + id;
                return null;
            }

            var read = ContentRuntime.Store.Read(contentId);
            if (read.Problem != null)
            {
                Debug.LogError("Slipstream music: " + contentId.Value + ": " + read.Problem);
                Status = "music: " + contentId.Value + " unreadable";
                return null;
            }

            var parsed = HmpFile.Parse(read.Value, contentId.FileName);
            if (parsed.Problem != null)
            {
                Debug.LogError("Slipstream music: " + contentId.Value + ": " + parsed.Problem);
                Status = "music: " + contentId.Value + " unparsed";
                return null;
            }
            if (!parsed.Value.HasGeneralMidiArrangement)
            {
                Status = "music: " + contentId.Value + " has no General MIDI tracks";
                return null;
            }

            try
            {
                return parsed.Value;
            }
            catch (Exception e)
            {
                Debug.LogError("Slipstream music: " + contentId.Value + ": " + e.Message);
                Status = "music: " + contentId.Value + " failed";
                return null;
            }
        }

        void OnAudioRead(float[] data)
        {
            lock (_gate)
            {
                if (!_playing || _sequencer == null || _synth == null)
                {
                    Array.Clear(data, 0, data.Length);
                    return;
                }

                int frames = data.Length / 2;
                if (_left == null || _left.Length < frames)
                {
                    _left = new float[frames];
                    _right = new float[frames];
                }

                _sequencer.Advance(frames);
                _synth.Render(_left.AsSpan(0, frames), _right.AsSpan(0, frames));

                for (int i = 0; i < frames; i++)
                {
                    data[i * 2] = _left[i];
                    data[i * 2 + 1] = _right[i];
                }

                if (_sequencer.EndOfSequence) _playing = false;
            }
        }

        void OnDestroy()
        {
            ConfigurationSettings.Changed -= OnConfigurationChanged;
            lock (_gate)
            {
                _playing = false;
                _sequencer = null;
            }
            if (_source != null) { _source.Stop(); _source.clip = null; }
            if (_clip != null) { Destroy(_clip); _clip = null; }
        }
    }
}
