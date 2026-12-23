// The timer-spawned DRONE targets (docs/race-screen.md section 7.5, docs/formats/records.md).
//
// They are not bullets or effects: FUN_0004A291 (called by the race loop at 0x59011) ticks its
// timer [0x4A22C], picks a track cell ten steps along the course (FUN_00036282) and calls
// FUN_0004A306 to allocate a DRONE entity from DRONE.ART (0x4A234) - up to six at a time
// ([0x4A228] < 6, 0x4A29F..0x4A2A6), one every 10000 ms (0x4A2EE) or a retry every 1000 ms
// when no cell is found (0x4A2FA).  The entity record is:
//
//   +0x38  0x4A3B2  FUN_0004A3B2, the per-frame body (message 0x104 -> FUN_0004A4CF, the
//                   orbiting motion; message 0x202 frees it with FUN_0004F3A0(5) debris and
//                   spawns the 0x3A98-pickup at its position)
//   +0x3C  0x4A399  FUN_0004A399, the model-assembly draw (FUN_00011E2F, the car's own draw path)
//   +0x40            FUN_00011EEC, the shadow body (FUN_00026F03)
//
// The aim scan FUN_000140BF keeps the motion nodes whose word[+0x44] has bit 2; FUN_00013509
// creates the drone's node with BX = 7 (0x4A349), so a drone in the sight cone is a legitimate
// target for the cockpit lock (FUN_000522C0).  The port had no presenter for draw body 0x4A399,
// so the lock could blink on an invisible target - the report that Practice "shows the red
// marker as if there was an enemy in sight".
using System.Collections.Generic;
using Slipstream.Sim;
using UnityEngine;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Race drones")]
    [DefaultExecutionOrder(100)] // after RaceCamera, which writes the camera pose in LateUpdate
    public sealed class RaceDrones : MonoBehaviour
    {
        /// <summary>`FUN_0004A399`: the drone draws its model assembly, like a car's 0x5949A.</summary>
        public const uint DroneDrawBody = 0x4A399u;

        /// <summary>`FUN_0004A3B2`: the per-frame body of a drone record.</summary>
        public const uint DroneUpdateBody = 0x4A3B2u;

        /// <summary>`0x4A234`: the model FUN_0004A240 loads for the timer-spawned targets.</summary>
        public const string Model = "drone.art";

        /// <summary>Entity positions are 16.16 guest units; 65536 of them are one world unit.</summary>
        public const float PositionScale = 1f / 65536f;

        /// <summary>`[0x26628]`: the entity pool's base address; `[0x26632]`: its slot count.</summary>
        public const int PoolPointerAddress = 0x26628;
        public const int PoolCountAddress = 0x26632;

        /// <summary>A cap on `[0x26632]`, so a wild count word cannot ask for an unbounded read.</summary>
        public const int MaxRecords = 256;

        sealed class Drone
        {
            public GameObject Root;
            public CraftShadow Shadow;
        }

        [SerializeField] RaceSession session;

        readonly Dictionary<int, Drone> _drones = new Dictionary<int, Drone>();
        byte[] _records;
        int _recordCount;

        public RaceSession Session
        {
            get => session;
            set => session = value;
        }

        /// <summary>How many pool records the presenter looked at on the last draw.</summary>
        public int RecordCount => _recordCount;

        /// <summary>How many live drones the last draw left visible.</summary>
        public int VisibleCount
        {
            get
            {
                int n = 0;
                foreach (Drone drone in _drones.Values)
                    if (drone.Root != null && drone.Root.activeSelf) n++;
                return n;
            }
        }

        /// <summary>The GameObject a drone record is drawn with, or null when it has none yet.</summary>
        public GameObject DroneObject(int record) =>
            _drones.TryGetValue(record, out Drone drone) ? drone.Root : null;

        /// <summary>`0x4A399` is the drone's assembly draw; the car has 0x5949A and nobody else this one.</summary>
        public static bool IsDroneDraw(uint draw) => draw == DroneDrawBody;

        /// <summary>Whether a live pool record is a drone (its draw body is `0x4A399`).</summary>
        public bool IsDrone(int record) =>
            record >= 0 && record < _recordCount && Live(record) && IsDroneDraw(DrawBody(record));

        /// <summary>
        /// Points the presenter at a block of 0xAE-byte records.  <see cref="TryReadRecords"/> calls
        /// it with the machine's pool every draw; the edit-mode test feeds records directly.
        /// </summary>
        public void LoadRecords(byte[] records, int count)
        {
            _records = records;
            _recordCount = records == null || records.Length < count * EntityRecordTable.Stride ? 0 : count;
        }

        /// <summary>`+0x14/+0x18/+0x1C` in world units (the craft position mapping).</summary>
        public Vector3 PositionOf(int record) =>
            new Vector3(I32(record, 0x14) * PositionScale, I32(record, 0x18) * PositionScale,
                        I32(record, 0x1C) * PositionScale);

        /// <summary>
        /// The drone's attitude - the +0x48 basis (right, up, forward, 0x4000 = 1.0) the
        /// vehicle update / FUN_0004A4CF maintains, with the direction fallback for a record
        /// before its first update.
        /// </summary>
        public Quaternion RotationOf(int record)
        {
            var forward = new Vector3(I16(record, 0x48 + 6 * 2), I16(record, 0x48 + 7 * 2),
                                      I16(record, 0x48 + 8 * 2));
            var up = new Vector3(I16(record, 0x48 + 3 * 2), I16(record, 0x48 + 4 * 2),
                                 I16(record, 0x48 + 5 * 2));
            if (forward.sqrMagnitude > 1e-6f && up.sqrMagnitude > 1e-6f)
                return Quaternion.LookRotation(forward, up);
            var direction = new Vector3(I16(record, 0x5A), I16(record, 0x5C), I16(record, 0x5E));
            return direction.sqrMagnitude < 1e-6f
                ? Quaternion.identity
                : Quaternion.LookRotation(direction, Vector3.up);
        }

        void OnDestroy()
        {
            foreach (Drone drone in _drones.Values)
            {
                if (drone.Shadow != null) drone.Shadow.Destroy();
                if (drone.Root != null) Destroy(drone.Root);
            }
            _drones.Clear();
        }

        void LateUpdate()
        {
            if (session == null) session = FindFirstObjectByType<RaceSession>();
            if (session == null || !TryReadRecords())
            {
                HideAll();
                return;
            }

            // Hide records that stopped being a drone before placing the live ones, so a reused
            // pool slot (the allocator frees and reuses slots) visibly swaps from drone to whatever
            // takes its place.
            foreach (var pair in _drones)
                if (pair.Key >= _recordCount || !IsDrone(pair.Key)) Hide(pair.Value);

            for (int record = 0; record < _recordCount; record++)
                if (IsDrone(record)) Place(record);
        }

        void Place(int record)
        {
            if (!_drones.TryGetValue(record, out Drone drone))
                _drones[record] = drone = new Drone();

            if (drone.Root == null)
            {
                var go = new GameObject("Drone " + record);
                go.transform.SetParent(transform, false);
                go.transform.localScale = Vector3.one * RaceSession.CraftScale;
                session.AttachModel(go, Model, out string problem);
                if (problem != null) Debug.LogError("RaceDrones: " + problem, go);
                drone.Root = go;
            }

            Transform root = drone.Root.transform;
            root.position = PositionOf(record);
            root.rotation = RotationOf(record);
            if (!drone.Root.activeSelf) drone.Root.SetActive(true);

            if (drone.Shadow == null && ContentRuntime.Ready)
                drone.Shadow = CraftShadow.Attach(Model, null);
            if (drone.Shadow != null)
            {
                drone.Shadow.SetVisible(true);
                drone.Shadow.Place(root, session.Track);
            }
        }

        static void Hide(Drone drone)
        {
            if (drone.Root != null && drone.Root.activeSelf) drone.Root.SetActive(false);
            if (drone.Shadow != null) drone.Shadow.SetVisible(false);
        }

        void HideAll()
        {
            foreach (Drone drone in _drones.Values) Hide(drone);
        }

        /// <summary>
        /// The records to present: the pool's own slots, as RaceEffects and RacePickups read them,
        /// because the allocator can place a drone past the contract's window.  A trace has no
        /// machine and falls back to the contract's records.
        /// </summary>
        bool TryReadRecords()
        {
            OriginalMachine machine = session.Machine;
            if (machine != null)
            {
                byte[] pointer = machine.Read(PoolPointerAddress, 4);
                byte[] countBytes = machine.Read(PoolCountAddress, 2);
                if (pointer != null && countBytes != null)
                {
                    int basis = I32(pointer, 0);
                    int count = Mathf.Clamp(countBytes[0] | (countBytes[1] << 8), 1, MaxRecords);
                    int bytes = count * EntityRecordTable.Stride;
                    if (basis > 0)
                    {
                        if (_records == null || _records.Length < bytes) _records = new byte[bytes];
                        if (machine.Read((uint)basis, _records, bytes))
                        {
                            _recordCount = count;
                            return true;
                        }
                    }
                }
            }

            RaceState state = session.State;
            if (state == null) return false;
            if (_records == null || _records.Length < EntityRecordTable.Bytes)
                _records = new byte[EntityRecordTable.Bytes];
            System.Buffer.BlockCopy(state.Entities.Raw, 0, _records, 0, EntityRecordTable.Bytes);
            _recordCount = EntityRecordTable.Records;
            return true;
        }

        // --- the record's own words (0xAE-byte records, offsets from docs/formats/records.md) ------

        bool Live(int record) => U16(record, 0x00) != 0;
        uint DrawBody(int record) => U32(record, 0x3C);

        int At(int record, int offset) => record * EntityRecordTable.Stride + offset;

        ushort U16(int record, int offset)
        {
            int at = At(record, offset);
            return (ushort)(_records[at] | (_records[at + 1] << 8));
        }

        short I16(int record, int offset) => (short)U16(record, offset);

        uint U32(int record, int offset)
        {
            int at = At(record, offset);
            return (uint)(_records[at] | (_records[at + 1] << 8) | (_records[at + 2] << 16) |
                          (_records[at + 3] << 24));
        }

        int I32(int record, int offset) => (int)U32(record, offset);

        static int I32(byte[] bytes, int offset) =>
            bytes[offset] | (bytes[offset + 1] << 8) | (bytes[offset + 2] << 16) | (bytes[offset + 3] << 24);
    }
}
