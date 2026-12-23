// The weapons' effects, transcribed from the record's draw body (docs/race-screen.md section 7.5).
//
// An effect is an ordinary entity record, and **the draw body at +0x3C says what it is**:
//
//   * 0x1FB0C  a debris fragment: `FUN_0001FB0C` reads the picture (`FUN_00027266`, +0x30), composes
//              the *record's* attitude matrix with the camera's (`FUN_0002723a` -> `FUN_00026fdc` ->
//              `FUN_0002298f`), loads the resource (`FUN_00025d3f`) and draws it (`FUN_00025d80`) -
//              the SHP model path, whose drawer reads the mesh's own header words +0x20..+0x34
//              (`FUN_0001a732`).  Measured in a ten-car Arizona race: picture handles that resolve
//              to "R0FRG50.SHP" .. "R0FRG53.SHP" and "R3FRG5x.SHP", body (+0x38) `0x4F9EC` (the
//              fragment physics: Raman-velocity spin at +0x2..+0x6 of the block, gravity 0x3d50
//              per frame, freed after 0x2710 ms or when it leaves the track).
//   * 0x27DB6  a particle: `FUN_00027DB6` reads the picture and the half-size (`FUN_00027273`,
//              +0x34), projects the position (`FUN_0002701e`) and calls `FUN_00019ACC(x, y, z, r,
//              picture)` - the *same* primitive the pickups' 0x42B99 draws: a camera-space square at
//              +/-r with the whole picture stretched into it.  `0x27DA2` is the same draw queued
//              through `FUN_0002A85E`.
//   * 0x28253  the turned variant: NOT a picture - two crossed one-pixel lines.  `FUN_00028253`
//              reads the half-size (+0x34), projects the position, computes the four endpoints from
//              the sine and cosine of `+0x30`'s **low** word (0x4000 = a right angle) and draws the
//              two chords with `FUN_0002CDA9` (the line rasteriser `FUN_0002CDBE`), coloured `BP`:
//              here the **high** word of `+0x30`, a palette index.  At turn 0 the chords are the
//              vertical and horizontal axes; a positive turn rotates them to `(sin, cos)` and
//              `(cos, -sin)` in screen coordinates (rows downward), i.e. +turn about the camera's
//              local +Z in Unity.  `0x2823E` is its queued form, and `FUN_00027F72` creates these
//              records with `EDX = 0x28253` (or `0x2823E` when [0x27F08] is set), so the vanish
//              burst is this body.  Measured in a Play Mode Single Race: twenty-two live records
//              at poll 398 505 840 all read `0x00b5????` - the one ink the burst draws with, and a
//              turn between 0x0193 and 0x1ee5 per particle - at the same spot, size `+0x34`
//              0x200..0x3b0.  `FUN_000281B0` rewrites the turn every frame.  The unrotated family
//              measured beside it read `0x00040240` = SMKBLK6.SPR and `0x03f8025b` = FIRE3.SPR: a
//              sprite handle in the low word, no turn.
//
// The particle pictures are the families `FUN_0004FB76` loads once per race - "Expl*.SPR" (6),
// "ExplF*.SPR" (6), "SmkBlk*.SPR" (6), "SmkBlkF*.SPR" (9), "SmkGry*.SPR" (6), "SmkGryF*.SPR" (9),
// "Fire*.SPR" (4) - plus the single "SPARK" (0x4F094), "SPLASH" (0x4F098) and "FRAGBACK" (0x4F09C)
// that `FUN_0004FD0D` loads.  Which of them a record holds is not a constant: the handle is the
// resource manager's slot (GameResourceTable), assigned in load order.  The record's own +0x30 is
// therefore resolved to a name through the machine's tables and that name's asset is drawn.
//
// Who spawns what (read, and measured; the machine runs it, this component only presents it):
//   * a shot's impact: the `0x202` message the shot body sends the struck entity (`0x5C599`) runs
//     `FUN_0004F3A0` -> `FUN_0004F7DE` -> `FUN_0004F81F` -> `FUN_0001F72A`, i.e. debris, which measured
//     over fourteen blaster hits gave `0x4F3A0` 14 entries and 23 records while every *sprite* spawner
//     (`0x27F72`, `0x27C38`, `0x278ED`, `0x4FD93`, `0x4FF2E`) stayed at 0 entries.  What the player sees
//     at the impact is a **model**: the weapon body `FUN_0005C2C6` draws records whose draw body is
//     `0x5C316` and whose picture is `FRAG.SHP` (measured live), so that body is a fragment here too;
//   * the craft's own track impact (the vehicle body at 0x50A64): FUN_0004FD93 bursts 0x20 SPARK
//     particles - or SPLASH when the surface under it is the material "WATE" (0x4FE97) - FUN_0004FF2E
//     adds 0x20 smoke puffs and FUN_0004F3A0(6) six plates;
//   * the timer-spawned DRONE target (RaceDrones): an entity whose body is 0x4A3B2, hit message
//     0x202 -> FUN_0004F3A0(5) debris before it frees itself; FUN_0004F36C is the race loop's
//     global refill of the owed debris count (not the entity's body);
//   * the debris: FUN_0004F81F's FUN_0001F72A creates the fragment record with draw body 0x1FB0C and a
//     picture picked from the model's own table by FUN_00012183 (+0x5C/+0x5E or +0x9E/+0xA0 of the
//     emitter's model block: a word picture plus an x/y/z offset per entry).
//
// Every primitive is *small* - a plate is 0x9A..0x13D pool words, a spark half-size 0x3D0 - and the
// original draws them into a 320x200 surface where its span filler lights the pixel a polygon touches.
// Unity drops anything smaller than a pixel, so each primitive is lifted to at least one row of that
// view (RowSize / FragmentScale / SizeFloor) and left at its measured size beyond that.
using System;
using System.Collections.Generic;
using Slipstream.Content;
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.Rendering;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Race effects")]
    [DefaultExecutionOrder(100)] // after RaceCamera, which writes the camera pose in LateUpdate
    public sealed class RaceEffects : MonoBehaviour
    {
        /// <summary>The per-frame body of a debris fragment: `FUN_0004F9EC`.</summary>
        public const uint FragmentBody = 0x4F9EC;

        /// <summary>The draw body of a debris fragment: `FUN_0001FB0C`, the SHP model draw.</summary>
        public const uint FragmentDrawBody = 0x1FB0C;

        /// <summary>`FUN_00027DB6`: the camera-space sprite square, the primitive 0x42B99 also uses.</summary>
        public const uint ParticleDrawBody = 0x27DB6;

        /// <summary>`FUN_00027DA2`: the same draw queued through `FUN_0002A85E`.</summary>
        public const uint ParticleQueuedDrawBody = 0x27DA2;

        /// <summary>`FUN_00028253`: two crossed camera-facing lines, turned by the low word of `+0x30`.</summary>
        public const uint RotatedParticleDrawBody = 0x28253;

        /// <summary>`FUN_0002823E`: the same draw queued (the body `FUN_00027F72` installs).</summary>
        public const uint RotatedQueuedDrawBody = 0x2823E;

        /// <summary>
        /// The third sprite-square draw body, installed by the burst's own creators (`FUN_0001E714` /
        /// `FUN_0001E896`): `0x1EAB7` runs the same `FUN_00027266` (picture at `+0x30`) -> `0x27273`
        /// (half-size at `+0x34`) -> `0x2701E` -> `FUN_00019ACC` the billboards use, and its per-frame
        /// body `0x1EAD2` is stepped by `FUN_0004F324`.  Measured live: a single record of this family
        /// appears beside a `SMKGRY*`/`FIRE*` pair, so it is the burst's sprite family and this component
        /// drew nothing for it before 2026-12-12.
        /// </summary>
        public const uint ParticleBurstDrawBody = 0x1EAB7;

        /// <summary>Entity positions are 16.16 guest units; 65536 of them are one world unit.</summary>
        public const float PositionScale = 1f / 65536f;

        /// <summary>
        /// The turn word is read by the 14-bit sine/cosine (`FUN_00023270` / `0x2329D`), where 0x4000
        /// is a right angle, so one unit is 360 / 65536 degrees.
        /// </summary>
        public const float AngleDegrees = 360f / 65536f;

        /// <summary>`[0x26628]`: the entity pool's base address; `[0x26632]`: its slot count.</summary>
        public const int PoolPointerAddress = 0x26628;
        public const int PoolCountAddress = 0x26632;

        /// <summary>A cap on `[0x26632]`, so a wild count word cannot ask for an unbounded read.</summary>
        public const int MaxRecords = 256;

        /// <summary>
        /// The original rasterises its 3-D view into a 320x200 surface (`FUN_00044AF6`, docs/race-screen.md
        /// section 3), so one of its rows is 1/200 of the view's height.  An effect primitive must keep the
        /// share of the view it has there; see <see cref="FragmentScale"/>.
        /// </summary>
        public const float OriginalViewRows = 200f;

        /// <summary>The .MAT library the fragment meshes' material names resolve against.</summary>
        public const string MaterialId = "cars.mat";

        [SerializeField] RaceSession session;
        [SerializeField] Camera viewCamera;

        [Tooltip("The palette the particles' pixel indices resolve through; empty = the track's own.")]
        [SerializeField] string paletteId = "";

        sealed class MeshAsset
        {
            public Mesh Mesh;
            public Material[] Materials;
        }

        sealed class Fragment
        {
            public GameObject Object;
            public MeshFilter Filter;
            public MeshRenderer Renderer;
        }

        sealed class Burst
        {
            public GameObject Root;
            public SpriteRenderer Vertical;
            public SpriteRenderer Horizontal;
        }

        readonly Dictionary<string, MeshAsset> _meshes = new Dictionary<string, MeshAsset>(StringComparer.OrdinalIgnoreCase);
        readonly List<Fragment> _fragments = new List<Fragment>();
        readonly List<SpriteRenderer> _particles = new List<SpriteRenderer>();
        readonly List<Burst> _bursts = new List<Burst>();

        Sprite _unit;
        Texture2D _unitTexture;

        byte[] _records;
        int _recordCount;
        bool _ready;

        public RaceSession Session
        {
            get => session;
            set => session = value;
        }

        public Camera ViewCamera
        {
            get => viewCamera;
            set => viewCamera = value;
        }

        public string PaletteId
        {
            get => paletteId;
            set => paletteId = value;
        }

        /// <summary>How many pool records the presenter looked at on the last draw.</summary>
        public int RecordCount => _recordCount;

        /// <summary>How many fragment meshes the last draw enabled.</summary>
        public int FragmentCount
        {
            get
            {
                int n = 0;
                foreach (Fragment fragment in _fragments)
                    if (fragment != null && fragment.Object != null && fragment.Object.activeSelf) n++;
                return n;
            }
        }

        /// <summary>How many particle billboards the last draw enabled.</summary>
        public int ParticleCount
        {
            get
            {
                int n = 0;
                foreach (SpriteRenderer particle in _particles)
                    if (particle != null && particle.enabled) n++;
                return n;
            }
        }

        /// <summary>The mesh drawn for a record, or null when it has none.</summary>
        public Mesh FragmentMesh(int record) =>
            record >= 0 && record < _fragments.Count && _fragments[record] != null
                ? _fragments[record].Filter.sharedMesh : null;

        /// <summary>The scale the fragment of a record was last drawn at.</summary>
        public float FragmentScaleOf(int record) =>
            record >= 0 && record < _fragments.Count && _fragments[record] != null
                   && _fragments[record].Object != null
                ? _fragments[record].Object.transform.localScale.x : 0f;

        /// <summary>The GameObject a record's fragment is drawn with, or null when it has none.</summary>
        public GameObject FragmentObject(int record) =>
            record >= 0 && record < _fragments.Count && _fragments[record] != null
                ? _fragments[record].Object : null;

        /// <summary>The billboard drawn for a record, or null when it has none.</summary>
        public SpriteRenderer Particle(int record) =>
            record >= 0 && record < _particles.Count ? _particles[record] : null;

        /// <summary>How many crossed-line bursts the last draw enabled.</summary>
        public int BurstCount
        {
            get
            {
                int n = 0;
                foreach (Burst burst in _bursts)
                    if (burst != null && burst.Root != null && burst.Root.activeSelf) n++;
                return n;
            }
        }

        /// <summary>The root of a record's crossed-line burst, or null when it has none.</summary>
        public GameObject BurstObject(int record) =>
            record >= 0 && record < _bursts.Count && _bursts[record] != null ? _bursts[record].Root : null;

        // --- the draw bodies (the whole classification) ---------------------------------------------

        /// <summary>
        /// The draw body of a weapon's own model, `FUN_0005C2C6`'s entry at `0x5C316`: it runs the *same*
        /// model path as the debris (`FUN_000271B0`, `FUN_0002701E`, `FUN_00025D5C`, `FUN_0002723A`,
        /// `FUN_00026FDC`, `FUN_00027266`, `FUN_00025D3F`, `FUN_00025D80`) and it is what carries the
        /// impact model - measured in the live pool: `pic=0x12e` = **`FRAG.SHP`**, half-size 0, i.e. the
        /// `+.SHP`'s own header bounds.  A record of this family is a fragment as far as drawing goes.
        /// </summary>
        public const uint ImpactDrawBody = 0x5C316;

        /// <summary>`0x1FB0C`: the record is drawn as a mesh in its own attitude.</summary>
        public static bool IsFragmentDraw(uint draw) =>
            draw == FragmentDrawBody || draw == ImpactDrawBody;

        /// <summary>`0x27DA2` / `0x27DB6`: the camera-facing sprite square.</summary>
        public static bool IsParticleDraw(uint draw) =>
            draw == ParticleDrawBody || draw == ParticleQueuedDrawBody ||
            draw == ParticleBurstDrawBody;

        /// <summary>`0x2823E` / `0x28253`: the two crossed lines, turned by the low word of `+0x30`.</summary>
        public static bool IsRotatedParticleDraw(uint draw) =>
            draw == RotatedParticleDrawBody || draw == RotatedQueuedDrawBody;

        /// <summary>Whether a draw body is one of the effects this component presents.</summary>
        public static bool IsEffectDraw(uint draw) =>
            IsFragmentDraw(draw) || IsParticleDraw(draw) || IsRotatedParticleDraw(draw);

        /// <summary>
        /// The scale a debris fragment is drawn at.  `RaceSession.CraftScale` is the true one (one `.TRC`
        /// pool word to one world unit, so a `.SHP` vertex `/64` then `/1024`), and it is right: a plate of
        /// a craft is a *small* thing - `R2FRG50.SHP` is 0x9A pool words across, `R3FRG50.SHP` 0x13D, and
        /// the craft itself 0x36F8 - so on the original's 200-row view a plate at close range covers one or
        /// two rows and further away less than one.  The original's span filler still lights the pixels a
        /// polygon covers, but Unity's rasteriser *drops* a mesh smaller than a pixel, so at a higher
        /// resolution the whole impact would disappear.  The floor keeps every fragment at least one
        /// original row across - the share of the view it has on the original's screen - and leaves it at
        /// its measured size whenever that is already bigger.
        /// </summary>
        /// <param name="craftScale">`RaceSession.CraftScale`: mesh units to world units.</param>
        /// <param name="meshExtent">The mesh's largest local bound.</param>
        /// <param name="distance">From the camera to the record's position, world units.</param>
        /// <param name="fieldOfView">The view camera's vertical field of view, degrees.</param>
        public static float FragmentScale(float craftScale, float meshExtent, float distance, float fieldOfView)
        {
            if (meshExtent <= 0f || distance <= 0f || fieldOfView <= 0f || fieldOfView >= 180f) return craftScale;
            float rowsPerWorld = OriginalViewRows / (2f * distance * Mathf.Tan(fieldOfView * 0.5f * Mathf.Deg2Rad));
            float floorScale = 1f / (rowsPerWorld * meshExtent);
            return floorScale > craftScale ? floorScale : craftScale;
        }

        /// <summary>One original row, in world units, at a distance under a field of view.</summary>
        public static float RowSize(float distance, float fieldOfView) =>
            2f * distance * Mathf.Tan(fieldOfView * 0.5f * Mathf.Deg2Rad) / OriginalViewRows;

        /// <summary>
        /// Lifts a primitive's world size to at least one row of the original's view: a spark is
        /// `0x3D0` half-size (0.03 world units, `FUN_0004FD93` passes it) and the sprite squares an
        /// effect record carries measure `0x200`..`0x3b0`, so at a few units the original draws them as
        /// a couple of pixels - and a rasteriser drops anything smaller than a pixel entire.
        /// </summary>
        public static float SizeFloor(float worldSize, float distance, float fieldOfView)
        {
            if (worldSize <= 0f || distance <= 0f || fieldOfView <= 0f || fieldOfView >= 180f) return worldSize;
            float row = RowSize(distance, fieldOfView);
            return worldSize < row ? row : worldSize;
        }

        /// <summary>The largest dimension of a mesh's local bounds.</summary>
        public static float Extent(Mesh mesh)
        {
            if (mesh == null) return 0f;
            Vector3 size = mesh.bounds.size;
            return Mathf.Max(size.x, Mathf.Max(size.y, size.z));
        }

        /// <summary>
        /// The square's side in world units: `FUN_00019ACC` draws at +/-the half-size, so twice it.
        /// (The pickups' `FUN_00042B99` passes the same +/-r to the same routine.)
        /// </summary>
        public static float SideOf(int halfSize) => RacePickups.SideOf(halfSize);

        /// <summary>The sprite square's turn about the view axis, in degrees (0x4000 = 90).</summary>
        public static float SpriteAngleOf(int angleWord) => angleWord * AngleDegrees;

        /// <summary>
        /// `FUN_00028253`'s cross orientation: the two chords are the camera plane's vertical and
        /// horizontal axes, turned by the low word of `+0x30`.  Screen rows run downward, so a
        /// positive turn in the original is a positive rotation about Unity's camera-local +Z.
        /// </summary>
        public static Quaternion BurstRotation(Quaternion facing, int angleWord) =>
            facing * Quaternion.Euler(0f, 0f, SpriteAngleOf(angleWord));

        /// <summary>
        /// Points the presenter at a block of 0xAE-byte records.  <see cref="TryReadRecords"/> calls it
        /// with the machine's pool every draw; the edit-mode test uses it to feed records without a
        /// machine or a content store.
        /// </summary>
        public void LoadRecords(byte[] records, int count)
        {
            _records = records;
            _recordCount = records == null || records.Length < count * EntityRecordTable.Stride ? 0 : count;
        }

        /// <summary>Whether a record is drawn as a debris fragment mesh.</summary>
        public bool IsFragment(int record) =>
            record >= 0 && record < _recordCount && Live(record) && IsFragmentDraw(DrawBody(record));

        /// <summary>Whether a record is drawn as a sprite square or a crossed-line burst.</summary>
        public bool IsParticle(int record) =>
            record >= 0 && record < _recordCount && Live(record) &&
            (IsParticleDraw(DrawBody(record)) || IsRotatedParticleDraw(DrawBody(record)));

        /// <summary>Whether a record is one of the effects at all.</summary>
        public bool IsEffect(int record) =>
            record >= 0 && record < _recordCount && Live(record) && IsEffectDraw(DrawBody(record));

        /// <summary>
        /// The word at `+0x30` - the picture of a fragment (an `.SHP`) and of a sprite square (a
        /// `.SPR`), the turn of a crossed-line burst.  The field is a dword and only the word is written: the
        /// create call stores `BP` into it (`MOV BP,word[0x1f79e]` then `MOV [ESI+0x30],EBP`), so the
        /// high half is whatever the caller carried - two live fragments read `0x110187` and `0x11018a`
        /// for the words 0x187/0x18a.
        /// </summary>
        public int PictureWord(int record) => U16(record, 0x30);

        /// <summary>
        /// `+0x30` of a **sprite** square (`0x27DB6`/`0x27DA2`): the sprite handle.  `FUN_00019ACC` is
        /// handed the whole dword and reads the handle from it (measured: `0x00040240` is SMKBLK6.SPR,
        /// `0x03f8025b` is FIRE3.SPR; the high half is the caller's `BP`).  The turned family has no
        /// picture at all - it draws crossed lines - so this is 0 there.
        /// </summary>
        public int SpriteHandle(int record) =>
            IsRotatedParticleDraw(DrawBody(record)) ? 0 : PictureWord(record);

        /// <summary>
        /// `+0x30` of a **turned burst** (`0x28253`/`0x2823E`): the turn, in the low word.  The shape
        /// is not a picture: `FUN_00028253` computes the endpoints of two crossed one-pixel lines
        /// from the sine and cosine of this word (`FUN_00023270` / `0x2329D`, 0x4000 = a right angle)
        /// and draws them with `FUN_0002CDA9` (the line rasteriser `FUN_0002CDBE`), coloured `BP`,
        /// here the **high** word of the same dword.  Measured: twenty-two records of one burst all
        /// read `0x00b5????`, the high word the burst's ink and the low word a turn in
        /// 0x0193..0x1ee5.  `FUN_000281B0` rewrites only the turn every frame.
        /// </summary>
        public int TurnOf(int record) =>
            IsRotatedParticleDraw(DrawBody(record)) ? PictureWord(record) : 0;

        /// <summary>`+0x32`: the burst's ink, a palette index (see <see cref="TurnOf"/>).</summary>
        public int FillColour(int record) =>
            IsRotatedParticleDraw(DrawBody(record)) ? U16(record, 0x32) : 0;

        /// <summary>`+0x34`: the square's half-size (16.16) - the mesh path ignores it.</summary>
        public int HalfSizeOf(int record) => I32(record, 0x34);

        /// <summary>The record's position in world units (the presentation's own mapping).</summary>
        public Vector3 PositionOf(int record) =>
            new Vector3(I32(record, 0x14) * PositionScale, I32(record, 0x18) * PositionScale,
                        I32(record, 0x1C) * PositionScale);

        /// <summary>
        /// The record's attitude - the +0x48 basis, three rows of three 16-bit words with 0x4000 = 1
        /// (right, up, forward), the same matrix the vehicle update maintains and the camera copies.
        /// </summary>
        public Quaternion RotationOf(int record)
        {
            var forward = new Vector3(I16(record, 0x48 + 6), I16(record, 0x48 + 7), I16(record, 0x48 + 8));
            var up = new Vector3(I16(record, 0x48 + 3), I16(record, 0x48 + 4), I16(record, 0x48 + 5));
            if (forward.sqrMagnitude < 1e-6f || up.sqrMagnitude < 1e-6f) return Quaternion.identity;
            return Quaternion.LookRotation(forward, up);
        }

        void OnDestroy()
        {
            foreach (Fragment fragment in _fragments)
                if (fragment != null && fragment.Object != null) Destroy(fragment.Object);
            _fragments.Clear();
            foreach (SpriteRenderer particle in _particles)
                if (particle != null) Destroy(particle.gameObject);
            _particles.Clear();
            foreach (Burst burst in _bursts)
                if (burst != null && burst.Root != null) Destroy(burst.Root);
            _bursts.Clear();
            foreach (MeshAsset asset in _meshes.Values)
            {
                if (asset == null) continue;
                if (asset.Mesh != null) Destroy(asset.Mesh);
                foreach (Material material in asset.Materials)
                    if (material != null) Destroy(material);
            }
            _meshes.Clear();
            if (_unit != null) Destroy(_unit);
            if (_unitTexture != null) Destroy(_unitTexture);
        }

        void LateUpdate()
        {
            if (session == null) session = FindFirstObjectByType<RaceSession>();
            if (viewCamera == null) viewCamera = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();
            if (session == null || !TryReadRecords())
            {
                HideAll();
                return;
            }

            _ready = ContentRuntime.Ready && ContentRuntime.Store != null;
            Quaternion facing = viewCamera != null ? viewCamera.transform.rotation : Quaternion.identity;

            for (int record = 0; record < _recordCount; record++)
            {
                if (!IsEffect(record))
                {
                    Hide(record);
                    continue;
                }

                if (IsFragment(record))
                {
                    string name = _ready ? GameResourceTable.NameOf(session.Machine, FragmentPicture(record)) : null;
                    if (name == null) Hide(record);
                    else PlaceFragment(record, name);
                }
                else if (IsRotatedParticleDraw(DrawBody(record)))
                {
                    PlaceBurst(record, facing);
                }
                else
                {
                    string name = _ready ? GameResourceTable.NameOf(session.Machine, SpriteHandle(record)) : null;
                    if (name == null) Hide(record);
                    else PlaceParticle(record, name, facing);
                }
            }
        }

        /// <summary>
        /// `+0x30` of a fragment: the word of the dword (the create call stores `BP` into it, so a live
        /// fragment reads `0x110187` for the word `0x187`), which is an `.SHP` handle.
        /// </summary>
        int FragmentPicture(int record) => PictureWord(record);

        void PlaceFragment(int record, string name)
        {
            MeshAsset asset = MeshFor(name);
            // a fragment is a SHP in the mesh path, so a name that is not a mesh (or cannot be read)
            // leaves the record undrawn rather than drawing it with the wrong primitive
            if (asset == null)
            {
                HideParticle(record);
                return;
            }

            Fragment fragment = FragmentFor(record);
            Transform t = fragment.Object.transform;
            t.position = PositionOf(record);
            t.rotation = RotationOf(record);
            // the plate keeps its measured size until that would fall below one row of the original's
            // 200-row view, which is where Unity's rasteriser would drop it entirely (FragmentScale)
            float fieldOfView = viewCamera != null ? viewCamera.fieldOfView : 0f;
            float distance = viewCamera != null
                ? Vector3.Distance(t.position, viewCamera.transform.position) : 0f;
            t.localScale = Vector3.one * FragmentScale(RaceSession.CraftScale, Extent(asset.Mesh),
                                                      distance, fieldOfView);
            fragment.Filter.sharedMesh = asset.Mesh;
            fragment.Renderer.sharedMaterials = asset.Materials;
            fragment.Object.SetActive(true);
            HideParticle(record);
            HideBurst(record);
        }

        void PlaceParticle(int record, string name, Quaternion facing)
        {
            Sprite sprite = _ready ? HudContent.Sprite(name, PaletteIdForTrack()) : null;
            if (sprite == null)
            {
                HideFragment(record);
                return;
            }

            int half = HalfSizeOf(record);
            if (half <= 0) half = RacePickups.DefaultHalfSize;

            SpriteRenderer renderer = ParticleFor(record);
            Transform t = renderer.transform;
            t.position = PositionOf(record);
            t.rotation = facing;   // FUN_00019ACC builds the square in the camera's own axes
            float side = SideOf(half);
            float grow = Growth(side, t.position);
            t.localScale = RacePickups.ScaleFor(side, sprite.texture.width, sprite.texture.height) * grow;
            renderer.sprite = sprite;
            renderer.color = Color.white;
            renderer.enabled = true;
            HideFragment(record);
            HideBurst(record);
        }

        /// <summary>
        /// The turned burst (`0x28253`): not a picture but two crossed one-pixel lines -
        /// `FUN_0002CDA9` is the line rasteriser, and its colour argument is the high word of
        /// `+0x30`.  At turn 0 the chords are vertical and horizontal; the low word rolls them about
        /// the view axis.  Each bar is lifted to one row thick and the chord length keeps the
        /// one-row visibility floor.
        /// </summary>
        void PlaceBurst(int record, Quaternion facing)
        {
            int half = HalfSizeOf(record);
            if (half <= 0) half = RacePickups.DefaultHalfSize;

            Burst burst = BurstFor(record);
            Transform root = burst.Root.transform;
            root.position = PositionOf(record);
            root.rotation = BurstRotation(facing, TurnOf(record));

            float side = SideOf(half);
            float distance = viewCamera != null
                ? Vector3.Distance(root.position, viewCamera.transform.position) : 0f;
            float fov = viewCamera != null ? viewCamera.fieldOfView : 0f;
            float length = SizeFloor(side, distance, fov);
            float thickness = distance > 0f && fov > 0f && fov < 180f
                ? RowSize(distance, fov)
                : Mathf.Max(side * 0.05f, 1e-4f);
            if (length <= 0f) length = thickness;

            Sprite sprite = UnitSprite();
            burst.Vertical.sprite = sprite;
            burst.Horizontal.sprite = sprite;
            burst.Vertical.transform.localScale = new Vector3(thickness, length, 1f);
            burst.Horizontal.transform.localScale = new Vector3(length, thickness, 1f);

            Color colour = HudContent.Colour(HudContent.Palette(PaletteIdForTrack()), FillColour(record),
                                             new Color32(255, 255, 255, 255));
            burst.Vertical.color = colour;
            burst.Horizontal.color = colour;
            burst.Vertical.enabled = true;
            burst.Horizontal.enabled = true;
            burst.Root.SetActive(true);
            HideFragment(record);
            HideParticle(record);
        }

        /// <summary>
        /// How much a primitive of this world size has to grow to keep one row of the original's view
        /// (<see cref="SizeFloor"/>); 1 when the camera is missing or the primitive is already bigger.
        /// </summary>
        float Growth(float worldSize, Vector3 position)
        {
            if (worldSize <= 0f || viewCamera == null) return 1f;
            float distance = Vector3.Distance(position, viewCamera.transform.position);
            return SizeFloor(worldSize, distance, viewCamera.fieldOfView) / worldSize;
        }

        /// <summary>A 1x1 white sprite one world unit across, for the crossed-line bars.</summary>
        Sprite UnitSprite()
        {
            if (_unit != null) return _unit;
            var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false)
            {
                name = "Slipstream effect",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            texture.SetPixel(0, 0, Color.white);
            texture.Apply(false);
            _unitTexture = texture;
            _unit = Sprite.Create(texture, new Rect(0f, 0f, 1f, 1f), new Vector2(0.5f, 0.5f), 1f, 0,
                                  SpriteMeshType.FullRect);
            _unit.name = "effect bar";
            return _unit;
        }

        void Hide(int record)
        {
            HideFragment(record);
            HideParticle(record);
            HideBurst(record);
        }

        void HideFragment(int record)
        {
            if (record >= 0 && record < _fragments.Count && _fragments[record] != null &&
                _fragments[record].Object != null)
                _fragments[record].Object.SetActive(false);
        }

        void HideParticle(int record)
        {
            if (record >= 0 && record < _particles.Count && _particles[record] != null)
                _particles[record].enabled = false;
        }

        void HideBurst(int record)
        {
            if (record < 0 || record >= _bursts.Count || _bursts[record] == null) return;
            Burst burst = _bursts[record];
            if (burst.Vertical != null) burst.Vertical.enabled = false;
            if (burst.Horizontal != null) burst.Horizontal.enabled = false;
            if (burst.Root != null) burst.Root.SetActive(false);
        }

        void HideAll()
        {
            foreach (Fragment fragment in _fragments)
                if (fragment != null && fragment.Object != null) fragment.Object.SetActive(false);
            foreach (SpriteRenderer particle in _particles)
                if (particle != null) particle.enabled = false;
            foreach (Burst burst in _bursts)
            {
                if (burst == null) continue;
                if (burst.Vertical != null) burst.Vertical.enabled = false;
                if (burst.Horizontal != null) burst.Horizontal.enabled = false;
                if (burst.Root != null) burst.Root.SetActive(false);
            }
        }

        Fragment FragmentFor(int record)
        {
            while (_fragments.Count <= record) _fragments.Add(null);
            Fragment fragment = _fragments[record];
            if (fragment != null) return fragment;

            var go = new GameObject("Fragment " + record);
            go.transform.SetParent(transform, false);
            fragment = new Fragment
            {
                Object = go,
                Filter = go.AddComponent<MeshFilter>(),
                Renderer = go.AddComponent<MeshRenderer>(),
            };
            fragment.Renderer.shadowCastingMode = ShadowCastingMode.Off;
            fragment.Renderer.receiveShadows = false;
            go.SetActive(false);
            _fragments[record] = fragment;
            return fragment;
        }

        SpriteRenderer ParticleFor(int record)
        {
            while (_particles.Count <= record) _particles.Add(null);
            SpriteRenderer renderer = _particles[record];
            if (renderer != null) return renderer;

            var go = new GameObject("Effect " + record);
            go.transform.SetParent(transform, false);
            renderer = go.AddComponent<SpriteRenderer>();
            renderer.enabled = false;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            _particles[record] = renderer;
            return renderer;
        }

        Burst BurstFor(int record)
        {
            while (_bursts.Count <= record) _bursts.Add(null);
            Burst burst = _bursts[record];
            if (burst != null) return burst;

            var root = new GameObject("Burst " + record);
            root.transform.SetParent(transform, false);
            burst = new Burst { Root = root };
            burst.Vertical = BurstBar(root.transform, "Vertical");
            burst.Horizontal = BurstBar(root.transform, "Horizontal");
            root.SetActive(false);
            _bursts[record] = burst;
            return burst;
        }

        static SpriteRenderer BurstBar(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var renderer = go.AddComponent<SpriteRenderer>();
            renderer.enabled = false;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return renderer;
        }

        string PaletteIdForTrack()
        {
            if (!string.IsNullOrEmpty(paletteId)) return paletteId;
            int track = session != null ? session.TrackId : RaceSession.DefaultTrackId;
            return ContentRequirements.TrackName(track).ToLowerInvariant() + ".pal";
        }

        /// <summary>
        /// The mesh for a fragment name, built from the user's archive through the same pipeline a
        /// ship part takes (ShpFile -> ShpMeshBuilder -> the race's CARS.MAT and track palette).
        /// </summary>
        MeshAsset MeshFor(string name)
        {
            MeshAsset cached;
            if (_meshes.TryGetValue(name, out cached)) return cached;

            ContentId id;
            if (!ContentId.TryParse(name, out id)) return null;

            byte[] bytes;
            ContentProblem problem;
            if (!ContentRuntime.Store.TryRead(id, out bytes, out problem))
            {
                Debug.LogWarning("RaceEffects: cannot read " + id + " (" + problem + ")", this);
                _meshes[name] = null;
                return null;
            }

            var parsed = ShpFile.Parse(bytes, id.FileName);
            if (!parsed.Ok)
            {
                Debug.LogWarning("RaceEffects: " + parsed.Problem, this);
                _meshes[name] = null;
                return null;
            }

            MaterialFile materials = null;
            ContentId materialId;
            if (ContentId.TryParse(MaterialId, out materialId) &&
                ContentRuntime.Store.TryRead(materialId, out bytes, out problem))
            {
                var parsedMaterials = MaterialFile.Parse(bytes, materialId.FileName);
                if (parsedMaterials.Ok) materials = parsedMaterials.Value;
            }

            PaletteFile palette = HudContent.Palette(PaletteIdForTrack());
            if (palette == null) return null;   // no LUT, no mesh - the palette indexes are meaningless
            var built = ShpMeshBuilder.Build(parsed.Value, materials, id.FileName);

            var shader = Shader.Find("Slipstream/PaletteLit");
            if (shader == null) shader = Shader.Find("Unlit/Color");
            var lut = ShpMeshBuilder.PaletteTexture(palette, id.FileName + " palette");
            var slots = new Material[built.Groups.Count];
            for (int i = 0; i < built.Groups.Count; i++)
            {
                var material = new Material(shader) { name = id.FileName + " " + built.Groups[i].Name };
                material.SetTexture("_MainTex", lut);
                ShipShading.Configure(material, built.Groups[i]);
                slots[i] = material;
            }

            var asset = new MeshAsset { Mesh = built.Mesh, Materials = slots };
            _meshes[name] = asset;
            return asset;
        }

        /// <summary>
        /// The records to present: the pool's own slots.  A ten-car race builds ten cars and then the
        /// track's pickups, so the effect records are past the simulation contract's window on a wider
        /// pool; the machine's own list is the authority.  A trace has no machine and falls back to the
        /// contract's records.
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
            Buffer.BlockCopy(state.Entities.Raw, 0, _records, 0, EntityRecordTable.Bytes);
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
