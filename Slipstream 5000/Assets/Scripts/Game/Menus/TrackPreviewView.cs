//
// The 3D pass of the track preview (FUN_00057a79): the selected track, one RACER0 craft and the
// track's .CAM stations used as the TV camera (mode 6, 0x45196).  The render lands in a
// RenderTexture that the scene's Track Preview RawImage displays, the same pattern as
// TrackGlobeView.
//
// What is transcribed: the track and craft come from the archive through TrackMeshHydrator and
// ShipAssemblyHydrator; the camera station is the one the preview machine's own TV camera
// (FUN_00044654 -> 0x45196) chose and left in [0x430F4], aimed with RaceCamera.FinishedBasis
// (0x2260a); the sky is the track's own SkyRamp.  The pass shares the race scene's lighting, the
// race's WaterReflection on flat-water tracks, and follows the configuration's Aspect Ratio
// (Wide fills the display; 4:3 keeps the original centred frame).
//
// The flight itself is the original's: the preview machine loaded from the preview fixture
// (MachineHost.StartPreview, frozen at FUN_00057a79's first entry) runs the AI controller
// (0x5135E), the vehicle update (0x51B0A) and the track-cell lookahead on every stepped frame.
// This view steps it with the frame time and reads the craft entity's position (entity +0x14)
// and attitude matrix (+0x48: right, up, forward) - the same rows RaceSession.HeadingOf uses -
// so the curves, bank and speed come from the original code and not from a spline.  The
// script's kind-6 progress (FUN_0003BD0D) is read from the same machine: the follower's cell
// (+0x1E), the cell's origin and its cumulative remaining distance (+0x24), plus the
// original's 0x21F87 distance (RaceAudio.Distance).
using Slipstream.Content;
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.Rendering;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Track preview view")]
    public sealed class TrackPreviewView : MonoBehaviour
    {
        /// <summary>Render texture pixels per original pixel (Tier B: the resolution is a free choice).</summary>
        public const int RenderScale = 4;

        const float Near = 0.3f;
        const float Far = 30000f;
        const float FocalPixels = 256f;

        Camera _camera;
        RenderTexture _texture;
        GameObject _root;
        TrackMeshHydrator _track;
        Transform _craft;
        Light _sun;
        Light _fill;
        Material _sky;
        Material _previousSky;
        Texture2D _skyPalette;
        Texture2D _panelTexture;
        Texture _previousPanel;
        float _previousPanelWidth;
        bool _panelGlobalSet;
        WaterReflection _reflection;
        bool _ambientSet;
        AmbientMode _previousAmbientMode;
        Color _previousAmbientSky, _previousAmbientEquator, _previousAmbientGround;
        float _previousAmbientIntensity;

        CameraFile _cameras;
        OriginalMachine _machine;
        ulong _machineStartMs;
        double _machineElapsedMs;
        bool _machineDone;
        bool _basesRead;
        uint _trdBase;
        uint _trcBase;
        uint _followerBase;
        readonly byte[] _entityRecord = new byte[SimulationState.EntityStride];
        readonly byte[] _scratch = new byte[4];
        readonly byte[] _boxName = new byte[10];
        readonly byte[] _cell = new byte[0x20];
        TrackModel _trackModel;
        CraftShadow _shadow;
        bool _visible;

        public bool Ready { get; private set; }
        public string Problem { get; private set; }
        public Camera Camera => _camera;
        public RenderTexture Texture => _texture;
        public bool Visible => _visible;
        public CameraFile Cameras => _cameras;
        public WaterReflection Reflection => _reflection;

        /// <summary>
        /// The .CAM station the preview camera is at: the machine's own pick in [0x430F4]
        /// (FUN_00045196's cell test, line-of-sight test and hysteresis), or the nearest station
        /// when the machine is not running or has not written a station pointer yet.
        /// </summary>
        public int StationIndex { get; private set; } = -1;

        /// <summary>True when the camera station came from the machine's [0x430F4] this frame.</summary>
        public bool StationFromMachine { get; private set; }
        public TrackSlotGraph Graph { get; private set; }
        public float ProgressRaw { get; private set; }
        public Vector3 CraftPosition { get; private set; }
        public Quaternion CraftRotation { get; private set; } = Quaternion.identity;
        public bool HasMachine => _machine != null;
        public bool MachineDone => _machineDone;
        public bool HasShadow => _shadow != null;
        public string ShadowMesh => _shadow != null ? _shadow.MeshName : null;

        /// <summary>The original preview machine while one is attached, or null.</summary>
        public OriginalMachine Machine => _machine;

        /// <summary>
        /// Raised once per <see cref="Advance"/> while the machine is attached and still inside the
        /// preview loop, after the craft has been read: the point the original's per-frame sound pass
        /// (0x57F32..0x57F46) is read at.
        /// </summary>
        public event System.Action FrameAdvanced;

        /// <summary>
        /// Hands the preview view the original preview machine (parked at FUN_00057a79's frame).
        /// The view then steps it with the frame time and reads the craft pose from it.
        /// </summary>
        public void AttachMachine(OriginalMachine machine)
        {
            _machine = machine;
            _machineDone = false;
            _basesRead = false;
            _machineElapsedMs = 0;
            if (machine != null)
            {
                _machineStartMs = machine.GuestMilliseconds;
                ReadCraft(machine);
            }
        }

        /// <summary>Builds the track, craft, camera, light and sky for track <paramref name="trackId"/>.</summary>
        public bool SetUp(int trackId, out ContentProblem problem)
        {
            Ready = false;
            Problem = null;
            Teardown();

            if (trackId < 1 || trackId > 10)
            {
                problem = new ContentProblem(ContentError.NotFound, "there is no track id " + trackId);
                Problem = problem.Message;
                return false;
            }

            string name = ContentRequirements.TrackName(trackId);
            string lower = name.ToLowerInvariant();

            if (!MenuArt.TryRead(lower + ".trd", out byte[] trdBytes, out problem)) return false;
            var graph = TrackSlotGraph.Parse(trdBytes, lower + ".trd");
            if (!graph.Ok)
            {
                problem = graph.Problem;
                Problem = problem.Message;
                return false;
            }
            Graph = graph.Value;
            if (!graph.Value.TryGet(graph.Value.First, out TrackSlot start))
            {
                problem = new ContentProblem(ContentError.BadFormat,
                    lower + ".trd has no first slot for the preview");
                Problem = problem.Message;
                return false;
            }
            CraftPosition = new Vector3(start.Origin.X, start.Origin.Y, start.Origin.Z);
            CraftRotation = Quaternion.identity;

            // The vehicle shadow needs the road panel under the craft (TrackModel, docs/race-screen.md
            // section 18); the .TRC is the same entry the track mesh is built from.
            if (MenuArt.TryRead(lower + ".trc", out byte[] trcBytes, out ContentProblem trcProblem))
            {
                try
                {
                    _trackModel = TrackModel.Parse(lower, trdBytes, trcBytes);
                }
                catch (System.InvalidOperationException)
                {
                    _trackModel = null;
                }
            }

            if (MenuArt.TryRead(lower + ".cam", out byte[] camBytes, out problem))
            {
                var parsedCam = CameraFile.Parse(camBytes, lower + ".cam");
                if (parsedCam.Ok) _cameras = parsedCam.Value;
            }
            if (_cameras == null)
            {
                problem = new ContentProblem(ContentError.NotFound, lower + ".cam has no camera stations");
                Problem = problem.Message;
                return false;
            }

            EnsureCamera();
            _root = new GameObject("Track preview 3D");
            _root.transform.SetParent(null, false);

            var trackObject = new GameObject("Track");
            trackObject.transform.SetParent(_root.transform, false);
            _track = trackObject.AddComponent<TrackMeshHydrator>();
            _track.ForceRuntimePath = true;
            _track.ShowTrack(lower + ".trd");
            if (_track.LastProblem != null || _track.Built == null)
            {
                problem = _track.LastProblem ?? new ContentProblem(ContentError.NotFound, "the track did not build");
                Problem = problem.Message;
                return false;
            }

            // The same flat-water tracks that reflect in a race reflect in the preview.
            var reflection = trackObject.GetComponent<WaterReflection>();
            if (WaterReflection.IsEnabledTrack(lower))
            {
                if (reflection == null) reflection = trackObject.AddComponent<WaterReflection>();
                reflection.TrackObject = _track;
                reflection.ViewCamera = _camera;
                reflection.enabled = true;
                _reflection = reflection;
            }
            else if (reflection != null)
            {
                reflection.enabled = false;
            }

            if (!BuildCraft(lower, out problem)) return false;
            BuildLight();
            BuildSky(trackId, _track.Palette);
            BuildPanelData();

            _visible = false;
            SetVisible(false);
            Advance(0f);
            Ready = true;
            problem = null;
            return true;
        }

        /// <summary>One frame: step the preview machine, then read the craft pose and point the TV station at it.</summary>
        public void Advance(float deltaTime)
        {
            if (!Ready) return;
            if (_machine != null) AdvanceMachine(deltaTime);
            if (_craft != null)
            {
                _craft.position = CraftPosition;
                _craft.rotation = CraftRotation;
                if (_shadow != null) _shadow.Place(_craft, _trackModel);
            }
            UpdateCamera();

            if (_machine != null && !_machineDone)
            {
                var advanced = FrameAdvanced;
                if (advanced != null) advanced();
            }
        }

        /// <summary>
        /// Steps the original machine to the guest-millisecond target for this frame (the same
        /// pacing as RaceSession.StepOriginal, 1 guest ms per frame millisecond), then reads the
        /// preview craft and its FUN_0003BD0D progress from guest memory.
        /// </summary>
        void AdvanceMachine(float deltaTime)
        {
            _machineElapsedMs += Mathf.Max(0f, deltaTime) * 1000.0;
            ulong target = _machineStartMs + (ulong)_machineElapsedMs;
            for (int ran = 0; ran < 8 && !_machineDone && _machine.GuestMilliseconds < target; ran++)
            {
                OriginalMachine machine = _machine;
                ulong before = machine.GuestMilliseconds;
                if (!machine.Step())
                {
                    _machineDone = true;
                    break;
                }
                if (!PreviewRunning(machine))
                {
                    _machineDone = true;
                    break;
                }
                if (machine.GuestMilliseconds == before) break;
            }
            if (_machine != null) ReadCraft(_machine);
        }

        bool PreviewRunning(OriginalMachine machine)
        {
            if (!machine.Read(MachineHost.PreviewActiveFlag, _scratch, 4)) return false;
            return (_scratch[0] | (_scratch[1] << 8) | (_scratch[2] << 16) | (_scratch[3] << 24)) != 0;
        }

        /// <summary>
        /// Reads the preview craft (entity 1, handle 0xAE) from the entity pool at [0x26628]:
        /// position +0x14/+0x18/+0x1C (16.16, world units = /65536) and the attitude matrix
        /// +0x48 (rows right, up, forward).  The forward/up rows drive LookRotation, which is
        /// RaceSession.HeadingOf's mapping - so bank comes straight from the vehicle update.
        /// </summary>
        void ReadCraft(OriginalMachine machine)
        {
            if (!machine.Read(0x26628, _scratch, 4)) return;
            uint pool = U32(_scratch, 0);
            if (pool == 0) return;
            if (!machine.Read(pool + SimulationState.EntityStride, _entityRecord, _entityRecord.Length)) return;
            if (U16(_entityRecord, 0) == 0) return;

            int rawX = I32(_entityRecord, 0x14);
            int rawY = I32(_entityRecord, 0x18);
            int rawZ = I32(_entityRecord, 0x1C);
            CraftPosition = new Vector3(rawX / 65536f, rawY / 65536f, rawZ / 65536f);

            var forward = new Vector3(I16(_entityRecord, 0x48 + 6 * 2), I16(_entityRecord, 0x48 + 7 * 2),
                                      I16(_entityRecord, 0x48 + 8 * 2));
            var up = new Vector3(I16(_entityRecord, 0x48 + 3 * 2), I16(_entityRecord, 0x48 + 4 * 2),
                                 I16(_entityRecord, 0x48 + 5 * 2));
            CraftRotation = forward.sqrMagnitude > 1e-6f && up.sqrMagnitude > 1e-6f
                ? Quaternion.LookRotation(forward, up)
                : Quaternion.identity;
            ReadProgress(machine, rawX, rawY, rawZ);
        }

        /// <summary>
        /// FUN_0003BD0D's progress: the craft's 0x21F87 distance from its follower's cell origin
        /// plus the cell's cumulative distance (+0x24, filled by FUN_0003BAF8 at track load).
        /// The follower sits at [0x33DE8] + word[entity+0x0E]; its current slot pointer is
        /// dword[follower+0xD0], the slot's cell offset word[slot+0x1E], and cells are relative
        /// to the .TRD load at [0x33D40] (the 0x3bd1f instruction between 0x36e57 and 0x3bd25
        /// is MOV EDI,[EDI+0xD0], followed by MOVZX EDI,[EDI+0x1E] + base).
        /// </summary>
        void ReadProgress(OriginalMachine machine, int rawX, int rawY, int rawZ)
        {
            if (!EnsureBases(machine)) return;
            if (!TryReadSlot(machine, out uint slot)) return;
            if (!machine.Read(slot + 0x1E, _scratch, 2)) return;
            int cellOffset = U16(_scratch, 0);
            if (cellOffset == 0) return;
            if (!machine.Read(_trdBase + (uint)cellOffset + 0x0C, _cell, 0x20)) return;
            int dx = rawX - I32(_cell, 0x00);
            int dy = rawY - I32(_cell, 0x04);
            int dz = rawZ - I32(_cell, 0x08);
            ProgressRaw = RaceAudio.Distance(dx, dy, dz) + I32(_cell, 0x18);
        }

        /// <summary>
        /// FUN_00035372, the kind-0 wait's pair: the preview craft's current cell's 8-byte name.
        /// The entity's follower record is <c>[0x33DE8] + word[entity+0x0E]</c> and its current
        /// slot pointer <c>dword[follower+0xD0]</c>; the slot's box offset <c>word[slot+0x02]</c>
        /// indexes the `.TRC` load at <c>[0x33D44]</c>, whose box carries a name flag at
        /// <c>+0x18</c> (0 = no name: the routine answers a null pointer) and the eight name bytes
        /// at <c>+0x1A</c>, which the dispatcher compares as the two dwords [0x57F0A..0x57F29].
        /// False when a link or the flag is missing.
        /// </summary>
        public bool TryReadBoxName(out uint first, out uint second)
        {
            first = second = 0;
            OriginalMachine machine = _machine;
            if (machine == null) return false;
            if (!EnsureBases(machine)) return false;
            if (!TryReadSlot(machine, out uint slot)) return false;
            if (!machine.Read(slot + 0x02, _scratch, 2)) return false;
            int boxOffset = U16(_scratch, 0);
            if (boxOffset == 0) return false;
            if (!machine.Read(_trcBase + (uint)boxOffset + 0x18, _boxName, _boxName.Length)) return false;
            if (U16(_boxName, 0) == 0) return false;
            first = U32(_boxName, 2);
            second = U32(_boxName, 6);
            return true;
        }

        bool EnsureBases(OriginalMachine machine)
        {
            if (_basesRead) return true;
            if (!machine.Read(0x33D40, _scratch, 4)) return false;
            _trdBase = U32(_scratch, 0);
            if (!machine.Read(0x33D44, _scratch, 4)) return false;
            _trcBase = U32(_scratch, 0);
            if (!machine.Read(0x33DE8, _scratch, 4)) return false;
            _followerBase = U32(_scratch, 0);
            _basesRead = _trdBase != 0 && _trcBase != 0 && _followerBase != 0;
            return _basesRead;
        }

        /// <summary>The craft's current slot pointer: <c>dword[follower+0xD0]</c> (FUN_00036E57).</summary>
        bool TryReadSlot(OriginalMachine machine, out uint slot)
        {
            slot = 0;
            int followerOffset = U16(_entityRecord, 0x0E);
            if (followerOffset == 0) return false;
            if (!machine.Read(_followerBase + (uint)followerOffset + 0xD0, _scratch, 4)) return false;
            slot = U32(_scratch, 0);
            return slot != 0;
        }

        static ushort U16(byte[] b, int o) => (ushort)(b[o] | (b[o + 1] << 8));
        static int I16(byte[] b, int o) => (short)U16(b, o);
        static uint U32(byte[] b, int o) =>
            (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
        static int I32(byte[] b, int o) => (int)U32(b, o);

        public void SetVisible(bool visible)
        {
            _visible = visible;
            if (_camera != null) _camera.enabled = visible;
            if (_root != null) _root.SetActive(visible);
            if (_shadow != null) _shadow.SetVisible(visible);
            if (visible)
            {
                if (_sky != null)
                {
                    if (_previousSky == null) _previousSky = RenderSettings.skybox;
                    RenderSettings.skybox = _sky;
                }
                ApplyAmbient();
            }
            else
            {
                if (_previousSky != null && RenderSettings.skybox == _sky)
                {
                    RenderSettings.skybox = _previousSky;
                    _previousSky = null;
                }
                RestoreAmbient();
            }
        }

        public void Teardown()
        {
            Ready = false;
            _visible = false;
            if (_root != null) Discard(_root);
            _root = null;
            _craft = null;
            _track = null;
            _reflection = null;
            _sun = null;
            _fill = null;
            if (_camera != null) Discard(_camera.gameObject);
            _camera = null;
            if (_texture != null) Discard(_texture);
            _texture = null;
            if (_previousSky != null && RenderSettings.skybox == _sky) RenderSettings.skybox = _previousSky;
            _previousSky = null;
            RestoreAmbient();
            if (_sky != null) Discard(_sky);
            _sky = null;
            if (_skyPalette != null) Discard(_skyPalette);
            _skyPalette = null;
            if (_panelGlobalSet)
            {
                Shader.SetGlobalTexture("_SlipPanelData", _previousPanel);
                Shader.SetGlobalFloat("_SlipPanelWidth", _previousPanelWidth);
                Shader.SetGlobalFloat("_SlipFogActive", 0f);
                _panelGlobalSet = false;
            }
            if (_panelTexture != null) Discard(_panelTexture);
            _panelTexture = null;
            if (_shadow != null) _shadow.Destroy();
            _shadow = null;
            _trackModel = null;
            _machine = null;
            _cameras = null;
            Graph = null;
        }

        void OnDestroy() => Teardown();

        void UpdateCamera()
        {
            if (_camera == null || _cameras == null) return;

            CameraStation station;
            StationFromMachine = TryMachineStation(out station);
            if (!StationFromMachine)
            {
                station = _cameras.Nearest(
                    Mathf.RoundToInt(CraftPosition.x * 65536f),
                    Mathf.RoundToInt(CraftPosition.y * 65536f),
                    Mathf.RoundToInt(CraftPosition.z * 65536f));
            }
            StationIndex = station.Index;
            Vector3 stationPosition = new Vector3(station.X, station.Y, station.Z);
            _camera.transform.position = stationPosition;
            _camera.transform.rotation = RaceCamera.FinishedBasis(CraftPosition - stationPosition);
        }

        /// <summary>
        /// The station FUN_00045196 chose on the last preview frame, from [0x430F4] (an address into
        /// the 0x42E1C .CAM array).  The preview's frame loop calls FUN_00044654(1) -> 0x45196
        /// (0x57CB1), so the cell test, line-of-sight test and the [0x430EC]/[0x430F0]/[0x45340]
        /// hysteresis are the machine's own.  False when the machine is not running or the pointer
        /// is not a station (the preview boot before the first TV frame leaves it -1).
        /// </summary>
        bool TryMachineStation(out CameraStation station)
        {
            station = default;
            if (_machine == null) return false;
            if (!_machine.Read((uint)RaceCamera.TvStationAddress, _scratch, 4)) return false;
            int pointer = _scratch[0] | (_scratch[1] << 8) | (_scratch[2] << 16) | (_scratch[3] << 24);
            int index = RaceCamera.StationIndexFromPointer(pointer);
            if (index < 0 || index >= _cameras.Stations.Count) return false;
            station = _cameras.Stations[index];
            return true;
        }

        /// <summary>
        /// The off-screen 3D target at <see cref="RenderScale"/> pixels per original pixel:
        /// 800 px high, its width following the display aspect in Wide or fixed to 4:3 when the
        /// configuration selects 4:3 (the same policy as RaceResolutionRenderer).
        /// </summary>
        public static Vector2Int RenderTargetSize(int aspectRatio, int screenWidth, int screenHeight) =>
            RaceResolutionRenderer.TextureSize(TrackPreview.ScreenHeight * RenderScale,
                                               screenWidth, screenHeight, aspectRatio);

        /// <summary>Rebuilds the target when the screen size or Aspect Ratio setting changed.</summary>
        public bool RefreshRenderTarget()
        {
            if (_camera == null) return false;
            bool wasEnabled = _camera.enabled;
            int oldWidth = _texture != null ? _texture.width : 0;
            int oldHeight = _texture != null ? _texture.height : 0;
            EnsureCamera();
            _camera.enabled = wasEnabled;
            return _texture != null && (_texture.width != oldWidth || _texture.height != oldHeight);
        }

        void EnsureCamera()
        {
            int aspect = ConfigurationSettings.EnsureLoaded().aspectRatio;
            int screenWidth = Screen.width > 0 ? Screen.width : 16;
            int screenHeight = Screen.height > 0 ? Screen.height : 9;
            Vector2Int size = RenderTargetSize(aspect, screenWidth, screenHeight);
            int width = size.x, height = size.y;
            if (_texture == null || _texture.width != width || _texture.height != height)
            {
                if (_texture != null) Discard(_texture);
                _texture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
                {
                    name = "track preview",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    antiAliasing = Mathf.Max(1, QualitySettings.antiAliasing),
                };
            }

            if (_camera == null)
            {
                var go = new GameObject("Track preview camera");
                go.transform.SetParent(null, false);
                _camera = go.AddComponent<Camera>();
                _camera.clearFlags = CameraClearFlags.SolidColor;
                _camera.backgroundColor = Color.black;
                _camera.allowHDR = false;
                _camera.allowMSAA = true;
                _camera.useOcclusionCulling = false;
                _camera.nearClipPlane = Near;
                _camera.farClipPlane = Far;
                _camera.fieldOfView = Mathf.Rad2Deg * 2f * Mathf.Atan(100f / FocalPixels);
                _camera.cullingMask = ~0;
            }

            _camera.enabled = true;
            _camera.targetTexture = _texture;
        }

        bool BuildCraft(string lower, out ContentProblem problem)
        {
            problem = null;
            var root = new GameObject("Craft");
            root.transform.SetParent(_root.transform, false);
            root.transform.localScale = Vector3.one * RaceSession.CraftScale;

            var assembly = new GameObject("Assembly");
            assembly.transform.SetParent(root.transform, false);
            assembly.transform.localRotation = Quaternion.identity;

            ContentPreview.EnsureStarted(null);
            var hydrator = assembly.AddComponent<ShipAssemblyHydrator>();
            hydrator.Configure(TrackPreview.CraftModelId, TrackPreview.CraftMaterialId, lower + ".pal");
            hydrator.LoadContentAsync().GetAwaiter().GetResult();
            if (hydrator.Assembly == null || hydrator.MeshCount == 0)
            {
                problem = hydrator.LastProblem ?? new ContentProblem(ContentError.NotFound,
                    "the craft " + TrackPreview.CraftModelId + " did not hydrate");
                Problem = problem.Message;
                return false;
            }

            _craft = root.transform;
            CentreOnBounds(_craft);
            // The same bank-2 silhouette the race draws under each car (CraftShadow): rotated with
            // the craft and laid on the road panel under it.
            _shadow = CraftShadow.Attach(TrackPreview.CraftModelId, null);
            return true;
        }

        static void CentreOnBounds(Transform root)
        {
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return;
            var bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
            Vector3 localCentre = root.InverseTransformPoint(bounds.center);
            localCentre.y = 0f;
            for (int i = 0; i < root.childCount; i++) root.GetChild(i).localPosition -= localCentre;
        }

        /// <summary>
        /// The track materials carry _UsePanelData: every panel's visibility comes from the global
        /// _SlipPanelData texture RaceAtmosphere fills during a race.  The preview has no RaceSession
        /// to drive that atmosphere, so it publishes an all-visible panel table itself - otherwise
        /// the track's panels sample the missing texture and are discarded.
        /// </summary>
        void BuildPanelData()
        {
            int count = _track != null && _track.Built != null && _track.Built.PanelInstances != null
                ? _track.Built.PanelInstances.Count : 0;
            int width = Mathf.NextPowerOfTwo(Mathf.Max(1, count));
            var colors = new Color[width];
            // .b/.a = -1 means no refuel-slot shade override (PaletteLit treats >= 0 as the override)
            for (int i = 0; i < width; i++)
                colors[i] = i < count ? new Color(0f, 1f, -1f, -1f) : new Color(0f, 0f, -1f, -1f);
            _panelTexture = new Texture2D(width, 1, TextureFormat.RGBAFloat, false, true)
            {
                name = "Track preview panel data",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            _panelTexture.SetPixelData(colors, 0);
            _panelTexture.Apply(false, false);

            _previousPanel = Shader.GetGlobalTexture("_SlipPanelData");
            _previousPanelWidth = Shader.GetGlobalFloat("_SlipPanelWidth");
            Shader.SetGlobalTexture("_SlipPanelData", _panelTexture);
            Shader.SetGlobalFloat("_SlipPanelWidth", Mathf.Max(1, width));
            Shader.SetGlobalFloat("_SlipFogActive", 0f);
            _panelGlobalSet = true;
        }

        void BuildLight()
        {
            // The race scene's two directional lights (20_Race's Sun and Fill), so the preview's
            // track and craft are shaded the same as the race track.
            _sun = CreateLight("Track preview sun",
                new Quaternion(0.38791165f, -0.27470842f, 0.12230807f, 0.8712638f),
                Color.white, 1.25f);
            _fill = CreateLight("Track preview fill",
                new Quaternion(-0.056018703f, 0.9430295f, 0.20906462f, 0.25268403f),
                new Color(0.7f, 0.8f, 1f, 1f), 0.35f);
        }

        Light CreateLight(string name, Quaternion rotation, Color color, float intensity)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root.transform, false);
            go.transform.rotation = rotation;
            Light light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = color;
            light.intensity = intensity;
            light.shadows = LightShadows.None;
            return light;
        }

        void ApplyAmbient()
        {
            if (_ambientSet) return;
            _ambientSet = true;
            _previousAmbientMode = RenderSettings.ambientMode;
            _previousAmbientSky = RenderSettings.ambientSkyColor;
            _previousAmbientEquator = RenderSettings.ambientEquatorColor;
            _previousAmbientGround = RenderSettings.ambientGroundColor;
            _previousAmbientIntensity = RenderSettings.ambientIntensity;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.36f, 0.42f, 0.52f, 1f);
            RenderSettings.ambientEquatorColor = new Color(0.26f, 0.28f, 0.3f, 1f);
            RenderSettings.ambientGroundColor = new Color(0.14f, 0.13f, 0.12f, 1f);
            RenderSettings.ambientIntensity = 1f;
        }

        void RestoreAmbient()
        {
            if (!_ambientSet) return;
            _ambientSet = false;
            RenderSettings.ambientMode = _previousAmbientMode;
            RenderSettings.ambientSkyColor = _previousAmbientSky;
            RenderSettings.ambientEquatorColor = _previousAmbientEquator;
            RenderSettings.ambientGroundColor = _previousAmbientGround;
            RenderSettings.ambientIntensity = _previousAmbientIntensity;
        }

        void BuildSky(int trackId, PaletteFile palette)
        {
            SkyRamp ramp = SkyRamp.ForTrack(ContentRequirements.TrackName(trackId));
            if (ramp == null || palette == null) return;
            Shader shader = Shader.Find("Slipstream/PaletteSky");
            if (shader == null) return;

            _skyPalette = ShpMeshBuilder.PaletteTexture(palette, "Track preview sky");
            _sky = new Material(shader) { name = "Track preview sky " + ramp.Track };
            _sky.SetTexture("_Palette", _skyPalette);
            _sky.SetFloat("_TopIndex", ramp.TopIndex);
            _sky.SetFloat("_BaseIndex", ramp.BaseIndex);
            _sky.SetFloat("_Levels", ramp.Levels);
            _sky.SetFloat("_Compression", ramp.Compression);
            _sky.SetFloat("_GroundIndex", ramp.GroundIndex);
            if (_camera != null) _camera.clearFlags = CameraClearFlags.Skybox;
        }

        static void Discard(Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) Destroy(value);
            else DestroyImmediate(value);
        }
    }
}
