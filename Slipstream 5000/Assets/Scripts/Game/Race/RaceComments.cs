// The race's opponent comments, presented from the original's own message state
// (docs/race-screen.md section 16).
//
// Nothing here decides *when* a comment happens.  The program running in the machine decides that:
// twenty-four sites call FUN_000530B8(messageId) - a weapon hit, a craft's rank changing, a weapon
// fired, a slot running out - each with the message id its own table gives (0x50881, 0x509BA,
// 0x50C03/0x50C2B, 0x515A4, 0x5A7A4, 0x5A7CC, 0x5ACB4/0x5ACBC, 0x46F54).  That body picks the id's
// record in the active bank, loads and starts its voice sample and stores the speaker in [0x52EF4].
// FUN_00053061, which the race loop calls every frame, returns that speaker (1..10) while the sample
// plays and clears it when the voice has finished; the loop then draws GAMEF<speaker-1>.SPR at
// (260,40) and the speaker's rank - or "FINISHED" - centred under it in SMALL.FNT.
//
// The bank a comment comes from is selected by FUN_00052F10 at race start: [0x52EDC] is 1, 2 or 3,
// and [0x52EE4 + 4*bank] is a table { u32 count; records[0x1C] }.  A record is
//   +0x00  char[14] the .SMP name the loader resolves (FUN_00024B4E)
//   +0x0E  u16      the loaded sample's handle
//   +0x10  u32      its data pointer (FUN_000248A5)
//   +0x14  u32      the play handle FUN_00011184 returns, 0 once the voice has finished
//   +0x18  u32      the speaker: 1..10 is the vehicle type, i.e. which GAMEF face, 0 = no portrait
// Bank 3 (0x5258C, 85 lines) is the in-race set and is grouped ten at a time, one line per driver.
//
// Presentation choices, allowed to differ (Tier B): the machine starts the sample through the SOS
// driver; the port reads the record's name and plays the same .SMP clip once per comment.  The face
// and the caption follow [0x52EF4], so their lifetime is the machine's.
using Slipstream.Content;
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.Audio;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Race comments")]
    [DefaultExecutionOrder(110)]        // after the session's step, with the other presentations
    public sealed class RaceComments : MonoBehaviour
    {
        // ---------------------------------------------------------------- the original's addresses

        /// <summary>[0x52EDC]: the active comment bank, 1..3; 0 when the race has none (FUN_00052F10).</summary>
        public const int BankAddress = 0x52EDC;

        /// <summary>The block from the bank word to the record pointer: bank, face index, record.</summary>
        public const int StateAddress = 0x52EDC;
        public const int StateBytes = 0x20;
        public const int StateBank = 0x00;
        public const int StateSpeaker = 0x18;
        public const int StateRecord = 0x1C;

        /// <summary>[0x54084]: the digital-audio gate every message body tests first.</summary>
        public const int MessagesEnabledAddress = 0x54084;

        /// <summary>The record fields FUN_000530B8 fills and FUN_00053061 clears.</summary>
        public const int RecordNameBytes = 0x0E;
        public const int RecordPlayHandle = 0x14;
        public const int RecordBytes = 0x1C;

        // ---------------------------------------------------------------- the original's drawing

        /// <summary>The race loop's blit at 0x58BF3: CX = 0x104, DX = 0x28 - GAMEF's top-left.</summary>
        public const int FaceScreenX = 0x104;
        public const int FaceScreenY = 0x28;

        /// <summary>The caption's row: 0x58C0E adds 0x27 to the face's row (EDX survives the blit).</summary>
        public const int CaptionRow = FaceScreenY + 0x27;

        /// <summary>The caption's clip rectangle, 0x58C28/0x58C2D: columns 0x104..0x137, centred.</summary>
        public const int CaptionLeft = 0x104;
        public const int CaptionRight = 0x137;

        /// <summary>GAMEF0..9 are 52x48 (docs/formats/spr.md).</summary>
        public const int FaceWidth = 52;
        public const int FaceHeight = 48;

        /// <summary>One GAMEF face per vehicle type; the record's +0x18 is the 1-based type.</summary>
        public const int FaceCount = 10;

        /// <summary>The caption's ink: `MOV EAX,0xFE` at 0x58C37 - the system tail's yellow.</summary>
        public const int CaptionColour = 0xFE;

        /// <summary>`LEA EDI,[EDI + EAX + 0x4]` with EAX = 0x1C - the record stride (0x5317D).</summary>
        public const int RecordStride = 0x1C;

        // ---------------------------------------------------------------- the scene

        [SerializeField] AudioMixerGroup soundGroup;
        [SerializeField] RaceSession session;
        [SerializeField] bool logComments;

        public RaceSession Session
        {
            get => session;
            set => session = value;
        }

        public AudioMixerGroup SoundGroup
        {
            get => soundGroup;
            set => soundGroup = value;
        }

        /// <summary>True while the original is showing a comment: [0x52EF4] is not 0 (0x53061).</summary>
        public bool Active { get; private set; }

        /// <summary>
        /// True while the comment belongs on screen: the original's own test, `[0x52EF4]` is not 0
        /// (FUN_00053061).  That word is the machine's, so the face goes away exactly when the
        /// original's does - the SOS mixer plays the voice out and the driver's status bit clears
        /// (see docs/race-screen.md section 16.5 for how the 8237 model has to answer the driver's
        /// position poll for that to happen at all).
        /// </summary>
        public bool Visible => Speaker != 0;


        /// <summary>The speaker's vehicle type, 1..10, which is also the GAMEF index; 0 = none.</summary>
        public int Speaker { get; private set; }

        /// <summary>"gamef&lt;speaker-1&gt;.spr", or null when no comment is up.</summary>
        public string FaceSpriteId { get; private set; }

        /// <summary>The speaker's rank, or "FINISHED" once their record has the finished byte.</summary>
        public string Caption { get; private set; }

        /// <summary>The .SMP id the record names ("em56.smp"), or null.</summary>
        public string SampleId { get; private set; }

        readonly byte[] _stateRaw = new byte[StateBytes];
        readonly byte[] _enabledRaw = new byte[4];
        readonly byte[] _recordRaw = new byte[RecordBytes];
        AudioSource _voice;
        string _loadedSampleId;
        AudioClip _clip;
        int _playedRecord = -1;
        int _playedSpeaker;
        bool _playedActive;

        // ---------------------------------------------------------------- the state, as bytes

        /// <summary>
        /// What the machine's words say.  `state` is <see cref="StateBytes"/> bytes from
        /// <see cref="StateAddress"/>; `messagesEnabled` is the dword at
        /// <see cref="MessagesEnabledAddress"/> - every message body returns early when it is 0.
        /// </summary>
        public struct Snapshot
        {
            public bool Enabled;        // [0x54084] != 0 and a bank is loaded ([0x52EDC] != 0)
            public int Speaker;         // [0x52EF4], 1..10 while a comment plays
            public int RecordPointer;   // [0x52EF8], the record the machine is playing
        }

        public static Snapshot Parse(byte[] state, int messagesEnabled)
        {
            var snapshot = new Snapshot();
            if (state == null || state.Length < StateBytes) return snapshot;
            snapshot.Enabled = messagesEnabled != 0 && I32(state, StateBank) != 0;
            snapshot.Speaker = I32(state, StateSpeaker);
            snapshot.RecordPointer = I32(state, StateRecord);
            return snapshot;
        }

        /// <summary>The GAMEF sprite for a speaker: vehicle type 1 is gamef0.spr (0x58BEB's 1-based index).</summary>
        public static string FaceSpriteIdFor(int speaker) =>
            speaker >= 1 && speaker <= FaceCount ? "gamef" + (speaker - 1) + ".spr" : null;

        /// <summary>
        /// The caption under the portrait: FUN_0005842C finds the driver record whose +0x00 (the vehicle
        /// type) equals the speaker, then 0x58C55 prints "FINISHED" when +0x0D is set and the record's
        /// rank (+0x24) otherwise.  Empty when there is no such record - the original then draws the
        /// face alone.
        /// </summary>
        public static string CaptionFor(Sim.DriverRecordTable drivers, int speaker)
        {
            if (drivers == null || speaker < 1) return "";
            int records = Mathf.Min(drivers.Count, Sim.DriverRecordTable.MaxRecords);
            for (int r = 0; r < records; r++)
            {
                if (drivers.VehicleType(r) != speaker) continue;
                return drivers.Finished(r) ? "FINISHED" : drivers.Rank(r).ToString();
            }
            return "";
        }

        /// <summary>The record's +0x00: the .SMP name the loader resolved, NUL-terminated in 14 bytes.</summary>
        public static string SampleNameOf(byte[] record)
        {
            if (record == null || record.Length < RecordNameBytes) return null;
            int length = 0;
            while (length < RecordNameBytes && record[length] != 0) length++;
            if (length == 0) return null;
            return System.Text.Encoding.ASCII.GetString(record, 0, length);
        }

        // ---------------------------------------------------------------- per frame

        void Awake()
        {
            _voice = gameObject.AddComponent<AudioSource>();
            _voice.playOnAwake = false;
            _voice.spatialBlend = 0f;            // the original's comment plays with no distance
            _voice.dopplerLevel = 0f;
            _voice.bypassReverbZones = true;
            _voice.loop = false;
            if (soundGroup != null) _voice.outputAudioMixerGroup = soundGroup;
        }

        void Update()
        {
            if (session == null) session = FindFirstObjectByType<RaceSession>();
            // the race loop's two-player branch (0x58B32) never calls the comment's own question
            // (0x53061), so a split-screen race shows and plays none
            if (session != null && session.IsSplitScreen)
            {
                SetIdle();
                return;
            }
            if (!ConfigurationSettings.EnsureLoaded().speech)
            {
                // FUN_00052f10 does not load the comment bank with Speech Off.
                SetIdle();
                return;
            }
            OriginalMachine machine = session != null ? session.Machine : null;
            if (machine == null)
            {
                // The transcribed fallback has no message system: its records and its tables are the
                // machine's own.  Say so by showing nothing rather than inventing comment triggers.
                SetIdle();
                return;
            }

            if (!machine.Read(MessagesEnabledAddress, _enabledRaw, 4) ||
                !machine.Read(StateAddress, _stateRaw, StateBytes))
            {
                SetIdle();
                return;
            }

            Snapshot snapshot = Parse(_stateRaw, I32(_enabledRaw, 0));
            Speaker = snapshot.Enabled ? snapshot.Speaker : 0;
            Active = Speaker != 0;
            FaceSpriteId = FaceSpriteIdFor(Speaker);
            Caption = Active ? CaptionFor(session.State != null ? session.State.Drivers : null, Speaker) : "";
            SampleId = null;

            if (!Active)
            {
                _playedActive = false;
                return;
            }

            if (snapshot.RecordPointer != 0 &&
                machine.Read((uint)snapshot.RecordPointer, _recordRaw, RecordBytes))
                SampleId = ToContentId(SampleNameOf(_recordRaw));

            bool isNew = !_playedActive || snapshot.RecordPointer != _playedRecord;
            _playedActive = true;
            if (isNew)
            {
                _playedRecord = snapshot.RecordPointer;
                _playedSpeaker = Speaker;
                PlayVoice();
            }
        }

        void SetIdle()
        {
            Active = false;
            Speaker = 0;
            FaceSpriteId = null;
            Caption = "";
            SampleId = null;
            _playedActive = false;
            if (_voice != null && _voice.isPlaying) _voice.Stop();
        }

        /// <summary>The record's name as a content id: "EM56.SMP" is the archive's "em56.smp".</summary>
        static string ToContentId(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            int dot = name.LastIndexOf('.');
            if (dot <= 0) return null;
            string stem = name.Substring(0, dot);
            string extension = name.Substring(dot);
            ContentId id;
            return ContentId.TryParse(stem.ToLowerInvariant() + extension.ToLowerInvariant(), out id)
                ? id.FileName
                : null;
        }

        void PlayVoice()
        {
            if (string.IsNullOrEmpty(SampleId) || _voice == null) return;
            if (!ConfigurationSettings.EnsureLoaded().speech) return;

            if (!string.Equals(SampleId, _loadedSampleId, System.StringComparison.OrdinalIgnoreCase))
            {
                _loadedSampleId = SampleId;
                _clip = null;
                if (!ContentRuntime.Ready && !ContentPreview.EnsureStarted(null)) return;

                ContentId id;
                if (!ContentId.TryParse(SampleId, out id))
                {
                    if (logComments) Debug.LogWarning("RaceComments: " + SampleId + " is not an id", this);
                    return;
                }
                byte[] bytes;
                ContentProblem problem;
                if (!ContentRuntime.Store.TryRead(id, out bytes, out problem))
                {
                    Debug.LogError("RaceComments: " + problem + " on " + id.FileName, this);
                    return;
                }
                var parsed = SoundSample.Parse(bytes, id.FileName);
                if (!parsed.Ok)
                {
                    Debug.LogError("RaceComments: " + parsed.Problem + " on " + id.FileName, this);
                    return;
                }
                _clip = SoundClip.Build(parsed.Value, id.FileName);
            }

            if (_clip == null) return;
            _voice.Stop();
            _voice.clip = _clip;
            _voice.pitch = 1f;
            _voice.volume = 1f;                  // FUN_00011184 starts the sample with no volume word
            _voice.Play();
            if (logComments)
                Debug.Log("RaceComments: speaker " + _playedSpeaker + " (" + SampleId + ") \"" +
                          Caption + "\"", this);
        }

        // ---------------------------------------------------------------- bytes

        static int I32(byte[] b, int o) =>
            b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24);
    }
}
