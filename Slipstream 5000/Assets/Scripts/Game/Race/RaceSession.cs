// The race scene's driver: it owns the race state for the scene and runs it from the fixed-step
// runner (docs/unity-plan.md, D1).
//
// Two sources of state, and the scene says which one it uses:
//
//   * **trace** - a .simrec captured from the translation (SLIP_SIM_SNAPSHOT).  The state is the
//     oracle's, so the scene can show a real race - the real track, the real craft positions - while
//     the vehicle update is still being transcribed.  It is presentation of *measured* state, not a
//     simulation, and the HUD says so.
//   * **live** - the C# race (Slipstream.Sim.RaceSimulation) stepped with the player's input.  Today
//     only the rules that are transcribed run (countdown, slot bookkeeping, laps), because the
//     vehicle update is still a seam; see RaceSimulation.
//
// Nothing renders here: the session publishes the state and places the craft transform, the camera
// and the HUD read it.  The renderer never runs a step.
using System;
using System.IO;
using Slipstream.Content;
using Slipstream.Sim;
using UnityEngine;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Race session")]
    [DisallowMultipleComponent]
    public sealed class RaceSession : MonoBehaviour, ISimulationStep
    {
        /// <summary>Arizona's game id: the Choose Track row 1 returns track 6 (constants.md section 10).</summary>
        public const int DefaultTrackId = 6;

        /// <summary>The entity handler of the player's car (docs/formats/records.md).</summary>
        public const uint PlayerHandler = 0x5047Cu;

        [Header("Race")]
        [Tooltip("The game's track id (1..10).  6 is Arizona, which the data calls CAN.")]
        [SerializeField] int trackId = DefaultTrackId;

        [Tooltip("A .simrec captured from the translation.  Empty or missing: the scene runs the C# race.")]
        [SerializeField] string tracePath = "build32/practice-arizona.simrec";

        [Header("Craft")]
        [Tooltip("The .ART model the player's craft is assembled from.")]
        [SerializeField] string assemblyId = "racer0.art";

        [Tooltip("The .MAT library the model's parts resolve against.")]
        [SerializeField] string materialId = "cars.mat";

        [Tooltip("Show the opponent entities the state carries (Practice parks them on the grid).")]
        [SerializeField] bool showOpponents;

        SimulationRunner _runner;
        InputRouter _input;
        RaceSimulation _race;
        RaceTrace _trace;
        int _traceIndex = -1;
        readonly RaceState _current = new RaceState();
        readonly RaceState _previous = new RaceState();
        bool _hasPrevious;
        TrackModel _track;
        TrackSky _sky;
        uint _skyNearAccumulator;
        uint _skyFarAccumulator;
        /// <summary>
        /// The ship model's own unit against the race's world unit.  An .ART/.SHP model is authored in
        /// units 64x the ones the track and the entity positions use (the baked assembly of RACER0 is
        /// 120 x 63 x 175 model units against a slot box of one to two world units), so a craft root
        /// carries this scale.
        ///
        /// PROTOTYPE: this is measured from the model and the track boxes, not read from the game.  The
        /// vehicle update places and orients the craft and knows the real factor (docs/unity-plan.md
        /// Step 3, item 1).
        /// </summary>
        public const float CraftScale = 1f / 64f;

        Transform _playerCraft;
        Renderer[] _playerRenderers;
        Transform[] _opponentCrafts;
        Transform _cockpit;
        float _modelYawOffset;
        Vector3 _forward = Vector3.forward;

        /// <summary>The state of the last step, or null before the first one.</summary>
        public RaceState State { get; private set; }

        /// <summary>
        /// Whether the player's own craft is drawn.  The game is first person, so a race never shows it;
        /// this exists for the chase/debug view and for the weapon mounts.
        /// </summary>
        public bool ShowOwnCraft { get; set; }

        /// <summary>True while the state is a captured trace rather than the C# race.</summary>
        public bool IsTrace => _trace != null;

        /// <summary>
        /// The player's cockpit: the `head` mount anchor the .ART assembly carries (docs/assemblies.md).
        /// Null until the craft exists, and on a model without one - the camera then falls back to the
        /// craft origin.
        /// </summary>
        public Transform CockpitAnchor => _cockpit;

        /// <summary>The track graph (null when the content source could not be read).</summary>
        public TrackModel Track => _track;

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

        /// <summary>The ids and the trace the scene was built with (used by the Editor scene builder).</summary>
        public void Configure(int track, string trace, string model, string materials, bool opponents)
        {
            trackId = track;
            tracePath = trace;
            assemblyId = model;
            materialId = materials;
            showOpponents = opponents;
        }

        void Awake()
        {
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

            _runner.Attach(this);
            LoadTrack();
            LoadTraceOrSpawn();
            CreateCrafts();
        }

        void OnDestroy()
        {
            if (_runner != null) _runner.Attach(null);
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
                _sky = TrackSky.ForTrack(name);
            }
            catch (Exception e)
            {
                Status = e.Message;
                Debug.LogError("RaceSession: " + e.Message, this);
            }
        }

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
            state.Drivers.SetBestLapWordsAbsent(RaceSimulation.PlayerRecord);

            int slot = _track != null ? _track.LastSlot : 0;
            state.Drivers.SetSlot(RaceSimulation.PlayerRecord, slot);

            state.Entities.SetHandler(1, PlayerHandler);
            if (_track != null)
            {
                var origin = _track.OriginOf(slot);
                state.Entities.SetX(1, origin.RawX);
                state.Entities.SetY(1, origin.RawY);
                state.Entities.SetZ(1, origin.RawZ);
                _forward = ForwardFromSlot(slot);
            }

            State = state;
            _race = new RaceSimulation(_track, state);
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

        void CreateCrafts()
        {
            if (State == null) return;
            if (_track != null) _forward = ForwardFromSlot(State.Drivers.Slot(RaceSimulation.PlayerRecord));

            var player = new GameObject("Player craft");
            player.transform.SetParent(transform, false);
            player.transform.localScale = Vector3.one * CraftScale;
            AttachCraft(player);
            _playerCraft = player.transform;
            _cockpit = FindAnchor(player.transform, "head");
            _modelYawOffset = ModelYawOffset(player.transform, _cockpit);
            PlaceCrafts();

            if (showOpponents)
            {
                _opponentCrafts = new Transform[EntityRecordTable.Records];
                for (int i = 2; i < EntityRecordTable.Records; i++)
                {
                    if (State.Entities.Handler(i) == 0) continue;
                    var go = new GameObject("Craft " + i);
                    go.transform.SetParent(transform, false);
                    AttachCraft(go);
                    _opponentCrafts[i] = go.transform;
                }
            }
        }

        /// <summary>The ship assembly on a craft root: the baked prefab in the Editor, the archive in a player.</summary>
        void AttachCraft(GameObject root)
        {
#if UNITY_EDITOR
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                ContentPaths.BakedPath("Assemblies", assemblyId + ".prefab"));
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
            hydrator.Configure(assemblyId, materialId, ContentRequirements.TrackName(trackId).ToLowerInvariant() + ".pal");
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

        /// <summary>
        /// The yaw that points an assembly's own front along its root's +Z.
        ///
        /// PROTOTYPE: the cockpit (`head`) sits in front of the model's origin, so the direction to that
        /// mount is a measured stand-in for the model's forward.  The real orientation comes from the
        /// vehicle update (docs/unity-plan.md Step 3, item 1).
        /// </summary>
        static float ModelYawOffset(Transform root, Transform head)
        {
            if (head == null) return 0f;
            Vector3 local = root.InverseTransformPoint(head.position);
            local.y = 0f;
            if (local.sqrMagnitude < 1e-6f) return 0f;
            return -Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
        }

        // ---------------------------------------------------------------- stepping

        /// <summary>One original frame: the runner calls this (once per simulation step).</summary>
        public void Step(in SimFrame frame)
        {
            // FUN_00012B8E runs once per race-loop frame, before the view is drawn.
            if (_sky != null)
                TrackSky.Advance(ref _skyNearAccumulator, ref _skyFarAccumulator, _sky.ScrollSpeed, frame.DeltaScale);

            if (State == null) return;
            State.CopyTo(_previous);
            _hasPrevious = true;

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
                return;
            }

            var sample = _input != null ? _input.Sample() : default;
            _race.Step(new RaceInput(sample.Yaw, sample.Pitch, sample.Roll, sample.Buttons), frame);
            State = _race.State;
        }

        /// <summary>Places the craft transforms from the last two states (presentation only).</summary>
        void PlaceCrafts()
        {
            if (State == null) return;

            float alpha = _runner != null ? _runner.Alpha : 1f;
            Vector3 player = PlayerWorld(State);
            if (_hasPrevious)
            {
                Vector3 before = PlayerWorld(_previous);
                player = Vector3.Lerp(before, player, alpha);
                var move = PlayerWorld(State) - before;
                if (move.sqrMagnitude > 1e-6f) _forward = move.normalized;
            }

            if (_playerCraft != null)
            {
                _playerCraft.position = player;
                if (_forward.sqrMagnitude > 1e-6f)
                    _playerCraft.rotation = Quaternion.LookRotation(_forward, Vector3.up) *
                                            Quaternion.Euler(0f, _modelYawOffset, 0f);

                if (_playerRenderers == null) _playerRenderers = _playerCraft.GetComponentsInChildren<Renderer>(true);
                foreach (var renderer in _playerRenderers)
                    if (renderer != null) renderer.enabled = ShowOwnCraft;
            }

            if (_opponentCrafts != null)
                for (int i = 2; i < _opponentCrafts.Length; i++)
                {
                    var craft = _opponentCrafts[i];
                    if (craft == null) continue;
                    craft.position = WorldOf(State, i);
                }
        }

        void LateUpdate() => PlaceCrafts();

        /// <summary>The player's world position (the game's axes, 1 world unit = 1 Unity unit).</summary>
        public Vector3 PlayerWorld(RaceState state)
        {
            int entity = RaceSimulation.EntityIndexOf(state.Drivers.EntityHandle(RaceSimulation.PlayerRecord));
            return entity >= 0 ? WorldOf(state, entity) : Vector3.zero;
        }

        static Vector3 WorldOf(RaceState state, int entity) =>
            new Vector3(state.Entities.X(entity) / 65536f, state.Entities.Y(entity) / 65536f,
                        state.Entities.Z(entity) / 65536f);

        /// <summary>Where the player's craft faces: the movement direction, else the slot's own.</summary>
        public Vector3 PlayerForward => _forward;

        /// <summary>
        /// The craft's own rotation - the matrix the cockpit view copies into the camera
        /// (FUN_00027152, docs/race-screen.md section 3).  Only the heading is reconstructed so far: the
        /// pitch and roll come out of the vehicle update (FUN_00051B0A), which is still to be read.
        /// </summary>
        public Quaternion PlayerRotation =>
            _forward.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(_forward, Vector3.up) : transform.rotation;

        /// <summary>The player entity's speed word, as the state carries it (the HUD divides it: 715 metric, 444 imperial).</summary>
        public int PlayerSpeed
        {
            get
            {
                if (State == null) return 0;
                int entity = RaceSimulation.EntityIndexOf(State.Drivers.EntityHandle(RaceSimulation.PlayerRecord));
                return entity >= 0 ? State.Entities.Speed(entity) : 0;
            }
        }

        /// <summary>
        /// The cockpit console number, 0..9: the race screen builds `CON&lt;n&gt;_...` from
        /// `'0' + [0x543F8]` (0x43CF8) and the vehicle select screen only ever stores 1..10 there
        /// (0x5587A..0x5588E), so the sprite family is the one-based vehicle number minus one.  The
        /// record's own vehicle word is one-based too (the Practice record carries 7).
        /// </summary>
        public int PlayerConsoleIndex
        {
            get
            {
                if (State == null) return 0;
                int vehicle = State.Drivers.VehicleType(RaceSimulation.PlayerRecord);
                return Mathf.Clamp(vehicle - 1, 0, 9);
            }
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
