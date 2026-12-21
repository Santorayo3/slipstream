// The race's sound, presented from the original's own voice table (docs/race-screen.md section 15).
//
// Nothing here decides *when* a sound is wanted: the program running in the machine decides that and
// writes its decision into its own bookkeeping, and this component reads that bookkeeping and plays
// it.  The sound module is `FUN_00010aa4` (install), `FUN_0004b298` (load the 24-entry bank) and the
// bodies between 0x4b290 and 0x4b9bd (per-frame update, play, engine, stop).  The words it keeps are
// the ones read here:
//
//   0x4aeb8  byte   the bank is installed (`FUN_0004b290`)
//   0x4aeb9  byte   sound enabled - `FUN_0004b298` sets it once the bank loaded, `FUN_0004b4db`
//                   tests it before playing anything
//   0x4aeba  dword  the engine loops are wanted (`FUN_0004b4d0`, the race loop's start)
//   0x4aebe  names  24 NUL-terminated `.SMP` names.  `FUN_0004b298` loads them in this order; slots
//                   12 and 18 hold "????.SMP" and are patched per track from the code table at
//                   0x4b38f / 0x4b3b7 (`EM0n`/`EFnn`), so the two per-track engine samples are
//                   "EF06.SMP"/"EF07.SMP" on Arizona, for instance.
//   0x4b0f0  20 x 0x14   the one-shot voices: +0 sound id, +4 mode, +6 object handle, +8/+c/+10
//                   position when the mode is 2 (`FUN_0004b92a` stores them, `FUN_0004b4db` plays)
//   0x4b0c4  2 x 0x16    the engine loops: +0 object handle, +2 gear, +4 last update (ms),
//                   +8 the speed the pitch comes from, +0xc is written from the caller's leftover
//                   ECX and never read.  +0x10 is the per-frame "touched" counter: FUN_0004b86d
//                   increments it for the craft being updated and FUN_0004b498 clears it after the
//                   play pass; the play pass stops a driver handle and clears +0 when +0 is set and
//                   +0x10 is zero.  +0x12 is the driver's handle (0 = not running)
//                   (`FUN_0004b86d` writes it).
//   0x4b644  listener: +0 mode (1 in a race), +4/+8/+c a position 16.16, +0x10/+0x12 the two
//                   listener objects.  In a race the *objects* are the listener: `FUN_0004b4db`
//                   resolves object 1's record position and ignores the stored point (0x4b5e6),
//                   and a voice on either object is played at full volume (0x4b5c1) - that is the
//                   player's own blaster, hull hits and scrapes.
//   0x4b7c4  the id table, 1-based, pointing into the two pointer arrays below.  Its element for id
//                   `n` is `0x4b7c4 + 4*n`, and the value is `0x4b004 + 4*slot` (and the matching
//                   `0x4b064 + 4*slot` for the length) - so id 1 is slot 5, CRASH.SMP, and id 8 is
//                   slot 13, WATERHIT.SMP, which is the "8 for water" docs/race-screen.md records.
//   0x4b004  24 dwords, the loaded samples' data pointers; 0x4b064 their lengths
//   0x7950a  the SOS play block `FUN_000110fc` / `FUN_0001120c` fill: +0 pointer, +8 length,
//                   +0x14 volume (only when +0x28 is 0x100), +0x28 the "a volume is given" flag.
//                   Four sounds never reach the voice table and are only visible here: JETPASS1
//                   (`FUN_0004b840`, half volume), the two engine-start samples (`FUN_0004b975` /
//                   `FUN_0004b99d`) and WOOSH (`FUN_0004b86d`).
//
// The distance and the volume are the original's: `FUN_00021f87` measures a 16.16 offset as
// `max + ((the other two sum) >> 2)` - not a Euclidean length - and `FUN_0004b4db` keeps a voice
// only under 0x11df0 of it, scaling 0x7fff linearly down to zero there (`FUN_0004b769`).  The card
// is mono at 11 025 Hz (docs/formats/smp.md), so there is no panning to preserve.
//
// The same module runs in the front end's track preview (FUN_00057a79): its setup asks for the
// engine loops at 0x57c6a (`FUN_0004b4d0`) and every frame takes the play pass with the preview
// craft as the listener's object (`0x57f32`: EDX = 1, SI = word[0x543dd], DI = 0), then clears the
// table (`FUN_0004b498`).  `Preview` makes this component read that machine instead of a race's
// (docs/formats/track-preview.md section 4).
//
// Presentation choices, allowed to differ (Tier B): the machine plays a voice by re-issuing its play
// call every frame it is wanted (`FUN_0004b4db` clears the table right after the pass, so a held
// sound - a scrape, a firing weapon - is registered again each frame), and each call to the SOS
// service (`FUN_00062718`) allocates the first free 32-slot driver voice and starts the sample from
// its beginning; it never looks for an already playing copy, so the machine retriggers rather than
// continues.  The port plays a voice's clip once when its id appears and repeats it only if the clip
// has finished while the id is still registered: same sounds, same moments, without the 12 Hz
// chopping.  The engine loops are played as real loops, with the pitch the machine puts in the slot.
using System;
using Slipstream.Content;
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.Audio;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Race audio")]
    [DefaultExecutionOrder(110)]        // after the session's step, with the other presentations
    public sealed class RaceAudio : MonoBehaviour
    {
        /// <summary>Sound enabled (`FUN_0004b298`'s last store).</summary>
        public const int EnabledAddress = 0x4AEB9;

        /// <summary>The engine loops are wanted (`FUN_0004b4d0`).</summary>
        public const int EngineEnabledAddress = 0x4AEBA;

        /// <summary>The 24 loaded names, NUL-terminated and packed; slots 12 and 18 are per track.</summary>
        public const int NamesAddress = 0x4AEBE;
        public const int NamesBytes = 0x114;

        /// <summary>The 20 one-shot voices, 0x14 bytes each (`FUN_0004b92a`).</summary>
        public const int VoiceAddress = 0x4B0F0;
        public const int VoiceStride = 0x14;
        public const int VoiceCount = 20;

        /// <summary>The two engine loops, 0x16 bytes each (`FUN_0004b86d`).</summary>
        public const int EngineAddress = 0x4B0C4;
        public const int EngineStride = 0x16;
        public const int EngineCount = 2;

        /// <summary>The listener block `FUN_0004b4db` fills from its arguments (0x4b4e9).</summary>
        public const int ListenerAddress = 0x4B644;

        /// <summary>`[0x26628]`: the entity pool's base, what `FUN_000271b0` adds a handle to.</summary>
        public const int PoolPointerAddress = 0x26628;

        /// <summary>The SOS play block, one request at a time (`FUN_000110fc`, `FUN_0001120c`).</summary>
        public const int PlayRequestAddress = 0x7950A;

        /// <summary>`FUN_0004b4db`'s cut-off: a voice further away than this is not played.</summary>
        public const int MaxDistance = 0x11DF0;

        /// <summary>`FUN_0004b769`'s numerator: the top of the volume scale the card is played at.</summary>
        public const int MaxVolume = 0x7FFF;

        /// <summary>FUN_00011318's engine volumes for Engine Sounds Quiet / Normal (0 = Off).</summary>
        public const int QuietEngineVolumeWord = 0x3000;

        public const int NormalEngineVolumeWord = 0x6000;

        /// <summary>The normalized engine volumes (word / 0x7fff) for level 0 Off, 1 Quiet, 2 Normal.</summary>
        public static float EngineVolumeFor(int engineLevel) =>
            engineLevel <= 0 ? 0f
            : engineLevel == 1 ? QuietEngineVolumeWord / (float)MaxVolume
            : NormalEngineVolumeWord / (float)MaxVolume;

        /// <summary>
        /// Whether an engine slot is active this frame.  `FUN_0004b4db` tests the slot's object
        /// (+0) and touched counter (+0x10): when +0 is set and +0x10 is zero it stops the driver
        /// handle and clears +0; `FUN_0004b86d` increments +0x10 and `FUN_0004b498` clears it every
        /// play pass, so +0x10 is "this craft was updated this frame".
        /// </summary>
        public static bool EngineActive(bool wanted, bool soundEffects, int engineLevel, int objectHandle,
                                        int touched) =>
            wanted && soundEffects && engineLevel > 0 && objectHandle != 0 && touched != 0;

        /// <summary>`FUN_0004b4db` starts at most four voices a frame (`EBX = 4` at 0x4b596).</summary>
        public const int VoicesPerFrame = 4;

        /// <summary>`LOW.SMP` - the sample both engine loops play (0x4b55d reads `[0x4b004]`).</summary>
        public const int EngineLoopSlot = 0;

        /// <summary>
        /// The name slot each sound id names, ids 1..16.  These are the values of the original's own
        /// id table: the dword at `0x4b7c4 + 4*id` is `0x4b004 + 4*slot`, i.e. slot 5 (CRASH.SMP) for
        /// id 1 .. slot 22 (AMBLER.SMP) for id 16.
        /// </summary>
        public static readonly int[] IdSlot =
        {
            5, 3, 4, 6, 7, 8, 11, 13, 14, 15, 16, 17, 19, 20, 21, 22,
        };

        /// <summary>
        /// The samples that are played straight to the driver and never registered as a voice, so only
        /// the play block shows them: JETPASS1 (slot 2, `FUN_0004b840`), the two per-track engine
        /// starts (slots 12 and 18, `FUN_0004b975` / `FUN_0004b99d`) and WOOSH (slot 23,
        /// `FUN_0004b86d`).
        /// </summary>
        public static readonly int[] DirectSlots = { 2, 12, 18, 23 };

        /// <summary>The mixer group every source of this scene plays into (`Assets/Audio/MainMixer`).</summary>
        [SerializeField] AudioMixerGroup soundGroup;

        [SerializeField] RaceSession session;

        [Tooltip("Log one line per sound started (which sample, at what volume).")]
        [SerializeField] bool logVoices;

        TrackPreviewView _preview;

        public RaceSession Session
        {
            get => session;
            set => session = value;
        }

        /// <summary>
        /// The preview's machine as the source of the tables, when this component plays the track
        /// preview's sounds instead of a race's: FUN_00057A79 runs the same play pass every frame
        /// (0x57F32: <c>FUN_0004B4DB(EDX = 1, SI = the preview craft, DI = 0)</c> then
        /// <c>FUN_0004B498</c>), with the preview craft as the listener's object, and its setup
        /// asked for the engine loops at 0x57C6A.
        /// </summary>
        public TrackPreviewView Preview
        {
            get => _preview;
            set
            {
                if (_preview == value) return;
                if (_preview != null && isActiveAndEnabled) _preview.FrameAdvanced -= AdvancePreview;
                _preview = value;
                if (_preview != null && isActiveAndEnabled) _preview.FrameAdvanced += AdvancePreview;
            }
        }

        public AudioMixerGroup SoundGroup
        {
            get => soundGroup;
            set
            {
                soundGroup = value;
                ApplyGroup();
            }
        }

        /// <summary>Log one line per sound started (which sample, at what volume) - a diagnosis aid.</summary>
        public bool LogVoices
        {
            get => logVoices;
            set => logVoices = value;
        }

        /// <summary>The last voice line logged (only while <see cref="LogVoices"/> is on).</summary>
        public string Status { get; private set; } = "";

        sealed class Voice
        {
            public AudioSource Source;
            public int Id;
            public int Slot = -1;
        }

        readonly Voice[] _voices = new Voice[VoiceCount];
        readonly AudioSource[] _engines = new AudioSource[EngineCount];
        readonly AudioSource[] _direct = new AudioSource[4];
        int _directNext;

        readonly byte[] _namesRaw = new byte[NamesBytes];
        readonly byte[] _namesLoaded = new byte[NamesBytes];
        string[] _names;
        readonly AudioClip[] _clips = new AudioClip[24];
        readonly bool[] _clipFailed = new bool[24];
        bool _namesValid;

        readonly byte[] _voicesRaw = new byte[VoiceCount * VoiceStride];
        readonly byte[] _soundRaw = new byte[OriginalMachine.SoundStateBytes];
        readonly byte[] _enginesRaw = new byte[EngineCount * EngineStride];
        readonly byte[] _listenerRaw = new byte[0x18];
        readonly byte[] _byteRaw = new byte[4];
        readonly byte[] _requestRaw = new byte[0x30];
        readonly byte[] _pointsRaw = new byte[0x60];
        readonly byte[] _poolPointerRaw = new byte[4];
        readonly byte[] _objectRaw = new byte[0x0C];

        int _lastRequestPointer;
        bool _started;
        bool _checkedTable;

        void Awake()
        {
            for (int i = 0; i < _voices.Length; i++)
                _voices[i] = new Voice { Source = NewSource("Voice " + (i + 1)) };
            for (int i = 0; i < _engines.Length; i++)
            {
                _engines[i] = NewSource("Engine " + (i + 1));
                _engines[i].loop = true;
                _engines[i].volume = 0f;
            }
            for (int i = 0; i < _direct.Length; i++)
                _direct[i] = NewSource("Direct " + (i + 1));
            ApplyGroup();
        }

        void OnEnable()
        {
            if (session != null) session.OriginalFrameAdvanced += Advance;
            if (_preview != null) _preview.FrameAdvanced += AdvancePreview;
        }

        void OnDisable()
        {
            if (session != null) session.OriginalFrameAdvanced -= Advance;
            if (_preview != null) _preview.FrameAdvanced -= AdvancePreview;
            Silence();
        }

        void Start()
        {
            if (session == null && _preview == null)
                Debug.LogError("RaceAudio: no RaceSession is assigned - the race's sound is not played", this);
        }

        void AdvancePreview() => Advance(_preview != null ? _preview.Machine : null);

        void Advance() => Advance(CurrentMachine);

        OriginalMachine CurrentMachine =>
            session != null ? session.Machine : _preview != null ? _preview.Machine : null;
        AudioSource NewSource(string sourceName)
        {
            var child = new GameObject(sourceName);
            child.transform.SetParent(transform, false);
            var source = child.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;        // the volume is the original's own distance scale
            source.dopplerLevel = 0f;
            source.bypassReverbZones = true;
            if (soundGroup != null) source.outputAudioMixerGroup = soundGroup;
            return source;
        }

        void ApplyGroup()
        {
            if (soundGroup == null) return;
            for (int i = 0; i < _voices.Length; i++)
                if (_voices[i]?.Source != null) _voices[i].Source.outputAudioMixerGroup = soundGroup;
            for (int i = 0; i < _engines.Length; i++)
                if (_engines[i] != null) _engines[i].outputAudioMixerGroup = soundGroup;
            for (int i = 0; i < _direct.Length; i++)
                if (_direct[i] != null) _direct[i].outputAudioMixerGroup = soundGroup;
        }

        void Silence()
        {
            for (int i = 0; i < _voices.Length; i++)
            {
                _voices[i].Id = 0;
                _voices[i].Slot = -1;
                if (_voices[i].Source != null) _voices[i].Source.Stop();
            }
            for (int i = 0; i < _engines.Length; i++)
                if (_engines[i] != null) { _engines[i].Stop(); _engines[i].volume = 0f; }
            for (int i = 0; i < _direct.Length; i++)
                if (_direct[i] != null) _direct[i].Stop();
            Status = "";
        }

        /// <summary>
        /// One original frame: the machine is parked, so its tables are the frame's.  Reads the sound
        /// module's state and makes the sources say it.  <paramref name="machine"/> is the race's or
        /// the preview's - the front end's preview runs the same sound module (0x57F41).
        /// </summary>
        void Advance(OriginalMachine machine)
        {
            if (machine == null) { if (_started) { Silence(); _started = false; } return; }

            if (!machine.Read(EnabledAddress, _listenerRaw, 1) || _listenerRaw[0] == 0)
            {
                if (_started) { Silence(); _started = false; }
                return;
            }
            if (!machine.Read(NamesAddress, _namesRaw, NamesBytes)) return;
            RefreshNames();
            _started = true;

            // The id table this component carries is the executable's; check it against the running
            // machine's own copy once, so a changed table shows up as a warning, not as wrong sounds.
            if (!_checkedTable)
            {
                _checkedTable = true;
                if (!TableMatchesMachine())
                    Debug.LogWarning("RaceAudio: the machine's sound id table (0x4b7c4) does not match " +
                                     "this component's - the sounds will be wrong", this);
            }

            // The voices come from the machine's own play pass (0x4b4db), because the table is
            // cleared right after it: the parked frame's table is always empty.  The listener block
            // is not cleared, so it is read live (the pass wrote it while it ran).
            if (machine.TrySoundState(_soundRaw))
                Buffer.BlockCopy(_soundRaw, 0, _voicesRaw, 0, _voicesRaw.Length);
            else if (!machine.Read(VoiceAddress, _voicesRaw, _voicesRaw.Length))
                return;
            if (!machine.Read(ListenerAddress, _listenerRaw, _listenerRaw.Length)) return;

            int listenerMode = I32(_listenerRaw, 0);
            int lx = I32(_listenerRaw, 4), ly = I32(_listenerRaw, 8), lz = I32(_listenerRaw, 0x0C);
            int listenerObject1 = U16(_listenerRaw, 0x10), listenerObject2 = U16(_listenerRaw, 0x12);
            int pool = Pool(machine);

            ConfigurationSettings config = ConfigurationSettings.EnsureLoaded();
            AdvanceVoices(machine, listenerMode, lx, ly, lz, listenerObject1, listenerObject2, pool,
                          config.soundEffects);
            bool engineWanted = machine.Read(EngineEnabledAddress, _byteRaw, 4) && I32(_byteRaw, 0) != 0;
            if (machine.Read(EngineAddress, _enginesRaw, _enginesRaw.Length))
                AdvanceEngines(engineWanted, config.soundEffects, config.engineSounds);

            AdvanceDirect(machine, config.soundEffects);
        }

        void AdvanceVoices(OriginalMachine machine, int listenerMode, int lx, int ly, int lz,
                           int listenerObject1, int listenerObject2, int pool, bool soundEffects)
        {
            if (!soundEffects)
            {
                for (int i = 0; i < _voices.Length; i++)
                {
                    Voice v = _voices[i];
                    v.Id = 0;
                    v.Slot = -1;
                    if (v.Source != null && v.Source.isPlaying) v.Source.Stop();
                }
                return;
            }

            int played = 0;
            var line = logVoices ? new System.Text.StringBuilder("RaceAudio:") : null;

            // In a race the listener is not a point but the player's own craft (0x4b5e6: at mode 1
            // the pass replaces the stored x/y/z with the position of object [0x4b654]).  That is
            // why the stored coordinates are leftovers in this mode.
            if (listenerMode == 1 && ObjectPosition(machine, listenerObject1, pool, out int ox, out int oy, out int oz))
            {
                lx = ox; ly = oy; lz = oz;
            }

            for (int i = 0; i < VoiceCount; i++)
            {
                Voice voice = _voices[i];
                int at = i * VoiceStride;
                int id = I32(_voicesRaw, at);
                if (id <= 0) { voice.Id = 0; continue; }

                int mode = U16(_voicesRaw, at + 4);
                int handle = U16(_voicesRaw, at + 6);
                int distance;

                if (PlaysUnattenuated(mode, handle, listenerMode, listenerObject1, listenerObject2))
                {
                    distance = 0;                    // 0x4b61e: no position is used at all
                }
                else
                {
                    int x, y, z;
                    if (mode == 2)
                    {
                        x = I32(_voicesRaw, at + 8);
                        y = I32(_voicesRaw, at + 0x0C);
                        z = I32(_voicesRaw, at + 0x10);
                    }
                    else if (!ObjectPosition(machine, handle, pool, out x, out y, out z))
                    {
                        voice.Id = 0;
                        continue;
                    }

                    distance = Distance(x - lx, y - ly, z - lz);
                }
                if (distance > MaxDistance) { voice.Id = 0; continue; }

                float volume = VolumeAt(distance);

                int slot = SlotOfId(id);
                AudioClip clip = slot >= 0 ? Clip(slot) : null;
                if (clip == null) { voice.Id = 0; continue; }

                if (played >= VoicesPerFrame) continue;   // 0x4b632: no more than four a frame
                played++;

                if (voice.Id != id || voice.Slot != slot)
                {
                    voice.Id = id;
                    voice.Slot = slot;
                    voice.Source.clip = clip;
                    voice.Source.pitch = 1f;
                    voice.Source.volume = volume;
                    voice.Source.Play();
                    if (line != null && slot < _names.Length)
                        line.Append(' ').Append(_names[slot]).Append('@').Append(volume.ToString("0.00"));
                }
                else
                {
                    voice.Source.volume = volume;
                    // The machine re-issues a held voice every frame and its SOS play call starts a
                    // fresh voice slot each time (FUN_00062718); the port keeps one sound going
                    // rather than chopping it - the Tier B choice explained in the file header.
                    if (!voice.Source.isPlaying) voice.Source.Play();
                }
            }

            if (line != null && line.Length > "RaceAudio:".Length)
            {
                Status = line.ToString();
                Debug.Log(Status, this);
            }
        }

        void AdvanceEngines(bool wanted, bool soundEffects, int engineLevel)
        {
            for (int i = 0; i < EngineCount; i++)
            {
                AudioSource source = _engines[i];
                int at = i * EngineStride;
                int handle = U16(_enginesRaw, at);
                int touched = U16(_enginesRaw, at + 0x10);
                int pitchWord = I32(_enginesRaw, at + 8);

                if (!EngineActive(wanted, soundEffects, engineLevel, handle, touched))
                {
                    if (source.isPlaying) source.Stop();
                    source.volume = 0f;
                    continue;
                }

                AudioClip clip = Clip(EngineLoopSlot);
                if (clip == null) continue;
                if (source.clip != clip) source.clip = clip;

                // 0x4b570: pitch = (the slot's speed >> 2) + 0x10000, in 16.16.
                float pitch = 1f + (pitchWord >> 2) / 65536f;
                source.pitch = Mathf.Clamp(pitch, 0.25f, 4f);
                source.volume = EngineVolumeFor(engineLevel);
                if (!source.isPlaying) source.Play();
            }
        }

        /// <summary>
        /// The three sounds that never reach the voice table: the play block carries one request at a
        /// time, so a change of its pointer is a request this frame has not seen.  A request for a
        /// voice-table sample is ignored - those are played from the table, with their positions.
        /// </summary>
        void AdvanceDirect(OriginalMachine machine, bool soundEffects)
        {
            if (!machine.Read(PlayRequestAddress, _requestRaw, _requestRaw.Length)) return;
            int pointer = I32(_requestRaw, 0);
            if (pointer == 0 || pointer == _lastRequestPointer) return;
            _lastRequestPointer = pointer;
            if (!soundEffects) return;

            int slot = SlotOfPointer(machine, pointer);
            if (slot < 0 || Array.IndexOf(DirectSlots, slot) < 0) return;

            AudioClip clip = Clip(slot);
            if (clip == null) return;

            // +0x28 = 0x100 is FUN_0001120c's "the block carries a volume"; FUN_000110fc leaves it 0.
            float volume = I32(_requestRaw, 0x28) == 0x100
                ? Mathf.Clamp01(I32(_requestRaw, 0x14) / (float)MaxVolume)
                : 1f;

            AudioSource source = _direct[_directNext];
            _directNext = (_directNext + 1) % _direct.Length;
            source.clip = clip;
            source.pitch = 1f;
            source.volume = volume;
            source.Play();
        }

        // --- the machine's tables ------------------------------------------------------------------

        /// <summary>The sample slot a play-block pointer names, or -1 when it is none of the 24.</summary>
        int SlotOfPointer(OriginalMachine machine, int pointer)
        {
            if (!machine.Read(0x4B004, _pointsRaw, _pointsRaw.Length)) return -1;
            for (int i = 0; i < 24; i++)
                if (I32(_pointsRaw, i * 4) == pointer) return i;
            return -1;
        }

        bool ObjectPosition(OriginalMachine machine, int handle, int pool, out int x, out int y, out int z)
        {
            x = y = z = 0;
            if (pool <= 0 || handle <= 0) return false;
            uint at = (uint)(pool + handle + 0x14);          // FUN_000271b0: +0x14/+0x18/+0x1c
            if (machine == null || !machine.Read(at, _objectRaw, _objectRaw.Length)) return false;
            x = I32(_objectRaw, 0);
            y = I32(_objectRaw, 4);
            z = I32(_objectRaw, 8);
            return true;
        }

        int Pool(OriginalMachine machine)
        {
            if (machine == null || !machine.Read(PoolPointerAddress, _poolPointerRaw, 4)) return 0;
            return I32(_poolPointerRaw, 0);
        }

        /// <summary>
        /// Whether the play pass skips the distance for a voice.  Two cases reach `0x4b61e` with an
        /// empty distance (`XOR EAX,EAX`, i.e. full volume): a mode-0 voice, and - at listener mode
        /// 1, a race - a voice whose own object is either of the listener's (`0x4b5c1`/`0x4b5ca`).
        /// The second case is the player's own blaster, hull hits, scrapes and pickups, which is why
        /// it must not be read as "silenced".  A mode-2 voice's position is already its own, so the
        /// test does not apply to it.
        /// </summary>
        public static bool PlaysUnattenuated(int mode, int objectHandle, int listenerMode,
                                             int listenerObject1, int listenerObject2) =>
            mode == 0 ||
            (mode != 2 && listenerMode == 1 &&
             (objectHandle == listenerObject1 || objectHandle == listenerObject2));

        /// <summary>
        /// `FUN_00021f87`: the guest's own distance - the largest axis plus a quarter of the other two,
        /// on the absolute values.  Not a Euclidean length, and the cut-off is calibrated to it.
        /// </summary>
        public static int Distance(int dx, int dy, int dz)
        {
            long ax = Math.Abs((long)dx), ay = Math.Abs((long)dy), az = Math.Abs((long)dz);
            long max = ax, other1 = ay, other2 = az;
            if (max < ay) { max = ay; other1 = ax; other2 = az; }
            if (max < az) { max = az; other1 = ax; other2 = ay; }
            long d = max + ((other1 + other2) >> 2);
            return d > int.MaxValue ? int.MaxValue : (int)d;
        }

        /// <summary>
        /// The volume `FUN_0004b769` computes for a distance: `0x7fff * (0x11df0 - d) / 0x11df0`, i.e. 1
        /// at the listener and 0 at the cut-off.  A distance of 0 takes the original's other branch
        /// (`FUN_000110fc`, the play with no volume), which is full volume.
        /// </summary>
        public static float VolumeAt(int distance)
        {
            if (distance <= 0) return 1f;
            if (distance >= MaxDistance) return 0f;
            return Mathf.Clamp01((MaxDistance - distance) / (float)MaxDistance);
        }

        /// <summary>The name slot of a sound id, or -1 (ids are the original's 1..16).</summary>
        public static int SlotOfId(int id) =>
            id >= 1 && id <= IdSlot.Length ? IdSlot[id - 1] : -1;

        // --- clips ---------------------------------------------------------------------------------

        void RefreshNames()
        {
            if (_namesValid)
            {
                bool same = true;
                for (int i = 0; i < _namesRaw.Length && same; i++)
                    same = _namesRaw[i] == _namesLoaded[i];
                if (same) return;
            }

            var names = new string[24];
            int at = 0, count = 0;
            while (at < _namesRaw.Length && count < names.Length)
            {
                int end = at;
                while (end < _namesRaw.Length && _namesRaw[end] != 0) end++;
                if (end == at) break;
                names[count++] = System.Text.Encoding.ASCII.GetString(_namesRaw, at, end - at);
                at = end + 1;
            }
            if (count == 0) return;

            Buffer.BlockCopy(_namesRaw, 0, _namesLoaded, 0, _namesRaw.Length);
            _namesValid = true;
            _names = names;
            Array.Clear(_clips, 0, _clips.Length);       // the per-track slots changed names
            Array.Clear(_clipFailed, 0, _clipFailed.Length);
        }

        AudioClip Clip(int slot)
        {
            if (slot < 0 || slot >= _clips.Length) return null;
            if (_clips[slot] != null) return _clips[slot];
            if (_clipFailed[slot] || _names == null || slot >= _names.Length) return null;

            string name = _names[slot];
            int dot = name.LastIndexOf('.');
            string stem = dot < 0 ? name : name.Substring(0, dot);
            var id = ContentId.FromEntry(stem, ".SMP");

            if (!ContentRuntime.Ready && !ContentPreview.EnsureStarted(null)) return null;
            if (!ContentRuntime.Store.TryRead(id, out byte[] bytes, out ContentProblem problem))
            {
                _clipFailed[slot] = true;
                Debug.LogError("RaceAudio: " + problem + " on " + id.FileName, this);
                return null;
            }

            var parsed = SoundSample.Parse(bytes, id.FileName);
            if (!parsed.Ok)
            {
                _clipFailed[slot] = true;
                Debug.LogError("RaceAudio: " + parsed.Problem + " on " + id.FileName, this);
                return null;
            }

            _clips[slot] = SoundClip.Build(parsed.Value, id.FileName);
            return _clips[slot];
        }

        // --- bytes ---------------------------------------------------------------------------------

        static int I32(byte[] b, int o) =>
            b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24);

        static int U16(byte[] b, int o) => b[o] | (b[o + 1] << 8);

        /// <summary>
        /// Checks the id table this component carries against the machine's own (0x4b7c4, 1-based):
        /// the value for id n is `0x4b004 + 4*slot`.  True when they agree, or when the machine is not
        /// there to ask - a mismatch means the table above is wrong, not the machine.
        /// </summary>
        public bool TableMatchesMachine()
        {
            OriginalMachine machine = CurrentMachine;
            if (machine == null) return true;
            var table = new byte[0x48];        // 1-based: the last entry (id 16) is at +0x40
            if (!machine.Read(0x4B7C4, table, table.Length)) return true;
            for (int id = 1; id <= IdSlot.Length; id++)
                if (I32(table, id * 4) != 0x4B004 + 4 * IdSlot[id - 1]) return false;
            return true;
        }
    }
}
