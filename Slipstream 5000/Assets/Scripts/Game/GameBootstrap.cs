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
