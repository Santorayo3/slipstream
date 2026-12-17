// The front end's screen flow, as the original runs it.
//
// FUN_0004CD6B is the menu tree: it calls the list widget FUN_0004CF09 with a tag prefix and a row
// count ("OPT1", 5) for the main menu, then with "OP11", 3 for Practice / Single Race / Championship
// (0x4CEAC), "OP21", 2 for the two-player submenu (0x4CE42) and "LNK1", 4 for Split Screen / Serial /
// Modem / Network (0x4CE06).  Picking a race-type row writes the mode word [0x543F0] from the table at
// 0x4CEFD: Practice 0x11, Single Race 0x12, Championship 0x13, and [0x54440] = 10 driver records.
//
// The screen change is the widget's dissolve: every row is blitted through FUN_0003259e at level
// [0x4D434], which FUN_00029BA8 tweens from 0 to 0xFFFF over 0x46 = 70 frames when the screen opens
// (0x4D13E-0x4D166) and back to 0 over the same 70 frames when a row is confirmed (0x4D1CA).  The
// confirmed row keeps level 0xFFFF, so it stays whole while the rest go (FUN_0004D2C5).
using Slipstream.Sim;
using System.Collections;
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

        [Tooltip("The main menu: One Player / Two Players / Saved Game / Configuration / Best Drivers.")]
        [SerializeField] MenuScreen startMenu;

        [Tooltip("The race-type menu: Practice / Single Race / Championship.")]
        [SerializeField] MenuScreen raceTypeMenu;

        [Tooltip("The vehicle selection screen the Single Race row opens.")]
        [SerializeField] VehicleScreen vehicleScreen;

        [Tooltip("The track list the vehicle panel's Accept opens (FUN_0005ad44).")]
        [SerializeField] TrackSelectScreen trackScreen;

        [Tooltip("The garage the track list's confirm opens; built at run time when it is not in the scene.")]
        [SerializeField] VehicleLoadoutScreen loadoutScreen;

        [Tooltip("The row of the main menu that opens the race-type menu (0 = One Player).")]
        [SerializeField] int onePlayerRow = 0;

        [Tooltip("The race-type row that opens the vehicle screen (1 = Single Race).")]
        [SerializeField] int singleRaceRow = 1;

        [Tooltip("The row of the main menu that opens the Configuration scene additively (3 = OPT4).")]
        [SerializeField] int configurationRow = 3;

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
        int _pinnedRow = -1;

        int _from;
        int _to;
        int _step;
        float _clock;

        /// <summary>The additive Configuration scene while it is up over the front end.</summary>
        bool _configurationOpen;
        ConfigurationScreen _configuration;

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

            /// <summary>The garage after the track choice (docs/formats/garage.md).</summary>
            Loadout,
        }

        Stage _stage = Stage.Menu;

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

        /// <summary>The garage, whether or not it is the screen that is up.</summary>
        public VehicleLoadoutScreen CurrentLoadout => loadoutScreen;
        public Stage CurrentStage => _stage;

        /// <summary>The track id the last confirmed row answered with (0 while none is).</summary>
        public int SelectedTrack { get; private set; }

        /// <summary>The zone the showroom accepted - the craft the garage hangs in its picture (0..9).</summary>
        public int SelectedVehicle { get; private set; }

        /// <summary>The running front end, so a probe or a test can drive it.</summary>
        public static MenuController Instance { get; private set; }

        /// <summary>Confirm a row of the current screen - the click the mouse/key handler makes.</summary>
        public void ConfirmRow(int row) => Confirm(row);

        /// <summary>For the scene builder and the tests.</summary>
        public void Configure(MenuScreen start, MenuScreen raceType, int onePlayer = 0,
                              VehicleScreen vehicle = null, int singleRace = 1,
                              TrackSelectScreen track = null, VehicleLoadoutScreen loadout = null)
        {
            startMenu = start;
            raceTypeMenu = raceType;
            onePlayerRow = onePlayer;
            vehicleScreen = vehicle;
            singleRaceRow = singleRace;
            trackScreen = track;
            loadoutScreen = loadout;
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

            EnsureLoadout();

            _current = startMenu;
            BeginIn();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void Update()
        {
            // The Configuration scene is an additive overlay that owns the input while it is up.
            if (_configurationOpen) return;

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

            if (_stage == Stage.Loadout)
            {
                TickLoadout();
                return;
            }

            if (_current == null) return;

            if (_phase != Phase.Idle)
            {
                Advance(Time.unscaledDeltaTime);
                return;
            }

            if (!TryCursor(out float x, out float y)) return;

            int hovered = _current.IndexAt(x, y);
            _current.SetHover(hovered);

            if (hovered >= 0 && ConfirmPressed()) Confirm(hovered);
        }

        void TickVehicle()
        {
            var vehicle = vehicleScreen;
            if (vehicle == null) return;

            var mouse = Mouse.current;
            if (mouse != null && vehicle.TryPoint(mouse.position.ReadValue(), out float x, out float y))
                vehicle.Point(x, y);

            vehicle.Tick(Time.unscaledDeltaTime, ConfirmPressed(), CancelPressed());

            // 0x46134's Accept: the original's next screen is the track list (FUN_0005ad44)
            if (vehicle.AcceptRequested)
            {
                vehicle.AcceptRequested = false;
                SelectedVehicle = vehicle.AcceptedZone;
                OpenTrack();
            }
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
            trackScreen.Reset();
            trackScreen.SetVisible(true);
        }

        void TickTrack()
        {
            var track = trackScreen;
            if (track == null) return;

            var mouse = Mouse.current;
            if (mouse != null && track.TryPoint(mouse.position.ReadValue(), out float x, out float y))
                track.Point(x, y);

            track.Tick(Time.unscaledDeltaTime, ConfirmPressed(), CancelPressed());

            if (track.Phase != TrackSelectScreen.Stage.Finished) return;

            if (track.Outcome == TrackSelectScreen.Result.Cancelled)
            {
                // Escape leaves the list: back to the showroom the panel sat on
                track.SetVisible(false);
                _stage = Stage.Vehicle;
                vehicleScreen?.SetVisible(true);
                return;
            }

            SelectedTrack = track.TrackId;
            Debug.Log("MenuController: track " + SelectedTrack + " (" + TrackSelect.LabelOf(track.ChosenRow) +
                      ") chosen - the garage follows (docs/formats/garage.md)");
            OpenLoadout();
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
            _stage = Stage.Loadout;
            loadout.SetVehicle(SelectedVehicle);
            loadout.Reset();
            loadout.SetVisible(true);
        }

        void TickLoadout()
        {
            var loadout = loadoutScreen;
            if (loadout == null) return;

            var mouse = Mouse.current;
            if (mouse != null && loadout.TryPoint(mouse.position.ReadValue(), out float x, out float y))
                loadout.Point(x, y);

            loadout.Tick(Time.unscaledDeltaTime, ConfirmPressed(), CancelPressed());
        }

        /// <summary>
        /// Start Race: the loadout goes into the race.  The race scene boots from the words the front
        /// end publishes (docs/formats/race-config.md), so the selection is kept where the boot path can
        /// read it and the scene is loaded.
        /// </summary>
        void OnStartRace(RaceLoadout loadout)
        {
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

            // the words the original's setup reads: the mode [0x543F0] the race-type row wrote, the
            // track id [0x543FC] the confirmed row answered with (docs/formats/race-config.md) and
            // the loadout the garage wrote into the player's driver record (docs/formats/garage.md)
            var race = RaceConfig.Track(SelectedMode ?? RaceBootMode.SingleRace, SelectedTrack, loadout);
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
        VehicleLoadoutScreen EnsureLoadout()
        {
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

        /// <summary>Escape (scancode 0x01) leaves a screen; in the vehicle panel it is Cancel.</summary>
        static bool CancelPressed()
        {
            var keyboard = Keyboard.current;
            return keyboard != null && keyboard.escapeKey.wasPressedThisFrame;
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
            var mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame) return true;

            var keyboard = Keyboard.current;
            if (keyboard == null) return false;
            return keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame;
        }

        void Confirm(int row)
        {
            if (_current == startMenu)
            {
                if (row == configurationRow)
                {
                    OpenConfiguration();
                    return;
                }

                if (row != onePlayerRow)
                {
                    // Two Players / Saved Game / Best Drivers open their own screens in the original
                    // (0x4CDDC branches 2..4); they are not built yet, and the menu stays put.
                    Debug.Log("MenuController: \"" + _current.name + "\" row " + row +
                              " has no screen yet - the row is inert");
                    return;
                }

                _pending = raceTypeMenu;
                BeginOut(row);
                return;
            }

            if (_current == raceTypeMenu && row < 3)
            {
                SelectedMode = (RaceBootMode)(0x11 + row);
                SelectedField = 10; // 0x4CED6: the race-type menu always writes ten driver records
                Debug.Log("MenuController: mode " + SelectedMode + " (" + (int)SelectedMode +
                          "), " + SelectedField + " driver records");

                if (row == singleRaceRow && vehicleScreen != null)
                {
                    // 0x4CEAC's Single Race row is the one whose next screen is the vehicle selection
                    _pendingVehicle = true;
                    BeginOut(row);
                }
                return;
            }
        }

        void BeginIn()
        {
            _from = 0;
            _to = 0xFFFF;
            _step = 0;
            _clock = 0f;
            _pinnedRow = -1;
            _phase = Phase.In;
            _current.SetLevel(0);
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

                if (_pendingVehicle)
                {
                    _pendingVehicle = false;
                    _current = null;
                    _stage = Stage.Vehicle;
                    vehicleScreen.Reset();
                    vehicleScreen.SetVisible(true);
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
