// The moving track doors (docs/formats/doors.md): the original finds them as flag-bit-0x20 panels of
// a group's box (`FUN_0003C324`), creates one scene object per door (`FUN_0003C75C`/`FUN_0003C813`)
// and moves the object with callback `FUN_0003BF86`:
//
//   * state +0x04 is 0 or -1.  When it is 0 the door moves along record +0x5E..62 (the stored axis)
//     towards StopA (+0x24); when it is -1 it moves along the negated axis towards Start (+0x30).
//   * every frame the step is `speed * deltaScale >> 14` applied to the 2.14 axis; when the predicted
//     position crosses the target the door clamps to the target, toggles state, resets speed to
//     0x37DC and copies +0x40 to +0x44 (the audit counter the sound/output side reads).
//
// The original machine executes all of that.  So in the race's *original* source this component reads
// the door table at 0x339A4/0x339A6, the scene-object pool at [0x26628] and each object's live
// position (+0x14/+0x18/+0x1C) every LateUpdate and only presents it.  When no machine is running
// (a trace or a test) it falls back to the same transcribed step over the content table.
//
//   * `FUN_0003C813` builds the draw template from the record's half extents: when +0x60 (motionY)
//     is zero the extents are swapped, and both are quantized to 1/64 world units
//     ((value >> 6) << 6).  The quad is those extents around the scene object's position.
//   * `FUN_0003C22A` sets the door's clip plane from record +0x18 (PointC) and the negated stored
//     axis (+0x5E..62) before drawing; vertices on the PointC side the motion does not enter are
//     removed (`0x21DC8` -> `0x199B8`, bit 0x2000).  For TOKYO this cuts the panel at the tunnel
//     ceiling so it never pokes through the roof when seen from an angle.
//   * The door is attached to two sector-list nodes (`FUN_00036E57`): the source slot's node uses
//     wrapper `FUN_0003C2EA`, which negates the node matrix's row0/row2 x/z entries (a 180-degree
//     Y flip: local X and Z reversed) before calling `FUN_0003C22A`, then restores it; the
//     neighbour slot's node calls `FUN_0003C22A` unflipped.  The quad is symmetric so the corners
//     are unchanged, but its U direction is mirrored on the source side.  The renderer picks that
//     flip from the camera's side of the panel plane.
//
// The panel's picture is the DOORS material's texture through the track's .PAL, drawn on the quad
// the template defines: local vertices (±halfW, ±halfH, 0), normal (0,0,-1), UVs
// (0,0)(1,0)(1,1)(0,1) in the original's top-down V convention (flipped for Unity below).
// Door panels are skipped by TrackMeshBuilder.IsDrawn (their `flags & 0x05 != 0`), so this component
// owns their whole presentation; it fills the panel-data shader channel with the always-visible
// setting because the original draws the door object unconditionally and the source box stays in
// the same slot the player is in.
// The clip plane is a world-space plane in the material property block: the shader keeps
// dot(worldPos, normal) + w >= 0, matching the original's negative-side bit 0x2000 clipping.
using System;
using System.Collections.Generic;
using Slipstream.Content;
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.Rendering;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Race doors")]
    [DefaultExecutionOrder(100)]
    public sealed class RaceDoors : MonoBehaviour
    {
        /// <summary>`[0x339A4]`: the number of live door records (0..8).</summary>
        public const uint DoorCountAddress = 0x339A4;
        /// <summary>`[0x339A6]`: the first 0x64-byte door record.</summary>
        public const uint DoorTableAddress = 0x339A6;
        /// <summary>`[0x26628]`: the scene-object pool base pointer; `[0x26632]`: its slot count.</summary>
        public const uint PoolPointerAddress = 0x26628;
        public const uint PoolCountAddress = 0x26632;
        /// <summary>The scene object's handle starts at door record +0x08 (a byte offset into the pool).</summary>
        public const int ObjectHandleOffset = 0x08;
        /// <summary>The scene object's live position in the 0xAE-byte pool record.</summary>
        public const int ObjectPositionOffset = 0x14;
        /// <summary>Read position plus the 9-word matrix at +0x48 (0x34 bytes past the position).</summary>
        public const int ObjectReadBytes = 0x4C;
        public const int ObjectMatrixInRead = 0x34;
        public const int ObjectStride = 0xAE;
        /// <summary>The initial / reset speed in the door record (+0x00).</summary>
        public const int BaseSpeed = 0x37DC;
        /// <summary>The world coordinate scale used by the track and all its props.</summary>
        public const float PositionScale = 1f / 65536f;
        public const string DoorMaterialName = "DOORS";

        [SerializeField] RaceSession session;
        [SerializeField] TrackMeshHydrator trackObject;

        struct RawPoint
        {
            public int X, Y, Z;
        }

        struct DoorMotion
        {
            public int X, Y, Z;
            public int State;
            public int Speed;
        }

        readonly List<MeshRenderer> _slots = new List<MeshRenderer>();
        readonly RawPoint[] _positions = new RawPoint[TrackDoorTable.MaxDoors];
        readonly bool[] _liveObject = new bool[TrackDoorTable.MaxDoors];
        readonly int[] _liveBasis = new int[TrackDoorTable.MaxDoors * 9];
        readonly byte[] _viewPosition = new byte[12];
        bool _hasGuestView;
        DoorMotion[] _motion = new DoorMotion[0];
        byte[] _records;
        readonly byte[] _objectRead = new byte[ObjectReadBytes];
        MaterialPropertyBlock _block;

        TrackDoorTable _doors;
        TrackMeshResult _builtResult;
        Material _doorMaterial;
        Texture2D _doorTexture;
        Mesh _quadMesh;
        int _fallbackSerial = -1;
        bool _ready;
        bool _materialFailed;

        public RaceSession Session
        {
            get => session;
            set => session = value;
        }

        public TrackMeshHydrator TrackObject
        {
            get => trackObject;
            set => trackObject = value;
        }

        /// <summary>The content table the current track loaded, or null.</summary>
        public TrackDoorTable Doors => _doors;
        public bool Ready => _ready;
        public int DoorCount => _doors != null ? _doors.Doors.Count : 0;
        public int VisibleCount
        {
            get
            {
                int n = 0;
                foreach (var slot in _slots)
                    if (slot != null && slot.enabled) n++;
                return n;
            }
        }

        /// <summary>The renderer of door <paramref name="index"/>, or null.</summary>
        public MeshRenderer RendererOf(int index) =>
            index >= 0 && index < _slots.Count ? _slots[index] : null;

        public void Configure(RaceSession race, TrackMeshHydrator track)
        {
            if (session != race || trackObject != track)
            {
                ClearBuilt();
                _ready = false;
            }
            session = race;
            trackObject = track;
            ResetFallback();
            _fallbackSerial = -1;
        }

        void OnDestroy()
        {
            ClearBuilt();
        }

        void LateUpdate()
        {
            if (session == null) session = FindFirstObjectByType<RaceSession>();
            if (trackObject == null)
                trackObject = FindFirstObjectByType<TrackMeshHydrator>(FindObjectsInactive.Include);
            if (session == null || trackObject == null || session.State == null)
            {
                HideAll();
                return;
            }

            if (!_ready || !SameTrack(trackObject))
            {
                if (!TryBuild()) { HideAll(); return; }
            }
            if (_doors == null || _doors.Doors.Count == 0 || _materialFailed)
            {
                HideAll();
                return;
            }

            bool guest = session.Machine != null;
            int count;
            if (guest)
            {
                count = ReadGuestPositions();
            }
            else
            {
                count = StepFallback();
            }
            if (count <= 0)
            {
                HideAll();
                return;
            }
            if (count > _doors.Doors.Count) count = _doors.Doors.Count;
            if (count > _positions.Length) count = _positions.Length;

            Vector3 viewWorld;
            if (guest && _hasGuestView)
                viewWorld = new Vector3(I32(_viewPosition, 0) * PositionScale,
                                        I32(_viewPosition, 4) * PositionScale,
                                        I32(_viewPosition, 8) * PositionScale);
            else
            {
                Camera camera = Camera.main;
                viewWorld = camera != null ? camera.transform.position : session.PresentedWorld;
            }

            for (int i = 0; i < count; i++)
            {
                TrackDoor door = _doors.Doors[i];
                var renderer = SlotFor(i);
                if (renderer == null)
                {
                    if (_materialFailed) continue;
                    renderer = CreateSlot(i);
                }
                if (renderer == null) continue;

                RawPoint p = _positions[i];
                Transform t = renderer.transform;
                t.position = new Vector3(p.X * PositionScale, p.Y * PositionScale, p.Z * PositionScale);

                bool sourceSide = IsOnSourceSide(door, viewWorld);
                Quaternion rotation;
                Vector3 scale;
                Vector4 clip;
                if (guest && _records != null && (i + 1) * TrackDoorTable.RecordBytes <= _records.Length)
                {
                    int record = i * TrackDoorTable.RecordBytes;
                    if (_liveObject[i])
                        rotation = RotationOfBasis(_liveBasis, i * 9, sourceSide);
                    else
                        rotation = RotationOfRecord(_records, record, sourceSide);
                    int halfWidth = I32(_records, record + 0x3C);
                    int halfHeight = I32(_records, record + 0x48);
                    int motionX = I16(_records, record + 0x5E);
                    int motionY = I16(_records, record + 0x60);
                    int motionZ = I16(_records, record + 0x62);
                    scale = ScaleOf(halfWidth, halfHeight, motionY);
                    clip = ClipPlaneOf(I32(_records, record + 0x18), I32(_records, record + 0x1C),
                                       I32(_records, record + 0x20), motionX, motionY, motionZ);
                }
                else
                {
                    rotation = RotationOf(door, sourceSide);
                    scale = ScaleOf(door);
                    clip = ClipPlaneOf(door);
                }

                t.rotation = rotation;
                t.localScale = scale;
                renderer.sharedMaterial = _doorMaterial;
                if (_block == null) _block = new MaterialPropertyBlock();
                _block.Clear();
                _block.SetFloat("_SlipClipActive", 1f);
                _block.SetVector("_SlipClipPlane", clip);
                renderer.SetPropertyBlock(_block);
                renderer.enabled = true;
            }
            for (int i = count; i < _slots.Count; i++)
                if (_slots[i] != null) _slots[i].enabled = false;
        }

        bool SameTrack(TrackMeshHydrator track) =>
            track != null && _ready && _doors == track.Doors && _builtResult == track.Built;

        void HideAll()
        {
            for (int i = 0; i < _slots.Count; i++)
                if (_slots[i] != null) _slots[i].enabled = false;
        }

        void ClearBuilt()
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                MeshRenderer slot = _slots[i];
                if (slot != null) DestroyAsset(slot.gameObject);
            }
            _slots.Clear();
            DestroyAsset(_doorMaterial);
            DestroyAsset(_doorTexture);
            DestroyAsset(_quadMesh);
            _doorMaterial = null;
            _doorTexture = null;
            _quadMesh = null;
            _builtResult = null;
            _doors = null;
            _materialFailed = false;
            _ready = false;
        }

        void ResetFallback()
        {
            int count = _doors != null ? _doors.Doors.Count : 0;
            _motion = new DoorMotion[count];
            for (int i = 0; i < count; i++)
            {
                TrackDoor door = _doors.Doors[i];
                _motion[i] = new DoorMotion
                {
                    X = door.Start.RawX,
                    Y = door.Start.RawY,
                    Z = door.Start.RawZ,
                    State = -1,
                    Speed = BaseSpeed,
                };
            }
        }

        bool TryBuild()
        {
            if (!ContentRuntime.Ready || ContentRuntime.Store == null) return false;
            TrackMeshHydrator track = trackObject;
            if (track == null || track.Built == null || track.Doors == null || track.Materials == null ||
                track.Palette == null)
                return false;

            if (_doors == track.Doors && _builtResult == track.Built && _ready)
            {
                return true;
            }

            ClearBuilt();
            _doors = track.Doors;
            _builtResult = track.Built;
            ResetFallback();
            _fallbackSerial = -1;
            _ready = true;

            if (_doors.Doors.Count == 0) return true;

            _doorMaterial = BuildDoorMaterial(track);
            if (_doorMaterial == null)
            {
                _materialFailed = true;
                return true;
            }
            _quadMesh = BuildUnitQuad();
            return true;
        }

        Material BuildDoorMaterial(TrackMeshHydrator track)
        {
            MaterialRecord? record = track.Materials.Find(DoorMaterialName);
            if (!record.HasValue)
            {
                Debug.LogWarning("RaceDoors: " + track.name + " has no DOORS material record", this);
                return null;
            }
            string textureName = record.Value.TextureName;
            if (string.IsNullOrEmpty(textureName))
            {
                Debug.LogWarning("RaceDoors: DOORS material in " + track.name + " names no texture", this);
                return null;
            }
            ContentId? resolved = TextureFamily.Resolve(ContentRuntime.Store.Registry, textureName,
                                                        TransparentMember);
            if (!resolved.HasValue)
            {
                Debug.LogWarning("RaceDoors: cannot resolve DOORS texture '" + textureName + "' in " +
                                 track.name, this);
                return null;
            }

            _doorTexture = TrackMaterialBuilder.LoadTexture(resolved.Value.Value, ReadTextureBytes,
                                                            track.Palette, track.name);
            if (_doorTexture == null)
            {
                Debug.LogWarning("RaceDoors: cannot load DOORS texture '" + resolved.Value.Value + "' on " +
                                 track.name, this);
                return null;
            }

            Shader shader = Shader.Find("Slipstream/PaletteTexturedLit");
            if (shader == null)
            {
                Debug.LogError("RaceDoors: the Slipstream/PaletteTexturedLit shader is missing", this);
                return null;
            }
            var material = new Material(shader) { name = track.name + " DOORS" };
            material.SetTexture("_MainTex", _doorTexture);
            material.mainTextureScale = Vector2.one;
            material.SetFloat("_LayerDepthBias", 0f);
            material.SetFloat("_UsePanelData", 0f);
            material.SetFloat("_Cull", 0f);
            material.SetFloat("_RecessInMeshUnits", 0f);
            return material;
        }

        static Mesh BuildUnitQuad()
        {
            var mesh = new Mesh { name = "Door quad" };
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, 0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(-0.5f, -0.5f, 0f),
            };
            mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            mesh.uv = new[]
            {
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f), new Vector2(0f, 0f),
            };
            // PaletteTexturedLit reads the paint/recess depth channels from TEXCOORD1/2; leaving
            // them absent lets the old vertex data leak into the door's SV_Depth and pushes it
            // behind walls.  Zero paint (no paint-order lean) and zero recess.
            mesh.uv2 = new Vector2[4];
            mesh.uv3 = new Vector2[4];
            mesh.colors32 = new[]
            {
                new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255),
                new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255),
            };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            return mesh;
        }

        MeshRenderer SlotFor(int index) => index >= 0 && index < _slots.Count ? _slots[index] : null;

        MeshRenderer CreateSlot(int index)
        {
            while (_slots.Count <= index)
            {
                int at = _slots.Count;
                var go = new GameObject("Door " + at);
                go.transform.SetParent(transform, false);
                go.layer = gameObject.layer;
                var filter = go.AddComponent<MeshFilter>();
                filter.sharedMesh = _quadMesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = _doorMaterial;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.enabled = false;
                _slots.Add(renderer);
            }
            return _slots[index];
        }

        /// <summary>Reads the original's live door table and scene-object positions.</summary>
        int ReadGuestPositions()
        {
            OriginalMachine machine = session.Machine;
            if (machine == null) return -1;

            byte[] countBytes = machine.Read(DoorCountAddress, 2);
            if (countBytes == null) return 0;
            int count = countBytes[0] | (countBytes[1] << 8);
            if (count <= 0 || count > TrackDoorTable.MaxDoors) return 0;

            int bytes = count * TrackDoorTable.RecordBytes;
            if (_records == null || _records.Length < bytes)
                _records = new byte[TrackDoorTable.MaxDoors * TrackDoorTable.RecordBytes];
            if (!machine.Read(DoorTableAddress, _records, bytes)) return 0;

            byte[] pointer = machine.Read(PoolPointerAddress, 4);
            byte[] poolCountBytes = machine.Read(PoolCountAddress, 2);
            int poolBase = pointer != null ? I32(pointer, 0) : 0;
            int poolCount = poolCountBytes != null ? (poolCountBytes[0] | (poolCountBytes[1] << 8)) : 0;
            if (poolCount < 0 || poolCount > 4096) poolCount = 0;

            // Root scene object 0 is the camera; its position selects the source/neighbour sector
            // whose draw callback (0x3c2ea flipped vs 0x3c22a normal) the original would run.
            _hasGuestView = poolBase != 0 && poolCount > 0 &&
                machine.Read((uint)(poolBase + ObjectPositionOffset), _viewPosition, 12);

            for (int i = 0; i < count; i++)
            {
                int record = i * TrackDoorTable.RecordBytes;
                int handle = _records[record + ObjectHandleOffset] |
                             (_records[record + ObjectHandleOffset + 1] << 8);
                bool read = false;
                _liveObject[i] = false;
                if (poolBase != 0 && handle >= 0 &&
                    (long)handle + ObjectPositionOffset + ObjectReadBytes <=
                    (long)poolCount * ObjectStride)
                {
                    if (machine.Read((uint)(poolBase + handle + ObjectPositionOffset), _objectRead,
                                     ObjectReadBytes))
                    {
                        _positions[i] = new RawPoint
                        {
                            X = I32(_objectRead, 0),
                            Y = I32(_objectRead, 4),
                            Z = I32(_objectRead, 8),
                        };
                        for (int k = 0; k < 9; k++)
                            _liveBasis[i * 9 + k] = I16(_objectRead, ObjectMatrixInRead + k * 2);
                        _liveObject[i] = true;
                        read = true;
                    }
                }
                if (!read)
                {
                    _positions[i] = new RawPoint
                    {
                        X = I32(_records, record + 0x30),
                        Y = I32(_records, record + 0x34),
                        Z = I32(_records, record + 0x38),
                    };
                }
            }
            return count;
        }

        int StepFallback()
        {
            if (_doors == null) return 0;
            int count = _doors.Doors.Count;
            if (_motion.Length != count) ResetFallback();
            if (_fallbackSerial != session.FrameSerial)
            {
                _fallbackSerial = session.FrameSerial;
                uint deltaScale = session.State != null ? session.State.DeltaScale : 0u;
                for (int i = 0; i < count; i++)
                {
                    TrackDoor door = _doors.Doors[i];
                    DoorMotion m = _motion[i];
                    StepMotion(ref m.X, ref m.Y, ref m.Z, ref m.State, ref m.Speed, door, deltaScale);
                    _motion[i] = m;
                }
            }
            for (int i = 0; i < count && i < _positions.Length; i++)
            {
                DoorMotion m = _motion[i];
                _positions[i] = new RawPoint { X = m.X, Y = m.Y, Z = m.Z };
            }
            return count;
        }

        /// <summary>The door draw orientation on its source side (with FUN_0003C2EA's 180-degree Y flip).</summary>
        public static Quaternion RotationOf(TrackDoor door) => RotationOf(door, true);

        /// <summary>
        /// The draw orientation for the side the view is on.  The original attaches the same panel
        /// to two sector lists: the source slot's node uses the flipping wrapper FUN_0003C2EA,
        /// while the neighbour slot's node calls FUN_0003C22A directly.  The two orientations
        /// differ by a 180-degree Y rotation (mirrored U), while the corner set is unchanged.
        /// </summary>
        public static Quaternion RotationOf(TrackDoor door, bool sourceSide)
        {
            if (door == null || door.Basis == null || door.Basis.Length < 9) return Quaternion.identity;
            return RotationOfBasis(door.Basis, 0, sourceSide);
        }

        /// <summary>
        /// True when <paramref name="viewWorld"/> is on the same side of the panel plane as the
        /// door's source slot origin (the source node is the flipped FUN_0003C2EA draw).
        /// </summary>
        public static bool IsOnSourceSide(TrackDoor door, Vector3 viewWorld)
        {
            if (door == null || door.Basis == null || door.Basis.Length < 9) return true;
            var normal = new Vector3(door.Basis[6], door.Basis[7], door.Basis[8]);
            if (normal.sqrMagnitude < 1e-8f) return true;
            normal.Normalize();
            var center = new Vector3(door.Center.RawX * PositionScale, door.Center.RawY * PositionScale,
                                     door.Center.RawZ * PositionScale);
            var source = new Vector3(door.SourceOrigin.RawX * PositionScale,
                                     door.SourceOrigin.RawY * PositionScale,
                                     door.SourceOrigin.RawZ * PositionScale);
            float sourceDot = Vector3.Dot(source - center, normal);
            if (Mathf.Abs(sourceDot) < 1e-6f) return true;
            return Vector3.Dot(viewWorld - center, normal) * sourceDot >= 0f;
        }

        static Quaternion RotationOfRecord(byte[] records, int record, bool sourceSide) =>
            RotationOfBasis(records, record + 0x4C, sourceSide);

        static Quaternion RotationOfBasis(int[] basis, int offset, bool sourceSide)
        {
            // FUN_0003C2EA draws the source-side node with the matrix's row0/row2 x/z entries
            // negated (a 180-degree Y flip) and restores them afterwards; the neighbour node calls
            // FUN_0003C22A with the matrix as-is.
            float sign = sourceSide ? -1f : 1f;
            var forward = new Vector3(sign * basis[offset + 6], sign * basis[offset + 7],
                                      sign * basis[offset + 8]);
            var up = new Vector3(basis[offset + 3], basis[offset + 4], basis[offset + 5]);
            if (forward.sqrMagnitude < 1e-8f || up.sqrMagnitude < 1e-8f) return Quaternion.identity;
            return Quaternion.LookRotation(forward.normalized, up.normalized);
        }

        static Quaternion RotationOfBasis(byte[] bytes, int offset, bool sourceSide)
        {
            float sign = sourceSide ? -1f : 1f;
            var forward = new Vector3(sign * I16(bytes, offset + 12), sign * I16(bytes, offset + 14),
                                      sign * I16(bytes, offset + 16));
            var up = new Vector3(I16(bytes, offset + 6), I16(bytes, offset + 8),
                                 I16(bytes, offset + 10));
            if (forward.sqrMagnitude < 1e-8f || up.sqrMagnitude < 1e-8f) return Quaternion.identity;
            return Quaternion.LookRotation(forward.normalized, up.normalized);
        }

        /// <summary>
        /// The unit quad's scale for the template extents that `FUN_0003C813` builds from the
        /// record's half extents: swap when motionY (+0x60) is zero, then quantize to 1/64.
        /// </summary>
        public static Vector3 ScaleOf(TrackDoor door) =>
            door == null ? Vector3.one : ScaleOf(door.HalfWidth, door.HalfHeight, door.MotionY);

        /// <summary>The template quad's scale from record +0x3C/+0x48/+0x60.</summary>
        public static Vector3 ScaleOf(int halfWidth, int halfHeight, int motionY)
        {
            int x = halfWidth, y = halfHeight;
            if (motionY == 0)
            {
                int swap = x;
                x = y;
                y = swap;
            }
            x = (x >> 6) << 6;
            y = (y >> 6) << 6;
            return new Vector3(x * 2f * PositionScale, y * 2f * PositionScale, 1f);
        }

        /// <summary>
        /// The draw clip plane `FUN_0003C22A` sets: through record +0x18 with normal -stored axis
        /// (+0x5E..62), stored as world `(nx, ny, nz, -dot(n, point))`.  The shader keeps
        /// `dot(worldPos, n) + w >= 0` (the side opposite the motion axis, where bit 0x2000 is clear).
        /// </summary>
        public static Vector4 ClipPlaneOf(TrackDoor door) =>
            door == null
                ? new Vector4(0f, 0f, 0f, 1f)
                : ClipPlaneOf(door.PointC.RawX, door.PointC.RawY, door.PointC.RawZ,
                              door.MotionX, door.MotionY, door.MotionZ);

        /// <summary>The draw clip plane from record PointC (+0x18) and motion axis (+0x5E..62).</summary>
        public static Vector4 ClipPlaneOf(int pointX, int pointY, int pointZ,
                                          int motionX, int motionY, int motionZ)
        {
            var normal = new Vector3(-motionX, -motionY, -motionZ);
            if (normal.sqrMagnitude < 1e-8f) return new Vector4(0f, 0f, 0f, 1f);
            normal.Normalize();
            var point = new Vector3(pointX * PositionScale, pointY * PositionScale, pointZ * PositionScale);
            return new Vector4(normal.x, normal.y, normal.z, -Vector3.Dot(normal, point));
        }

        /// <summary>
        /// One frame of `FUN_0003BF86` with the supplied delta scale (`[0x12D70]`).  The state is 0 or
        /// -1; state 0 moves along the record axis to StopA, state -1 along its negation to Start.
        /// Returns true when the door reached its stop and toggled this frame.
        /// </summary>
        public static bool StepMotion(ref int x, ref int y, ref int z, ref int state, ref int speed,
                                      TrackDoor door, uint deltaScale)
        {
            if (door == null) return false;
            int step = (int)(((long)(uint)speed * deltaScale) >> 14);
            int sign = state == 0 ? 1 : -1;
            int dx = (int)(((long)door.MotionX * sign * step) >> 14);
            int dy = (int)(((long)door.MotionY * sign * step) >> 14);
            int dz = (int)(((long)door.MotionZ * sign * step) >> 14);
            int px = x + dx, py = y + dy, pz = z + dz;

            int tx, ty, tz;
            if (state == 0)
            {
                tx = door.StopA.RawX;
                ty = door.StopA.RawY;
                tz = door.StopA.RawZ;
            }
            else
            {
                tx = door.Start.RawX;
                ty = door.Start.RawY;
                tz = door.Start.RawZ;
            }

            long dot = (long)(px - tx) * door.MotionX + (long)(py - ty) * door.MotionY +
                       (long)(pz - tz) * door.MotionZ;
            bool hit = state == 0 ? dot >= 0 : dot < 0;
            if (!hit)
            {
                x = px;
                y = py;
                z = pz;
                return false;
            }
            x = tx;
            y = ty;
            z = tz;
            state = state == 0 ? -1 : 0;
            speed = BaseSpeed;
            return true;
        }

        byte[] ReadTextureBytes(string id)
        {
            ContentId parsed;
            if (ContentRuntime.Store == null || !ContentId.TryParse(id, out parsed)) return null;
            byte[] bytes;
            ContentProblem problem;
            return ContentRuntime.Store.TryRead(parsed, out bytes, out problem) ? bytes : null;
        }

        static bool TransparentMember(ContentId id)
        {
            if (ContentRuntime.Store == null) return false;
            byte[] bytes;
            ContentProblem problem;
            if (!ContentRuntime.Store.TryRead(id, out bytes, out problem)) return false;
            var sprite = SpriteFile.Parse(bytes, id.FileName);
            return sprite.Ok && sprite.Value.TransparentIndex >= 0;
        }

        static int I32(byte[] bytes, int offset) =>
            bytes[offset] | (bytes[offset + 1] << 8) | (bytes[offset + 2] << 16) | (bytes[offset + 3] << 24);

        static int I16(byte[] bytes, int offset) =>
            (short)(bytes[offset] | (bytes[offset + 1] << 8));

        static void DestroyAsset(UnityEngine.Object asset)
        {
            if (asset == null) return;
            if (Application.isPlaying) Destroy(asset);
            else DestroyImmediate(asset);
        }
    }
}
