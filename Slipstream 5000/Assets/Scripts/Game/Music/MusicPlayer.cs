// The original's music, played from the user's own files.
//
// The seven .HMP entries in the CD archive are HMI sequences of General MIDI events
// (docs/formats/hmp.md).  The port reads the entry out of the content store, converts it to a
// Standard MIDI File in memory (HmpFile.ToStandardMidi - CC110/CC111 kept as the loop controllers
// the original driver reads) and renders it with MeltySynth, a GM SoundFont synthesizer, so the
// soundtrack plays on whatever bank the player's build carries instead of the OPL2 chip's FM
// voices.  The compositions are still the original's and stay in the user's archive; only the
// SoundFont (MuseScore_General.sf2, MIT) is shipped, in StreamingAssets/Music.
//
// The loop rule is the driver's, measured on the translation: a CC111 (loop end) jumps back to
// the CC110 (loop start) before it and repeats for as long as the sequence plays - CC110's value
// 255 is the infinite count the HMI branch table carries.  That is MeltySynth's
// MidiFileLoopType.IncredibleMachine with Play(loop: true).  The branch table's other records
// (the CC109 loop counts and the CC113/CC114 callbacks) are not reproduced: the game never
// registered a callback, and the driver went round the loop endlessly (docs/formats/hmp.md).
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
        MidiFileSequencer _sequencer;
        AudioClip _clip;
        AudioSource _source;
        float[] _left;
        float[] _right;
        bool _playing;

        string _wanted;
        bool _wantedLoop = true;
        Task<Engine> _load;
        string _loadError;

        sealed class Engine
        {
            public Synthesizer Synthesizer;
        }

        /// <summary>
        /// Plays the sequence named by a content id ("intro.hmp", "ingame2.hmp", ...).  The
        /// SoundFont is loaded on first use, so a scene with no music pays nothing.
        /// </summary>
        public void Play(string hmpId, bool loop = true)
        {
            _wanted = hmpId;
            _wantedLoop = loop;

            if (_sequencer != null) { ApplyWanted(); return; }
            EnsureLoaded();
        }

        /// <summary>Stops whatever plays, and forgets what was asked for.</summary>
        public void Stop()
        {
            _wanted = null;
            lock (_gate)
            {
                _playing = false;
                _sequencer?.Stop();
            }
            if (_source != null && _source.isPlaying) _source.Stop();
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
            _sequencer = new MidiFileSequencer(engine.Synthesizer);
            EnsureAudio();
            if (_wanted != null) ApplyWanted();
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
            _source.volume = 1f;
            _source.clip = _clip;
            _source.outputAudioMixerGroup = musicGroup;
        }

        void ApplyWanted()
        {
            string id = _wanted;
            if (string.IsNullOrEmpty(id)) { Stop(); return; }

            MidiFile midi = BuildMidi(id);
            if (midi == null) { Stop(); return; }

            lock (_gate)
            {
                _sequencer.Play(midi, _wantedLoop);
                _playing = true;
            }

            if (_source != null && !_source.isPlaying) _source.Play();
            Status = "playing " + id + (_wantedLoop ? " (loop)" : "");
        }

        /// <summary>The .HMP entry as a MeltySynth MIDI file with the HMI loop controllers kept.</summary>
        MidiFile BuildMidi(string id)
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
                byte[] smf = parsed.Value.ToStandardMidi(true);
                return new MidiFile(new MemoryStream(smf), MidiFileLoopType.IncredibleMachine);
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
                if (!_playing || _sequencer == null)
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

                _sequencer.Render(_left.AsSpan(0, frames), _right.AsSpan(0, frames));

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
