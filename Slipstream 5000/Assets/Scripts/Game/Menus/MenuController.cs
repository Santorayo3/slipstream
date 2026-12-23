// The front end's screen flow, as the original runs it.
//
// FUN_0004CD6B is the menu tree: it calls the list widget FUN_0004CF09 with a tag prefix and a row
// count ("OPT1", 5) for the main menu (the port adds its sixth Quit Game row), then with "OP11", 3 for Practice / Single Race / Championship
// (0x4CEAC), "OP21", 2 for the two-player submenu (0x4CE42) and "LNK1", 4 for Split Screen / Serial /
// Modem / Network (0x4CE06).  The port's Two Players canvas keeps only Split Screen (LNK1): the
// Serial / Modem / Network rows are removed, not implemented.  Picking a race-type row writes the mode word [0x543F0] from the table at
// 0x4CEFD: Practice 0x11, Single Race 0x12, Championship 0x13, and [0x54440] = 10 driver records.
//
// The screen change is the widget's dissolve: every row is blitted through FUN_0003259e at level
// [0x4D434], which FUN_00029BA8 tweens from 0 to 0xFFFF over 0x46 = 70 frames when the screen opens
// (0x4D13E-0x4D166) and back to 0 over the same 70 frames when a row is confirmed (0x4D1CA).  The
// confirmed row keeps level 0xFFFF, so it stays whole while the rest go (FUN_0004D2C5).
using Slipstream.Sim;
using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Menu controller")]
    [DefaultExecutionOrder(50)]
    public sealed class MenuController : MonoBehaviour
    {
        /// <summary>The tween's frame count (0x4D15F: ECX = 0x46).</summary>
        public const int DissolveFrames = 0x46;

        /// <summary>The menu loop's clock: the display retrace the widget waits on is 70 Hz.</summary>
        public const float ScreenHz = 70f;

        /// <summary>
        /// The list widget's idle wait: [0x4D376] = 0x7530 (30 000 ms) at FUN_0004CF09's entry
        /// (0x4CF0F), decremented by the frame delta at 0x4D224.  When the signed word underflows
        /// the widget returns -1 (0x4D22C) and the menu tree hands -1 to FUN_000557B6, which falls
        /// into the attract race (0x5581A).
        /// </summary>
        public const int IdleTimeoutMs = 0x7530;

        [Tooltip("The main menu: One Player / Two Players / Saved Game / Configuration / Best Drivers / Quit Game.")]
        [SerializeField] MenuScreen startMenu;

        [Tooltip("The race-type menu: Practice / Single Race / Championship.")]
        [SerializeField] MenuScreen raceTypeMenu;

        [Tooltip("The Two Players submenu: Split Screen (LNK1); the port omits Serial / Modem / Network.")]
        [SerializeField] MenuScreen twoPlayerMenu;

        [Tooltip("The two-player mode menu Split Screen opens: Head to Head / Single Race (OP21..OP22).")]
        [SerializeField] MenuScreen twoPlayerModeMenu;

        [Tooltip("The vehicle selection screen the Single Race row opens.")]
        [SerializeField] VehicleScreen vehicleScreen;

        [Tooltip("The track list the vehicle panel's Accept opens (FUN_0005ad44).")]
        [SerializeField] TrackSelectScreen trackScreen;

        [Tooltip("The Championship track introduction (FUN_000573b7): globe, reporter, caption and voice.")]
        [SerializeField] TrackIntroScreen introScreen;

        [Tooltip("The 3D track preview after the introduction (FUN_00057a79).")]
        [SerializeField] TrackPreviewScreen previewScreen;

        [Tooltip("The garage the track list's confirm opens; built at run time when it is not in the scene.")]
        [SerializeField] VehicleLoadoutScreen loadoutScreen;

        [Tooltip("The row of the main menu that opens the race-type menu (0 = One Player).")]
        [SerializeField] int onePlayerRow = 0;

        [Tooltip("The race-type row that opens the vehicle screen (0 = Practice).")]
        [SerializeField] int practiceRow = 0;

        [Tooltip("The race-type row that opens the vehicle screen (1 = Single Race).")]
        [SerializeField] int singleRaceRow = 1;

        [Tooltip("The race-type row that opens the vehicle screen and the track intro (2 = Championship).")]
        [SerializeField] int championshipRow = 2;

        [Tooltip("The row of the main menu that opens the Configuration scene additively (3 = OPT4).")]
        [SerializeField] int configurationRow = 3;

        [Tooltip("The row of the main menu that opens the two-player submenu (1 = Two Players).")]
        [SerializeField] int twoPlayersRow = 1;

        [Tooltip("The Best Drivers screen: the fastest laps of each track (FUN_0004208E).")]
        [SerializeField] BestDriversScreen bestDrivers;

        [Tooltip("The Championship Positions screen after rounds 1..N-1 (FUN_0005623E).")]
        [SerializeField] ChampionshipStandingsScreen championshipPositions;

        [Tooltip("The Final Positions screen after the last round (FUN_00056FF0).")]
        [SerializeField] ChampionshipStandingsScreen finalPositions;

        [Tooltip("The row of the main menu that opens Best Drivers (4 = OPT5).")]
        [SerializeField] int bestDriversRow = 4;

        [Tooltip("The port-added main menu row that quits the game (5 = the sixth row after OPT5).")]
        [SerializeField] int quitGameRow = 5;

        [Tooltip("The Saved Game screen: FUN_00053318 (main menu OPT3) and FUN_00053536 (Championship Positions).")]
        [SerializeField] SaveGameScreen savedGame;

        [Tooltip("The row of the main menu that opens the Saved Game screen (2 = OPT3).")]
        [SerializeField] int savedGameRow = 2;

        [Tooltip("The row of the two-player submenu that is Split Screen (0 = LNK1).")]
        [SerializeField] int splitScreenRow = 0;

        [Tooltip("The row of the two-player mode menu that is Head to Head (0 = OP21); the other is Single Race.")]
        [SerializeField] int headToHeadRow = 0;

        enum Phase
        {
            Idle,
            Out,
            In,
        }

        Phase _phase = Phase.Idle;
        MenuScreen _current;
        MenuScreen _pending;
        bool _pendingVehicle;
        int _pendingPlayer;
        int _pinnedRow = -1;

        /// <summary>The list screen whose REFINERY sequence pointer is active (reset on a screen change).</summary>
        MenuScreen _cheatScreen;

        int _from;
        int _to;
        int _step;
        float _clock;

        /// <summary>The list widget's idle timer [0x4D376], armed to <see cref="IdleTimeoutMs"/> at each screen.</summary>
        public int IdleTimerMs { get; private set; } = IdleTimeoutMs;
        float _idleClock;

        /// <summary>The additive Configuration scene while it is up over the front end.</summary>
        bool _configurationOpen;
        ConfigurationScreen _configuration;

        /// <summary>True while the Best Drivers screen (or its name entry) is up over the front end.</summary>
        bool _bestDriversOpen;

        // Ctrl+F8 in the main menu (a debug aid): the test entry put into track 0's first row,
        // and the row's original entry to put back when the name entry closes.
        bool _debugNameEntry;
        FastLapTrack _debugNameTrack;
        int _debugNameSlot = -1;
        FastLapEntry _debugNameOriginal;

        /// <summary>The Championship Positions / Final Positions screen currently up, if any.</summary>
        ChampionshipStandingsScreen _championshipScreen;

        /// <summary>True while a Championship standings screen owns the input (its Update polls it).</summary>
        bool _championshipScreenOpen;

        /// <summary>True while the Saved Game screen (load or save) owns the input.</summary>
        bool _savedGameOpen;

        /// <summary>True when the Saved Game screen was opened from Championship Positions.</summary>
        bool _savedGameFromChampionship;

        /// <summary>
        /// The frame the intro / preview was opened on.  A click on the screen that opened it
        /// (e.g. Championship Continue) still has wasPressedThisFrame set when this controller's
        /// Update runs later in that same frame, so the new screen must not consume it as a skip.
        /// </summary>
        int _stageOpenedFrame = -1;

        /// <summary>
        /// The screen whose hover the gamepad set: while it is the current screen the pointer only
        /// takes the hover back when it moves or clicks, so a resting mouse cannot clear the pad's
        /// highlight.  Any other screen leaves the pointer in charge, as the original has it.
        /// </summary>
        Component _gamepadHoverOwner;

        /// <summary>The pointer position last seen (to tell a moving mouse from a resting one).</summary>
        Vector2 _lastMouse;

        /// <summary>
        /// Which of the two kinds of screen is up: the list widget's menus (MenuScreen) or the vehicle
        /// selection, which is not a list at all - the showroom is a picture the pointer is mapped into
        /// (docs/formats/vehicle-select.md).
        /// </summary>
        public enum Stage
        {
            Menu,
            Vehicle,
            Track,

            /// <summary>The Championship track introduction (FUN_000573b7), before the track preview.</summary>
            Intro,

            /// <summary>The 3D track preview (FUN_00057a79), between the two introductions.</summary>
            Preview,

            /// <summary>The garage after the track choice (docs/formats/garage.md).</summary>
            Loadout,
        }

        Stage _stage = Stage.Menu;

        /// <summary>Which split-screen player is selecting: 0 the single-player path, 1 or 2 in split screen.</summary>
        int _player;

        /// <summary>The loadout the last Start Race carried out (weapon ids, then the turbo index).</summary>
        public int SelectedWeaponLeft { get; private set; } = -1;
        public int SelectedWeaponRight { get; private set; } = -1;
        public int SelectedTurbo { get; private set; }
        public RaceLoadout SelectedLoadout { get; private set; } = RaceLoadout.None;

        /// <summary>The mode the race-type menu last selected ([0x543F0]), or null.</summary>
        public RaceBootMode? SelectedMode { get; private set; }
        /// <summary>The driver-record count the race-type menu writes ([0x54440]).</summary>
        public int SelectedField { get; private set; }

        public bool Transitioning => _phase != Phase.Idle;
        public MenuScreen CurrentMenu => _current;
        public VehicleScreen CurrentVehicle => _stage == Stage.Vehicle ? vehicleScreen : null;
        public TrackSelectScreen CurrentTrack => _stage == Stage.Track ? trackScreen : null;

        /// <summary>The Championship track introduction, whether or not it is the screen that is up.</summary>
        public TrackIntroScreen CurrentIntro => introScreen;

        /// <summary>The 3D track preview, whether or not it is the screen that is up.</summary>
        public TrackPreviewScreen CurrentPreview => previewScreen;

        /// <summary>
        /// The Championship round the next intro is for ([0x543FE], 1 for the first round).  The
        /// round indexes the row-to-track table at 0x54e0f: round 1 -> track 6, Arizona.
        /// </summary>
        public int ChampionshipRound { get; set; } = 1;

        /// <summary>The garage, whether or not it is the screen that is up.</summary>
        public VehicleLoadoutScreen CurrentLoadout => loadoutScreen;
        /// <summary>The Championship Positions / Final Positions screen while one is up, else null.</summary>
        public ChampionshipStandingsScreen CurrentChampionshipScreen => _championshipScreen;

        /// <summary>The Saved Game screen while it is up (or assigned in the scene), else null.</summary>
        public SaveGameScreen SavedGame => savedGame;
        public Stage CurrentStage => _stage;

        /// <summary>The track id the last confirmed row answered with (0 while none is).</summary>
        public int SelectedTrack { get; private set; }

        /// <summary>The zone the showroom accepted - the craft the garage hangs in its picture (0..9).</summary>
        public int SelectedVehicle { get; private set; }

        /// <summary>
        /// The link word the Two Players submenu wrote ([0x543F4]): 1 = Split Screen (the only link
        /// mode the port implements) and 0 on the single-player path.
        /// </summary>
        public int SelectedLink { get; private set; }

        /// <summary>The second split-screen player's vehicle (the zone the second showroom accepted, 1..10; 0 while none).</summary>
        public int SecondVehicle { get; private set; }

        /// <summary>The second split-screen player's garage loadout (RaceLoadout.None while none).</summary>
        public RaceLoadout SecondLoadout { get; private set; } = RaceLoadout.None;

        /// <summary>
        /// True once both split-screen players have confirmed Start Race in their garage.  The
        /// split-screen race itself is a separate task; the flow stops there.
        /// </summary>
        public bool SplitScreenReady { get; private set; }

        /// <summary>Which player a vehicle or loadout screen belongs to: 0 single player, 1 or 2 split screen.</summary>
        public int SelectingPlayer => _player;

        /// <summary>The running front end, so a probe or a test can drive it.</summary>
        public static MenuController Instance { get; private set; }

        /// <summary>Confirm a row of the current screen - the click the mouse/key handler makes.</summary>
        public void ConfirmRow(int row) => Confirm(row);

        /// <summary>
        /// Raised when the port-added Quit Game row is confirmed, before Application.Quit - lets
        /// the PlayMode test observe the dispatch without closing the Editor's test run.
        /// </summary>
        public event Action QuitGameRequested;

        /// <summary>The port's main menu Quit Game row: Application.Quit, as Exit To Dos does in the race.</summary>
        public void QuitGame()
        {
            QuitGameRequested?.Invoke();
            Application.Quit();
        }

        /// <summary>For the scene builder and the tests.</summary>
        public void Configure(MenuScreen start, MenuScreen raceType, int onePlayer = 0,
                              VehicleScreen vehicle = null, int singleRace = 1,
                              TrackSelectScreen track = null, VehicleLoadoutScreen loadout = null,
                              MenuScreen twoPlayers = null, MenuScreen twoPlayerMode = null,
                              int twoPlayersRowIndex = 1, int splitScreenRowIndex = 0,
                              int practice = 0, TrackIntroScreen intro = null, int championship = 2,
                              TrackPreviewScreen preview = null, int quitGameRowIndex = 5)
        {
            startMenu = start;
            raceTypeMenu = raceType;
            onePlayerRow = onePlayer;
            vehicleScreen = vehicle;
            singleRaceRow = singleRace;
            practiceRow = practice;
            trackScreen = track;
            loadoutScreen = loadout;
            twoPlayerMenu = twoPlayers;
            twoPlayerModeMenu = twoPlayerMode;
            twoPlayersRow = twoPlayersRowIndex;
            splitScreenRow = splitScreenRowIndex;
            introScreen = intro;
            championshipRow = championship;
            previewScreen = preview;
            quitGameRow = quitGameRowIndex;
        }

        void Awake()
        {
            Instance = this;

            var bootstrap = GameBootstrap.Instance;
            if (bootstrap != null && bootstrap.Music != null)
                bootstrap.Music.Play(MusicTracks.Intro);

            if (startMenu == null || raceTypeMenu == null)
            {
                Debug.LogError("MenuController: both menu screens have to be assigned", this);
                enabled = false;
                return;
            }

            startMenu.SetUp();
            raceTypeMenu.SetUp();
            startMenu.SetLevel(0);
            raceTypeMenu.SetLevel(0);
            startMenu.SetVisible(true);
            raceTypeMenu.SetVisible(false);

            if (twoPlayerMenu != null)
            {
                twoPlayerMenu.SetUp();
                twoPlayerMenu.SetLevel(0);
                twoPlayerMenu.SetVisible(false);
            }
            if (twoPlayerModeMenu != null)
            {
                twoPlayerModeMenu.SetUp();
                twoPlayerModeMenu.SetLevel(0);
                twoPlayerModeMenu.SetVisible(false);
            }
            if (twoPlayerMenu == null || twoPlayerModeMenu == null)
                Debug.LogWarning("MenuController: the Two Players / Split Screen screens are not assigned", this);

            if (vehicleScreen != null)
            {
                if (!vehicleScreen.SetUp(out var problem))
                    Debug.LogError("MenuController: the vehicle screen could not be built: " + problem, vehicleScreen);
                vehicleScreen.SetVisible(false);
            }

            if (trackScreen != null)
            {
                if (!trackScreen.SetUp(out var problem))
                    Debug.LogError("MenuController: the track list could not be built: " + problem, trackScreen);
                trackScreen.SetVisible(false);
            }

            if (introScreen != null)
            {
                if (!introScreen.SetUp(out var problem))
                    Debug.LogError("MenuController: the track introduction could not be built: " + problem,
                                   introScreen);
                introScreen.SetVisible(false);
            }

            if (previewScreen != null)
            {
                if (!previewScreen.SetUp(out var problem))
                    Debug.LogError("MenuController: the track preview could not be built: " + problem,
                                   previewScreen);
                previewScreen.SetVisible(false);
            }

            if (championshipPositions != null) WireStandings(championshipPositions, false);
            if (finalPositions != null) WireStandings(finalPositions, true);

            EnsureLoadout();

            // the race's results screen leaves a new best-lap entry here for its name to be typed
            // (FUN_000422EC -> FUN_00042389, before the front end comes back)
            if (bootstrap != null && bootstrap.TryTakeNameEntry(out var pending))
            {
                OpenBestDrivers(pending.TrackId - 1, pending.Entry);
                if (_bestDriversOpen) return;
            }

            if (OpenPendingChampionshipReview()) return;

            _current = startMenu;
            BeginIn();
        }

        void OnDestroy()
        {
            if (_championshipScreen != null)
            {
                _championshipScreen.SaveRequested -= OnChampionshipSave;
                _championshipScreen.ContinueRequested -= OnChampionshipContinue;
                _championshipScreen.OkRequested -= OnChampionshipFinalOk;
            }
            if (savedGame != null)
            {
                savedGame.Loaded -= OnSavedGameLoaded;
                savedGame.Saved -= OnSavedGameSaved;
                savedGame.Cancelled -= OnSavedGameCancelled;
            }
            if (Instance == this) Instance = null;
        }

        // 0x20104 / 0x20111: FUN_00020104 hides the front end's own mouse pointer (byte[0x1FBB5] = 1
        // then FUN_00032D48, which saves the pixels under it and sets [0x2B9CA]) and FUN_00020111
        // brings it back (FUN_00032D6B restores them).  The championship flow brackets the garages
        // with the pair: 0x55CDB hides it, 0x55CE0/0x55CEA open player 1's and player 2's garage,
        // 0x55D02 shows it again.  The garage screens keep reading the mouse (FUN_0002011E, and the
        // hovered row or tile is highlighted), so in the original the bracket only takes its drawn
        // arrow off the screen.  The port has no software pointer - its pointer is the operating
        // system's - so there is nothing to bracket: the garage is mouse-driven and the operating
        // system's pointer has to stay visible there (hiding Cursor.visible left it with none).
        void WireSavedGame()
        {
            if (savedGame == null) return;
            savedGame.Loaded -= OnSavedGameLoaded;
            savedGame.Loaded += OnSavedGameLoaded;
            savedGame.Saved -= OnSavedGameSaved;
            savedGame.Saved += OnSavedGameSaved;
            savedGame.Cancelled -= OnSavedGameCancelled;
            savedGame.Cancelled += OnSavedGameCancelled;
        }

        void WireStandings(ChampionshipStandingsScreen screen, bool isFinal)
        {
            if (isFinal)
            {
                screen.OkRequested -= OnChampionshipFinalOk;
                screen.OkRequested += OnChampionshipFinalOk;
            }
            else
            {
                screen.SaveRequested -= OnChampionshipSave;
                screen.SaveRequested += OnChampionshipSave;
                screen.ContinueRequested -= OnChampionshipContinue;
                screen.ContinueRequested += OnChampionshipContinue;
            }
        }

        void Update()
        {
            // The Configuration scene is an additive overlay that owns the input while it is up.
            if (_configurationOpen) return;
            // The Best Drivers screen polls its own pointer and keyboard.
            if (_bestDriversOpen) return;
            // The Championship positions / final screen polls its own pointer and keyboard.
            if (_championshipScreenOpen) return;
            // The Saved Game screen polls its own pointer and keyboard.
            if (_savedGameOpen) return;

            if (_stage == Stage.Vehicle)
            {
                TickVehicle();
                return;
            }

            if (_stage == Stage.Track)
            {
                TickTrack();
                return;
            }

            if (_stage == Stage.Intro)
            {
                TickIntro();
                return;
            }

            if (_stage == Stage.Preview)
            {
                TickPreview();
                return;
            }

            if (_stage == Stage.Loadout)
            {
                TickLoadout();
                return;
            }

            if (_current == null) return;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            // Debug aid: Ctrl+F8 in the main menu opens the Best Drivers name entry on a fresh
            // test record so the keyboard/gamepad name entry can be tried without driving a race.
            if (_current == startMenu && _phase == Phase.Idle && DebugNameEntryPressed() &&
                OpenDebugBestDriversNameEntry())
                return;
#endif

            // 0x4D224..0x4D235: the frame delta is subtracted from the list widget's 30 s word; when
            // the signed result underflows the widget returns -1 (0x4D430 = 0xFFFF) and the front
            // end idles into the attract race (0x5581A).
            if (AdvanceIdleTimeout(Time.unscaledDeltaTime)) return;

            // 0x4D1F1..0x4D218: the REFINERY word is matched against the key scancodes on every
            // list screen (FUN_0004CF09's loop); progress belongs to the screen and resets with it.
            ProcessCheatInput();

            if (_phase != Phase.Idle)
            {
                Advance(Time.unscaledDeltaTime);
                return;
            }

            var mouse = Mouse.current;
            if (PointerTookOver(_current, mouse) && TryCursor(out float x, out float y))
                _current.SetHover(_current.IndexAt(x, y));

            Vector2Int step = GamepadUi.Navigate();
            if (step != Vector2Int.zero)
            {
                ClaimGamepadHover(_current, mouse);
                NavigateMenu(step);
            }

            if (GamepadUi.Connected && _current.Hovered < 0 && _current.RowCount > 0)
            {
                ClaimGamepadHover(_current, mouse);
                _current.SetHover(0);
            }

            int hovered = _current.Hovered;
            if (hovered >= 0 && ConfirmPressed())
            {
                Confirm(hovered);
                return;
            }

            if (CancelPressed()) CancelCurrentMenu();
        }

        /// <summary>
        /// True when the pointer owns the hover this frame: always, unless the gamepad took the
        /// current screen's hover and the mouse has neither moved nor clicked since.
        /// </summary>
        bool PointerTookOver(Component owner, Mouse mouse)
        {
            if (mouse == null) return false;
            Vector2 position = mouse.position.ReadValue();
            bool click = mouse.leftButton.wasPressedThisFrame;
            bool moved = position != _lastMouse;
            _lastMouse = position;
            if (_gamepadHoverOwner != owner) return true;
            if (!moved && !click) return false;
            _gamepadHoverOwner = null;
            return true;
        }

        void ClaimGamepadHover(Component owner, Mouse mouse)
        {
            _gamepadHoverOwner = owner;
            if (mouse != null) _lastMouse = mouse.position.ReadValue();
        }

        /// <summary>Moves the list menu's highlight one row (gamepad d-pad / left stick).</summary>
        void NavigateMenu(Vector2Int step)
        {
            int count = _current != null ? _current.RowCount : 0;
            if (count <= 0) return;
            bool forward = step.y > 0 || (step.y == 0 && step.x > 0);
            bool backward = step.y < 0 || (step.y == 0 && step.x < 0);
            if (!forward && !backward) return;

            int current = _current.Hovered;
            int next;
            if (current < 0 || current >= count) next = backward ? count - 1 : 0;
            else next = forward ? (current + 1) % count : (current + count - 1) % count;
            _current.SetHover(next);
        }

        void TickVehicle()
        {
            var vehicle = vehicleScreen;
            if (vehicle == null) return;

            var mouse = Mouse.current;
            if (PointerTookOver(vehicle, mouse) && mouse != null &&
                vehicle.TryPoint(mouse.position.ReadValue(), out float x, out float y))
                vehicle.Point(x, y);

            Vector2Int step = GamepadUi.Navigate();
            if (step != Vector2Int.zero)
            {
                ClaimGamepadHover(vehicle, mouse);
                vehicle.Navigate(step.x, step.y);
            }

            if (GamepadUi.Connected && vehicle.PreselectForGamepad()) ClaimGamepadHover(vehicle, mouse);

            vehicle.Tick(Time.unscaledDeltaTime, ConfirmPressed(), CancelPressed(), PointerConfirmPressed());

            if (vehicle.CancelRequested)
            {
                vehicle.CancelRequested = false;
                CancelShowroom();
                return;
            }

            // 0x46134's Accept: the original names the craft and moves to the next step of the mode
            // branch - player 2's showroom for a split-screen player 1, the track list otherwise.
            if (vehicle.AcceptRequested)
            {
                vehicle.AcceptRequested = false;

                if (_player == 1)
                {
                    SelectedVehicle = vehicle.AcceptedZone;
                    Debug.Log("MenuController: split screen player 1 chose vehicle " + SelectedVehicle +
                              " - player 2's showroom follows (0x55B11)");
                    BeginVehicleSelection(2);
                    return;
                }

                if (_player == 2)
                {
                    SecondVehicle = vehicle.AcceptedZone;
                    Debug.Log("MenuController: split screen player 2 chose vehicle " + SecondVehicle);
                }
                else
                {
                    SelectedVehicle = vehicle.AcceptedZone;
                }

                // 0x55c09: the Championship branch does not open the track list - the round picks the
                // track (byte[0x54e0f + [0x543fe]] -> [0x543fc]) and 0x573b7 shows its introduction.
                if (SelectedMode == RaceBootMode.Championship && SelectedLink == 0)
                {
                    // 0x55C09: the showroom's craft starts the series; [0x543FE] = 1 and the
                    // driver records FUN_00058448 builds are carried across the rounds.
                    var series = ChampionshipSeries.NewGame(SelectedVehicle,
                                                             ConfigurationSettings.EnsureLoaded().difficulty);
                    var bootstrap = Bootstrap();
                    if (bootstrap != null) bootstrap.SetChampionship(series);
                    ChampionshipRound = 1;
                    OpenChampionshipIntro();
                    return;
                }

                OpenTrack();
            }
        }

        /// <summary>
        /// Opens the showroom for one player (FUN_000458c8).  Player 1 is the single-player call
        /// (0x55AE9, AX = [0x53FDC] = 0); the split-screen second call passes player 1's vehicle in
        /// AX (0x55B19), which reserves it ([0x457F4]) and names the title PLAYER TWO (0x47176).
        /// </summary>
        void BeginVehicleSelection(int player)
        {
            _player = player;
            if (vehicleScreen == null) return;

            vehicleScreen.SplitScreen = SelectedLink == 1;
            vehicleScreen.PlayerTwo = player == 2;
            vehicleScreen.ReservedZone = player == 2 ? SelectedVehicle : 0;
            vehicleScreen.Reset();
            vehicleScreen.SetVisible(true);
        }

        /// <summary>
        /// Escape in the showroom returns 0 from FUN_000458c8.  At 0x55B21 a split-screen player 2
        /// cancellation reopens player 1's showroom (0x55ADF); otherwise 0x55AF3 jumps to 0x557D1 and
        /// the front end starts over (the port's scene front end shows the main menu).
        /// </summary>
        void CancelShowroom()
        {
            if (SelectedLink == 1 && _player == 2)
            {
                BeginVehicleSelection(1);
                return;
            }

            vehicleScreen?.SetVisible(false);
            _stage = Stage.Menu;
            _player = 0;
            _pending = null;
            _pendingVehicle = false;
            _pendingPlayer = 0;
            _pinnedRow = -1;
            _current = startMenu;
            _current.SetHover(-1);
            _current.SetVisible(true);
            BeginIn();
        }

        /// <summary>
        /// Escape on a menu list returns to the screen that opened it (FUN_0004cf09's 0: LNK1 -> OPT1,
        /// OP21 -> LNK1, OP11 -> OPT1).  Escape at the main menu is inert here; the original runs the
        /// cleanup at 0x5592F and returns to its front-end loop at 0x557BD, while the port keeps the
        /// main menu up.
        /// </summary>
        void CancelCurrentMenu()
        {
            MenuScreen parent = null;
            if (_current == raceTypeMenu || _current == twoPlayerMenu) parent = startMenu;
            else if (_current == twoPlayerModeMenu) parent = twoPlayerMenu;
            if (parent == null) return;

            _pending = parent;
            _pendingVehicle = false;
            _pendingPlayer = 0;
            BeginOut(-1);
        }

        /// <summary>Shows the track list - the screen a confirmed vehicle leads to.</summary>
        void OpenTrack()
        {
            if (trackScreen == null)
            {
                Debug.Log("MenuController: Accept leads to the track list, which this scene does not have");
                return;
            }

            vehicleScreen?.SetVisible(false);
            _stage = Stage.Track;
            // 0x5b339: FUN_0005b339 answers 10 when [0x543f4] (the link word) is non-zero, else
            // FUN_00049a23's allowed-track count [0x493e6] (FastLapBook.allowedTrack).
            trackScreen.AllowedRow = SelectedLink == 0
                ? FastLapBook.EnsureLoaded().allowedTrack
                : TrackSelect.RowCount;
            trackScreen.Reset();
            trackScreen.SetVisible(true);
        }

        void TickTrack()
        {
            var track = trackScreen;
            if (track == null) return;

            var mouse = Mouse.current;
            if (PointerTookOver(track, mouse) && mouse != null &&
                track.TryPoint(mouse.position.ReadValue(), out float x, out float y))
                track.Point(x, y);

            Vector2Int step = GamepadUi.Navigate();
            if (step != Vector2Int.zero)
            {
                ClaimGamepadHover(track, mouse);
                track.Navigate(step.x, step.y);
            }

            if (GamepadUi.Connected && track.PreselectForGamepad()) ClaimGamepadHover(track, mouse);

            track.Tick(Time.unscaledDeltaTime, ConfirmPressed(), CancelPressed());

            if (track.Phase != TrackSelectScreen.Stage.Finished) return;

            if (track.Outcome == TrackSelectScreen.Result.Cancelled)
            {
                // 0x55B3B: a cancelled list returns to the mode branch's showroom call - for split
                // screen that is player 1's showroom again (0x55ADF), not player 2's.
                track.SetVisible(false);
                _stage = Stage.Vehicle;
                BeginVehicleSelection(SelectedLink == 1 ? 1 : 0);
                return;
            }

            SelectedTrack = track.TrackId;
            if (SelectedMode == RaceBootMode.Practice && SelectedLink == 0)
            {
                // 0x55A16: the Practice branch calls the showroom and the track list, then
                // FUN_00058448 builds one driver record and 0x55AD0 calls the race - there is
                // no garage (0x4BAEE) and no countdown/key recorder (0x5BC8C).
                Debug.Log("MenuController: track " + SelectedTrack + " (" + TrackSelect.LabelOf(track.ChosenRow) +
                          ") chosen - Practice starts the race directly (0x55AD0)");
                StartPracticeRace();
                return;
            }

            Debug.Log("MenuController: track " + SelectedTrack + " (" + TrackSelect.LabelOf(track.ChosenRow) +
                      ") chosen - the garage follows (docs/formats/garage.md)");
            OpenLoadout();
        }

        /// <summary>
        /// The Championship branch's next screen (0x55c09): the round [0x543fe] (1 for the first
        /// round) indexes the row-to-track table byte[0x54e0f + round], so the first round is track 6
        /// (Arizona), and FUN_000573b7 opens the track introduction.
        /// </summary>
        void OpenChampionshipIntro()
        {
            if (introScreen == null)
            {
                Debug.LogWarning("MenuController: the Championship track introduction is not in the scene", this);
                return;
            }

            var bootstrap = Bootstrap();
            var series = bootstrap != null ? bootstrap.Championship : null;
            if (series != null)
            {
                ChampionshipRound = series.Round;
                if (series.PlayerVehicle > 0) SelectedVehicle = series.PlayerVehicle;
            }

            int round = Mathf.Clamp(ChampionshipRound, 1, TrackSelect.RowCount);
            int track = TrackIntro.TrackOfRound(round);
            if (track < 1)
            {
                Debug.LogWarning("MenuController: Championship round " + ChampionshipRound +
                                 " names no track (0x54e0f)", this);
                return;
            }

            SelectedTrack = track;
            vehicleScreen?.SetVisible(false);
            trackScreen?.SetVisible(false);
            previewScreen?.SetVisible(false);
            if (!introScreen.Open(track, false, out var problem))
            {
                Debug.LogError("MenuController: the track introduction failed to open: " + problem, introScreen);
                ReturnToMainMenu();
                return;
            }

            _stage = Stage.Intro;
            _stageOpenedFrame = Time.frameCount;
            introScreen.SetVisible(true);
            Debug.Log("MenuController: Championship round " + round + " -> track " + track + " (" +
                      TrackIntro.TitleOfTrack(track) + ") - track introduction (0x573b7)");

            // The preview fixture takes several seconds to load and run FUN_00057a79's setup, so
            // start it behind the reporter's introduction; the preview screen attaches when it
            // is parked at the preview's first frame.
            string source = ContentPreview.ResolveSourcePath();
            string exe = string.IsNullOrEmpty(source) ? "" : Path.Combine(source, "SLIPSTRM.EXE");
            if (MachineHost.StartPreview(exe, MachineRoot.Prepare(source) ?? source, track))
                Debug.Log("MenuController: loading the preview machine for track " + track +
                          " during the introduction");
            else
                Debug.LogWarning("MenuController: the preview machine did not start: " + MachineHost.PreviewError, this);
        }

        void TickIntro()
        {
            var intro = introScreen;
            if (intro == null) return;

            bool acceptInput = Time.frameCount > _stageOpenedFrame;
            intro.Tick(Time.unscaledDeltaTime,
                       acceptInput && (ConfirmPressed() || CancelPressed()));
            if (!intro.Finished) return;

            if (!intro.Report)
            {
                // 0x55cb4 stops the intro music, 0x55cb9 runs the track preview (FUN_00057a79)
                OpenChampionshipPreview();
                return;
            }

            // 0x55cd6 returns from the report; 0x55cde/0x55cea opens player 1's garage
            Debug.Log("MenuController: Championship track report " + intro.Outcome +
                      " - the garage follows (0x4baee)");
            introScreen.SetVisible(false);
            OpenLoadout();
        }

        /// <summary>
        /// 0x55cb9 FUN_00057a79: the track preview with the RACER0 craft and the TV camera while
        /// the track's PREV script shows its captions.  The music switches to an INGAME sequence
        /// (0x5801a's table) for the preview.
        /// </summary>
        void OpenChampionshipPreview()
        {
            introScreen?.SetVisible(false);
            if (previewScreen == null)
            {
                Debug.LogWarning("MenuController: the track preview is not in the scene", this);
                ReturnToMainMenu();
                return;
            }
            if (!previewScreen.Ready && !previewScreen.SetUp(out var setupProblem))
            {
                Debug.LogError("MenuController: the track preview could not be set up: " + setupProblem,
                               previewScreen);
                ReturnToMainMenu();
                return;
            }
            if (!previewScreen.Open(SelectedTrack, out var problem))
            {
                Debug.LogError("MenuController: the track preview failed for track " + SelectedTrack +
                               ": " + problem, previewScreen);
                ReturnToMainMenu();
                return;
            }

            _stage = Stage.Preview;
            _stageOpenedFrame = Time.frameCount;
            previewScreen.SetVisible(true);

            var bootstrap = GameBootstrap.Instance != null ? GameBootstrap.Instance
                                                           : FindFirstObjectByType<GameBootstrap>();
            if (bootstrap != null && bootstrap.Music != null)
            {
                bootstrap.Music.Stop();
                bootstrap.Music.Play(TrackPreview.PickMusic());
            }

            Debug.Log("MenuController: Championship track preview (0x57a79) on track " + SelectedTrack +
                      " (" + TrackIntro.TitleOfTrack(SelectedTrack) + ")");
        }

        void TickPreview()
        {
            var preview = previewScreen;
            if (preview == null) return;

            bool acceptInput = Time.frameCount > _stageOpenedFrame;
            preview.Tick(Time.unscaledDeltaTime, acceptInput ? PreviewExitScan() : 0);
            if (!preview.Finished) return;

            Debug.Log("MenuController: Championship track preview " + preview.Outcome +
                      " - returning to the commentator (0x573b7 with EBX=1, IN1 script)");
            OpenChampionshipReport();
        }

        /// <summary>
        /// 0x57F4B's three scan codes: 1 Escape, 0x1C Enter and 0x80 - the mouse button the handler
        /// at 0x1FED6 posts as a key - so the key the player pressed is what the original tests.
        /// </summary>
        static int PreviewExitScan() =>
            CancelPressed() ? TrackPreviewScreen.ExitEscape
            : ConfirmPressed() ? TrackPreviewScreen.ExitEnter
            : 0;

        /// <summary>
        /// 0x55cbe..0x55cd6: start INTRO.HMP again, select the vehicle's theme (FUN_00055efc) and
        /// call FUN_000573b7 with EBX = 1, which uses the track's *IN1.ANN report script.
        /// </summary>
        void OpenChampionshipReport()
        {
            previewScreen?.SetVisible(false);

            var bootstrap = GameBootstrap.Instance != null ? GameBootstrap.Instance
                                                           : FindFirstObjectByType<GameBootstrap>();
            if (bootstrap != null && bootstrap.Music != null)
            {
                bootstrap.Music.Stop();
                bootstrap.Music.Play(MusicTracks.Intro);
                bootstrap.Music.SetTheme(VehicleThemes.ForZone(SelectedVehicle));
            }

            if (introScreen == null)
            {
                Debug.LogError("MenuController: the track report failed to open (no intro screen in the scene)");
                ReturnToMainMenu();
                return;
            }
            if (!introScreen.Open(SelectedTrack, true, out var problem))
            {
                Debug.LogError("MenuController: the track report failed to open: " + problem, introScreen);
                ReturnToMainMenu();
                return;
            }

            _stage = Stage.Intro;
            _stageOpenedFrame = Time.frameCount;
            introScreen.SetVisible(true);
            Debug.Log("MenuController: Championship track report (0x573b7 EBX=1) on track " + SelectedTrack);
        }

        /// <summary>
        /// Hides the Championship screens and shows the start menu again (the front-end loop
        /// 0x557D1).  Reaching here from a Championship error or the Final Positions screen
        /// abandons the series, so the carried state is cleared with the screen.
        /// </summary>
        void ReturnToMainMenu()
        {
            if (_championshipScreen != null) CloseChampionshipScreen();
            if (savedGame != null && savedGame.IsOpen) savedGame.Close();
            _savedGameOpen = false;
            _savedGameFromChampionship = false;
            introScreen?.SetVisible(false);
            previewScreen?.SetVisible(false);
            MachineHost.StopPreview();
            vehicleScreen?.SetVisible(false);
            trackScreen?.SetVisible(false);
            loadoutScreen?.SetVisible(false);
            var bootstrap = Bootstrap();
            if (bootstrap != null) bootstrap.ClearChampionship();
            _stage = Stage.Menu;
            _player = 0;
            _pending = null;
            _pendingVehicle = false;
            _pendingPlayer = 0;
            _pinnedRow = -1;
            _gamepadHoverOwner = null;
            _current = startMenu;
            _current.SetHover(-1);
            _current.SetVisible(true);
            BeginIn();
        }

        GameBootstrap Bootstrap()
        {
            return GameBootstrap.Instance != null ? GameBootstrap.Instance
                                                  : FindFirstObjectByType<GameBootstrap>();
        }

        void CloseChampionshipScreen()
        {
            if (_championshipScreen != null)
            {
                _championshipScreen.Close();
                _championshipScreen = null;
            }
            _championshipScreenOpen = false;
        }

        /// <summary>
        /// Takes the post-race review request the race scene left on the bootstrap and opens the
        /// screen FUN_000557B6 picks after the points step: Championship Positions between rounds,
        /// Final Positions after the last round (0x55C2A / 0x55C4A).
        /// </summary>
        bool OpenPendingChampionshipReview()
        {
            var bootstrap = Bootstrap();
            if (bootstrap == null || !bootstrap.TakeChampionshipReview()) return false;
            var series = bootstrap.Championship;
            if (series == null) return false;
            ShowChampionshipStandings(series, series.IsFinalRound);
            return true;
        }

        void ShowChampionshipStandings(ChampionshipSeries series, bool final)
        {
            var screen = final ? finalPositions : championshipPositions;
            if (screen == null)
            {
                Debug.LogWarning("MenuController: the " + (final ? "Final Positions" : "Championship Positions") +
                                 " screen is not in the scene", this);
                ReturnToMainMenu();
                return;
            }
            if (!screen.Ready && !screen.SetUp())
            {
                Debug.LogError("MenuController: the standings screen could not be set up: " + screen.Problem,
                               screen);
                ReturnToMainMenu();
                return;
            }

            if (_championshipScreen != null && _championshipScreen != screen) _championshipScreen.Close();
            WireStandings(screen, final);
            startMenu?.SetHover(-1);
            startMenu?.SetVisible(false);
            raceTypeMenu?.SetVisible(false);
            twoPlayerMenu?.SetVisible(false);
            twoPlayerModeMenu?.SetVisible(false);
            vehicleScreen?.SetVisible(false);
            trackScreen?.SetVisible(false);
            introScreen?.SetVisible(false);
            previewScreen?.SetVisible(false);
            loadoutScreen?.SetVisible(false);
            if (savedGame != null && savedGame.IsOpen) savedGame.Close();
            _savedGameOpen = false;

            _championshipScreen = screen;
            _championshipScreenOpen = true;
            _stage = Stage.Menu;
            _player = 0;
            _pending = null;
            _pendingVehicle = false;
            _pendingPlayer = 0;
            _pinnedRow = -1;
            _current = null;

            screen.Show(series);
            Debug.Log("MenuController: " + (final ? "Final Positions (0x56ff0)" : "Championship Positions (0x5623e)") +
                      " after round " + series.Round + " of " + series.SeriesLength);
        }

        void OnChampionshipSave()
        {
            // FUN_0005623e row 1 (or Escape) opens FUN_00053536's six-slot Save Game screen.
            // Its successful save falls through 0x55dad like Continue; Cancel returns to
            // FUN_0005623e's positions loop.
            var series = _championshipScreen != null ? _championshipScreen.Series : null;
            var bootstrap = Bootstrap();
            if (series == null && bootstrap != null) series = bootstrap.Championship;
            if (series == null)
            {
                Debug.LogWarning("MenuController: Save Game requested without a Championship series", this);
                return;
            }
            if (savedGame == null)
            {
                Debug.LogWarning("MenuController: the Saved Game screen is not in the scene", this);
                return;
            }
            if (!savedGame.Ready && !savedGame.SetUp()) return;

            WireSavedGame();
            CloseChampionshipScreen();
            _savedGameOpen = true;
            _savedGameFromChampionship = true;
            if (!savedGame.ShowSave(series))
            {
                _savedGameOpen = false;
                _savedGameFromChampionship = false;
                ShowChampionshipStandings(series, false);
            }
        }

        void OpenSavedGameLoad()
        {
            if (savedGame == null)
            {
                Debug.LogWarning("MenuController: the Saved Game screen is not in the scene", this);
                return;
            }
            if (!savedGame.Ready && !savedGame.SetUp()) return;

            WireSavedGame();
            _current?.SetHover(-1);
            _current?.SetVisible(false);
            _phase = Phase.Idle;
            _pending = null;
            _pendingVehicle = false;
            _pendingPlayer = 0;
            _pinnedRow = -1;
            _savedGameOpen = true;
            _savedGameFromChampionship = false;
            if (!savedGame.ShowLoad())
            {
                _savedGameOpen = false;
                RestoreStartMenu();
            }
        }

        void OnSavedGameLoaded(SaveGamePayload payload)
        {
            _savedGameOpen = false;
            _savedGameFromChampionship = false;
            var series = SaveGameBridge.FromPayload(payload, ConfigurationSettings.EnsureLoaded().difficulty);
            var bootstrap = Bootstrap();
            if (series.DriverCount <= 0 || series.PlayerRecord < 0)
            {
                // 0x5596e scans the loaded records for slot +0x02 == 0; with none it jumps
                // back to the front-end loop (0x557d1) without opening Championship Positions.
                Debug.Log("MenuController: the loaded save has no player record - back to the menu");
                if (bootstrap != null) bootstrap.ClearChampionship();
                RestoreStartMenu();
                return;
            }

            if (bootstrap != null) bootstrap.SetChampionship(series);
            SelectedMode = RaceBootMode.Championship;
            SelectedField = 10;
            SelectedLink = 0;
            SecondVehicle = 0;
            SecondLoadout = RaceLoadout.None;
            SplitScreenReady = false;
            ChampionshipRound = series.Round;
            SelectedVehicle = series.PlayerVehicle;
            SelectedLoadout = series.Loadout;
            SelectedWeaponLeft = series.Loadout.LeftWeapon;
            SelectedWeaponRight = series.Loadout.RightWeapon;
            SelectedTurbo = series.Loadout.Turbo;

            Debug.Log("MenuController: loaded saved game - round " + series.Round + ", craft " +
                      series.PlayerVehicle + ", cash " + series.Loadout.Cash);
            ShowChampionshipStandings(series, false);
        }

        void OnSavedGameSaved()
        {
            _savedGameOpen = false;
            if (!_savedGameFromChampionship)
            {
                Debug.LogWarning("MenuController: Saved came from a load screen", this);
                return;
            }
            _savedGameFromChampionship = false;

            // 0x536b8 returns 0; the caller's do/while falls through 0x55dad (round++, reverse
            // grid, next round intro) exactly as Continue does.
            OnChampionshipContinue();
        }

        void OnSavedGameCancelled()
        {
            _savedGameOpen = false;
            if (_savedGameFromChampionship)
            {
                _savedGameFromChampionship = false;
                var bootstrap = Bootstrap();
                var series = bootstrap != null ? bootstrap.Championship : null;
                if (series != null)
                {
                    ShowChampionshipStandings(series, false);
                    return;
                }
                ReturnToMainMenu();
                return;
            }
            RestoreStartMenu();
        }

        void RestoreStartMenu()
        {
            _stage = Stage.Menu;
            _player = 0;
            _pending = null;
            _pendingVehicle = false;
            _pendingPlayer = 0;
            _pinnedRow = -1;
            _gamepadHoverOwner = null;
            _current = startMenu;
            if (_current != null)
            {
                _current.SetHover(-1);
                _current.SetVisible(true);
            }
            BeginIn();
        }

        void OnChampionshipContinue()
        {
            var bootstrap = Bootstrap();
            var series = bootstrap != null ? bootstrap.Championship : null;
            CloseChampionshipScreen();
            if (series == null)
            {
                ReturnToMainMenu();
                return;
            }

            // 0x55DB5: the round advances and each record's grid rank becomes 0x0B - rank.
            series.AdvanceRound();
            ChampionshipRound = series.Round;
            SelectedMode = RaceBootMode.Championship;
            SelectedField = 10;
            SelectedLink = 0;
            if (series.PlayerVehicle > 0) SelectedVehicle = series.PlayerVehicle;
            SelectedLoadout = series.Loadout;
            Debug.Log("MenuController: Championship Continue - round " + series.Round + " of " +
                      series.SeriesLength + ", track " + TrackIntro.TrackOfRound(series.Round));
            OpenChampionshipIntro();
        }

        void OnChampionshipFinalOk()
        {
            CloseChampionshipScreen();
            var bootstrap = Bootstrap();
            if (bootstrap != null) bootstrap.ClearChampionship();
            ChampionshipRound = 1;
            ReturnToMainMenu();
        }

        /// <summary>
        /// The Practice branch of FUN_000557B6: one driver record and straight into the race at
        /// 0x55AD0.  The craft the showroom accepted is FUN_00058448's AX to FUN_0005854F, the
        /// record builder; the plugin writes it into record 0 and [0x543F8].  There is no garage
        /// to write a loadout, so the record keeps the builder's own empty weapon block.
        /// </summary>
        void StartPracticeRace()
        {
            var bootstrap = FindFirstObjectByType<GameBootstrap>();
            if (bootstrap == null)
            {
                Debug.LogWarning("MenuController: there is no GameBootstrap to load the race scene");
                return;
            }
            if (SelectedTrack < 1)
            {
                Debug.LogWarning("MenuController: Practice without a confirmed track - staying here", this);
                return;
            }

            RaceConfig race;
            try
            {
                race = RaceConfig.Practice(SelectedTrack, SelectedVehicle);
            }
            catch (ArgumentException e)
            {
                Debug.LogWarning("MenuController: Practice race not started: " + e.Message, this);
                return;
            }

            SelectedLoadout = RaceLoadout.None;
            SelectedWeaponLeft = -1;
            SelectedWeaponRight = -1;
            SelectedTurbo = 0;
            Debug.Log("MenuController: Practice - track " + SelectedTrack + ", vehicle " + SelectedVehicle +
                      ", one driver record, no garage and no countdown");
            bootstrap.StartRace(RaceSceneName, race);
        }

        /// <summary>Shows the garage - the screen a confirmed track leads to (FUN_000472FB).</summary>
        void OpenLoadout()
        {
            var loadout = EnsureLoadout();
            if (loadout == null)
            {
                // no garage in this build: keep the picker usable rather than falling into a dead screen
                trackScreen?.Reset();
                return;
            }

            trackScreen?.SetVisible(false);
            introScreen?.SetVisible(false);
            previewScreen?.SetVisible(false);
            _stage = Stage.Loadout;
            _player = SelectedLink == 1 ? 1 : 0;

            var bootstrap = Bootstrap();
            var series = bootstrap != null ? bootstrap.Championship : null;
            bool championship = SelectedMode == RaceBootMode.Championship && SelectedLink == 0 && series != null;
            if (championship && series.PlayerVehicle > 0) SelectedVehicle = series.PlayerVehicle;
            loadout.SetVehicle(SelectedVehicle);
            if (championship && series.Loadout.Supplied) loadout.SetProfile(series.Loadout);
            else loadout.Reset();
            loadout.SetVisible(true);
        }

        void TickLoadout()
        {
            var loadout = loadoutScreen;
            if (loadout == null) return;

            var mouse = Mouse.current;
            if (PointerTookOver(loadout, mouse) && mouse != null &&
                loadout.TryPoint(mouse.position.ReadValue(), out float x, out float y))
                loadout.Point(x, y);

            Vector2Int step = GamepadUi.Navigate();
            if (step != Vector2Int.zero)
            {
                ClaimGamepadHover(loadout, mouse);
                loadout.Navigate(step.x, step.y);
            }

            if (GamepadUi.Connected && loadout.PreselectForGamepad()) ClaimGamepadHover(loadout, mouse);

            loadout.Tick(Time.unscaledDeltaTime, ConfirmPressed(), CancelPressed());
        }

        /// <summary>
        /// Start Race: the loadout goes into the race.  The race scene boots from the words the front
        /// end publishes (docs/formats/race-config.md), so the selection is kept where the boot path can
        /// read it and the scene is loaded.
        ///
        /// On the split-screen path the garage is the player's own: Start Race closes player 1's
        /// garage and opens player 2's (FUN_0004BAEE called with EAX = 1, then 2, at 0x55B72/0x55B85),
        /// and player 2's Start Race is the setup (0x55B8A..): FUN_00058448 builds the two player
        /// records for [0x54440] = SelectedField, and FUN_000586F2 runs the split-screen race.
        /// </summary>
        void OnStartRace(RaceLoadout loadout)
        {
            if (SelectedLink == 1)
            {
                OnSplitScreenStartRace(loadout);
                return;
            }

            SelectedLoadout = loadout;
            SelectedWeaponLeft = loadout.LeftWeapon;
            SelectedWeaponRight = loadout.RightWeapon;
            SelectedTurbo = loadout.Turbo;

            Debug.Log("MenuController: Start Race - track " + SelectedTrack +
                      ", weapons " + loadout.LeftWeapon + "/" + loadout.RightWeapon +
                      ", rounds " + loadout.LeftAmmo + "/" + loadout.RightAmmo +
                      ", turbo " + loadout.Turbo + ", systems 0x" + loadout.Systems.ToString("x") +
                      ", cash " + loadout.Cash);

            var bootstrap = FindFirstObjectByType<GameBootstrap>();
            if (bootstrap == null)
            {
                Debug.LogWarning("MenuController: there is no GameBootstrap to load the race scene");
                return;
            }

            if (SelectedTrack < 1)
            {
                Debug.LogWarning("MenuController: Start Race without a confirmed track - staying here", this);
                return;
            }

            if (SelectedMode == RaceBootMode.Championship)
            {
                var series = bootstrap.Championship;
                if (series == null)
                {
                    series = ChampionshipSeries.NewGame(SelectedVehicle,
                                                        ConfigurationSettings.EnsureLoaded().difficulty);
                    bootstrap.SetChampionship(series);
                }
                if (SelectedVehicle > 0) series.PlayerVehicle = SelectedVehicle;
                series.Loadout = loadout;
            }

            // the words the original's setup reads: the mode [0x543F0] the race-type row wrote, the
            // track id [0x543FC] the confirmed row answered with (docs/formats/race-config.md) and
            // the loadout the garage wrote into the player's driver record (docs/formats/garage.md)
            var race = RaceConfig.Track(SelectedMode ?? RaceBootMode.SingleRace, SelectedTrack, loadout);
            bootstrap.StartRace(RaceSceneName, race);
        }

        /// <summary>
        /// The split-screen garage sequence: player 1's Start Race keeps its loadout and opens
        /// player 2's garage (with player 2's vehicle); player 2's Start Race publishes the
        /// split-screen race and loads the race scene.  The two-player setup (docs/formats/
        /// race-config.md, "Two players") is the plugin's: the single-race fixture is patched
        /// into the two-player race both players drive (the PLAYER 2 keys are the second binding
        /// record, 0x492CA).
        /// </summary>
        void OnSplitScreenStartRace(RaceLoadout selection)
        {
            if (_player == 1)
            {
                SelectedLoadout = selection;
                SelectedWeaponLeft = selection.LeftWeapon;
                SelectedWeaponRight = selection.RightWeapon;
                SelectedTurbo = selection.Turbo;
                _player = 2;

                Debug.Log("MenuController: split screen player 1 loadout - weapons " +
                          selection.LeftWeapon + "/" + selection.RightWeapon +
                          ", rounds " + selection.LeftAmmo + "/" + selection.RightAmmo +
                          ", turbo " + selection.Turbo + ", systems 0x" + selection.Systems.ToString("x") +
                          ", cash " + selection.Cash + " - player 2's garage follows");

                if (loadoutScreen != null)
                {
                    loadoutScreen.SetVehicle(SecondVehicle);
                    loadoutScreen.Reset();
                    loadoutScreen.SetVisible(true);
                }
                return;
            }

            SecondLoadout = selection;
            SplitScreenReady = true;
            Debug.Log("MenuController: split screen - both players have chosen (mode " +
                      (SelectedMode.HasValue ? (int)SelectedMode.Value : 0) + ", field " + SelectedField +
                      ", track " + SelectedTrack + ", vehicles " + SelectedVehicle + "/" + SecondVehicle +
                      ", player 2 weapons " + selection.LeftWeapon + "/" + selection.RightWeapon +
                      ", rounds " + selection.LeftAmmo + "/" + selection.RightAmmo +
                      ", turbo " + selection.Turbo + ", systems 0x" + selection.Systems.ToString("x") +
                      ", cash " + selection.Cash + ")");

            var bootstrap = FindFirstObjectByType<GameBootstrap>();
            if (bootstrap == null)
            {
                Debug.LogWarning("MenuController: there is no GameBootstrap to load the race scene");
                return;
            }
            if (SelectedTrack < 1)
            {
                Debug.LogWarning("MenuController: split screen Start Race without a confirmed track - staying here", this);
                return;
            }

            RaceConfig race;
            try
            {
                // [0x543F4] = 1 and [0x54402] = 1, [0x543F8]/[0x543FA] the two vehicles and
                // [0x54440]/[0x54444] the field (2 for Head to Head, 10 for Single Race)
                race = RaceConfig.SplitScreen(SelectedMode ?? RaceBootMode.SingleRace, SelectedTrack,
                                              SelectedVehicle, SecondVehicle, SelectedLoadout, SecondLoadout,
                                              SelectedField == 2 ? 2 : 10);
            }
            catch (ArgumentException e)
            {
                Debug.LogWarning("MenuController: split screen race not started: " + e.Message, this);
                return;
            }
            bootstrap.StartRace(RaceSceneName, race);
        }

        /// <summary>The race scene, committed under Assets/Scenes.</summary>
        public const string RaceSceneName = "20_Race";

        /// <summary>
        /// Opens Configuration (the start menu's OPT4 row) as an additive scene over the front end.
        /// The configuration screen is its own scene so the same asset can also be loaded over a
        /// paused race (docs/formats/configuration.md); nothing in it is built at run time.
        /// </summary>
        void OpenConfiguration()
        {
            if (_configurationOpen) return;
            _configurationOpen = true;
            CheatState.ResetInput();
            _current.SetHover(-1);
            StartCoroutine(OpenConfigurationRoutine());
        }

        IEnumerator OpenConfigurationRoutine()
        {
            ConfigurationScreen screen = null;
            yield return ConfigurationScene.Load(false, loaded => screen = loaded);
            if (screen == null)
            {
                _configurationOpen = false;
                yield break;
            }

            _configuration = screen;
            _configuration.CloseRequested += OnConfigurationClosed;
        }

        void OnConfigurationClosed()
        {
            if (_configuration != null) _configuration.CloseRequested -= OnConfigurationClosed;
            _configuration = null;
            StartCoroutine(CloseConfigurationRoutine());
        }

        IEnumerator CloseConfigurationRoutine()
        {
            yield return ConfigurationScene.Unload();
            _configurationOpen = false;
        }

        /// <summary>
        /// The garage, as the other screens: a canvas in the scene whose layers are assigned to
        /// <see cref="loadoutScreen"/>.  Nothing here builds or hides its graphics.
        /// </summary>
        VehicleLoadoutScreen EnsureLoadout()        {
            if (loadoutScreen == null)
            {
                Debug.LogError("MenuController: the garage canvas is not assigned", this);
                return null;
            }

            if (loadoutScreen.Ready) return loadoutScreen;

            if (!loadoutScreen.SetUp())
            {
                Debug.LogError("MenuController: the garage could not be built: " + loadoutScreen.Problem,
                               loadoutScreen);
                return null;
            }

            loadoutScreen.StartRaceRequested += OnStartRace;
            loadoutScreen.SetVisible(false);
            return loadoutScreen;
        }

        /// <summary>
        /// The Best Drivers screen: FUN_0004208E with EAX = 0 (the main menu's row 5), or
        /// FUN_00042389 - the same screen reading a name for the entry the race's best-lap update
        /// has just filled.  Its canvas is authored in this scene; the screen owns its own input.
        /// </summary>
        void OpenBestDrivers(int trackIndex, FastLapEntry entry = null)
        {
            if (bestDrivers == null)
            {
                Debug.LogWarning("MenuController: the Best Drivers screen is not in the scene", this);
                return;
            }
            if (!bestDrivers.Ready && !bestDrivers.SetUp()) return;

            bestDrivers.CloseRequested -= OnBestDriversClosed;
            bestDrivers.CloseRequested += OnBestDriversClosed;
            if (_current != null)
            {
                _current.SetHover(-1);
                _current.SetVisible(false);
            }
            _bestDriversOpen = true;
            if (entry != null) bestDrivers.ShowNameEntry(trackIndex, entry);
            else bestDrivers.Show(trackIndex);
        }

        static bool DebugNameEntryPressed()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null || !keyboard.f8Key.wasPressedThisFrame) return false;
            return keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed;
        }

        /// <summary>
        /// Debug aid (Ctrl+F8 in the main menu): opens the Best Drivers name entry on a fresh empty
        /// test entry in track 0's first row, so the gamepad/keyboard name entry can be tried
        /// without driving a race.  The row's own entry is put back when the name entry closes.
        /// </summary>
        public bool OpenDebugBestDriversNameEntry()
        {
            if (bestDrivers == null) return false;
            if (!bestDrivers.Ready && !bestDrivers.SetUp()) return false;

            var book = FastLapBook.EnsureLoaded();
            FastLapTrack track = book.Track(1);
            if (track == null || track.entries == null || track.entries.Length == 0) return false;

            FastLapEntry original = track.entries[0];
            var entry = new FastLapEntry(original != null ? original.vehicle : 0, "",
                                         original != null ? original.timeMs : 0u) { isNew = true };
            track.entries[0] = entry;
            _debugNameEntry = true;
            _debugNameTrack = track;
            _debugNameSlot = 0;
            _debugNameOriginal = original;

            OpenBestDrivers(0, entry);
            if (!_bestDriversOpen) RestoreDebugNameEntry();
            return _bestDriversOpen;
        }

        void RestoreDebugNameEntry()
        {
            if (!_debugNameEntry) return;
            _debugNameEntry = false;
            if (_debugNameTrack != null && _debugNameTrack.entries != null &&
                _debugNameSlot >= 0 && _debugNameSlot < _debugNameTrack.entries.Length)
                _debugNameTrack.entries[_debugNameSlot] = _debugNameOriginal;
            _debugNameTrack = null;
            _debugNameSlot = -1;
            _debugNameOriginal = null;
            FastLapBook.EnsureLoaded().Save();
        }

        void OnBestDriversClosed()
        {
            if (bestDrivers != null)
            {
                bestDrivers.CloseRequested -= OnBestDriversClosed;
                bestDrivers.Close();
            }
            _bestDriversOpen = false;
            RestoreDebugNameEntry();

            // a split-screen race fills an entry for each player: the second name follows straight away
            var bootstrap = GameBootstrap.Instance != null ? GameBootstrap.Instance
                                                           : FindFirstObjectByType<GameBootstrap>();
            if (bootstrap != null && bootstrap.TryTakeNameEntry(out var pending))
            {
                OpenBestDrivers(pending.TrackId - 1, pending.Entry);
                return;
            }

            // 0x55C04 -> 0x55C2A: after the best-lap entries the Championship branch shows its
            // positions screen (or Final Positions after the last round) before the menu returns.
            if (OpenPendingChampionshipReview()) return;

            // back to the main menu, as the original's jump to 0x557D1 redraws it
            _stage = Stage.Menu;
            _player = 0;
            _pending = null;
            _pendingVehicle = false;
            _pendingPlayer = 0;
            _pinnedRow = -1;
            _current = startMenu;
            _current.SetHover(-1);
            _current.SetVisible(true);
            BeginIn();
        }

        /// <summary>
        /// Escape (scancode 0x01) leaves a screen; in the vehicle panel it is Cancel.  East on the
        /// gamepad is that same key (<see cref="GamepadUi.BackButtonPressed"/>).
        /// </summary>
        static bool CancelPressed()
        {
            if (GamepadUi.BackButtonPressed()) return true;
            var keyboard = Keyboard.current;
            return keyboard != null && keyboard.escapeKey.wasPressedThisFrame;
        }

        /// <summary>
        /// FUN_0004CF09's 0x4D1F1..0x4D218 sequence matcher.  The original reads one scancode per
        /// frame; here the physical letter keys are fed in scancode order (R=0x13, E=0x12, F=0x21,
        /// I=0x17, N=0x31, Y=0x15).  Modifiers are ignored so the word can be typed in either case;
        /// any other key or the mouse button is a mismatch and resets the pointer at 0x4D20E.
        /// </summary>
        void ProcessCheatInput()
        {
            if (_cheatScreen != _current)
            {
                _cheatScreen = _current;
                CheatState.ResetInput();
            }

            var keyboard = Keyboard.current;
            if (keyboard == null) return;
            if (keyboard.escapeKey.wasPressedThisFrame) return;      // 0x4D1A8 exits before the check

            bool click = Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
            if (!keyboard.anyKey.wasPressedThisFrame && !click) return;

            bool fed = false;
            if (keyboard.eKey.wasPressedThisFrame) { fed = true; FeedCheat(0x12); }
            if (keyboard.rKey.wasPressedThisFrame) { fed = true; FeedCheat(0x13); }
            if (keyboard.yKey.wasPressedThisFrame) { fed = true; FeedCheat(0x15); }
            if (keyboard.iKey.wasPressedThisFrame) { fed = true; FeedCheat(0x17); }
            if (keyboard.fKey.wasPressedThisFrame) { fed = true; FeedCheat(0x21); }
            if (keyboard.nKey.wasPressedThisFrame) { fed = true; FeedCheat(0x31); }
            if (!fed) CheatState.Feed(-1);
        }

        void FeedCheat(int scanCode)
        {
            if (!CheatState.Feed(scanCode)) return;
            Debug.Log("MenuController: REFINERY cheat " + (CheatState.Enabled ? "enabled" : "disabled"));
            startMenu?.RefreshCheatMessage();
            raceTypeMenu?.RefreshCheatMessage();
            twoPlayerMenu?.RefreshCheatMessage();
            twoPlayerModeMenu?.RefreshCheatMessage();
        }

        /// <summary>
        /// The pointer, in the current screen's top-left coordinates, or false when there is no
        /// mouse (the original's menus are pointer-driven: FUN_0002011E returns the driver's CX/DX
        /// and FUN_0005B84E tests the row rectangles against it).
        /// </summary>
        bool TryCursor(out float x, out float y)
        {
            x = y = 0f;
            var mouse = Mouse.current;
            if (mouse == null) return false;
            return _current.TryPoint(mouse.position.ReadValue(), out x, out y);
        }

        /// <summary>
        /// Enter (scancode 0x1C) and the mouse's left button (the handler at 0x1FED6 posts it as
        /// key 0x80) both confirm the hovered row - FUN_0004CF09 treats 0x1C and 0x80 alike.
        /// </summary>
        static bool ConfirmPressed()
        {
            if (GamepadUi.ConfirmButtonPressed()) return true;

            var mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame) return true;

            var keyboard = Keyboard.current;
            if (keyboard == null) return false;
            return keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame;
        }

        /// <summary>
        /// The mouse button alone: the vehicle panel treats a click on the craft silhouette as a
        /// per-craft sample (0x4609C..0x460E4) but Enter/gamepad on the same area as Accept.
        /// </summary>
        static bool PointerConfirmPressed()
        {
            var mouse = Mouse.current;
            return mouse != null && mouse.leftButton.wasPressedThisFrame;
        }

        void Confirm(int row)
        {
            if (row >= 0) Bootstrap()?.FrontEndAudio?.PlaySelect();

            if (_current == startMenu)
            {
                if (row == configurationRow)
                {
                    OpenConfiguration();
                    return;
                }

                if (row == onePlayerRow)
                {
                    // 0x4CED0 clears the link word on the single-player path
                    SelectedLink = 0;
                    SecondVehicle = 0;
                    SecondLoadout = RaceLoadout.None;
                    SplitScreenReady = false;
                    _pending = raceTypeMenu;
                    _pendingVehicle = false;
                    _pendingPlayer = 0;
                    BeginOut(row);
                    return;
                }

                if (row == twoPlayersRow && twoPlayerMenu != null)
                {
                    // OPT2 opens the link-type menu (0x4CDDC -> 0x4CE06): the port's canvas holds
                    // Split Screen alone (Serial / Modem / Network are not implemented)
                    _pending = twoPlayerMenu;
                    _pendingVehicle = false;
                    _pendingPlayer = 0;
                    BeginOut(row);
                    return;
                }

                if (row == bestDriversRow)
                {
                    // OPT5: 0x55943 clears the argument (EAX = 0) and calls FUN_0004208E, which
                    // loads its own resources and opens on track index 0
                    OpenBestDrivers(0);
                    return;
                }

                if (row == savedGameRow)
                {
                    // OPT3: 0x5596e calls FUN_00053318's six-slot load screen.
                    OpenSavedGameLoad();
                    return;
                }

                if (row == quitGameRow)
                {
                    // The port's sixth row, after the original OPT1..OPT5.
                    QuitGame();
                    return;
                }

                // the remaining rows have no screen yet
                Debug.Log("MenuController: \"" + _current.name + "\" row " + row +
                          " has no screen yet - the row is inert");
                return;
            }

            if (_current == raceTypeMenu && row < 3)
            {
                SelectedMode = (RaceBootMode)(0x11 + row);
                SelectedField = 10; // 0x4CED6: the race-type menu always writes ten driver records
                SelectedLink = 0;   // 0x4CED0: [0x543F4] = 0
                Debug.Log("MenuController: mode " + SelectedMode + " (" + (int)SelectedMode +
                          "), " + SelectedField + " driver records");

                if ((row == practiceRow || row == singleRaceRow || row == championshipRow) &&
                    vehicleScreen != null)
                {
                    // 0x4CEAC's three rows all open the vehicle showroom FUN_000458C8 first
                    // (0x55A16 Practice, 0x55ADF Single Race, 0x55C09 Championship); the mode
                    // branches after the showroom differ.
                    _pendingVehicle = true;
                    _pendingPlayer = 0;
                    BeginOut(row);
                }
                return;
            }

            if (_current == twoPlayerMenu)
            {
                if (row == splitScreenRow && twoPlayerModeMenu != null)
                {
                    // 0x4CE22: [0x543F4] = the LNK1 row (1 Split Screen; the port dropped Serial,
                    // Modem and Network); 0x4CDDC/d485 answers Split Screen with EAX = 0, EBX = 1,
                    // so 0x4CE42 runs OP21.
                    SelectedLink = 1;
                    SecondVehicle = 0;
                    SecondLoadout = RaceLoadout.None;
                    SplitScreenReady = false;
                    _pending = twoPlayerModeMenu;
                    _pendingVehicle = false;
                    _pendingPlayer = 0;
                    BeginOut(row);
                    return;
                }

                // the port's Two Players menu holds only Split Screen; the original's Serial /
                // Modem / Network rows dispatched FUN_0004d485's link screens and are gone
                Debug.Log("MenuController: link row " + row + " has no screen - the row is inert");
                return;
            }

            if (_current == twoPlayerModeMenu)
            {
                // 0x4CE42: OP21 Head to Head (row 1) writes two driver records, OP22 Single Race
                // (row 2) ten; both map through 0x4CF03 to mode 0x12 (0x4CE7F).
                SelectedMode = RaceBootMode.SingleRace;
                SelectedField = row == headToHeadRow ? 2 : 10;
                Debug.Log("MenuController: split screen mode " + SelectedMode + " (" +
                          (int)SelectedMode + "), " + SelectedField + " driver records");

                if (vehicleScreen != null)
                {
                    // 0x4CD6B returns 1: the mode branch (0x55ADF) opens the showroom for player 1
                    _pendingVehicle = true;
                    _pendingPlayer = 1;
                    BeginOut(row);
                }
                return;
            }
        }

        void BeginIn()
        {
            Bootstrap()?.FrontEndAudio?.PlaySelect();
            _from = 0;
            _to = 0xFFFF;
            _step = 0;
            _clock = 0f;
            _pinnedRow = -1;
            _phase = Phase.In;
            CheatState.ResetInput();              // FUN_0004CF09 resets [0x4CD67] at 0x4CF25
            _cheatScreen = _current;
            _current.SetLevel(0);
            ArmIdleTimeout();                     // 0x4CF0F: [0x4D376] = 0x7530 at the widget's entry
        }

        /// <summary>Arms the widget's idle word for a freshly entered list screen (0x4CF0F).</summary>
        public void ArmIdleTimeout()
        {
            IdleTimerMs = IdleTimeoutMs;
            _idleClock = 0f;
        }

        /// <summary>
        /// 0x4D224..0x4D235: subtract FUN_00012F03's frame delta - whole milliseconds, the clock's
        /// 0..1000 ms word from FUN_00012E7B (0x12E9F clamps it at 1000) - from [0x4D376], and
        /// expire when the signed result goes below zero (JS).  The timer is not reset by the
        /// pointer or the keys, only by a new screen.  On expiry the widget returns -1 and the
        /// front end falls into the attract race (0x5581A); returns true then.
        /// </summary>
        public bool AdvanceIdleTimeout(float deltaTime)
        {
            if (_current == null || deltaTime <= 0f) return false;

            _idleClock += deltaTime * 1000f;
            int deltaMs = (int)_idleClock;
            if (deltaMs <= 0) return false;
            if (deltaMs > 1000)
            {
                deltaMs = 1000;
                _idleClock = 0f;
            }
            else
            {
                _idleClock -= deltaMs;
            }

            IdleTimerMs -= deltaMs;
            if (IdleTimerMs >= 0) return false;
            EnterAttract();
            return true;
        }

        /// <summary>
        /// The list widget's return of -1 (the idle timeout) reaching FUN_000557B6: the menu
        /// tree ends ([0x4CEF8]) and the front end's attract prologue (0x5581A..0x558CB) picks a
        /// random track and vehicle and runs the one-lap Single Race: mode 0x12, one player, ten
        /// driver records, [0x5440E] = 1, [0x54410] = [0x54414] = 1, [0x50254] = 1 (the race
        /// config carries those words; the plugin writes them into the Single Race fixture).
        /// </summary>
        void EnterAttract()
        {
            if (_current != null)
            {
                _current.SetHover(-1);
                _current.SetVisible(false);
            }
            _current = null;
            _pending = null;
            _pendingVehicle = false;
            _pendingPlayer = 0;
            _pinnedRow = -1;
            _phase = Phase.Idle;
            _stage = Stage.Menu;
            _gamepadHoverOwner = null;

            var bootstrap = Bootstrap();
            if (bootstrap == null)
            {
                Debug.LogWarning("MenuController: the idle timeout expired but there is no GameBootstrap", this);
                return;
            }

            var race = bootstrap.Attract.NextRace();
            Debug.Log("MenuController: the idle timeout expired ([0x4D376] < 0) - attract race on track " +
                      race.TrackId + ", vehicle " + race.Vehicle);
            bootstrap.StartRace(RaceSceneName, race);
        }

        void BeginOut(int row)
        {
            _from = 0xFFFF;
            _to = 0;
            _step = 0;
            _clock = 0f;
            _pinnedRow = row;
            _phase = Phase.Out;
        }

        void Advance(float deltaTime)
        {
            float seconds = 1f / ScreenHz;
            _clock += deltaTime;
            int steps = Mathf.FloorToInt(_clock / seconds);
            if (steps <= 0) return;

            _clock -= steps * seconds;
            _step = Mathf.Min(_step + steps, DissolveFrames);

            int level = _from + (int)((long)(_to - _from) * _step / DissolveFrames);
            _current.SetLevel((ushort)level, _phase == Phase.Out ? _pinnedRow : -1);

            if (_step < DissolveFrames) return;

            if (_phase == Phase.Out)
            {
                _current.SetHover(-1);
                _current.SetLevel(0);
                _current.SetVisible(false);
                _gamepadHoverOwner = null;

                if (_pendingVehicle)
                {
                    _pendingVehicle = false;
                    _current = null;
                    _stage = Stage.Vehicle;
                    BeginVehicleSelection(_pendingPlayer);
                    _phase = Phase.Idle;
                    _pinnedRow = -1;
                    return;
                }

                _current = _pending;
                _pending = null;
                _current.SetVisible(true);
                BeginIn();
                return;
            }

            _phase = Phase.Idle;
            _pinnedRow = -1;
        }
    }
}
