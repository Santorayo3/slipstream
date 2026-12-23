// The race scene's driver: it owns the race state for the scene and runs it from the fixed-step
// runner (docs/unity-plan.md, D1).
//
// Three sources of state, in the order the scene prefers them:
//
//   * **original** - the recompiled program running in the native machine
//     (Slipstream.Sim.OriginalMachine, tools/recomp32/plugin32.c).  This is the one that counts:
//     the AI, the physics, the weapons, the laps and the standings are the original's own code,
//     executed, so every rule is at parity by construction (Tier A).  The scene only reads the
//     frame's records and presents them.  The front end is walked by the measured script
//     (OriginalRaceScript) until the race has started.
//   * **trace** - a .simrec captured from the translation (SLIP_SIM_SNAPSHOT) when the machine
//     cannot run (no plugin, no user copy).  Presentation of *measured* state.
//   * **transcribed** - the C# race (Slipstream.Sim.RaceSimulation), only the rules transcribed so
//     far.  A last resort, and labelled as such in the status line.
//
// Nothing renders here: the session publishes the state and places the craft transforms, the camera
// and the HUD read it.  The renderer never runs a step, and the poses it is given come from the frames
// the machine produced, blended on the guest's clock by FrameTimeline (a race frame is 71-114 ms, not
// one 70 Hz step, so the renderer fills five draws out of six).
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Slipstream.Content;
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;

namespace Slipstream.Game
{
    /// <summary>Where the race state comes from (the scene says which; see the file header).</summary>
    public enum RaceSource
    {
        None = 0,
        Original = 1,
        Trace = 2,
        Transcribed = 3,
    }

    [AddComponentMenu("Slipstream/Race session")]
    [DefaultExecutionOrder(-50)]                 // its LateUpdate places the pose the camera reads
    [DisallowMultipleComponent]
    public sealed class RaceSession : MonoBehaviour, ISimulationStep
    {
        /// <summary>Arizona's game id: the Choose Track row 1 returns track 6 (constants.md section 10).</summary>
        public const int DefaultTrackId = 6;

        /// <summary>The entity handler recorded for the player's car (docs/formats/records.md).</summary>
        public const uint PlayerHandler = 0x5047Cu;

        /// <summary>
        /// [0x1FBC8]/[0x1FBCA]: the mouse driver motion counters FUN_00020068 accumulates from
        /// INT 33h 0Bh on the timer hook, and FUN_000200B0 drains for FUN_00059904's mouse scheme.
        /// </summary>
        public const uint MouseMotionAddress = 0x1FBC8u;

        /// <summary>Guest axis state blocks: player 1 at [0x54438], player 2 at [0x5443C].</summary>
        const uint AxisStatePlayer1 = 0x54438u;
        const uint AxisStatePlayer2 = 0x5443Cu;

        /// <summary>Guest live axes: player 1 at [0x54420]/[0x54422], player 2 at [0x5442C]/[0x5442E].</summary>
        const uint AxisLivePlayer1 = 0x54420u;
        const uint AxisLivePlayer2 = 0x5442Cu;

        [Header("Race")]
        [Tooltip("The game's track id (1..10).  6 is Arizona, which the data calls CAN.")]
        [SerializeField] int trackId = DefaultTrackId;

        [Tooltip("Which one-player mode the machine's own front end is walked into.")]
        [SerializeField] RaceBootMode bootMode = RaceBootMode.SingleRace;

        [Tooltip("Optional: the scene's TrackMeshHydrator (a plain placeholder object).  Empty uses one " +
                 "already in the scene, or creates a fresh \"Track\" object at runtime.")]
        [SerializeField] TrackMeshHydrator trackObject;

        [Tooltip("Run the original program in the native machine (Assets/Plugins/x86_64).  " +
                 "When it cannot start, the scene falls back to the trace.")]
        [SerializeField] bool useOriginalMachine = true;

        [Tooltip("Test aid, never part of the game: set the program's own AI switch [0x50254] at the poll " +
                 "build32/capture-practice-drive.ps1 uses, so the original drives the player's craft and a " +
                 "race can finish with nobody at the keyboard.")]
        [SerializeField] bool aiPlayer;

        [Tooltip("A .simrec captured from the translation, used when the machine is unavailable.")]
        [SerializeField] string tracePath = "build32/practice-arizona.simrec";

        [Header("Craft")]
        [Tooltip("Fallback .ART model when a record's vehicle type is outside 1..10.")]
        [SerializeField] string assemblyId = "racer0.art";

        [Tooltip("The .MAT library the models' parts resolve against.")]
        [SerializeField] string materialId = "cars.mat";

        [Tooltip("Draw the opponent cars the state carries.")]
        [SerializeField] bool showOpponents = true;

        [FormerlySerializedAs("configurationOnPause")]
        [Tooltip("Escape / Pause opens the original's in-race pause menu while the race is frozen " +
                 "(docs/formats/pause-menu.md).")]
        [SerializeField] bool pauseMenuOnEscape = true;

        [Tooltip("The scene's uGUI pause popup (four Buttons, Images and TMP labels).")]
        [SerializeField] RacePauseMenu pauseMenu;

        [Tooltip("The scene's results screen, shown when the race ends (after the machine returns from the race loop).")]
        [SerializeField] RaceResults results;

        [Header("Presentation")]
        [Tooltip("How far behind the newest original frame the picture is placed, in original frames.  " +
                 "A race frame lasts 71-114 ms on the machine's clock: 0 is a 12 Hz staircase, and just " +
                 "over 1 is the smallest delay that always has a newer frame to interpolate towards " +
                 "(see FrameTimeline).")]
        [SerializeField, Range(0f, 3f)] float presentationDelayFrames = 1.3f;

        SimulationRunner _runner;
        InputRouter _input;
        RaceSimulation _race;
        RaceTrace _trace;
        int _traceIndex = -1;
        readonly RaceState _current = new RaceState();

        // The original frames the machine has produced, as a ring in arrival order, with the guest
        // clock each one was parked at - the presentation's own timeline (FrameTimeline).  The ring
        // is not shifted: two RaceState fields cannot be swapped by copying the references, they
        // would alias and every slot would hold the newest frame.
        readonly RaceState[] _frames = new RaceState[FrameTimeline.Capacity];
        readonly double[] _frameMs = new double[FrameTimeline.Capacity];
        readonly double[] _frameTimes = new double[FrameTimeline.Capacity];   // ordered scratch
        int _frameCount;
        int _frameHead;                                                       // the oldest frame's slot

        TrackModel _track;
        CameraFile _cameras;
        TrackSky _sky;
        uint _skyNearAccumulator;
        uint _skyFarAccumulator;

        OriginalMachine _machine;
        int _raceMusicSong = -1;
        int _raceMusicTheme = -1;
        RaceLoadout _loadout = RaceLoadout.None;
        ChampionshipSeries _championship;          // the series this race is a round of, if any
        RaceConfig? _raceConfig;                   // the pending race the front end published, if any
        bool _splitScreen;                         // _raceConfig.TwoPlayer
        bool _attract;                             // _raceConfig.Attract (the menu's idle-timeout race)
        bool _hostStarted;
        ulong _guestBaseMs;
        long _simBaseMs = -1;
        double _simNowMs;
        RaceSource _source;

        bool _configurationOpen;
        bool _configurationClosing;
        bool _configurationFromPause;
        ConfigurationScreen _configuration;
        bool _paused;
        bool _mouseControlActive;
        readonly byte[] _mouseMotionBytes = new byte[4];
        bool _cursorCaptured;
        bool _mouseMotionWriteWarned;

        /// <summary>
        /// True once the spawn frame has become the start of the presentation's timeline
        /// (<see cref="RebaseAfterLoad"/>).  The adopted frame precedes the original's spawn pass,
        /// so the frame that places the craft is where pacing and interpolation begin.
        /// </summary>
        bool _spawnRebased;

        /// <summary>True once the race loop has returned and the results screen (or the menu) is up.</summary>
        bool _raceOver;

        /// <summary>True between Replay and the replayed race loop's return (the results table comes from 0x54444).</summary>
        bool _replaying;

        /// <summary>
        /// The debug replay recording this race is booted from, or null
        /// (<see cref="DebugReplay"/>, docs/formats/results.md "A recorded replay"): the machine
        /// is opened from the fixture with the recording installed and [0x543D9] = 1, so the
        /// race loop's replay branch plays the recorded race.  Taken from
        /// <see cref="DebugReplay.TakePending"/> in Awake; set before <c>StartMachineBoot</c>.
        /// </summary>
        string _debugReplay;

        /// <summary>
        /// The craft root's scale: the ship model's own unit against the race's world unit - the same
        /// 1/1024 the track's mesh builder applies to its pool words (<see cref="TrackMeshBuilder.VertexScale"/>).
        ///
        /// The chain is the data's, stage by stage:
        ///   * a `.SHP` pool vertex is **1/64 of a `.TRC` pool word** (docs/formats/shp.md, "the vertex
        ///     pool"), and a `.TRC` pool word is 1/1024 of a world unit (docs/formats/trc-geometry.md);
        ///     the original's own code says the same: the containment test compares a 16.16 position
        ///     with `bound &lt;&lt; 6`, and the mesh transform adds a **raw** vertex to a 16.16 origin
        ///     (`FUN_000262d8`: `SAR 14` against a matrix of Â±0x4000 = 1.0, written by `FUN_000228a0`;
        ///     the `.SHP` `+0x02` scale exponent is 0 on every racer mesh, read from the ten meshes in
        ///     `build32/ship_mesh_dump.bin`).
        ///   * `ShpMeshBuilder` divides the pool by 64 and `ShipAssemblyBuilder` puts a `.ART` position
        ///     at `1/1.199/64`, so a baked prefab is authored in **`.TRC` pool words**, exactly like the
        ///     track's own pool.  The root is therefore pool -> world: 1/1024, nothing else.
        ///
        /// Measured, so the ratio can be checked without a picture: `CAN`'s slot box at the player's
        /// first race frame is 5.86 x 1.37 x 12.87 world units (6001 x 1400 x 13183 pool words), and
        /// the craft's whole assembly measures 0.21 x 0.14 x 0.22 - 3.6% of the tunnel's width, a tenth
        /// of its length.  The earlier 1/64 put the same model at 30%, i.e. sixteen times too big.
        /// </summary>
        public const float CraftScale = 1f / 1024f;

        /// <summary>One craft root per live entity record (records 0..19), null when there is none.</summary>
        Transform[] _crafts;
        Transform[] _craftHeads;
        Transform[] _craftLasersLeft;
        Transform[] _craftLasersRight;
        Renderer[][] _craftRenderers;
        CraftShadow[] _craftShadows;
        readonly Transform[] _cockpits = new Transform[3];       // the players' `head` anchors, index 1/2
        readonly Vector3[] _forwards = { Vector3.forward, Vector3.forward, Vector3.forward };

        /// <summary>The state of the last step, or null before the first one.</summary>
        public RaceState State { get; private set; }

        /// <summary>
        /// Raised once per *original frame*, after the machine parked and the frame's state was read:
        /// a step that runs no frame does not raise it, and a step that runs three raises it three
        /// times.  A presentation that must see every frame (the sound module's voice table is cleared
        /// and rebuilt inside each one) can subscribe instead of sampling LateUpdate.
        /// </summary>
        public event Action OriginalFrameAdvanced;

        /// <summary>
        /// How many original frames have been recorded into the history.  Increments once per frame
        /// (machine, trace or fallback), so a presentation that changes its own random picture once
        /// per original frame can watch this instead of subscribing to the event.
        /// </summary>
        public int FrameSerial { get; private set; }

        /// <summary>Where this state comes from.</summary>
        public RaceSource Source => _source;

        /// <summary>
        /// Whether the player's own craft is drawn.  The game is first person, so a race never shows it;
        /// this exists for the chase/debug view and for the weapon mounts.
        /// </summary>
        public bool ShowOwnCraft { get; set; }

        readonly bool[] _ownCraftShown = new bool[3];

        /// <summary>
        /// Tells the session that player <paramref name="player"/>'s view draws the player's own
        /// craft: the original renders every entity record through its assembly draw body, so the
        /// hull is on screen in every view except the cockpit (mode 3), which is inside it.  The
        /// port's first-person view hides it, so the camera tells the session which view is up.
        /// </summary>
        public void SetOwnCraftShown(int player, bool shown)
        {
            if (player >= 1 && player < _ownCraftShown.Length) _ownCraftShown[player] = shown;
        }

        /// <summary>True while a player's view draws the player's own craft (any view but the cockpit).</summary>
        public bool OwnCraftShown =>
            _ownCraftShown[1] || (_splitScreen && _ownCraftShown[2]);

        /// <summary>True while the state is a captured trace rather than a live source.</summary>
        public bool IsTrace => _source == RaceSource.Trace;

        /// <summary>
        /// The player's cockpit: the `head` mount anchor the .ART assembly carries (docs/assemblies.md).
        /// Null until the craft exists, and on a model without one - the camera then falls back to the
        /// craft origin.
        /// </summary>
        public Transform CockpitAnchor => _cockpits[1];

        /// <summary>Player <paramref name="player"/>'s (1 or 2) cockpit anchor, for that player's camera.</summary>
        public Transform CockpitAnchorFor(int player) => _cockpits[player];

        /// <summary>The craft root of entity record <paramref name="entity"/>, or null.</summary>
        public Transform CraftOf(int entity) =>
            _crafts != null && entity >= 0 && entity < _crafts.Length ? _crafts[entity] : null;

        /// <summary>
        /// The craft's laser mount anchor: the model's `lasl` (left) or `lasr` (right) node, which is
        /// the `FUN_00011d36` lookup the refuel bolts start from (`FUN_0003d8c0`).  Null until the
        /// craft exists or on a model without that mount.
        /// </summary>
        public Transform LaserMountOf(int entity, bool left)
        {
            Transform[] mounts = left ? _craftLasersLeft : _craftLasersRight;
            return mounts != null && entity >= 0 && entity < mounts.Length ? mounts[entity] : null;
        }

        /// <summary>True when this race is the split-screen two-player race ([0x543F4] = 1).</summary>
        public bool IsSplitScreen => _splitScreen;

        /// <summary>
        /// True when this is the front end's attract race (RaceConfig.AttractRace): a one-lap Single
        /// Race with the player's craft on the original's AI, repeated until the pause key returns
        /// to the menu (FUN_000557B6, 0x55843..0x558E5).
        /// </summary>
        public bool IsAttract => _attract;

        /// <summary>`[0x43233]`: screen flags, written by `FUN_00043B4A` (bit 0 = no text HUD / gauges).</summary>
        public const uint ScreenFlagsAddress = 0x43233u;

        /// <summary>
        /// The machine's `[0x43233]` screen flags.  The preview `FUN_00057a79` passes 1 to
        /// `FUN_00043B4A` (no HUD), while the race loop `FUN_000586f2` passes 0 at `0x58947`; with no
        /// machine the flag is clear.
        /// </summary>
        public int ScreenFlags
        {
            get
            {
                var raw = _machine != null ? _machine.Read(ScreenFlagsAddress, 4) : null;
                if (raw != null && raw.Length == 4)
                    return raw[0] | (raw[1] << 8) | (raw[2] << 16) | (raw[3] << 24);
                return 0;
            }
        }

        /// <summary>
        /// True while `[0x43233]` bit 0 suppresses `FUN_000453B8`'s text HUD and `FUN_00044557`'s
        /// bars/weapon display.  `RaceHud` honours it; the race loop itself clears the bit.
        /// </summary>
        public bool NoHud => (ScreenFlags & 1) != 0;

        /// <summary>The track graph (null when the content source could not be read).</summary>
        public TrackModel Track => _track;

        /// <summary>
        /// The track's `.CAM` camera stations (docs/formats/cam.md).  Loaded from the track's own
        /// entry the way the `.TRD`/`.TRC` are; the original copies the same 720 bytes to 0x42E1C and
        /// FUN_00044CCC walks that copy (cam.md's proof: the live copy equals the entry byte for byte).
        /// </summary>
        public CameraFile Cameras => _cameras;

        /// <summary>The track's sky billboards, or null when the track has none (docs/race-screen.md section 10).</summary>
        public TrackSky Sky => _sky;

        /// <summary>
        /// The near list's whole-part angle, [0x12958]: the high word of the 16.16 accumulator
        /// FUN_00012B8E advances.  Added to every record's azimuth; 0x10000 is one turn.
        /// </summary>
        public ushort SkyNearAngle => (ushort)(_skyNearAccumulator >> 16);

        /// <summary>The second list's angle, [0x1295C] (the high word of the 16.16 accumulator at [0x1295A]).</summary>
        public ushort SkyFarAngle => (ushort)(_skyFarAccumulator >> 16);

        /// <summary>Why the scene has no content or no state, for the HUD.</summary>
        public string Status { get; private set; } = "";

        public SimulationRunner Runner => _runner;

        /// <summary>The game's track id this scene races on.</summary>
        public int TrackId => trackId;

        /// <summary>The machine, once it has been opened (null otherwise).</summary>
        public OriginalMachine Machine => _machine;

        /// <summary>The ids and the trace the scene was built with (used by the Editor scene builder).</summary>
        public void Configure(int track, string trace, string model, string materials, bool opponents)
        {
            trackId = track;
            tracePath = trace;
            assemblyId = model;
            materialId = materials;
            showOpponents = opponents;
        }

        /// <summary>Picks the source and the mode (the Editor's scene builder and tests use this).</summary>
        public void ConfigureSource(RaceBootMode mode, bool originalMachine)
        {
            bootMode = mode;
            useOriginalMachine = originalMachine;
        }

        void Awake()
        {
            if (GetComponent<RaceLoadingScreen>() == null)
                gameObject.AddComponent<RaceLoadingScreen>();
            if (GetComponent<RaceResolutionRenderer>() == null)
                gameObject.AddComponent<RaceResolutionRenderer>();
            var drones = GetComponent<RaceDrones>();
            if (drones == null) drones = gameObject.AddComponent<RaceDrones>();
            drones.Session = this;

            for (int i = 0; i < _frames.Length; i++) _frames[i] = new RaceState();

            // The race the front end published on the object that survives the scene load: the mode
            // and the track id its own setup reads (docs/formats/race-config.md).  A scene opened
            // without one keeps the words its inspector carries, which is how 20_Race is authored.
            var launch = GameBootstrap.Instance != null ? GameBootstrap.Instance : FindFirstObjectByType<GameBootstrap>();
            var race = launch != null ? launch.TakePendingRace() : null;
            if (race.HasValue)
            {
                _raceConfig = race.Value;
                trackId = race.Value.TrackId;
                bootMode = race.Value.Mode;
                _loadout = race.Value.Loadout;
            }
            _splitScreen = _raceConfig.HasValue && _raceConfig.Value.TwoPlayer;
            _attract = _raceConfig.HasValue && _raceConfig.Value.Attract;
            _debugReplay = DebugReplay.TakePending();
            ApplySplitScreenObjects();

            _runner = GetComponent<SimulationRunner>();
            if (_runner == null)
            {
                var bootstrap = GameBootstrap.Instance != null ? GameBootstrap.Instance : FindFirstObjectByType<GameBootstrap>();
                if (bootstrap != null) _runner = bootstrap.Runner;
            }
            if (_runner == null)
            {
                var host = new GameObject("Slipstream (bootstrap)");
                host.AddComponent<GameBootstrap>();
                _runner = host.GetComponent<SimulationRunner>();
            }

            var bootstrapOwner = GameBootstrap.Instance;
            if (bootstrapOwner != null) _input = bootstrapOwner.Input;
            if (_input != null)
            {
                _input.MouseControlActive = false;
                _input.ResetAxes();
            }
            _mouseControlActive = false;

            // The Championship round: the series the front end started at the showroom and the
            // race's own mode.  The points step (FUN_000561cf) runs on the final table in
            // ContinueFromResults, so the same object survives this scene and is handed back to
            // the menu for the Championship Positions / Final Positions screen.
            if (bootMode == RaceBootMode.Championship)
            {
                var championshipOwner = launch != null ? launch : FindFirstObjectByType<GameBootstrap>();
                _championship = championshipOwner != null ? championshipOwner.Championship : null;
                if (_championship == null)
                {
                    _championship = ChampionshipSeries.NewGame(0, ConfigurationSettings.EnsureLoaded().difficulty);
                    if (championshipOwner != null) championshipOwner.SetChampionship(_championship);
                }
                if (!_raceConfig.HasValue && _loadout.Supplied == false)
                    _loadout = _championship.Loadout;
            }

            // A race scene loaded after an earlier race finished inherits the persistent runner,
            // which the previous session disabled when its race loop returned (OnRaceLoopReturned
            // / the Championship cheat).  This session owns the runner again; without re-enabling
            // it the machine is never adopted or stepped and the loading screen waits forever.
            _runner.enabled = true;
            _runner.Attach(this);

            // The race's sequence (FUN_00057a79: one of the four INGAME entries).  With the original
            // machine running, the sequence and its theme are read from 0x59312/0x5930a as soon as
            // the machine is adopted, so nothing random is started before that.
            if (launch != null && launch.Music != null && !useOriginalMachine)
                StartFallbackRaceMusic(launch.Music);

            LoadTrack();
            if (useOriginalMachine && StartMachineBoot()) return;

            if (launch != null && launch.Music != null && _raceMusicSong < 0)
                StartFallbackRaceMusic(launch.Music);

            LoadTraceOrSpawn();
            CreateCrafts();
        }

        /// <summary>
        /// The split screen's second camera and second HUD are authored in 20_Race.unity switched
        /// off, so the scene shows one view in the Editor and in a one-player race.  The split-
        /// screen race switches them on here; player 1's camera and HUD stay the single-player
        /// ones (RaceHud and RaceCamera reposition themselves for their player when split).
        /// </summary>
        void ApplySplitScreenObjects()
        {
            foreach (RaceCamera camera in FindObjectsByType<RaceCamera>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (camera.Player >= 2 && camera.gameObject.activeSelf != _splitScreen)
                    camera.gameObject.SetActive(_splitScreen);
            foreach (RaceHud hud in FindObjectsByType<RaceHud>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (hud.Player >= 2 && hud.gameObject.activeSelf != _splitScreen)
                    hud.gameObject.SetActive(_splitScreen);
        }

        void OnDestroy()
        {
            ReleaseRaceInput();
            if ((_paused || _configurationOpen) && _runner != null) _runner.enabled = true;
            if (pauseMenu != null && pauseMenu.IsOpen) pauseMenu.Close();
            UnwirePauseMenu();
            UnwireResults();
            if (results != null && results.IsOpen) results.Close();
            if (_runner != null) _runner.Attach(null);
            if (_craftShadows != null)
                for (int i = 0; i < _craftShadows.Length; i++)
                    if (_craftShadows[i] != null) _craftShadows[i].Destroy();
            if (_hostStarted || _machine != null) MachineHost.Stop();
            _hostStarted = false;
            _machine = null;
        }

        void OnApplicationQuit()
        {
            MachineHost.Stop();
            _hostStarted = false;
            _machine = null;
        }

        // ---------------------------------------------------------------- pause menu and configuration overlay

        public const string MenuSceneName = "11_Menus";

        /// <summary>True while the in-race pause popup (or its Configuration overlay) is up.</summary>
        public bool Paused => _paused;

        /// <summary>The scene's pause popup, once wired (null in a scene without one).</summary>
        public RacePauseMenu PauseMenu => pauseMenu;

        void WirePauseMenu()
        {
            if (pauseMenu == null) pauseMenu = FindFirstObjectByType<RacePauseMenu>();
            if (pauseMenu == null) return;
            if (!pauseMenu.Ready) pauseMenu.SetUp();
            pauseMenu.ContinueRequested -= OnContinueRequested;
            pauseMenu.ContinueRequested += OnContinueRequested;
            pauseMenu.ConfigurationRequested -= OnConfigurationRequested;
            pauseMenu.ConfigurationRequested += OnConfigurationRequested;
            pauseMenu.QuitRaceRequested -= OnQuitRaceRequested;
            pauseMenu.QuitRaceRequested += OnQuitRaceRequested;
            pauseMenu.ExitToDesktopRequested -= OnExitToDesktopRequested;
            pauseMenu.ExitToDesktopRequested += OnExitToDesktopRequested;
            pauseMenu.Close();
        }

        void UnwirePauseMenu()
        {
            if (pauseMenu == null) return;
            pauseMenu.ContinueRequested -= OnContinueRequested;
            pauseMenu.ConfigurationRequested -= OnConfigurationRequested;
            pauseMenu.QuitRaceRequested -= OnQuitRaceRequested;
            pauseMenu.ExitToDesktopRequested -= OnExitToDesktopRequested;
        }

        /// <summary>
        /// Escape (the Pause action) toggles the original's pause state (0x58D5E): phase 1 shows the
        /// four-row popup and freezes the simulation runner while it is up, and the same key resumes.
        /// The pause menu itself handles pointer hover, click and keyboard navigation.
        /// </summary>
        void Update()
        {
            SyncRuntimeState();
            if (_attract)
            {
                // 0x58D5E..0x58D70: while [0x54414] is set the pause button exits the race loop
                // (0x591CE, [0x592D4] = 1) back to the front end instead of opening the pause
                // popup; the attract race's quit keys (Enter/Space/mouse) are ignored (0x58D1F).
                if (!_raceOver && State != null && !_configurationOpen && !_configurationClosing && PausePressed())
                    GoToMenu(null);
                return;
            }

            // Debug cheat: Ctrl+W in a running Championship race completes the round as a
            // player win and returns to the menu's Championship review step.
            if (State != null && bootMode == RaceBootMode.Championship && !_raceOver &&
                !_paused && !_configurationOpen && !_configurationClosing &&
                ChampionshipCheatPressed())
            {
                FinishChampionshipRaceCheat();
                return;
            }

            if (!pauseMenuOnEscape || State == null) return;
            if (_raceOver || _configurationOpen || _configurationClosing) return;

            if (_paused)
            {
                if (PausePressed()) ClosePauseMenu();
                return;
            }

            if (_runner == null || !_runner.enabled) return;
            if (PausePressed()) OpenPauseMenu();
        }

        /// <summary>
        /// True while the vehicle is actually in the player's control: a live race past its
        /// start countdown, not frozen by the pause popup or Configuration overlay, and not the
        /// attract/AI demo or a recorded replay.  The Mouse scheme only takes motion while this
        /// holds; the original's countdown gate (0x51169) zeroes the axes and the pause stops
        /// the race loop.
        /// </summary>
        public bool PlayerInControl
        {
            get
            {
                if (State == null || _raceOver || _paused || _configurationOpen || _configurationClosing)
                    return false;
                if (_source != RaceSource.Original && _source != RaceSource.Transcribed) return false;
                if (_attract || aiPlayer || _replaying) return false;
                return State.Countdown == 0;
            }
        }

        /// <summary>
        /// Gates the Mouse scheme to player control and re-centres it on the way in: while
        /// <see cref="PlayerInControl"/> is false no motion is accumulated or sampled, and when
        /// control begins (the countdown reaching zero, or resuming from the pause popup) the
        /// host mouse axes and the guest's Mouse-scheme axes/counters are cleared, so motion
        /// made during the countdown or in the menus cannot steer the start.
        /// </summary>
        void SyncMouseControl()
        {
            bool active = PlayerInControl;
            if (_input == null)
            {
                _mouseControlActive = false;
                return;
            }
            if (active)
            {
                if (!_mouseControlActive)
                {
                    _input.ResetMouseAxes();
                    ResetGuestMouseDeflection();
                    _mouseControlActive = true;
                }
            }
            else
            {
                _input.ClearMouseMotion();
                _mouseControlActive = false;
            }
            _input.MouseControlActive = active;
        }

        /// <summary>
        /// Clears the Mouse-scheme deflection in the parked guest: the state block
        /// [0x54438]/[0x5443C], the live axis pair [0x54420]/[0x5442C] and the motion counters
        /// [0x1FBC8]/[0x1FBCA], for whichever player records use scheme 3.
        /// </summary>
        void ResetGuestMouseDeflection()
        {
            if (_machine == null) return;
            var p1 = MachineHost.Player1Controls;
            var p2 = _splitScreen ? MachineHost.Player2Controls : null;
            bool p1Mouse = p1 != null && ControlBinding.MachineScheme(p1.scheme) == ControlBinding.SchemeMouse;
            bool p2Mouse = p2 != null && ControlBinding.MachineScheme(p2.scheme) == ControlBinding.SchemeMouse;
            if (!p1Mouse && !p2Mouse) return;

            var zero = new byte[4];
            bool ok = true;
            if (p1Mouse)
            {
                ok &= _machine.Write(AxisStatePlayer1, zero, 4);
                ok &= _machine.Write(AxisLivePlayer1, zero, 4);
            }
            if (p2Mouse)
            {
                ok &= _machine.Write(AxisStatePlayer2, zero, 4);
                ok &= _machine.Write(AxisLivePlayer2, zero, 4);
            }
            ok &= _machine.Write(MouseMotionAddress, zero, 4);
            if (!ok && !_mouseMotionWriteWarned)
            {
                _mouseMotionWriteWarned = true;
                Debug.LogWarning("RaceSession: cannot reset the guest mouse axes", this);
            }
        }

        /// <summary>
        /// The running race owns the pointer: the original hides its software cursor (FUN_00020104
        /// at 0x58DC4) and its mouse scheme reads relative motion, so the host hides and locks the
        /// OS pointer while the race is live.  The pause popup, the Configuration overlay, the
        /// results screen and the front end are pointer-driven, so they get the visible, unlocked
        /// pointer back (the original's FUN_00020111 bracketing the pause and the menu screens).
        /// </summary>
        void SyncRuntimeState()
        {
            SyncMouseControl();
            bool racing = State != null && !_raceOver && !_paused && !_configurationOpen && !_configurationClosing;
            if (racing)
            {
                if (Cursor.lockState != CursorLockMode.Locked) Cursor.lockState = CursorLockMode.Locked;
                if (Cursor.visible) Cursor.visible = false;
                _cursorCaptured = true;
            }
            else if (_cursorCaptured)
            {
                ReleaseCursor();
            }
        }

        void ReleaseCursor()
        {
            _cursorCaptured = false;
            if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
            if (!Cursor.visible) Cursor.visible = true;
        }

        void ReleaseRaceInput()
        {
            ReleaseCursor();
            _mouseControlActive = false;
            if (_input != null)
            {
                _input.MouseControlActive = false;
                _input.ResetMouseAxes();
            }
        }

        bool PausePressed()
        {
            bool pressed = _input != null && _input.Pressed(InputRouter.ActionPause);
            if (!pressed)
            {
                var keyboard = Keyboard.current;
                pressed = keyboard != null && keyboard.escapeKey.wasPressedThisFrame;
            }
            return pressed;
        }

        /// <summary>Freezes the race and shows the pause popup (Continue Race / Configuration / Quit Race / Exit To Dos).</summary>
        public void OpenPauseMenu()
        {
            if (_paused || _configurationOpen || _configurationClosing) return;
            _paused = true;
            if (_runner != null) _runner.enabled = false;
            SyncMouseControl();
            SyncRuntimeState();
            WirePauseMenu();
            if (pauseMenu != null) pauseMenu.Open();
        }

        /// <summary>Continue Race (or Escape): hides the popup and resumes the race.</summary>
        public void ClosePauseMenu()
        {
            if (!_paused) return;
            _paused = false;
            _configurationFromPause = false;
            if (pauseMenu != null) pauseMenu.Close();
            SyncMouseControl();
            if (!_configurationOpen && !_configurationClosing && _runner != null)
                _runner.enabled = true;
            SyncRuntimeState();
        }

        void OnContinueRequested() => ClosePauseMenu();
        void OnConfigurationRequested() => OpenConfiguration();

        void OnQuitRaceRequested() => QuitRace();

        /// <summary>Quit Race (row 3): back to the front end; the machine is released with the scene.</summary>
        public void QuitRace()
        {
            _paused = false;
            if (pauseMenu != null) pauseMenu.Close();
            if (_runner != null) _runner.enabled = true;
            ReleaseRaceInput();
            var bootstrap = GameBootstrap.Instance != null ? GameBootstrap.Instance : FindFirstObjectByType<GameBootstrap>();
            if (bootMode == RaceBootMode.Championship && bootstrap != null) bootstrap.ClearChampionship();
            if (bootstrap != null) bootstrap.GoTo(MenuSceneName);
            else SceneManager.LoadScene(MenuSceneName);
        }

        void OnExitToDesktopRequested() => ExitToDesktop();

        /// <summary>Exit To Dos (row 4): the original's stack-restoring exit, Application.Quit here.</summary>
        public void ExitToDesktop()
        {
            _paused = false;
            if (pauseMenu != null) pauseMenu.Close();
            if (_runner != null) _runner.enabled = true;
            ReleaseRaceInput();
            Application.Quit();
        }

        /// <summary>
        /// Opens the Configuration scene additively over the frozen race (pause menu row 2, or a probe).
        /// Closing it unloads the scene: when it was opened from the pause menu the popup returns and
        /// the race stays paused, as FUN_00055FEA's restore at 0x58F95..0x58FF7 does.
        /// </summary>
        public void OpenConfiguration()
        {
            if (_configurationOpen || _configurationClosing) return;
            _configurationOpen = true;
            _configurationFromPause = _paused;
            if (_runner != null) _runner.enabled = false;
            SyncMouseControl();
            SyncRuntimeState();
            if (pauseMenu != null && pauseMenu.IsOpen) pauseMenu.Close();
            StartCoroutine(OpenConfigurationRoutine());
        }

        IEnumerator OpenConfigurationRoutine()
        {
            ConfigurationScreen screen = null;
            yield return ConfigurationScene.Load(true, loaded => screen = loaded);
            if (screen == null)
            {
                _configurationOpen = false;
                RestoreAfterConfiguration();
                yield break;
            }

            _configuration = screen;
            _configuration.CloseRequested += OnConfigurationClosed;
        }

        void RestoreAfterConfiguration()
        {
            bool fromPause = _configurationFromPause;
            _configurationFromPause = false;
            SyncMouseControl();
            if (fromPause && _paused)
            {
                if (_runner != null) _runner.enabled = false;
                if (pauseMenu != null) pauseMenu.Open();
                SyncRuntimeState();
                return;
            }
            if (!_configurationOpen && !_configurationClosing && _runner != null)
                _runner.enabled = true;
            SyncRuntimeState();
        }

        void OnConfigurationClosed()
        {
            if (_configurationClosing) return;
            _configurationClosing = true;
            if (_configuration != null) _configuration.CloseRequested -= OnConfigurationClosed;
            StartCoroutine(CloseConfigurationRoutine());
        }

        IEnumerator CloseConfigurationRoutine()
        {
            yield return ConfigurationScene.Unload();
            _configuration = null;
            _configurationClosing = false;
            _configurationOpen = false;
            RestoreAfterConfiguration();
        }

        void OnDisable()
        {
            ReleaseRaceInput();
            if ((_configurationOpen || _paused) && _runner != null) _runner.enabled = true;
            if (_configuration != null) _configuration.CloseRequested -= OnConfigurationClosed;
            _configuration = null;
            _configurationClosing = false;
            _configurationOpen = false;
            _configurationFromPause = false;
            _paused = false;
            if (pauseMenu != null && pauseMenu.IsOpen) pauseMenu.Close();
            if (results != null && results.IsOpen) results.Close();
        }

        // ---------------------------------------------------------------- content

        void LoadTrack()
        {
            try
            {
                if (!ContentPreview.EnsureStarted(null))
                {
                    Status = "no content source";
                    return;
                }

                string name = ContentRequirements.TrackName(trackId);
                byte[] trd, trc;
                ContentProblem problem;
                if (!ContentRuntime.Store.TryRead(ContentId.FromEntry(name, ".TRD"), out trd, out problem) ||
                    !ContentRuntime.Store.TryRead(ContentId.FromEntry(name, ".TRC"), out trc, out problem))
                {
                    Status = problem.ToString();
                    return;
                }

                _track = TrackModel.Parse(name.ToLowerInvariant(), trd, trc);
                byte[] cam;
                if (ContentRuntime.Store.TryRead(ContentId.FromEntry(name, ".CAM"), out cam, out problem))
                {
                    var parsed = CameraFile.Parse(cam, name + ".CAM");
                    if (parsed.Ok) _cameras = parsed.Value;
                    else Debug.LogError("RaceSession: " + parsed.Problem + " on " + name + ".CAM", this);
                }
                else
                {
                    Debug.LogError("RaceSession: " + problem + " on " + name + ".CAM", this);
                }
                _sky = TrackSky.ForTrack(name);
                ShowTrackObject(name);
            }
            catch (Exception e)
            {
                Status = e.Message;
                Debug.LogError("RaceSession: " + e.Message, this);
            }
        }

        /// <summary>
        /// Points the scene's track object at this race's track.  The race scene carries no specific
        /// track prefab: it either has a plain placeholder TrackMeshHydrator or none, in which case
        /// one is created under the race here.  The chosen track is always hydrated from its own
        /// .TRD/.TRC/.MAT/.PAL: the track is content, not a scene
        /// (docs/asset-pipeline.md; docs/formats/race-config.md, the track word [0x543FC]).
        /// </summary>
        void ShowTrackObject(string name)
        {
            if (trackObject == null)
                trackObject = FindFirstObjectByType<TrackMeshHydrator>(FindObjectsInactive.Include);
            if (trackObject == null)
            {
                var host = new GameObject("Track");
                var parent = transform.parent != null ? transform.parent : transform;
                host.transform.SetParent(parent, false);
                trackObject = host.AddComponent<TrackMeshHydrator>();
            }

            trackObject.ShowTrack(name.ToLowerInvariant() + ".trd");

            // Water reflection experiment (Tier B, docs/unity-plan.md): the flat-water tracks (CAN,
            // AMAZON, LONDON, NORWAY, HAWAII) reflect their water plane; other tracks keep the plain
            // water panels for now.  The component computes the plane once the hydrator's build has filled Built.
            var reflection = trackObject.GetComponent<WaterReflection>();
            if (WaterReflection.IsEnabledTrack(name))
            {
                if (reflection == null) reflection = trackObject.gameObject.AddComponent<WaterReflection>();
                reflection.TrackObject = trackObject;
                reflection.enabled = true;
            }
            else if (reflection != null)
            {
                reflection.enabled = false;
            }

            var doors = trackObject.GetComponent<RaceDoors>();
            if (doors == null) doors = trackObject.gameObject.AddComponent<RaceDoors>();
            doors.Configure(this, trackObject);
        }

        // ---------------------------------------------------------------- the original machine

        /// <summary>
        /// Starts the machine (on its own thread, owned by <see cref="MachineHost"/>): opening
        /// it builds the flat image from the user's SLIPSTRM.EXE and boots the DOS/4GW
        /// program; the host then walks the measured front-end script to the race while this
        /// scene keeps rendering.
        /// </summary>
        bool StartMachineBoot()
        {
            string source = ContentPreview.ResolveSourcePath();
            string exe = string.IsNullOrEmpty(source) ? "" : Path.Combine(source, "SLIPSTRM.EXE");
            // the machine opens its files in its own prepared folder (MachineRoot): CONFIG.INI and
            // the installed archive name are supplied there, the player's folder is left alone
            string resRoot = MachineRoot.Prepare(source) ?? source;
            // The normal way in is the recorded machine (docs/unity-plan.md section 0c): the
            // fixture is applied and the measured words are written, so the original's own
            // setup builds the race - about two seconds, no click script.  A missing fixture
            // is captured from the original first; the front-end walk stays as the fallback
            // when the machine cannot be started at all.
            string fixture = MachineHost.FixturePath(bootMode);
            bool canCapture = !string.IsNullOrEmpty(exe) && File.Exists(exe);
            if (bootMode == RaceBootMode.Championship &&
                (string.IsNullOrEmpty(fixture) || !File.Exists(fixture)))
            {
                // A mode-0x13 capture is produced when the machine can run.  If it cannot,
                // keep the fallback to the single-race fixture with the mode word written by
                // the plugin's Championship state.
                string fallback = MachineHost.FixturePath(RaceBootMode.SingleRace);
                if ((string.IsNullOrEmpty(fixture) || !canCapture) &&
                    !string.IsNullOrEmpty(fallback) && File.Exists(fallback))
                {
                    Debug.Log("RaceSession: no Championship fixture - booting from " +
                              Path.GetFileName(fallback) + " with the Championship state");
                    fixture = fallback;
                }
            }
            if (_debugReplay != null)
            {
                // The debug replay (docs/formats/results.md, "A recorded replay"): the machine
                // boots from the fixture with the recording installed and [0x543D9] = 1, so the
                // race loop's own replay branch restores the recorded snapshot and RNG and plays
                // the recorded controls - the original's Replay without a race having been run.
                if (fixture.Length == 0 || (!File.Exists(fixture) && !canCapture))
                {
                    Status = "the debug replay needs the race fixture - " + fixture + " is missing";
                    Debug.LogError("RaceSession: " + Status, this);
                    return false;
                }
                var replayConfig = _raceConfig.HasValue ? _raceConfig.Value
                                                        : RaceConfig.Track(bootMode, trackId, _loadout);
                if (!MachineHost.StartFromFixture(exe, resRoot, fixture, replayConfig, aiPlayer,
                                                  _debugReplay, _championship))
                {
                    string why = MachineHost.Error;
                    Status = "cannot boot the recorded replay from " + Path.GetFileName(_debugReplay) +
                             (why.Length > 0 ? ": " + why : "");
                    Debug.LogError("RaceSession: " + Status, this);
                    return false;
                }
                _hostStarted = true;
                Status = "booting the recorded replay from " + Path.GetFileName(_debugReplay);
                return true;
            }
            if (fixture.Length > 0 && (File.Exists(fixture) || canCapture))
            {
                var config = _raceConfig.HasValue ? _raceConfig.Value
                                                  : RaceConfig.Track(bootMode, trackId, _loadout);
                bool capturing = !File.Exists(fixture);
                if (!MachineHost.StartFromFixture(exe, resRoot, fixture, config, aiPlayer, _championship))
                {
                    Status = "cannot boot from " + Path.GetFileName(fixture);
                    Debug.LogError("RaceSession: " + Status, this);
                    return false;
                }
                _hostStarted = true;
                Status = capturing
                    ? "capturing " + Path.GetFileName(fixture) + " from the original machine"
                    : (config.TwoPlayer ? "booting the two-player race from " : "booting the original machine from ") +
                      Path.GetFileName(fixture);
                return true;
            }
            if (_splitScreen)
            {
                // no front-end walk can reach the two-player split: the menu flow that would set
                // the second binding record and the second player's record is the walk's own
                // route and has never been scripted, so the fixture is the only way in.
                Status = "two players needs a race fixture - " + fixture +
                         " is missing (SLIP_RACE_FIXTURE names one)";
                Debug.LogError("RaceSession: " + Status, this);
                return false;
            }
            if (bootMode == RaceBootMode.Championship)
            {
                // the measured front-end walk stops at the Championship countdown's sound wait
                // (FUN_0004B41F), so a Championship round needs a race-setup fixture.
                Status = "Championship needs a race fixture - " + fixture +
                         " is missing (SLIP_RACE_FIXTURE names one)";
                Debug.LogError("RaceSession: " + Status, this);
                return false;
            }
            // The attract race has no fixture of its own: the walk is the fallback, and its poke
            // puts the player's craft on the AI so the demo still drives itself (without the
            // one-lap limit and the random craft the fixture path's words carry).
            if (!MachineHost.Start(exe, resRoot, bootMode, aiPlayer || _attract, _loadout))
            {
                Status = "no SLIPSTRM.EXE in the content source - using the capture";
                Debug.LogError("RaceSession: " + Status, this);
                return false;
            }
            _hostStarted = true;
            Status = "booting the original machine";
            // The measured walk clicks the first Choose Track row (Arizona, track 6) and has no
            // measured route to another row, so it cannot carry a choice - say so rather than
            // present a race on a track the player did not pick.
            if (trackId != DefaultTrackId && !_attract)
                Debug.LogWarning("RaceSession: no fixture for " + bootMode + " - the measured walk starts " +
                                 "track " + DefaultTrackId + ", not " + trackId, this);
            // The walk's showroom click is the measured craft too (the Practice fixture's 7); the
            // showroom's craft is written by the fixture path only.
            if (bootMode == RaceBootMode.Practice && _raceConfig.HasValue && _raceConfig.Value.Vehicle > 0)
                Debug.LogWarning("RaceSession: no Practice fixture - the measured walk picks the scripted " +
                                 "craft, not vehicle " + _raceConfig.Value.Vehicle, this);
            return true;
        }

        /// <summary>Adopts the machine once it has reached the race.</summary>
        bool AdoptMachine()
        {
            if (!_hostStarted) return false;
            var machine = MachineHost.Current;
            if (machine == null)
            {
                string error = MachineHost.Error;
                if (error.Length == 0) return false;          // still booting
                _hostStarted = false;
                Status = error;
                // The fallback presents a capture, which is a one-record Practice field - not the
                // race the scene asks for.  Say so where it cannot be missed: this is how a machine
                // that failed to start used to look like a race with no opponents.
                Debug.LogError("RaceSession: " + error + " - presenting the capture instead", this);
                return false;
            }

            var state = machine.ReadState();
            if (state == null)
            {
                Status = "the machine has no state";
                MachineHost.Stop();
                _hostStarted = false;
                return false;
            }

            _machine = machine;
            _current.Restore(state);
            State = _current;
            _source = RaceSource.Original;
            // FUN_0005983D clears the axis blocks and drains the motion counters at race setup;
            // drop any motion accumulated while the machine booted and keep the Mouse scheme
            // off until the race is past its countdown.
            SyncMouseControl();
            SyncRaceMusic();
            // A debug replay is a race loop entered in its replay mode: like the results screen's
            // Replay, its return leaves the replayed records in the restored copy at 0x54A68 and
            // the screen's table is the recorded race's final one at 0x54444 (written with the
            // recording), which LoadResultsDrivers reads when the loop returns.
            if (_debugReplay != null) _replaying = true;
            _guestBaseMs = _machine.GuestMilliseconds;
            _simBaseMs = -1;
            _frameCount = 0;
            _frameHead = 0;
            RecordFrame(_machine.GuestMilliseconds);         // the presentation starts at the adopted frame
            _spawnRebased = NewestPlayerPlaced();
            Status = _debugReplay != null
                ? "original machine: recorded replay " + Path.GetFileName(_debugReplay)
                : "original machine: " + bootMode;
            CreateCrafts();
            UnityEngine.Debug.Log("session: adopted " + State.Drivers.Count + " driver record(s) at poll " +
                                  _machine.Polls + " (" + bootMode + ")");
            return true;
        }

        // ---------------------------------------------------------------- trace / fallback

        void LoadTraceOrSpawn()
        {
            if (!string.IsNullOrEmpty(tracePath))
            {
                string path = ResolvePath(tracePath);
                if (File.Exists(path))
                {
                    try
                    {
                        _trace = RaceTrace.Load(path);
                        _traceIndex = _trace.FirstDrivenRaceIndex();
                        if (_traceIndex < 0) _traceIndex = 0;
                        _current.Restore(_trace.RecordAt(_traceIndex));
                        State = _current;
                        _source = RaceSource.Trace;
                        if (_track != null && State.Track != 0 && State.Track != trackId)
                            Status = "trace is track " + State.Track + ", the scene is track " + trackId;
                        return;
                    }
                    catch (Exception e)
                    {
                        Status = "trace: " + e.Message;
                        Debug.LogError("RaceSession: cannot read " + path + ": " + e.Message, this);
                    }
                }
            }

            SpawnPracticeRace();
        }

        /// <summary>
        /// The spawn state of a Practice race, from the measured dump (docs/formats/records.md and
        /// tools/README.md "the course"): one driver record - the player, vehicle type 7, cash 750,
        /// field index 1, entity handle 0xAE, slot = the track's last slot - and entity 1 at that
        /// slot's origin with the player's handler.
        /// </summary>
        void SpawnPracticeRace()
        {
            var state = _current;
            state.Phase = GameplayConstants.RaceModePractice;
            state.Track = (ushort)trackId;
            state.Opponents = 10;

            state.Drivers.Count = 1;
            state.Drivers.SetVehicleType(RaceSimulation.PlayerRecord, 7);
            state.Drivers.SetCash(RaceSimulation.PlayerRecord, 750);
            state.Drivers.SetFieldIndex(RaceSimulation.PlayerRecord, 1);
            state.Drivers.SetEntityHandle(RaceSimulation.PlayerRecord, EntityRecordTable.HandleOf(1));
            state.Drivers.SetRank(RaceSimulation.PlayerRecord, 1);
            state.Drivers.SetWeaponsAbsent(RaceSimulation.PlayerRecord);

            int slot = _track != null ? _track.LastSlot : 0;
            state.Drivers.SetSlot(RaceSimulation.PlayerRecord, slot);

            state.Entities.SetHandler(1, PlayerHandler);
            if (_track != null)
            {
                var origin = _track.OriginOf(slot);
                state.Entities.SetX(1, origin.RawX);
                state.Entities.SetY(1, origin.RawY);
                state.Entities.SetZ(1, origin.RawZ);
                _forwards[1] = ForwardFromSlot(slot);
            }

            State = state;
            _source = RaceSource.Transcribed;
            var settings = ConfigurationSettings.EnsureLoaded();
            _race = new RaceSimulation(_track, state)
            {
                Difficulty = settings.difficulty,
                DamageEnabled = settings.damage,
            };
        }

        /// <summary>The direction a craft in this slot faces: towards the first slot it can reach.</summary>
        public Vector3 ForwardFromSlot(int slotOffset)
        {
            if (_track == null) return Vector3.forward;
            TrackSlot slot;
            if (!_track.TryGetSlot(slotOffset, out slot)) return Vector3.forward;

            var origin = slot.Origin;
            for (int k = 0; k < 3; k++)
            {
                int next = slot.Neighbour(k);
                if (next == 0) continue;
                TrackSlot other;
                if (!_track.TryGetSlot(next, out other)) continue;
                var d = new Vector3((other.Origin.RawX - origin.RawX) / 65536f,
                                    (other.Origin.RawY - origin.RawY) / 65536f,
                                    (other.Origin.RawZ - origin.RawZ) / 65536f);
                if (d.sqrMagnitude > 0.0001f) return d.normalized;
            }
            return Vector3.forward;
        }

        // ---------------------------------------------------------------- crafts

        /// <summary>
        /// One craft per driver record, assembled from the model that record's vehicle type names:
        /// the race loader picks `RACER&lt;type-1&gt;.ART` from the table at 0x54D78 with the type
        /// word at record +0x00 (0x588A5..0x588B7), so type 1 is RACER0 and type 10 is RACER9.
        /// The opponents therefore get their own ships, not the player's.
        ///
        /// The field is exactly the driver records - the original's race loader is what builds it,
        /// and nothing else in the entity list is a car (its other members are projectiles and the
        /// like, whose own model is a rule still to read).  A capture therefore presents its own
        /// records too; presenting extra entities as ships would be an invention, not a reading.
        ///
        /// Idempotent, because a record names its entity late: the handle at `+0x1A` is written by
        /// the original's own spawn pass, so at the race's *first* frame - the moment the machine is
        /// adopted - it is still 0.  Creating the crafts once there left the field empty; the loop
        /// skips what exists and creates what has appeared, so the next placement fills the grid.
        /// </summary>
        void EnsureCrafts()
        {
            if (State == null) return;
            if (_crafts == null)
            {
                _crafts = new Transform[EntityRecordTable.Records];
                _craftHeads = new Transform[EntityRecordTable.Records];
                _craftLasersLeft = new Transform[EntityRecordTable.Records];
                _craftLasersRight = new Transform[EntityRecordTable.Records];
                _craftRenderers = new Renderer[EntityRecordTable.Records][];
                _craftShadows = new CraftShadow[EntityRecordTable.Records];
            }

            int records = Mathf.Min(State.Drivers.Count, Slipstream.Sim.DriverRecordTable.MaxRecords);
            for (int r = 0; r < records; r++)
            {
                int entity = RaceSimulation.EntityIndexOf(State.Drivers.EntityHandle(r));
                if (entity < 0 || entity >= EntityRecordTable.Records) continue;
                if (_crafts[entity] != null) continue;              // already there
                // the human records are the ones FUN_00058448 marks +0x02 = 0 (player 1) or 1 (player 2)
                int slot = State.Drivers.PlayerSlot(r);
                bool player = slot <= 1;

                string model = "racer" + Mathf.Clamp(State.Drivers.VehicleType(r) - 1, 0, 9) + ".art";
                var go = new GameObject((player ? "Player " : "Opponent ") + r + " (" + model + ")");
                go.transform.SetParent(transform, false);
                go.transform.localScale = Vector3.one * CraftScale;
                AttachCraft(go, model, out string problem);
                if (problem != null)
                {
                    Status = problem;
                    Debug.LogError("RaceSession: " + problem, go);
                }

                _crafts[entity] = go.transform;
                _craftHeads[entity] = FindAnchor(go.transform, "head");
                _craftLasersLeft[entity] = FindAnchor(go.transform, "lasl");
                _craftLasersRight[entity] = FindAnchor(go.transform, "lasr");
                _craftRenderers[entity] = go.GetComponentsInChildren<Renderer>(true);
                // the vehicle shadow: the model's bank-2 silhouette (docs/race-screen.md,
                // "The vehicle shadows"); a model without one simply has none
                _craftShadows[entity] = CraftShadow.Attach(model, null);
                if (player)
                {
                    _cockpits[slot + 1] = _craftHeads[entity];
                    if (_track != null) _forwards[slot + 1] = ForwardFromSlot(State.Drivers.Slot(r));
                }
            }
        }

        void CreateCrafts()
        {
            EnsureCrafts();
            PlaceCrafts();
        }

        /// <summary>Attaches a model assembly (a ship or the DRONE) under <paramref name="root"/>.</summary>
        public void AttachModel(GameObject root, string model, out string problem) =>
            AttachCraft(root, model, out problem);

        /// <summary>The ship assembly on a craft root: the baked prefab in the Editor, the archive in a player.</summary>
        void AttachCraft(GameObject root, string model, out string problem)
        {
            problem = null;
#if UNITY_EDITOR
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                ContentPaths.BakedPath("Assemblies", model + ".prefab"));
            if (prefab != null)
            {
                var instance = (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(prefab, root.transform);
                instance.transform.localPosition = Vector3.zero;
                instance.transform.localRotation = Quaternion.identity;
                CentreOnBounds(root.transform);
                return;
            }
#endif
            var assembly = new GameObject("Assembly");
            assembly.transform.SetParent(root.transform, false);
            assembly.transform.localRotation = Quaternion.identity;
            var hydrator = assembly.AddComponent<ShipAssemblyHydrator>();
            hydrator.Configure(model, materialId, ContentRequirements.TrackName(trackId).ToLowerInvariant() + ".pal");
            // AddComponent ran the hydrator's OnEnable while its ids were still empty, so the load has
            // to be asked for here - the same call VehicleModelView and TrackGlobeView make.  It
            // completes synchronously (ContentStore.ReadAsync is a finished task), so the renderers
            // below are the assembled ones.
            ContentPreview.EnsureStarted(null);
            var loading = hydrator.LoadContentAsync();
            if (hydrator.Assembly == null || hydrator.MeshCount == 0)
                problem = "the craft model " + model + " did not hydrate" +
                          (hydrator.LastProblem != null ? ": " + hydrator.LastProblem : "");
        }

        /// <summary>
        /// Moves a model so its own bounding-box centre sits on the entity position: the .ART nodes are
        /// placed relative to the file's own origin, which need not be the craft's centre of mass.
        /// </summary>
        static void CentreOnBounds(Transform root)
        {
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return;

            var bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);

            Vector3 localCentre = root.InverseTransformPoint(bounds.center);
            localCentre.y = 0f;
            for (int i = 0; i < root.childCount; i++)
                root.GetChild(i).localPosition -= localCentre;
        }

        /// <summary>A mount anchor by tag ("mount[2] head"), found anywhere in the assembly.</summary>
        static Transform FindAnchor(Transform root, string tag)
        {
            foreach (var child in root.GetComponentsInChildren<Transform>(true))
                if (child != root && child.name.IndexOf(tag, System.StringComparison.OrdinalIgnoreCase) >= 0)
                    return child;
            return null;
        }

        // ---------------------------------------------------------------- stepping

        /// <summary>One original frame: the runner calls this (once per simulation step).</summary>
        public void Step(in SimFrame frame)
        {
            // FUN_00012B8E runs once per race-loop frame, before the view is drawn.
            if (_sky != null)
                TrackSky.Advance(ref _skyNearAccumulator, ref _skyFarAccumulator, _sky.ScrollSpeed, frame.DeltaScale);

            if (_source == RaceSource.None)
            {
                if (!AdoptMachine())
                {
                    if (_hostStarted || MachineHost.Booting) return;   // the machine is still booting
                    LoadTraceOrSpawn();                               // it failed: present the capture
                    CreateCrafts();
                }
            }
            if (State == null) return;
            SyncMouseControl();

            if (_source == RaceSource.Original)
            {
                StepOriginal(frame);
                return;
            }

            if (_trace != null)
            {
                // The harness captures one record per frame (SLIP_SIM_SNAPSHOT's default cadence is
                // 0x10000 polls, "a frame", tools/recomp32/simstate.h), so a step consumes one record.
                if (_traceIndex + 1 < _trace.Count)
                {
                    _traceIndex++;
                    _current.Restore(_trace.RecordAt(_traceIndex));
                }
                State = _current;
                // A capture is one frame per step: the runner's own clock is its timeline.
                _simNowMs = frame.Milliseconds;
                RecordFrame(frame.Milliseconds);
                return;
            }

            var sample = _input != null ? _input.Sample(frame.DeltaScale) : default;
            _race.Step(new RaceInput(sample.Yaw, sample.Pitch, sample.Roll, sample.Buttons), frame);
            if (!ReferenceEquals(_race.State, _current)) _race.State.CopyTo(_current);
            State = _current;
            SyncMouseControl();
            _simNowMs = frame.Milliseconds;
            RecordFrame(frame.Milliseconds);
        }

        /// <summary>
        /// One step of the recompiled original.  The controls go in first (the machine applies them at
        /// the frame boundary it is parked on), then the machine runs whole frames until its *own* clock
        /// has reached the moment this step represents - so the race keeps the original's speed and a
        /// render frame may see 0, 1 or N frames (D1).
        ///
        /// The frames are stepped one at a time rather than in one native call because a race frame
        /// lasts 71-114 ms on the machine's clock: five of six steps run nothing, and after a hitch one
        /// step can run several.  Each frame goes into the history with its own clock, which is what the
        /// presentation interpolates between (FrameTimeline); a step that ran two frames and kept only
        /// the second would present the pair as one 170 ms jump.
        /// </summary>
        void StepOriginal(in SimFrame frame)
        {
            SyncMouseControl();
            var sample = _input != null ? _input.Sample(frame.DeltaScale) : default;
            _machine.SetControls(ControlsOf(sample, KeysForGuest(MachineHost.Player1Controls)));
            SendFreeCameraKeys();
            var second = default(InputSample);
            if (_splitScreen)
            {
                // FUN_00059869 reads the second binding record (0x492CA) into [0x5442C..0x54430]
                // whenever [0x543DF] names a second player (docs/formats/records.md)
                second = _input != null ? _input.SampleSecond(frame.DeltaScale) : default;
                _machine.SetControls2(ControlsOf(second, KeysForGuest(MachineHost.Player2Controls)));
            }
            if (_mouseControlActive) FeedMouseMotion(sample, second);
            SendAxes(sample, second);

            if (_simBaseMs < 0) _simBaseMs = frame.Milliseconds;
            long target = (long)_guestBaseMs + (long)(frame.Milliseconds - (uint)_simBaseMs);
            _simNowMs = target;

            for (int ran = 0; ran < 8 && _machine.GuestMilliseconds < (ulong)Math.Max(0, target); ran++)
            {
                ulong before = _machine.GuestMilliseconds;
                if (!_machine.Step())
                {
                    Status = _machine.Status.Length > 0 ? _machine.Status : "the machine stopped";
                    if (_machine.Ended) OnRaceLoopReturned();
                    break;
                }
                PushFrame(_machine.GuestMilliseconds);
                SyncMouseControl();

                if (!_spawnRebased && NewestPlayerPlaced())
                {
                    RebaseAfterLoad(frame.Milliseconds);
                    break;
                }

                // What the loop chases is the guest's own clock (`[0x12e54]`, the 70 Hz retrace
                // accumulator, docs/formats/clock.md).  A frame that did not move it is not progress:
                // nothing this step can run will reach the target, so the remaining frames would only
                // burn host time.  Measured 2026-12-12: a machine whose clock had stalled (the
                // retrace interrupt was not being delivered) ran the full eight-frame cap on every
                // step, 64 machine frames per rendered frame, and the scene fell to 1 fps.
                if (_machine.GuestMilliseconds == before)
                {
                    NoteStalledClock();
                    break;
                }
                _clockStalled = false;
            }
            State = _current;
        }

        /// <summary>
        /// The external camera's held movement keys (FUN_00044FB4, docs/race-screen.md section 3):
        /// numpad +/-, Insert/Delete, Page Up/Down and left Shift.  FUN_00020514 reads the held bit
        /// of the guest's key table, so each key is delivered as a held key and the machine's own
        /// 0x44FB4 does the zoom, the clearance clamp and the basis rotation.
        /// </summary>
        void SendFreeCameraKeys()
        {
            if (_input == null) return;
            RaceViews.FreeCameraKey[] keys = RaceViews.FreeCameraKeys;
            for (int i = 0; i < keys.Length; i++)
                _machine.HoldKey(keys[i].Scan, _input.Held(keys[i].Action));
        }

        /// <summary>True when the session's last-read state has the player's craft (or both
        /// split-screen crafts) at a spawned position (<see cref="IsPlayerPlaced"/>).</summary>
        bool NewestPlayerPlaced()
        {
            if (!IsPlayerPlaced(_current)) return false;
            return !_splitScreen || IsPlayerPlaced(_current, 2);
        }

        /// <summary>
        /// The first frame after a race is adopted carries the rest of the original's load (the
        /// spawn pass and the track build).  On the fast machine it finishes in a fraction of a
        /// second but still advances the guest clock by seconds to come (6.7 s on CHICAGO,
        /// 5.4 s on CAN): pacing from the adopted frame would hold every later frame back until
        /// real time caught up with that jump, and the presentation's delay (1.3 x the frame
        /// span) would keep the pre-spawn adopted frame in the blend.  The loading cover waits
        /// for both blended frames to be placed, so it then stayed up for those seconds.  The
        /// spawn frame is the start of the race timeline instead: rebase pacing and history there.
        /// </summary>
        void RebaseAfterLoad(double runnerMs)
        {
            _spawnRebased = true;
            _guestBaseMs = _machine.GuestMilliseconds;
            _simBaseMs = (long)runnerMs;
            _simNowMs = _guestBaseMs;
            _frameCount = 0;
            _frameHead = 0;
            _presentOlder = -1;
            _presentAlpha = 1f;
            _presentDelayMs = 0;
            RecordFrame(_machine.GuestMilliseconds);
        }

        // ---------------------------------------------------------------- the end of the race

        /// <summary>The scene's results screen, once wired (null in a scene without one).</summary>
        public RaceResults Results => results;

        /// <summary>True once the race loop returned and the results (or the front end) are up.</summary>
        public bool RaceOver => _raceOver;

        /// <summary>
        /// The original's race loop FUN_000586F2 has returned - the machine's entry is that loop, so
        /// its return is the normal end of the race ([0x592D4] = 0, set at 0x591EB).  The rest of
        /// the original's tail is the front end's: 0x55BC9 reads the result, 0x55BDF calls the results
        /// screen FUN_0005A820, 0x55BF5 runs FUN_000422EC (the best-lap update) and 0x55C04 jumps back
        /// to the menu loop.  The port presents that screen itself, in a scene-authored Canvas, so
        /// the machine is parked here and the records it just wrote are the screen's data.
        /// </summary>
        void OnRaceLoopReturned()
        {
            if (_raceOver) return;
            _raceOver = true;
            bool replay = _replaying;
            _replaying = false;

            // the state after the last frame the loop ran (FUN_0005A461 has written the totals)
            var final = _machine != null ? _machine.ReadState() : null;
            if (final != null)
            {
                _current.Restore(final);
                State = _current;
                // a replayed loop ends on its exhausted recording (0x591CE, before FUN_0005A461);
                // the results screen's records are the array at 0x54444 it was opened with
                if (replay) LoadResultsDrivers();
            }
            if (_runner != null) _runner.enabled = false;
            if (pauseMenu != null && pauseMenu.IsOpen) pauseMenu.Close();
            _paused = false;
            if (_input != null) _input.ClearMouseMotion();
            SyncRuntimeState();

            if (_attract)
            {
                // FUN_000557B6's attract loop (0x558D9..0x558E5): AX = FUN_0005A7F8's answer, i.e.
                // the word [0x592D4] the race loop left (0 = normal end at 0x591EB, 1 = the quit
                // path at 0x591CE).  A normal end repeats the attract race at 0x55843 - a new
                // random track and vehicle, no results screen; the quit path restores the front
                // end's flags (0x558EB..0x5590D) and goes back to the menu.
                if (AttractResult() == 0)
                {
                    StartNextAttractRace();
                    return;
                }
                GoToMenu(null);
                return;
            }

            if (bootMode == RaceBootMode.Practice)
            {
                // the Practice branch of FUN_000559D8 has no results screen: the race loop returns
                // straight to the front end
                GoToMenu(null);
                return;
            }

            WireResults();
            if (results == null)
            {
                Debug.LogWarning("RaceSession: the race is over but the scene has no results screen", this);
                return;
            }

            results.Show(trackId, State != null ? State.Drivers : null, !_splitScreen);
        }

        /// <summary>[0x592D4]: the race loop's answer to the front end - 0 normal end, 1 quit (0x591CE).</summary>
        public const uint RaceResultAddress = 0x592D4u;

        int AttractResult()
        {
            var raw = _machine != null ? _machine.Read(RaceResultAddress, 2) : null;
            return raw != null && raw.Length == 2 ? raw[0] | (raw[1] << 8) : 1;
        }

        /// <summary>
        /// The attract loop's repeat (0x558D9 -> 0x55843): the next random track and vehicle (each
        /// different from the race just run, 0x55860/0x5587A) and the race scene loaded again with
        /// that configuration.
        /// </summary>
        void StartNextAttractRace()
        {
            var bootstrap = GameBootstrap.Instance != null ? GameBootstrap.Instance
                                                           : FindFirstObjectByType<GameBootstrap>();
            if (bootstrap == null)
            {
                Debug.LogWarning("RaceSession: the attract race ended and there is no GameBootstrap", this);
                return;
            }
            var next = bootstrap.Attract.NextRace();
            Debug.Log("RaceSession: attract race on track " + trackId + " ended - next attract race on track " +
                      next.TrackId + ", vehicle " + next.Vehicle);
            bootstrap.StartRace(MenuController.RaceSceneName, next);
        }

        void WireResults()
        {
            if (results == null) results = FindFirstObjectByType<RaceResults>(FindObjectsInactive.Include);
            if (results == null) return;
            if (!results.Ready) results.SetUp();
            results.ReplayRequested -= OnResultsReplay;
            results.ReplayRequested += OnResultsReplay;
            results.ContinueRequested -= OnResultsContinue;
            results.ContinueRequested += OnResultsContinue;
        }

        void UnwireResults()
        {
            if (results == null) return;
            results.ReplayRequested -= OnResultsReplay;
            results.ContinueRequested -= OnResultsContinue;
        }

        void OnResultsReplay() => ReplayRace();
        void OnResultsContinue() => ContinueFromResults();

        /// <summary>
        /// Replay (the results screen's row 1): FUN_0005A80C sets [0x543D9] = 1 and calls the race
        /// loop again, inside the same screen and on the same machine (docs/formats/results.md).
        /// The loop's replay branch restores the driver-record snapshot and the RNG state saved at
        /// the race setup's entry and plays back the controls the key recorder captured while the
        /// race ran, so the same race runs again with the same inputs - not a new race.  While
        /// the source is the original machine it is driven into that replay in place; a capture
        /// or the transcription has no machine or recorder, so it reloads the race scene with the
        /// same RaceConfig (the same race's words) instead.
        /// </summary>
        public void ReplayRace()
        {
            if (_source == RaceSource.Original && _machine != null && _raceOver)
            {
                if (_machine.ReplayRace(trackId))
                {
                    StartReplay();
                    return;
                }
                Debug.LogWarning("RaceSession: the machine refused the replay (" + _machine.Status +
                                 ") - reloading the race instead", this);
            }

            var bootstrap = GameBootstrap.Instance != null ? GameBootstrap.Instance
                                                           : FindFirstObjectByType<GameBootstrap>();
            if (bootstrap == null)
            {
                Debug.LogWarning("RaceSession: there is no GameBootstrap to replay the race", this);
                return;
            }

            RaceConfig race;
            if (_raceConfig.HasValue) race = _raceConfig.Value;
            else
            {
                try { race = RaceConfig.Track(bootMode, trackId, _loadout); }
                catch (ArgumentOutOfRangeException e)
                {
                    Debug.LogWarning("RaceSession: cannot replay track " + trackId + ": " + e.Message, this);
                    return;
                }
            }
            bootstrap.StartRace(MenuController.RaceSceneName, race);
        }

        /// <summary>The machine is parked at the replay's first frame (the setup re-entered the race loop
        /// with [0x543D9] = 1): hide the results screen, restart the presentation's frame ring at
        /// the replay's own guest clock and re-enable the runner.  The race's music is picked
        /// again, as the setup repeats on re-entry.  When the replayed race loop returns,
        /// OnRaceLoopReturned shows the results screen again - the original's 0x5ABEF loops back
        /// into the screen's entry at 0x5A888.
        /// </summary>
        void StartReplay()
        {
            if (results != null) results.Close();
            _raceOver = false;
            _replaying = true;
            _paused = false;
            _clockStalled = false;

            var state = _machine.ReadState();
            if (state != null)
            {
                _current.Restore(state);
                State = _current;
            }

            _frameCount = 0;
            _frameHead = 0;
            _presentOlder = -1;
            _presentAlpha = 1f;
            _presentDelayMs = 0;
            _guestBaseMs = _machine.GuestMilliseconds;
            _simBaseMs = -1;
            _simNowMs = _guestBaseMs;
            RecordFrame(_machine.GuestMilliseconds);
            _spawnRebased = NewestPlayerPlaced();
            Status = "original machine: replay";

            _raceMusicSong = -1;
            _raceMusicTheme = -1;
            SyncRaceMusic();
            if (_raceMusicSong < 0)
            {
                var bootstrap = GameBootstrap.Instance != null ? GameBootstrap.Instance
                                                               : FindFirstObjectByType<GameBootstrap>();
                if (bootstrap != null && bootstrap.Music != null)
                    StartFallbackRaceMusic(bootstrap.Music);
            }
            if (_runner != null) _runner.enabled = true;
            if (_input != null) _input.ClearMouseMotion();
            SyncRuntimeState();
        }

        void StartFallbackRaceMusic(MusicPlayer music)
        {
            _raceMusicSong = MusicTracks.PickRaceIndex();
            _raceMusicTheme = -1;
            music.Play(MusicTracks.Race[_raceMusicSong]);
        }

        /// <summary>
        /// Reads the race sequence's own song (0x59312) and resolved theme (0x5930a) and hands
        /// them to the HMI player: a new song calls Play, and a new resolved theme calls SetTheme
        /// with the 0x80 branch bit FUN_000624F2 adds (the 10 s check at 0x590b6..0x5916b).
        /// </summary>
        void SyncRaceMusic()
        {
            if (_machine == null) return;
            var bootstrap = GameBootstrap.Instance != null ? GameBootstrap.Instance
                                                           : FindFirstObjectByType<GameBootstrap>();
            MusicPlayer music = bootstrap != null ? bootstrap.Music : null;
            if (music == null) return;

            var raw = new byte[4];
            if (_machine.Read(RaceMusic.SongAddress, raw, 4))
            {
                int song = raw[0] | (raw[1] << 8) | (raw[2] << 16) | (raw[3] << 24);
                if (song >= 0 && song < MusicTracks.Race.Length && song != _raceMusicSong)
                {
                    _raceMusicSong = song;
                    _raceMusicTheme = -1;
                    music.Play(MusicTracks.Race[song]);
                }
            }

            if (!_machine.Read(RaceMusic.ThemeAddress, raw, 4)) return;
            int theme = raw[0] | (raw[1] << 8) | (raw[2] << 16) | (raw[3] << 24);
            if (theme < 0 || theme == _raceMusicTheme) return;
            _raceMusicTheme = theme;
            music.SetTheme(RaceMusic.BranchId(theme));
        }

        /// <summary>
        /// The table the results screen shows: 0x5A820 was handed the record array at 0x54444
        /// (0x55BDA, kept in [0x5ACF0]) and re-enters itself with that pointer after a replay
        /// (0x5ABEF -> 0x5A888).  A replay works on the restored copy at 0x54A68 through
        /// [0x592D0] and ends when its recording runs out (0x591CE, [0x592D4] = 1, before
        /// FUN_0005A461), so after a replay the screen shows the first race's final records -
        /// the same table, the replay being the same race.
        /// </summary>
        void LoadResultsDrivers()
        {
            var raw = new byte[2 + Slipstream.Sim.DriverRecordTable.Bytes];
            if (!_machine.Read(0x54444u, raw, raw.Length)) return;
            ushort count = (ushort)(raw[0] | (raw[1] << 8));
            State.Drivers.Load(raw, 2, count);
        }

        /// <summary>
        /// Continue (the results screen's row 2), the original's 0x55BE4..0x55C04:
        /// FUN_000422EC inserts each human player's best lap into the track's table, FUN_00042389
        /// reads a name for every entry it filled, and FUN_0005A820's unlock step advances the
        /// allowed-track count when the player finished in the top four on the frontier track.
        /// Then the front end comes back, with any new entry's name still to be typed there.
        /// </summary>
        public void ContinueFromResults()
        {
            var book = FastLapBook.EnsureLoaded();
            var drivers = State != null ? State.Drivers : null;

            List<FastLapEntry> inserted = book.Record(trackId, drivers);

            if (!_splitScreen && bootMode != RaceBootMode.Championship && drivers != null)
            {
                int playerRecord = drivers.FindPlayerRecord(1);
                if (playerRecord >= 0)
                    book.TryUnlock(trackId, drivers, drivers.VehicleType(playerRecord));
            }
            book.Save();

            var bootstrap = GameBootstrap.Instance != null ? GameBootstrap.Instance
                                                           : FindFirstObjectByType<GameBootstrap>();
            if (bootstrap != null)
                for (int i = 0; i < inserted.Count; i++) bootstrap.QueueNameEntry(trackId, inserted[i]);

            if (bootMode == RaceBootMode.Championship)
            {
                if (_championship == null)
                    _championship = bootstrap != null && bootstrap.Championship != null
                        ? bootstrap.Championship
                        : ChampionshipSeries.NewGame(0, ConfigurationSettings.EnsureLoaded().difficulty);
                if (drivers != null) _championship.ApplyRaceResult(drivers);
                if (bootstrap != null) bootstrap.BeginChampionshipReview(_championship);
            }

            GoToMenu(bootstrap);
        }

        static bool ChampionshipCheatPressed()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null || !keyboard.wKey.wasPressedThisFrame) return false;
            return keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed;
        }

        /// <summary>
        /// Debug cheat for exercising the Championship series without driving every race: called
        /// by Ctrl+W while a Championship race is running (and directly by tests).  It marks every
        /// record finished with the player first (the remaining records take places 2..count),
        /// runs the series' points step (FUN_000561cf) on that table, stops the machine, and goes
        /// back to the front end with the post-race review request so Championship Positions /
        /// Final Positions opens there.  The results screen and the best-lap book are skipped.
        /// </summary>
        public bool FinishChampionshipRaceCheat()
        {
            if (bootMode != RaceBootMode.Championship || _raceOver || State == null) return false;

            var bootstrap = GameBootstrap.Instance != null ? GameBootstrap.Instance
                                                           : FindFirstObjectByType<GameBootstrap>();
            var series = _championship != null ? _championship : (bootstrap != null ? bootstrap.Championship : null);
            if (series == null)
            {
                series = ChampionshipSeries.NewGame(0, ConfigurationSettings.EnsureLoaded().difficulty);
                _championship = series;
            }

            var drivers = State.Drivers;
            int count = Mathf.Min((int)drivers.Count, Slipstream.Sim.DriverRecordTable.MaxRecords);
            if (count <= 0) return false;
            int player = drivers.FindPlayerRecord(1);
            if (player < 0 || player >= count) player = 0;

            int rank = 1;
            for (int r = 0; r < count; r++)
            {
                if (r == player) continue;
                drivers.SetFinished(r, true);
                drivers.SetRank(r, (ushort)(++rank));
            }
            drivers.SetFinished(player, true);
            drivers.SetRank(player, 1);

            series.ApplyRaceResult(drivers);
            _championship = series;
            _raceOver = true;
            _paused = false;
            if (pauseMenu != null && pauseMenu.IsOpen) pauseMenu.Close();
            if (_runner != null) _runner.enabled = false;
            if (results != null && results.IsOpen) results.Close();
            ReleaseRaceInput();
            if (_machine != null || _hostStarted)
            {
                MachineHost.Stop();
                _machine = null;
                _hostStarted = false;
            }

            if (bootstrap != null)
            {
                bootstrap.BeginChampionshipReview(series);
                GoToMenu(bootstrap);
            }
            else
            {
                SceneManager.LoadScene(MenuSceneName);
            }
            Debug.Log("RaceSession: Ctrl+W Championship cheat - round " + series.Round +
                      " won by the player; returning to the menu review");
            return true;
        }

        void GoToMenu(GameBootstrap bootstrap)
        {
            ReleaseRaceInput();
            if (bootstrap == null)
                bootstrap = GameBootstrap.Instance != null ? GameBootstrap.Instance
                                                           : FindFirstObjectByType<GameBootstrap>();
            if (bootstrap != null) bootstrap.GoTo(MenuSceneName);
            else SceneManager.LoadScene(MenuSceneName);
        }

        /// <summary>True once the machine's clock has been seen to stall (a report, not a repair).</summary>
        bool _clockStalled;
        void NoteStalledClock()
        {
            if (_clockStalled) return;
            _clockStalled = true;
            Debug.LogWarning("RaceSession: the machine's clock ([0x12e54]) is not advancing - the race's " +
                             "own time is frozen, so it will not progress", this);
        }

        /// <summary>
        /// Appends the machine's parked state to the presentation's history.  The state is read once
        /// and copied twice, so <see cref="State"/> keeps being the newest frame (the HUD's numbers)
        /// while the history keeps the sequence the poses are blended across.
        /// </summary>
        void PushFrame(double guestMs)
        {
            var state = _machine.ReadState();
            if (state == null) return;
            _current.Restore(state);
            SyncRaceMusic();
            RecordFrame(guestMs);
            var advanced = OriginalFrameAdvanced;
            if (advanced != null) advanced();
        }

        /// <summary>Appends the current state to the history (FrameTimeline's timeline).</summary>
        void RecordFrame(double ms)
        {
            int slot;
            if (_frameCount < _frames.Length)
            {
                slot = (_frameHead + _frameCount) % _frames.Length;
                _frameCount++;
            }
            else
            {
                slot = _frameHead;                        // the oldest slot becomes the newest frame
                _frameHead = (_frameHead + 1) % _frames.Length;
            }
            _current.CopyTo(_frames[slot]);
            _frameMs[slot] = ms;
            FrameSerial++;

            // The presentation's delay is one original frame plus a margin, so the render moment
            // always has a frame after it to interpolate towards.  It follows slowly: a delay that
            // jumped with each frame's own length would move the picture backwards whenever the
            // machine took longer, which is exactly the snap a player notices on a turn.
            if (_frameCount < 2 || presentationDelayFrames <= 0f) { _presentDelayMs = 0; return; }
            double span = FrameTimeline.Span(OrderedTimes(), _frameCount);
            double want = span * presentationDelayFrames;
            _presentDelayMs = _presentDelayMs <= 0 ? want
                            : _presentDelayMs + (want - _presentDelayMs) * DelayFollow;
        }

        /// <summary>How fast the presentation's delay follows the frame length (per original frame).</summary>
        const double DelayFollow = 0.08;

        /// <summary>
        /// The frames' guest clocks, oldest first.  Fills the scratch array the ring is copied into,
        /// because FrameTimeline's search takes contiguous times.
        /// </summary>
        double[] OrderedTimes()
        {
            for (int i = 0; i < _frameCount; i++)
                _frameTimes[i] = _frameMs[(_frameHead + i) % _frames.Length];
            return _frameTimes;
        }

        /// <summary>The history's <paramref name="index"/>-th frame, oldest first.</summary>
        RaceState FrameAt(int index) => _frames[(_frameHead + index) % _frames.Length];

        /// <summary>True when the player's guest record runs the keyboard scheme: only that one
        /// turns the directions into keys and ramps them (FUN_00059a05); a joystick scheme reads
        /// the gameport instead (<see cref="SendAxes"/>), and the mouse scheme reads its own
        /// motion counters (<see cref="FeedMouseMotion"/>).</summary>
        static bool KeysForGuest(ControlBinding binding) =>
            binding == null || ControlBinding.MachineScheme(binding.scheme) == ControlBinding.SchemeKeyboard;

        /// <summary>
        /// The mouse scheme's motion counts: FUN_00059904 scheme 3 drains [0x1FBC8]/[0x1FBCA]
        /// through FUN_000200B0, adds dx &lt;&lt; 5 / dy &lt;&lt; 6 to the axes and clamps them.
        /// FUN_00020068 adds every timer tick's INT 33h counts into those words, and the race
        /// frame drains them once every 71-114 ms (five to eight 70 Hz steps), so the host
        /// <b>adds</b> each step's counts into the parked guest's words rather than overwriting
        /// them - the motion of all the steps between two race frames must survive until the
        /// guest's own drain.  The counters go to whichever record uses the scheme (the
        /// original's first matching record drains them once).  Only called while the vehicle is
        /// in the player's control (<see cref="PlayerInControl"/>).
        /// </summary>
        void FeedMouseMotion(in InputSample first, in InputSample second)
        {
            if (!_mouseControlActive) return;
            var p1 = MachineHost.Player1Controls;
            var p2 = _splitScreen ? MachineHost.Player2Controls : null;
            int dx, dy;
            if (p1 != null && ControlBinding.MachineScheme(p1.scheme) == ControlBinding.SchemeMouse)
            {
                dx = first.MouseX;
                dy = first.MouseY;
            }
            else if (p2 != null && ControlBinding.MachineScheme(p2.scheme) == ControlBinding.SchemeMouse)
            {
                dx = second.MouseX;
                dy = second.MouseY;
            }
            else return;
            if (dx == 0 && dy == 0) return;

            byte[] counters = _machine.Read(MouseMotionAddress, 4);
            int x = 0, y = 0;
            if (counters != null && counters.Length == 4)
            {
                x = counters[0] | (counters[1] << 8);
                y = counters[2] | (counters[3] << 8);
            }
            x = unchecked((short)(x + dx));
            y = unchecked((short)(y + dy));
            _mouseMotionBytes[0] = (byte)x;
            _mouseMotionBytes[1] = (byte)(x >> 8);
            _mouseMotionBytes[2] = (byte)y;
            _mouseMotionBytes[3] = (byte)(y >> 8);
            if (!_machine.Write(MouseMotionAddress, _mouseMotionBytes, 4) && !_mouseMotionWriteWarned)
            {
                _mouseMotionWriteWarned = true;
                Debug.LogWarning("RaceSession: cannot write the mouse motion counters at 0x1FBC8", this);
            }
        }

        /// <summary>
        /// The gameport sticks: a joystick-scheme record reads its axes through FUN_000207bd,
        /// so the host's analog sample goes to whichever stick the player's record names.  The
        /// keyboard scheme never reads the gameport.
        /// </summary>
        void SendAxes(in InputSample first, in InputSample second)
        {
            var c1 = MachineHost.Player1Controls;
            var c2 = _splitScreen ? MachineHost.Player2Controls : null;
            int s1 = ControlBinding.MachineScheme(c1 != null ? c1.scheme : ControlBinding.SchemeKeyboard);
            int s2 = c2 != null ? ControlBinding.MachineScheme(c2.scheme) : ControlBinding.SchemeKeyboard;
            int yaw1 = 0, pitch1 = 0, yaw2 = 0, pitch2 = 0;
            if (s1 == ControlBinding.SchemeJoystick1) { yaw1 = first.Yaw; pitch1 = first.Pitch; }
            else if (s1 == ControlBinding.SchemeJoystick2) { yaw2 = first.Yaw; pitch2 = first.Pitch; }
            if (s2 == ControlBinding.SchemeJoystick1) { yaw1 = second.Yaw; pitch1 = second.Pitch; }
            else if (s2 == ControlBinding.SchemeJoystick2) { yaw2 = second.Yaw; pitch2 = second.Pitch; }
            _machine.SetAxes(yaw1, pitch1, yaw2, pitch2);
        }

        /// <summary>The player's controls as the keys the original reads (GameplayConstants bits).</summary>
        static MachineControls ControlsOf(in InputSample sample, bool directions)
        {
            var c = MachineControls.None;
            if (sample.IsDown(GameplayConstants.ButtonThrottle)) c |= MachineControls.Throttle;
            if (sample.IsDown(GameplayConstants.ButtonFire)) c |= MachineControls.Fire;
            if (sample.IsDown(GameplayConstants.ButtonSelectWeapon)) c |= MachineControls.Select;
            // The keyboard scheme's guest runs its own FUN_00059A05 ramp from the direction
            // keys; a joystick scheme takes the stick from the gameport, so no keys go in.
            if (directions)
            {
                if (sample.Right) c |= MachineControls.Right;
                if (sample.Left) c |= MachineControls.Left;
                if (sample.Up) c |= MachineControls.Up;
                if (sample.Down) c |= MachineControls.Down;
            }
            return c;
        }

        /// <summary>
        /// Whether the player's craft is at its grid position and the frames the picture blends
        /// are both past the original's spawn pass.  Between adoption and that pass a driver
        /// record carries no entity handle, so that frame cannot name the player's entity however
        /// much stale data the pool still holds; the loading cover waits for this before it fades.
        /// </summary>
        public bool PlayerAtStart
        {
            get
            {
                if (!IsPlayerPlaced(NewerFrameState)) return false;
                if (_presentOlder >= 0 && !IsPlayerPlaced(FrameAt(_presentOlder))) return false;
                if (_splitScreen)
                {
                    if (!IsPlayerPlaced(NewerFrameState, 2)) return false;
                    if (_presentOlder >= 0 && !IsPlayerPlaced(FrameAt(_presentOlder), 2)) return false;
                }
                return true;
            }
        }

        /// <summary>The frame's own player record names an entity that has its spawn position.</summary>
        public static bool IsPlayerPlaced(RaceState state) => IsPlayerPlaced(state, 1);

        /// <summary>Player <paramref name="player"/>'s record (1 or 2) names a placed entity.</summary>
        public static bool IsPlayerPlaced(RaceState state, int player)
        {
            if (state == null) return false;
            int record = state.Drivers.FindPlayerRecord(player);
            // a state without a marked slot (a synthetic state, a transcribed practice race) still
            // has player 1 at record 0, the record RaceSimulation.PlayerRecord names
            if (record < 0 && player == 1) record = RaceSimulation.PlayerRecord;
            if (record < 0) return false;
            int entity = RaceSimulation.EntityIndexOf(state.Drivers.EntityHandle(record));
            return IsCraftPlaced(state, entity);
        }

        /// <summary>
        /// A craft record has been through the original's spawn pass: its entity has a world
        /// position.  Before the spawn the pool may still hold zero or stale words, so callers
        /// reach this through the frame's own player-record handle (<see cref="IsPlayerPlaced"/>).
        /// </summary>
        public static bool IsCraftPlaced(RaceState state, int entity)
        {
            if (state == null || entity < 0 || entity >= EntityRecordTable.Records) return false;
            return state.Entities.X(entity) != 0 ||
                   state.Entities.Y(entity) != 0 ||
                   state.Entities.Z(entity) != 0;
        }

        // ---------------------------------------------------------------- presentation

        /// <summary>
        /// The frame the picture is blended from and how far the render moment sits towards the one
        /// after it, recomputed once per rendered frame (FrameTimeline).  The moment is the runner's
        /// own clock - which the machine's target follows, so it is the render clock in the guest's
        /// units - placed a little over one original frame behind the newest frame, because a race
        /// frame lasts 71-114 ms on the machine's clock and only then is there a frame on both sides
        /// of it to interpolate between.
        /// </summary>
        void UpdatePresentation()
        {
            _presentOlder = -1;
            _presentAlpha = 1f;
            if (_frameCount < 2 || _presentDelayMs <= 0) return;

            double now = _simNowMs + (_runner != null ? _runner.Alpha * _runner.StepMilliseconds : 0.0);
            if (!FrameTimeline.Bracket(OrderedTimes(), _frameCount, now, _presentDelayMs,
                                       out int older, out float alpha))
                return;
            _presentOlder = older;
            _presentAlpha = alpha;
        }

        int _presentOlder = -1;
        float _presentAlpha = 1f;
        double _presentDelayMs;

        /// <summary>
        /// Where an entity is drawn: between the two original frames the render moment brackets, by
        /// the presentation's alpha.  Presentation only - the state is untouched.
        /// </summary>
        Vector3 PresentedPositionOf(int entity)
        {
            Vector3 now = WorldOf(NewerFrameState, entity);
            if (_presentOlder < 0 || _presentAlpha >= 1f) return now;
            return Vector3.Lerp(WorldOf(FrameAt(_presentOlder), entity), now, _presentAlpha);
        }

        /// <summary>The heading an entity is drawn with - the blend the position gets, for the view.</summary>
        Quaternion PresentedRotationOf(int entity, int player = 1)
        {
            Quaternion to = HeadingOrNearest(HeadingOf(NewerFrameState, entity), player);
            if (_presentOlder < 0 || _presentAlpha >= 1f) return to;
            return Quaternion.Slerp(HeadingOrNearest(HeadingOf(FrameAt(_presentOlder), entity), player), to, _presentAlpha);
        }

        /// <summary>
        /// The newer of the two frames the picture is blended from - the newest frame until two exist
        /// (the adopted frame, a race before its first step).
        /// </summary>
        RaceState NewerFrameState => _presentOlder >= 0 ? FrameAt(_presentOlder + 1)
                                  : _frameCount > 0 ? FrameAt(_frameCount - 1)
                                  : State;

        /// <summary>
        /// The two original frames the picture is blended from and how far the render moment sits
        /// between them (FrameTimeline).  A presentation that draws entity *records* - the projectiles'
        /// stripes do - blends them exactly as the craft's pose is blended, so everything on screen
        /// moves on the render clock instead of stepping at the machine's own frame rate.  With no
        /// bracket there is no <paramref name="older"/> frame and <paramref name="alpha"/> is 1.
        /// </summary>
        public void PresentedFrames(out RaceState older, out RaceState newer, out float alpha)
        {
            older = _presentOlder >= 0 ? FrameAt(_presentOlder) : null;
            newer = NewerFrameState;
            alpha = older != null ? _presentAlpha : 1f;
        }

        /// <summary>
        /// The guest-clock timestamps of the two frames <see cref="PresentedFrames"/> returns, so
        /// a presentation that keeps its own history per original frame (the chase camera's damped
        /// basis) can blend the same pair the craft is blended from.  With no bracket both times are
        /// the newest frame's.
        /// </summary>
        public void PresentedFrameTimes(out double olderMs, out double newerMs, out float alpha)
        {
            olderMs = 0;
            newerMs = 0;
            alpha = 1f;
            if (_frameCount <= 0) return;
            int newest = (_frameHead + _frameCount - 1) % _frames.Length;
            if (_presentOlder < 0 || _frameCount < 2)
            {
                olderMs = newerMs = _frameMs[newest];
                return;
            }
            olderMs = _frameMs[(_frameHead + _presentOlder) % _frames.Length];
            newerMs = _frameMs[(_frameHead + _presentOlder + 1) % _frames.Length];
            alpha = _presentAlpha;
        }

        /// <summary>A degenerate heading (no direction words yet) falls back to the last good one.</summary>
        Quaternion HeadingOrNearest(Quaternion heading, int player = 1) =>
            heading == Quaternion.identity && _forwards[player].sqrMagnitude > 1e-6f
                ? Quaternion.LookRotation(_forwards[player], Vector3.up)
                : heading;

        /// <summary>The player's drawn position (the camera reads this).</summary>
        public Vector3 PresentedWorld => PlayerWorld(1);

        /// <summary>The player's drawn heading (the camera reads this).</summary>
        public Quaternion PresentedRotation => PlayerRotation(1);

        /// <summary>Where the player's craft is drawn facing (the chase camera reads this).</summary>
        public Vector3 PresentedForward => PlayerForward(1);

        /// <summary>Player <paramref name="player"/>'s (1 or 2) drawn position.</summary>
        public Vector3 PlayerWorld(int player)
        {
            int entity = PlayerEntityOf(player);
            return entity >= 0 ? PresentedPositionOf(entity) : Vector3.zero;
        }

        /// <summary>Player <paramref name="player"/>'s drawn heading - the split screen's other camera.</summary>
        public Quaternion PlayerRotation(int player)
        {
            int entity = PlayerEntityOf(player);
            if (State == null || entity < 0) return transform.rotation;
            return PresentedRotationOf(entity, player);
        }

        /// <summary>Where player <paramref name="player"/>'s craft is drawn facing (the chase camera reads this).</summary>
        public Vector3 PlayerForward(int player)
        {
            int entity = PlayerEntityOf(player);
            if (State == null || entity < 0) return _forwards[player];
            Vector3 to = DirectionOf(NewerFrameState, entity);
            if (_presentOlder >= 0 && _presentAlpha < 1f)
            {
                Vector3 from = DirectionOf(FrameAt(_presentOlder), entity);
                if (from.sqrMagnitude > 1e-6f && to.sqrMagnitude > 1e-6f)
                    to = Vector3.Slerp(from, to, _presentAlpha);
            }
            return to.sqrMagnitude > 1e-6f ? to : _forwards[player];
        }

        /// <summary>Places the craft transforms for this render frame (presentation only).</summary>
        void PlaceCrafts()
        {
            if (State == null) return;
            EnsureCrafts();                 // a record whose entity handle was written after adoption
            if (_crafts == null) return;

            UpdatePresentation();
            int playerOne = PlayerEntityOf(1);
            int playerTwo = _splitScreen ? PlayerEntityOf(2) : -1;
            for (int entity = 0; entity < _crafts.Length; entity++)
            {
                var craft = _crafts[entity];
                if (craft == null) continue;

                craft.position = PresentedPositionOf(entity);
                craft.rotation = PresentedRotationOf(entity, entity == playerTwo ? 2 : 1);

                bool ownCraft = ShowOwnCraft || OwnCraftShown;
                bool player = entity == playerOne || entity == playerTwo;
                if (player && _craftRenderers[entity] != null)
                    foreach (var renderer in _craftRenderers[entity])
                        if (renderer != null) renderer.enabled = ownCraft;
                else if (!player)
                    craft.gameObject.SetActive(showOpponents);

                var shadow = _craftShadows != null ? _craftShadows[entity] : null;
                if (shadow != null)
                {
                    bool shown = player ? ownCraft : showOpponents;
                    shadow.SetVisible(shown);
                    if (shown) shadow.Place(craft, _track);
                }
            }

            for (int player = 1; player <= (_splitScreen ? 2 : 1); player++)
            {
                if (PlayerEntityOf(player) < 0) continue;
                Vector3 direction = PlayerForward(player);
                if (direction.sqrMagnitude > 1e-6f) _forwards[player] = direction;
            }
        }

        void LateUpdate() => PlaceCrafts();

        /// <summary>The player's entity record index, or -1.</summary>
        public int PlayerEntity => PlayerEntityOf(1);

        /// <summary>
        /// The driver record of human player <paramref name="player"/> (1 or 2): the one whose
        /// +0x02 word is 0 or 1 (FUN_00058448's player records; the loader at 0x588BC keeps them in
        /// [0x543DD] and [0x543DF]).  -1 when the state has no such record.
        /// </summary>
        public int PlayerRecordOf(int player) =>
            State == null ? -1 : State.Drivers.FindPlayerRecord(player);

        /// <summary>Player <paramref name="player"/>'s entity record index, or -1.</summary>
        public int PlayerEntityOf(int player)
        {
            int record = PlayerRecordOf(player);
            return record < 0 ? -1 : RaceSimulation.EntityIndexOf(State.Drivers.EntityHandle(record));
        }

        /// <summary>
        /// The stateâ†’world mapping for one entity: the game's axes, 1 world unit = 1 Unity unit
        /// (the position words are 16.16).
        /// </summary>
        public static Vector3 WorldOf(RaceState state, int entity) =>
            new Vector3(state.Entities.X(entity) / 65536f, state.Entities.Y(entity) / 65536f,
                        state.Entities.Z(entity) / 65536f);

        /// <summary>
        /// The craft's own direction: the three signed 16-bit components at entity +0x5A/+0x5C/+0x5E,
        /// 0x4000 = 1.0 - the attitude matrix's **forward row**.  Measured against the movement of
        /// every AI car in a Single Race (dot product 0.99..1.00 over ten frames), so it is the
        /// heading the vehicle update left behind.
        /// </summary>
        public static Vector3 DirectionOf(RaceState state, int entity)
        {
            var d = new Vector3(state.Entities.DirectionX(entity), state.Entities.DirectionY(entity),
                                state.Entities.DirectionZ(entity)) / 16384f;
            return d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.zero;
        }

        /// <summary>
        /// The craft's heading: its **attitude matrix**, which is what the camera copies
        /// (`FUN_0002723a` -> `0x27254` -> `FUN_00027152` -> the view entity, docs/race-screen.md
        /// section 3).  The matrix's forward row is the craft's direction and its up row carries the
        /// bank the vehicle update gives it, so the view leans into a turn exactly as the original
        /// does; `LookRotation` takes that up instead of the world's, which is why nothing has to be
        /// invented.  A record whose attitude was never written (a spawn fixture, a frame before the
        /// first update) falls back to the direction vector against the world up.
        /// </summary>
        public static Quaternion HeadingOf(RaceState state, int entity)
        {
            var forward = new Vector3(state.Entities.Attitude(entity, 6), state.Entities.Attitude(entity, 7),
                                      state.Entities.Attitude(entity, 8));
            var up = new Vector3(state.Entities.Attitude(entity, 3), state.Entities.Attitude(entity, 4),
                                 state.Entities.Attitude(entity, 5));
            if (forward.sqrMagnitude > 1e-6f && up.sqrMagnitude > 1e-6f)
                return Quaternion.LookRotation(forward, up);

            Vector3 direction = DirectionOf(state, entity);
            return direction.sqrMagnitude < 1e-6f ? Quaternion.identity : Quaternion.LookRotation(direction, Vector3.up);
        }

        /// <summary>The player entity's speed word, as the state carries it (the HUD divides it: 715 metric, 444 imperial).</summary>
        public int PlayerSpeed => PlayerSpeedOf(1);

        /// <summary>Player <paramref name="player"/>'s speed word (the split screen's second HUD).</summary>
        public int PlayerSpeedOf(int player)
        {
            if (State == null) return 0;
            int entity = PlayerEntityOf(player);
            return entity >= 0 ? State.Entities.Speed(entity) : 0;
        }

        /// <summary>
        /// The cockpit console number, 0..9: the race screen builds `CON&lt;n&gt;_...` from
        /// `'0' + [0x543F8]` (0x43CF8) and the vehicle select screen only ever stores 1..10 there
        /// (0x5587A..0x5588E), so the sprite family is the one-based vehicle number minus one.  The
        /// record's own vehicle word is one-based too (the Practice record carries 7).
        /// In two players the second console is built from [0x543FA] (player 2's vehicle) - the
        /// record of player <paramref name="player"/> carries that word in its +0x00.
        /// </summary>
        public int PlayerConsoleIndex => PlayerConsoleIndexOf(1);

        /// <summary>Player <paramref name="player"/>'s console number (0..9).</summary>
        public int PlayerConsoleIndexOf(int player)
        {
            int record = PlayerRecordOf(player);
            if (record < 0) return 0;
            return Mathf.Clamp(State.Drivers.VehicleType(record) - 1, 0, 9);
        }

        readonly Dictionary<uint, string> _imageTexts = new Dictionary<uint, string>();

        /// <summary>
        /// A NUL-terminated string in the user's image, cached - the cockpit's weapon names and its
        /// READY/LOADING line are the original's own data, read where its code reads them
        /// (docs/race-screen.md section 7).  Null when there is no machine or the bytes are not a
        /// printable string, so a caller keeps its placeholder.
        /// </summary>
        public string ImageText(uint address, int maxBytes = RaceWeapons.RecordBytes)
        {
            if (_machine == null) return null;
            string text;
            if (_imageTexts.TryGetValue(address, out text)) return text;
            text = RaceWeapons.Text(_machine.Read(address, maxBytes));
            if (text != null) _imageTexts[address] = text;
            return text;
        }

        static string ResolvePath(string path)
        {
            if (Path.IsPathRooted(path)) return path;

            // A relative trace path is read from the project folder, then from the checkout that holds
            // it (the captures live in <repo>/build32, next to the Unity project).
            string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string first = Path.GetFullPath(Path.Combine(project, path));
            if (File.Exists(first)) return first;

            string repo = Path.GetFullPath(Path.Combine(project, ".."));
            return Path.GetFullPath(Path.Combine(repo, path));
        }
    }
}
