using Slipstream.Sim;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.SceneManagement;

namespace Slipstream.Game
{
    /// <summary>
    /// The one object that survives scene loads: the runner (fixed-step clock) and the input
    /// router live on it, so a scene change never resets the time base or the mapping.  It
    /// creates itself if a scene forgot it, which keeps Play Mode working from any scene.
    /// </summary>
    [DefaultExecutionOrder(-200)]
    [DisallowMultipleComponent]
    public sealed class GameBootstrap : MonoBehaviour
    {
        public static GameBootstrap Instance { get; private set; }

        public SimulationRunner Runner { get; private set; }
        public InputRouter Input { get; private set; }

        /// <summary>The runtime music player on this object (it survives every scene load).</summary>
        public MusicPlayer Music { get; private set; }

        /// <summary>The front end's one-shot samples (SELECT/SELECT, REFINERY, the panel samples).</summary>
        public FrontEndAudio FrontEndAudio { get; private set; }

        /// <summary>
        /// The attract race's random track and vehicle picks (docs/formats/mainmenu.md, "The
        /// attract loop"): the menu's idle timeout and each repeated attract race draw from it,
        /// and it survives the race scene loads so the next race differs from the one before.
        /// </summary>
        public AttractSequence Attract { get; private set; } = new AttractSequence();

        /// <summary>The Music group of Assets/Audio/MainMixer the music player routes into.</summary>
        [SerializeField] AudioMixerGroup musicGroup;

        /// <summary>
        /// The race the front end asked for, in the original's own words
        /// (<see cref="RaceConfig"/> / docs/formats/race-config.md): the track it picked and the
        /// mode it is.  The menus and the race are separate scenes and this is the object that
        /// survives the load, so it is where the garage publishes them and where the race scene
        /// reads them (docs/formats/garage.md section 7.6).  Null when the front end has not asked
        /// for a race - a `20_Race` opened on its own keeps the words its inspector carries.
        /// </summary>
        public RaceConfig? PendingRace { get; private set; }

        /// <summary>
        /// Takes the published words, leaving none: a race is started once, and a scene reloaded
        /// without the front end (Play Mode's restart, a presentation test) then keeps its own.
        /// </summary>
        public RaceConfig? TakePendingRace()
        {
            var race = PendingRace;
            PendingRace = null;
            return race;
        }

        /// <summary>A best-lap entry the results screen's Continue left for the Best Drivers screen.</summary>
        public readonly struct PendingName
        {
            public PendingName(int trackId, FastLapEntry entry)
            {
                TrackId = trackId;
                Entry = entry;
            }

            public int TrackId { get; }
            public FastLapEntry Entry { get; }
        }

        readonly System.Collections.Generic.List<PendingName> _pendingNames =
            new System.Collections.Generic.List<PendingName>();

        /// <summary>
        /// Queues an entry whose name FUN_00042389 would read next: the front end is the scene that
        /// owns the Best Drivers screen, so the results screen leaves the entry here (FUN_000422EC
        /// calls the name entry as soon as it fills an entry, before the menu comes back).
        /// </summary>
        public void QueueNameEntry(int trackId, FastLapEntry entry)
        {
            if (entry != null) _pendingNames.Add(new PendingName(trackId, entry));
        }

        /// <summary>Takes the next queued entry, or false when there is none.</summary>
        public bool TryTakeNameEntry(out PendingName pending)
        {
            if (_pendingNames.Count == 0)
            {
                pending = default;
                return false;
            }
            pending = _pendingNames[0];
            _pendingNames.RemoveAt(0);
            return true;
        }

        /// <summary>How many name entries are still queued (a probe hook).</summary>
        public int PendingNameCount => _pendingNames.Count;

        /// <summary>
        /// The Championship series in progress, carried across the menu and race scene loads
        /// (docs/formats/results.md section 1.4).  Null outside a Championship: the front end starts one
        /// at the showroom, the race reads it and writes the points step's result back, and the
        /// menu it returns to draws the Championship Positions screen (or Final Positions after
        /// the last round).  The original keeps [0x543FE] and the ten driver records in the one
        /// process; this object is the equivalent.
        /// </summary>
        public ChampionshipSeries Championship { get; private set; }

        /// <summary>The series this app is playing, or null.</summary>
        public bool HasChampionship => Championship != null;

        /// <summary>Starts or replaces the active Championship series.</summary>
        public void SetChampionship(ChampionshipSeries series)
        {
            Championship = series;
        }

        /// <summary>Abandons the active series (Quit Race, returning to the main menu).</summary>
        public void ClearChampionship()
        {
            Championship = null;
            ChampionshipReviewPending = false;
        }

        /// <summary>
        /// True after a Championship race's Continue: the front end it loads then shows the
        /// Championship Positions screen (FUN_0005623e) or, after the last round, Final Positions
        /// (FUN_00056ff0), before its next menu step.  This is the step the original runs after
        /// the results screen and the best-lap name entry.
        /// </summary>
        public bool ChampionshipReviewPending { get; private set; }

        /// <summary>The race scene hands the updated series back and asks the menu for the positions.</summary>
        public void BeginChampionshipReview(ChampionshipSeries series)
        {
            Championship = series;
            ChampionshipReviewPending = true;
        }

        /// <summary>Takes the review request once; the menu then opens the right positions screen.</summary>
        public bool TakeChampionshipReview()
        {
            bool pending = ChampionshipReviewPending;
            ChampionshipReviewPending = false;
            return pending;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void EnsureExists()
        {
            if (Instance != null) return;
            var go = new GameObject("Slipstream (bootstrap)");
            go.AddComponent<GameBootstrap>();
            DontDestroyOnLoad(go);
        }

        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);

            Runner = GetComponent<SimulationRunner>();
            if (Runner == null) Runner = gameObject.AddComponent<SimulationRunner>();

            Input = GetComponent<InputRouter>();
            if (Input == null) Input = gameObject.AddComponent<InputRouter>();
            Input.enabled = true;

            Music = GetComponent<MusicPlayer>();
            if (Music == null) Music = gameObject.AddComponent<MusicPlayer>();
            Music.MusicGroup = musicGroup;

            FrontEndAudio = GetComponent<FrontEndAudio>();
            if (FrontEndAudio == null) FrontEndAudio = gameObject.AddComponent<FrontEndAudio>();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            // F9 plays a recorded race back through the original's Replay (DebugReplay.cs)
            if (GetComponent<DebugReplayKey>() == null) gameObject.AddComponent<DebugReplayKey>();
#endif
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>Test aid: when set, <see cref="StartRace"/> publishes the race but loads no scene.</summary>
        public static bool DeferSceneLoad { get; set; }

        /// <summary>Load a scene by name, keeping the runner and the clock.</summary>
        public void GoTo(string sceneName)
        {
            if (DeferSceneLoad) return;
            SceneManager.LoadScene(sceneName);
        }

        /// <summary>
        /// Publishes the race the front end asked for and loads the scene that races it.  The
        /// words are the ones the original's own setup reads from its globals, so the race scene
        /// builds the chosen race instead of whatever track its inspector happens to name.
        /// </summary>
        public void StartRace(string sceneName, RaceConfig race)
        {
            PendingRace = race;
            GoTo(sceneName);
        }
    }
}
