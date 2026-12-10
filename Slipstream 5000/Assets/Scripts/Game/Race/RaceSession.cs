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
// and the HUD read it.  The renderer never runs a step.
using System;
using System.IO;
using Slipstream.Content;
using Slipstream.Sim;
using UnityEngine;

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
    [DisallowMultipleComponent]
    public sealed class RaceSession : MonoBehaviour, ISimulationStep
    {
        /// <summary>Arizona's game id: the Choose Track row 1 returns track 6 (constants.md section 10).</summary>
        public const int DefaultTrackId = 6;

        /// <summary>The entity handler recorded for the player's car (docs/formats/records.md).</summary>
        public const uint PlayerHandler = 0x5047Cu;

        [Header("Race")]
        [Tooltip("The game's track id (1..10).  6 is Arizona, which the data calls CAN.")]
        [SerializeField] int trackId = DefaultTrackId;

        [Tooltip("Which one-player mode the machine's own front end is walked into.")]
        [SerializeField] RaceBootMode bootMode = RaceBootMode.SingleRace;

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

        OriginalMachine _machine;
        bool _hostStarted;
        ulong _guestBaseMs;
        long _simBaseMs = -1;
        RaceSource _source;

        /// <summary>
        /// The craft root's scale: the ship model's own unit against the race's world unit - the same
        /// 1/1024 the track's mesh builder applies to its pool words (<see cref="TrackMeshBuilder.VertexScale"/>).
        ///
        /// The chain is the data's, stage by stage:
        ///   * a `.SHP` pool vertex is **1/64 of a `.TRC` pool word** (docs/formats/shp.md, "the vertex
        ///     pool"), and a `.TRC` pool word is 1/1024 of a world unit (docs/formats/trc-geometry.md);
        ///     the original's own code says the same: the containment test compares a 16.16 position
        ///     with `bound &lt;&lt; 6`, and the mesh transform adds a **raw** vertex to a 16.16 origin
        ///     (`FUN_000262d8`: `SAR 14` against a matrix of ±0x4000 = 1.0, written by `FUN_000228a0`;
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
        Renderer[][] _craftRenderers;
        Transform _cockpit;
        Vector3 _forward = Vector3.forward;

        /// <summary>The state of the last step, or null before the first one.</summary>
        public RaceState State { get; private set; }

        /// <summary>Where this state comes from.</summary>
        public RaceSource Source => _source;

        /// <summary>
        /// Whether the player's own craft is drawn.  The game is first person, so a race never shows it;
        /// this exists for the chase/debug view and for the weapon mounts.
        /// </summary>
        public bool ShowOwnCraft { get; set; }

        /// <summary>True while the state is a captured trace rather than a live source.</summary>
        public bool IsTrace => _source == RaceSource.Trace;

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
            if (useOriginalMachine && StartMachineBoot()) return;
            LoadTraceOrSpawn();
            CreateCrafts();
        }

        void OnDestroy()
        {
            if (_runner != null) _runner.Attach(null);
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
            // The normal way in is the recorded machine (docs/unity-plan.md section 0c): the
            // fixture is applied and the measured words are written, so the original's own
            // setup builds the race - about two seconds, no click script.  The front-end walk
            // stays as the fallback for a machine that has no fixture yet.
            string fixture = MachineHost.FixturePath(bootMode);
            if (fixture.Length > 0 && File.Exists(fixture))
            {
                if (!MachineHost.StartFromFixture(exe, source, fixture,
                                                  RaceConfig.Track(bootMode, trackId), aiPlayer))
                {
                    Status = "cannot boot from " + Path.GetFileName(fixture);
                    Debug.LogError("RaceSession: " + Status, this);
                    return false;
                }
                _hostStarted = true;
                Status = "booting the original machine from " + Path.GetFileName(fixture);
                return true;
            }
            if (!MachineHost.Start(exe, source, bootMode, aiPlayer))
            {
                Status = "no SLIPSTRM.EXE in the content source - using the capture";
                Debug.LogError("RaceSession: " + Status, this);
                return false;
            }
            _hostStarted = true;
            Status = "booting the original machine";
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
            _guestBaseMs = _machine.GuestMilliseconds;
            _simBaseMs = -1;
            Status = "original machine: " + bootMode;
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
            _source = RaceSource.Transcribed;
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
                _craftRenderers = new Renderer[EntityRecordTable.Records][];
            }

            int records = Mathf.Min(State.Drivers.Count, Slipstream.Sim.DriverRecordTable.MaxRecords);
            for (int r = 0; r < records; r++)
            {
                int entity = RaceSimulation.EntityIndexOf(State.Drivers.EntityHandle(r));
                if (entity < 0 || entity >= EntityRecordTable.Records) continue;
                if (_crafts[entity] != null) continue;              // already there
                bool player = r == RaceSimulation.PlayerRecord;

                string model = "racer" + Mathf.Clamp(State.Drivers.VehicleType(r) - 1, 0, 9) + ".art";
                var go = new GameObject((player ? "Player " : "Opponent ") + r + " (" + model + ")");
                go.transform.SetParent(transform, false);
                go.transform.localScale = Vector3.one * CraftScale;
                AttachCraft(go, model, out string problem);
                if (problem != null) Status = problem;

                _crafts[entity] = go.transform;
                _craftHeads[entity] = FindAnchor(go.transform, "head");
                _craftRenderers[entity] = go.GetComponentsInChildren<Renderer>(true);
                if (player)
                {
                    _cockpit = _craftHeads[entity];
                    if (_track != null) _forward = ForwardFromSlot(State.Drivers.Slot(RaceSimulation.PlayerRecord));
                }
            }
        }

        void CreateCrafts()
        {
            EnsureCrafts();
            PlaceCrafts();
        }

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
            problem = "no baked assembly for " + model;
#endif
            var assembly = new GameObject("Assembly");
            assembly.transform.SetParent(root.transform, false);
            assembly.transform.localRotation = Quaternion.identity;
            var hydrator = assembly.AddComponent<ShipAssemblyHydrator>();
            hydrator.Configure(model, materialId, ContentRequirements.TrackName(trackId).ToLowerInvariant() + ".pal");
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

            if (_source == RaceSource.Original)
            {
                StepOriginal(frame);
                return;
            }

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

        /// <summary>
        /// One step of the recompiled original.  The controls go in first (the machine applies them at
        /// the frame boundary it is parked on), then the machine runs whole frames until its *own* clock
        /// has reached the moment this step represents - so the race keeps the original's speed and a
        /// render frame may see 0, 1 or N frames (D1).
        /// </summary>
        void StepOriginal(in SimFrame frame)
        {
            var sample = _input != null ? _input.Sample() : default;
            _machine.SetControls(ControlsOf(sample));

            if (_simBaseMs < 0) _simBaseMs = frame.Milliseconds;
            long target = (long)_guestBaseMs + (long)(frame.Milliseconds - (uint)_simBaseMs);
            long ran = _machine.RunUntilMilliseconds((ulong)Math.Max(0, target), 8);
            if (ran < 0) Status = _machine.Status.Length > 0 ? _machine.Status : "the machine stopped";

            State.CopyTo(_previous);
            _hasPrevious = true;
            var state = _machine.ReadState();
            if (state != null) _current.Restore(state);
            State = _current;
        }

        /// <summary>The player's controls as the keys the original reads (GameplayConstants bits).</summary>
        static MachineControls ControlsOf(in InputSample sample)
        {
            var c = MachineControls.None;
            if (sample.IsDown(GameplayConstants.ButtonThrottle)) c |= MachineControls.Throttle;
            if (sample.IsDown(GameplayConstants.ButtonFire)) c |= MachineControls.Fire;
            if (sample.IsDown(GameplayConstants.ButtonSelectWeapon)) c |= MachineControls.Select;
            const int dead = 0x400;
            if (sample.Yaw > dead) c |= MachineControls.Right;
            else if (sample.Yaw < -dead) c |= MachineControls.Left;
            if (sample.Pitch > dead) c |= MachineControls.Up;
            else if (sample.Pitch < -dead) c |= MachineControls.Down;
            return c;
        }

        /// <summary>Places the craft transforms from the last two states (presentation only).</summary>
        void PlaceCrafts()
        {
            if (State == null) return;
            EnsureCrafts();                 // a record whose entity handle was written after adoption
            if (_crafts == null) return;

            float alpha = _runner != null ? _runner.Alpha : 1f;
            for (int entity = 0; entity < _crafts.Length; entity++)
            {
                var craft = _crafts[entity];
                if (craft == null) continue;

                Vector3 now = WorldOf(State, entity);
                if (_hasPrevious)
                    now = Vector3.Lerp(WorldOf(_previous, entity), now, alpha);

                Quaternion rotation = RotationOf(State, entity);
                if (_hasPrevious)
                    rotation = Quaternion.Slerp(RotationOf(_previous, entity), rotation, alpha);

                craft.position = now;
                craft.rotation = rotation;

                bool player = entity == PlayerEntity;
                if (player && _craftRenderers[entity] != null)
                    foreach (var renderer in _craftRenderers[entity])
                        if (renderer != null) renderer.enabled = ShowOwnCraft;
                else if (!player)
                    craft.gameObject.SetActive(showOpponents);
            }

            if (PlayerEntity >= 0)
            {
                Vector3 direction = DirectionOf(State, PlayerEntity);
                if (direction.sqrMagnitude > 1e-6f) _forward = direction;
            }
        }

        void LateUpdate() => PlaceCrafts();

        /// <summary>The player's entity record index, or -1.</summary>
        public int PlayerEntity
        {
            get
            {
                if (State == null) return -1;
                return RaceSimulation.EntityIndexOf(State.Drivers.EntityHandle(RaceSimulation.PlayerRecord));
            }
        }

        /// <summary>The player's world position (the game's axes, 1 world unit = 1 Unity unit).</summary>
        public Vector3 PlayerWorld(RaceState state)
        {
            int entity = RaceSimulation.EntityIndexOf(state.Drivers.EntityHandle(RaceSimulation.PlayerRecord));
            return entity >= 0 ? WorldOf(state, entity) : Vector3.zero;
        }

        static Vector3 WorldOf(RaceState state, int entity) =>
            new Vector3(state.Entities.X(entity) / 65536f, state.Entities.Y(entity) / 65536f,
                        state.Entities.Z(entity) / 65536f);

        /// <summary>
        /// The craft's own direction: the three signed 16-bit components at entity +0x5A/+0x5C/+0x5E,
        /// 0x4000 = 1.0.  Measured against the movement of every AI car in a Single Race (dot product
        /// 0.99..1.00 over ten frames), so it is the heading the vehicle update left behind.
        /// </summary>
        public static Vector3 DirectionOf(RaceState state, int entity)
        {
            var d = new Vector3(state.Entities.DirectionX(entity), state.Entities.DirectionY(entity),
                                state.Entities.DirectionZ(entity)) / 16384f;
            return d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.zero;
        }

        /// <summary>The craft's heading: its direction vector, with no presentation correction.</summary>
        public static Quaternion HeadingOf(RaceState state, int entity)
        {
            Vector3 direction = DirectionOf(state, entity);
            return direction.sqrMagnitude < 1e-6f ? Quaternion.identity : Quaternion.LookRotation(direction, Vector3.up);
        }

        /// <summary>
        /// The craft's rotation: its heading.  The assembly's own +Z is its nose - the axis the entity
        /// matrix's third column maps the direction onto - so nothing else turns it.
        /// </summary>
        public static Quaternion RotationOf(RaceState state, int entity) => HeadingOf(state, entity);

        /// <summary>Where the player's craft faces: the craft's own direction, else the slot's.</summary>
        public Vector3 PlayerForward => _forward;

        /// <summary>
        /// The craft's own rotation - the matrix the cockpit view copies into the camera
        /// (FUN_00027152, docs/race-screen.md section 3).  The heading comes from the entity's own
        /// direction vector; pitch and roll are carried by the same vector.
        /// </summary>
        public Quaternion PlayerRotation
        {
            get
            {
                int entity = PlayerEntity;
                if (State == null || entity < 0) return transform.rotation;
                Quaternion heading = HeadingOf(State, entity);
                if (heading == Quaternion.identity)
                    return _forward.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(_forward, Vector3.up) : transform.rotation;
                return heading;
            }
        }

        /// <summary>The player entity's speed word, as the state carries it (the HUD divides it: 715 metric, 444 imperial).</summary>
        public int PlayerSpeed
        {
            get
            {
                if (State == null) return 0;
                int entity = PlayerEntity;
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
