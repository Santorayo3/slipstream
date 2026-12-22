// The refuel tunnel's lightning (docs/race-screen.md, "The refuel tunnel's lightning").
//
// The original marks one track slot as the refuel tunnel at load time: FUN_0003d568 walks the
// group table's slot runs and keeps the slot whose box's first panel list names a material whose
// runtime name starts with "REFUEL 3" (the compare is the two dwords 0x55464552 "REFU" and
// 0x33204c45 "EL 3").  The vehicle update (FUN_00050dd5 -> FUN_00035e53) repairs a craft whose
// driver record sits in that slot, and the slot's own draw (FUN_00039aca -> FUN_0003d8c0) builds
// the electricity around it:
//
//   * FUN_0003d8c0 walks the refuel slot's occupant list; for every active entity ([+0xa0] & 4) it
//     spawns 8 line entries, alternating the craft's `lasr` and `lasl` mount nodes (the lookup is
//     FUN_00011d36(tag, "main"), the same node lookup the weapon mounts use).  The first RNG draw
//     after XORing [0x3dacc] is `lasr`, so the order is lasr, lasl, lasr, ...
//   * Each entry starts at the mount and runs 0xEE480 (16.16 world units, 14.8926) along a random
//     direction: five FUN_0003667b draws - the first two are dead (they only advance the LFSR), the
//     third is a full 0..0xFFFF pitch about the camera's horizontal right axis (0x22B40), the fourth
//     and fifth give a yaw of +/-((r >> 4)) about the up axis (0x22C11), then FUN_00023003
//     orthonormalises and the direction is the matrix's row 2.  The base is the camera's horizontal
//     forward: FUN_0002723a copies the view's matrix ([0x26628] + view + 0x48), FUN_000231f4
//     extracts its yaw and FUN_00022bd9 builds the yaw-only basis.
//   * FUN_00035aae clips the segment to the start slot: if the endpoint is still in the same slot
//     it is kept, otherwise the first box panel (flags & 0x40 == 0) the ray enters is intersected
//     (point-in-polygon FUN_00036cec), the hit is pushed 0x3D0 (0.0149) back along the panel
//     normal, and when no panel is hit FUN_0003eeb4 bisects the segment twelve times to find the
//     point still in the slot.
//   * FUN_0003db46 draws the entry's +0x28 != 0 branch: the segment is transformed to view space
//     (FUN_0002227b), its direction normalised (FUN_000223b0) and rejected when the view-space z
//     exceeds 0x3FFD (0x3df2f).  FUN_000226b6 builds a basis with row 0 = view-forward x dir and
//     row 1 = row 0 x dir; if the start lies on the positive side of row 1 the basis is flipped
//     180 degrees about the direction (FUN_00022d61), and a start exactly on the plane is skipped.
//     The ink is 0x40 + (rng & 0xF) (palette indices 0x40..0x4F, CHICAGO's blue-white ramp), then
//     the segment is cut into 8 pieces (delta = (end - start) >> 3).  Each joint is offset along
//     row 0 by ((rng >> 5) + 0x200) in 16.16 with alternating signs starting positive, and the
//     piece is filled as a four-corner polygon (FUN_00019f33) of half-width 0x40 (0.00098) in
//     view space, with the same ink.
//
// The port draws the same picture as world geometry in the view's plane: the eight zigzag quads
// per bolt, vertex-coloured from the track palette.  The original's 0x40 half-width is sub-pixel
// beyond a fraction of a unit, so (like the port's other primitives, RaceEffects.SizeFloor) each
// end's half-width is lifted to at least half an original 200-row row; the original's 2D filler
// lights every pixel a polygon touches.  The original paints the polygon after the 3D pass; the
// port keeps the Tracer shader's depth test (ZTest LEqual), which hides the part beyond the
// tunnel wall the way the slot clip already shortens it.
//
// FUN_00039aca also draws the refuel slot's own light: when an active craft makes [0x3d560] non-zero
// it takes one FUN_0003667b draw (& 0x3FFF) for the slot's panels, and while the slot is drawn
// FUN_0001abd1(0x40, 0x4F) overrides every panel's shade ramp to palette 0x40..0x4F.  The machine
// runs these itself, so the presentation must not consume the guest's RNG (FUN_0003667b, the 16-bit
// LFSR at 0x36693 seeded 0x5A4A); this component keeps its own copy and follows the original's
// order: all of the spawn's five-draw directions first, then the slot-light draw, then only the
// entries that survive the draw's view checks consume their ink and eight jitter draws.
//
// In the split screen the original runs the slot draw per view, so a second effect on player 2's
// camera draws that half's own bolts (see ApplyViewIsolation).
using System.Collections.Generic;
using Slipstream.Content;
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.Rendering;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Race refuel effect")]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(100)] // after RaceCamera and RaceSession, which place the view and the crafts
    public sealed class RaceRefuelEffect : MonoBehaviour
    {
        /// <summary>How many bolts FUN_0003d8c0 spawns per active entity in the refuel slot (ECX = 8).</summary>
        public const int BoltsPerCraft = 8;

        /// <summary>How many pieces the draw cuts each bolt into (ECX = 8 at 0x3e023).</summary>
        public const int SegmentsPerBolt = 8;

        /// <summary>The bolt's length: EBP = 0xEE480 at 0x3d9d8, 16.16 world units.</summary>
        public const int BoltLength = 0xEE480;

        /// <summary>0xEE480 in world units (14.892578125).</summary>
        public const float BoltLengthWorld = BoltLength / 65536f;

        /// <summary>The polygon's half-width in view space: 0x40 at 0x3e0b4..0x3e147.</summary>
        public const int HalfWidth = 0x40;

        /// <summary>0x40 in world units (0.0009765625).</summary>
        public const float HalfWidthWorld = HalfWidth / 65536f;

        /// <summary>The jitter's fixed floor: ADD DX,0x200 at 0x3e07a.</summary>
        public const int JitterBase = 0x200;

        /// <summary>The jitter's range: MUL BX with BX = 0x800 at 0x3e073..0x3e07a (r >> 5).</summary>
        public const int JitterShift = 5;

        /// <summary>The ink range's base: ADD EAX,0x40 at 0x3dfec.</summary>
        public const int InkBase = 0x40;

        /// <summary>The ink range's size: AND EAX,0xF at 0x3dfe9 (0x40..0x4F).</summary>
        public const int InkCount = 0x10;

        /// <summary>The view-space z rejection: CMP CX,0x3FFD at 0x3df2f (2.14 units).</summary>
        public const int DirectionReject = 0x3FFD;

        /// <summary>0x3FFD in 2.14 units.</summary>
        public const float RejectZ = DirectionReject / 16384f;

        /// <summary>The LFSR's reset seed: word [0x36693] = 0x5A4A.</summary>
        public const ushort FirstRngState = 0x5A4A;

        /// <summary>The LFSR's feedback: XOR AX,0xB400 at 0x36688.</summary>
        public const ushort RngFeedback = 0xB400;

        /// <summary>The clip's push off the panel plane: EBP = 0x3D0 at 0x35ce0, 16.16 world units.</summary>
        public const int ClipSkin = 0x3D0;

        /// <summary>The clip's push in world units (0.014892578125).</summary>
        public const float ClipSkinWorld = ClipSkin / 65536f;

        /// <summary>How many times FUN_0003eeb4 bisects a segment that leaves its slot (ECX = 0xC).</summary>
        public const int ClipBisections = 12;

        /// <summary>The shader the quads are drawn with (the same vertex-colour material as the tracers).</summary>
        public const string TracerShader = RaceProjectiles.TracerShader;

        /// <summary>Depth below which a view-space point cannot be projected.</summary>
        public const float NearPlane = RaceProjectiles.NearPlane;

        /// <summary>
        /// The original's RNG FUN_0003667b: `t = state + 1; carry = t & 1; t >>= 1; if (carry) t ^= 0xB400;
        /// state = t; return t`.  The guest's own LFSR is advanced by the machine; this copy only
        /// decides what the presentation looks like.
        /// </summary>
        public struct BoltRng
        {
            ushort _state;

            public BoltRng(ushort seed) { _state = seed; }

            public ushort State => _state;

            public ushort Next()
            {
                ushort t = (ushort)(_state + 1);
                bool carry = (t & 1) != 0;
                t >>= 1;
                if (carry) t ^= RngFeedback;
                _state = t;
                return t;
            }
        }

        sealed class Bolt
        {
            public int Entity;
            public bool Left;
            public Vector3 Direction;
            public int Ink;
            public readonly ushort[] Jitter = new ushort[SegmentsPerBolt];
        }

        [SerializeField] RaceSession session;

        [Tooltip("The camera the view is drawn with; the bolts live in its own plane.")]
        [SerializeField] Camera view;

        [Tooltip("The race palette the ink indices are read from; empty = the track's own.")]
        [SerializeField] string paletteId = "";

        BoltRng _rng = new BoltRng(FirstRngState);
        int _generatedSerial = -1;
        Camera _isolatedCamera;
        int _savedCullingMask;
        bool _maskSaved;

        readonly List<Bolt> _boltPool = new List<Bolt>();
        readonly List<Bolt> _candidatePool = new List<Bolt>();
        int _boltCount;
        int _candidateCount;

        readonly Color32[] _inks = new Color32[InkCount];
        bool _colours;

        GameObject _boltObject;
        MeshFilter _boltFilter;
        MeshRenderer _boltRenderer;
        Mesh _boltMesh;
        Material _boltMaterial;
        readonly List<Vector3> _vertices = new List<Vector3>();
        readonly List<Color32> _coloursList = new List<Color32>();
        readonly List<int> _triangles = new List<int>();
        readonly Vector3[] _ribbon = new Vector3[SegmentsPerBolt * 4];

        public RaceSession Session
        {
            get => session;
            set => session = value;
        }

        public Camera View
        {
            get => view;
            set => view = value;
        }

        public string PaletteId
        {
            get => paletteId;
            set => paletteId = value;
        }

        /// <summary>
        /// The slot light `FUN_00039ACA` draws for the refuel slot this frame (`FUN_0003667b` &amp;
        /// 0x3FFF), or 0 when the slot is empty.
        /// </summary>
        public int RefuelLight { get; private set; }

        /// <summary>
        /// True when `FUN_0003d8c0` found an active craft in the refuel slot (`[0x3d560] != 0`):
        /// the slot panels take the pulsing light and the bolts are lit.
        /// </summary>
        public bool RefuelOccupied { get; private set; }

        /// <summary>The mount tag of bolt <paramref name="index"/>: the original's order is lasr, lasl, ...</summary>
        public static string MountTag(int index) => (index & 1) == 0 ? "lasr" : "lasl";

        /// <summary>
        /// The direction FUN_0003d8c0 builds for one bolt: the yaw-only basis about the view's
        /// horizontal forward (0x22bd9), pitched by <paramref name="pitch"/> about its row 0
        /// (0x22b40) and yawed by <paramref name="yaw"/> about row 1 (0x22c11); row 2 is the result.
        /// </summary>
        public static Vector3 BoltDirection(float baseYaw, float pitch, float yaw)
        {
            float c = Mathf.Cos(baseYaw), s = Mathf.Sin(baseYaw);
            Vector3 row0 = new Vector3(c, 0f, -s);
            Vector3 row1 = Vector3.up;
            Vector3 row2 = new Vector3(s, 0f, c);

            float cp = Mathf.Cos(pitch), sp = Mathf.Sin(pitch);
            Vector3 pitched = cp * row2 + sp * row1;
            float cy = Mathf.Cos(yaw), sy = Mathf.Sin(yaw);
            Vector3 turned = cy * pitched + sy * row0;
            return turned.normalized;
        }

        /// <summary>
        /// The eight zigzag quads of one bolt in view space: <paramref name="start"/> and
        /// <paramref name="end"/> are the view-space segment (already clipped to the slot), the
        /// jitter words are the eight FUN_0003667b draws the draw makes, and the corners are
        /// written four per quad.  Returns the number of quads (0 when the bolt is rejected:
        /// view-space z above 0x3FFD, or the start on the positive side of the basis' row 1).
        /// </summary>
        public static int Ribbon(Vector3 start, Vector3 end, float fieldOfView, ushort[] jitter,
                                 Vector3[] corners)
        {
            if (corners == null || corners.Length < SegmentsPerBolt * 4) return 0;
            Vector3 delta = end - start;
            float length = delta.magnitude;
            if (length < 1e-9f) return 0;
            Vector3 dir = delta / length;
            if (dir.z > RejectZ) return 0;

            // 0x226b6: the constant vector is (0,0,-1); the negated cross (0,0,-1) x dir is
            // forward x dir, and row 1 is row 0 x dir
            Vector3 row0 = Vector3.Cross(Vector3.forward, dir);
            if (row0.sqrMagnitude < 1e-12f) return 0;
            row0.Normalize();
            Vector3 row1 = Vector3.Cross(row0, dir);
            if (row1.sqrMagnitude < 1e-12f) return 0;
            row1.Normalize();

            // 0x193c3: a start on the positive side of row 1 flips the basis 180 degrees about dir;
            // a start exactly on the plane is rejected after the flip
            float side = Vector3.Dot(start, row1);
            if (side >= 0f)
            {
                row0 = -row0;
                side = -side;
            }
            if (side >= 0f) return 0;

            Vector3 step = delta / SegmentsPerBolt;
            Vector3 prev = start;
            int quads = 0;
            for (int i = 0; i < SegmentsPerBolt; i++)
            {
                Vector3 cur = prev + step;
                int magnitude = (jitter[i] >> JitterShift) + JitterBase;
                bool positive = (i & 1) == 0;
                cur += row0 * ((positive ? magnitude : -magnitude) / 65536f);

                float halfPrev = Mathf.Max(HalfWidthWorld,
                    0.5f * RaceEffects.RowSize(Mathf.Max(prev.z, NearPlane), fieldOfView));
                float halfCur = Mathf.Max(HalfWidthWorld,
                    0.5f * RaceEffects.RowSize(Mathf.Max(cur.z, NearPlane), fieldOfView));

                int at = quads * 4;
                corners[at] = prev - row0 * halfPrev;
                corners[at + 1] = cur - row0 * halfCur;
                corners[at + 2] = cur + row0 * halfCur;
                corners[at + 3] = prev + row0 * halfPrev;
                quads++;
                prev = cur;
            }
            return quads;
        }

        /// <summary>
        /// `FUN_00035aae`'s clip to the start slot: the end is returned unchanged when it is still
        /// in the slot (or when the start is in no slot), otherwise the segment is cut at the first
        /// box panel it enters (pushed <see cref="ClipSkinWorld"/> back along the panel's normal),
        /// or - when no panel takes the hit - at the bisected point FUN_0003eeb4 finds still inside.
        /// </summary>
        public static Vector3 ClipToSlot(TrackModel track, int slot, Vector3 start, Vector3 end)
        {
            if (track == null || slot == 0) return end;
            int startSlot = track.Contains(slot, Raw(start.x), Raw(start.y), Raw(start.z))
                ? slot
                : track.FindSlotAt(0, Raw(start.x), Raw(start.y), Raw(start.z));
            if (startSlot == 0) return end;
            if (track.Contains(startSlot, Raw(end.x), Raw(end.y), Raw(end.z))) return end;

            Vector3 clipped;
            if (TryClipAtPanel(track, startSlot, start, end, out clipped)) return clipped;

            Vector3 inside = start;
            Vector3 outside = end;
            for (int i = 0; i < ClipBisections; i++)
            {
                Vector3 mid = (inside + outside) * 0.5f;
                if (track.Contains(startSlot, Raw(mid.x), Raw(mid.y), Raw(mid.z))) inside = mid;
                else outside = mid;
            }
            return inside;
        }

        static bool TryClipAtPanel(TrackModel track, int slot, Vector3 start, Vector3 end, out Vector3 clipped)
        {
            clipped = end;
            TrackSlot record;
            TrackBoxGeometry box;
            if (!track.TryGetSlot(slot, out record) || !track.TryGetBoxGeometry(slot, out box)) return false;

            Vector3 delta = end - start;
            float length = delta.magnitude;
            if (length < 1e-9f) return false;
            Vector3 dir = delta / length;

            for (int i = 0; i < box.Panels.Count; i++)
            {
                TrackPanel panel = box.Panels[i];
                if ((panel.Flags & 0x40) != 0 || panel.Indices.Count < 3) continue;

                var normal = new Vector3(panel.NormalX, panel.NormalY, panel.NormalZ) / 16384f;
                if (normal.sqrMagnitude < 1e-12f) continue;
                normal.Normalize();
                float facing = Vector3.Dot(dir, normal);
                if (facing >= -0x10 / 16384f) continue;        // OR AX,AX / CMP AX,0x10 at 0x35bd6..0x35be6

                TrackPoint first = box.Pool.Vertices[panel.Indices[0]];
                var corner = new Vector3(
                    (record.Origin.RawX + ((long)first.X << 6)) / 65536f,
                    (record.Origin.RawY + ((long)first.Y << 6)) / 65536f,
                    (record.Origin.RawZ + ((long)first.Z << 6)) / 65536f);
                float distance = Vector3.Dot(start - corner, normal);
                if (distance < 0f) continue;                    // JS at 0x35c3b

                float t = distance / -facing;
                if (t < 0f) continue;
                Vector3 hit = start + dir * t;
                if (!InsidePanel(box, panel, normal, hit)) continue;

                clipped = hit + normal * ClipSkinWorld;        // EBP = 0x3D0 at 0x35ce0
                return true;
            }
            return false;
        }

        static bool InsidePanel(TrackBoxGeometry box, TrackPanel panel, Vector3 normal, Vector3 point)
        {
            int count = panel.Indices.Count;
            if (count < 2) return false;
            TrackPoint a = box.Pool.Vertices[panel.Indices[0]];
            for (int i = 1; i <= count; i++)
            {
                int next = i == count ? panel.Indices[0] : panel.Indices[i];
                TrackPoint b = box.Pool.Vertices[next];
                var edge = new Vector3((b.X - a.X) / 1024f, (b.Y - a.Y) / 1024f, (b.Z - a.Z) / 1024f);
                Vector3 side = Vector3.Cross(normal, edge);
                if (Vector3.Dot(side, point - new Vector3(a.X / 1024f, a.Y / 1024f, a.Z / 1024f)) < 0f)
                    return false;
                a = b;
            }
            return true;
        }

        static int Raw(float world) => Mathf.RoundToInt(world * 65536f);

        void LateUpdate()
        {
            if (session == null) session = FindFirstObjectByType<RaceSession>();
            if (view == null) view = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();
            if (session == null || session.State == null || session.Track == null || view == null)
            {
                RestoreViewIsolation();
                Hide();
                return;
            }

            ApplyViewIsolation();
            if (_generatedSerial != session.FrameSerial)
            {
                _generatedSerial = session.FrameSerial;
                Regenerate();
            }
            Build();
        }

        /// <summary>
        /// In the split screen the original runs the slot draw once per view, so each half has its
        /// own bolt picture.  The port's second effect lives on player 2's camera; each effect puts
        /// its world-space ribbons on its own unused layer and removes the other view's layer from
        /// its camera's mask, so player 1's quads do not appear in player 2's half and vice versa.
        /// </summary>
        void ApplyViewIsolation()
        {
            bool split = session != null && session.IsSplitScreen && view != null;
            if (!split)
            {
                RestoreViewIsolation();
                if (_boltObject != null && _boltObject.layer != 0) _boltObject.layer = 0;
                return;
            }

            RaceCamera raceCamera = view.GetComponent<RaceCamera>();
            int player = raceCamera != null ? raceCamera.Player : 1;
            int layer = player >= 2 ? 31 : 30;
            if (_boltObject != null && _boltObject.layer != layer) _boltObject.layer = layer;
            if (!_maskSaved || _isolatedCamera != view)
            {
                RestoreViewIsolation();
                _isolatedCamera = view;
                _savedCullingMask = view.cullingMask;
                _maskSaved = true;
            }
            int own = 1 << layer;
            int other = 1 << (layer == 30 ? 31 : 30);
            int wanted = (_savedCullingMask | own) & ~other;
            if (view.cullingMask != wanted) view.cullingMask = wanted;
        }

        void RestoreViewIsolation()
        {
            if (_maskSaved && _isolatedCamera != null) _isolatedCamera.cullingMask = _savedCullingMask;
            _maskSaved = false;
            _isolatedCamera = null;
        }

        /// <summary>
        /// Once per original frame: the bolts of every craft whose driver record is in the refuel
        /// slot, with the direction, ink and jitter draws in FUN_0003d8c0/FUN_0003db46's own order.
        /// </summary>
        void Regenerate()
        {
            _boltCount = 0;
            _candidateCount = 0;
            RefuelOccupied = false;
            RefuelLight = 0;
            int refuel = session.Track.RefuelSlot;
            if (refuel == 0 || view == null) return;
            EnsureColours();

            RaceState state = session.State;
            int records = Mathf.Min((int)state.Drivers.Count, Slipstream.Sim.DriverRecordTable.MaxRecords);
            Matrix4x4 toView = view.transform.worldToLocalMatrix;
            Vector3 forward = view.transform.forward;
            float baseYaw = Mathf.Atan2(forward.x, forward.z);

            // FUN_0003d8c0: first every active occupant's eight directions (five draws each); the
            // queue entries are only drawn later, after FUN_00039ACA's slot-light draw.
            for (int r = 0; r < records; r++)
            {
                if (state.Drivers.Slot(r) != refuel) continue;
                int entity = RaceSimulation.EntityIndexOf(state.Drivers.EntityHandle(r));
                Transform craft = session.CraftOf(entity);
                if (craft == null || !craft.gameObject.activeInHierarchy) continue;
                RefuelOccupied = true;

                for (int i = 0; i < BoltsPerCraft; i++)
                {
                    bool left = (i & 1) == 1;
                    // five draws: two dead, pitch (full circle), yaw magnitude and its sign
                    _rng.Next();
                    _rng.Next();
                    float pitch = _rng.Next() * (2f * Mathf.PI / 65536f);
                    int yawWord = _rng.Next() >> 4;
                    bool negative = (_rng.Next() & 0x8000) != 0;
                    float yaw = (negative ? -yawWord : yawWord) * (2f * Mathf.PI / 65536f);

                    Bolt candidate = CandidateAt(_candidateCount++);
                    candidate.Entity = entity;
                    candidate.Left = left;
                    candidate.Direction = BoltDirection(baseYaw, pitch, yaw);
                }
            }

            // FUN_00039ACA: the refuel slot's panel light is one LFSR draw per occupied frame.
            if (RefuelOccupied) RefuelLight = _rng.Next() & 0x3FFF;

            // FUN_0003db46's queue draw: only an entry that survives the view checks consumes its
            // ink and eight jitter draws (0x3df2f / 0x193c3 return before 0x3dfe4).
            for (int c = 0; c < _candidateCount; c++)
            {
                Bolt candidate = _candidatePool[c];
                Transform craft = session.CraftOf(candidate.Entity);
                if (craft == null || !craft.gameObject.activeInHierarchy) continue;
                Transform mount = session.LaserMountOf(candidate.Entity, candidate.Left);
                Vector3 start = mount != null ? mount.position : craft.position;
                Vector3 startView = toView.MultiplyPoint3x4(start);
                Vector3 endView = toView.MultiplyPoint3x4(start + candidate.Direction * BoltLengthWorld);
                if (!Accepts(startView, endView)) continue;

                Bolt bolt = BoltAt(_boltCount++);
                bolt.Entity = candidate.Entity;
                bolt.Left = candidate.Left;
                bolt.Direction = candidate.Direction;
                bolt.Ink = InkBase + (_rng.Next() & 0x0F);
                for (int j = 0; j < SegmentsPerBolt; j++) bolt.Jitter[j] = _rng.Next();
            }
        }

        Bolt BoltAt(int index)
        {
            while (_boltPool.Count <= index) _boltPool.Add(new Bolt());
            return _boltPool[index];
        }

        Bolt CandidateAt(int index)
        {
            while (_candidatePool.Count <= index) _candidatePool.Add(new Bolt());
            return _candidatePool[index];
        }

        /// <summary>The draw's rejection and basis orientation (0x3df2f and 0x193c3).</summary>
        static bool Accepts(Vector3 startView, Vector3 endView)
        {
            Vector3 delta = endView - startView;
            float length = delta.magnitude;
            if (length < 1e-9f) return false;
            Vector3 dir = delta / length;
            if (dir.z > RejectZ) return false;
            Vector3 row0 = Vector3.Cross(Vector3.forward, dir);
            if (row0.sqrMagnitude < 1e-12f) return false;
            row0.Normalize();
            Vector3 row1 = Vector3.Cross(row0, dir);
            if (row1.sqrMagnitude < 1e-12f) return false;
            row1.Normalize();
            return Vector3.Dot(startView, row1) != 0f;
        }

        /// <summary>The frame's quads, in world space, rebuilt from the stored bolts and the current pose.</summary>
        void Build()
        {
            _vertices.Clear();
            _coloursList.Clear();
            _triangles.Clear();
            if (_boltCount == 0 || session == null || session.Track == null || view == null)
            {
                Hide();
                return;
            }

            Matrix4x4 toView = view.transform.worldToLocalMatrix;
            int refuel = session.Track.RefuelSlot;
            float fov = view.fieldOfView;

            for (int b = 0; b < _boltCount; b++)
            {
                Bolt bolt = _boltPool[b];
                Transform craft = session.CraftOf(bolt.Entity);
                if (craft == null || !craft.gameObject.activeInHierarchy) continue;
                Transform mount = session.LaserMountOf(bolt.Entity, bolt.Left);
                Vector3 start = mount != null ? mount.position : craft.position;
                Vector3 end = ClipToSlot(session.Track, refuel, start, start + bolt.Direction * BoltLengthWorld);

                Vector3 startView = toView.MultiplyPoint3x4(start);
                Vector3 endView = toView.MultiplyPoint3x4(end);
                int quads = Ribbon(startView, endView, fov, bolt.Jitter, _ribbon);
                if (quads == 0) continue;

                Color32 colour = _inks[Mathf.Clamp(bolt.Ink - InkBase, 0, InkCount - 1)];
                for (int q = 0; q < quads; q++)
                {
                    int first = _vertices.Count;
                    for (int k = 0; k < 4; k++)
                    {
                        _vertices.Add(view.transform.TransformPoint(_ribbon[q * 4 + k]));
                        _coloursList.Add(colour);
                    }
                    _triangles.Add(first);
                    _triangles.Add(first + 1);
                    _triangles.Add(first + 2);
                    _triangles.Add(first);
                    _triangles.Add(first + 2);
                    _triangles.Add(first + 3);
                }
            }

            Upload();
        }

        void Upload()
        {
            if (_vertices.Count == 0)
            {
                Hide();
                return;
            }

            EnsureMesh();
            if (session != null && session.IsSplitScreen && view != null)
            {
                RaceCamera raceCamera = view.GetComponent<RaceCamera>();
                int layer = raceCamera != null && raceCamera.Player >= 2 ? 31 : 30;
                if (_boltObject.layer != layer) _boltObject.layer = layer;
            }
            else if (_boltObject.layer != 0)
            {
                _boltObject.layer = 0;
            }
            _boltMesh.Clear();
            _boltMesh.SetVertices(_vertices);
            _boltMesh.SetColors(_coloursList);
            _boltMesh.SetTriangles(_triangles, 0);
            _boltMesh.RecalculateBounds();
            _boltRenderer.enabled = true;
        }

        void Hide()
        {
            if (_boltRenderer != null) _boltRenderer.enabled = false;
        }

        void EnsureColours()
        {
            if (_colours) return;
            PaletteFile palette = HudContent.Palette(PaletteIdForTrack());
            for (int i = 0; i < InkCount; i++)
            {
                _inks[i] = palette != null
                    ? HudContent.Colour(palette, InkBase + i, new Color32(255, 255, 255, 255))
                    : new Color32(255, 255, 255, 255);
            }
            _colours = palette != null;
        }

        string PaletteIdForTrack()
        {
            if (!string.IsNullOrEmpty(paletteId)) return paletteId;
            int track = session != null ? session.TrackId : RaceSession.DefaultTrackId;
            return ContentRequirements.TrackName(track).ToLowerInvariant() + ".pal";
        }

        void EnsureMesh()
        {
            if (_boltMesh != null) return;

            Shader shader = Shader.Find(TracerShader);
            if (shader == null) shader = Shader.Find("Sprites/Default");
            if (shader != null) _boltMaterial = new Material(shader) { name = "Refuel bolts" };

            // no parent: the vertices are world-space and a canvas' scale would distort them
            _boltObject = new GameObject("Refuel bolts");
            _boltFilter = _boltObject.AddComponent<MeshFilter>();
            _boltRenderer = _boltObject.AddComponent<MeshRenderer>();
            _boltRenderer.sharedMaterial = _boltMaterial;
            _boltRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _boltRenderer.receiveShadows = false;
            _boltRenderer.lightProbeUsage = LightProbeUsage.Off;
            _boltRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            _boltRenderer.enabled = false;

            _boltMesh = new Mesh { name = "Refuel bolts" };
            _boltMesh.MarkDynamic();
            _boltFilter.sharedMesh = _boltMesh;
        }

        /// <summary>How many queue entries `FUN_0003d8c0` spawned in the last Regenerate.</summary>
        public int SpawnedBoltCount => _candidateCount;

        /// <summary>How many spawned bolts survived `FUN_0003db46`'s view checks and were drawn.</summary>
        public int BoltCount => _boltCount;

        /// <summary>The mesh the last Build filled, for a test or a tool.</summary>
        public Mesh BoltMesh => _boltMesh;

        /// <summary>How many quads the last Build left in the mesh.</summary>
        public int QuadCount => _vertices.Count / 4;

        void OnDisable()
        {
            RestoreViewIsolation();
        }

        void OnDestroy()
        {
            RestoreViewIsolation();
            if (_boltObject != null) Destroy(_boltObject);
            if (_boltMesh != null) Destroy(_boltMesh);
            if (_boltMaterial != null) Destroy(_boltMaterial);
        }
    }
}
