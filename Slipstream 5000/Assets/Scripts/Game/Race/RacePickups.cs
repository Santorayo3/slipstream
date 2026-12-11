// The race's pickups - the flying bonus icons the player flies through (docs/race-screen.md
// section 12).  Everything here is the original's own number, named with its site:
//
//   * the six pictures.  `FUN_00042A67` loads `BONUS*.SPR`, indices 0..5, into the handle array at
//     `0x42A5B` (one call to the wildcard loader with a first index of 0 and a count of 6).  The
//     archive's BONUS0..5 are all 65x63 with transparent index 0, and a dump of the six loaded
//     entries proved the order is numeric - handle `0x13F` is BONUS0 and `0x144` is BONUS5 - even
//     though the archive holds BONUS4 before BONUS3.
//   * the placement.  The race body `FUN_000586F2` walks the track's own 16-byte list at
//     `[0x5502C + 4 * track]` (`0x55058` for track 6, CAN - the screen's *Arizona*, 14 records) and
//     calls `FUN_00042A9A` with `{x, y, z, type}`; the type `-1` picks a random entry from the
//     tables at `0x42A1C`/`0x42A34`, type 4 becomes 2 outside a Championship, and in a two-player
//     race types 0 and 1 become 2.  The positions are raw 16.16 in the entity records' own units
//     (a running Arizona race's 14 pickups sit at exactly the table's values).
//   * the object.  An entity record whose **draw body** (`+0x3C`) is `0x42B99`, with the picture
//     handle at `+0x30`, the square's half-size at `+0x34` (`0x1C98` = 7320), the type at `+0x60`
//     and the lifetime at `+0x64` (`-1` = forever; `FUN_00042BD5` is the per-frame body that counts
//     it down and frees the record).
//   * the picture.  `0x42B99` projects the position (`FUN_0002701E`) and calls `FUN_00019ACC` with
//     `EDX = +0x34`; that routine builds a camera-space square at ±EDX around the point and
//     stretches the whole picture into it (the four-corner path's uv table is
//     `(0,0x4000) (0,0) (0x4000,0) (0x4000,0x4000)` over `(x±r, y±r)`, i.e. the whole image upright;
//     the two-point path builds the same rect from `(x-r, y+r)` to `(x+r, y-r)`).  So the billboard
//     is a camera-facing square of side `2r`, centred on the entity, the picture stretched to fill
//     it - not a world-up billboard and not an aspect-preserving one.
//   * the colour.  The picture is an 8-bit index image and the race's DAC holds the track's `.PAL`,
//     so it resolves through the same palette the track's own surfaces use.
//
// A Unity camera has a real depth buffer, so a pickup behind a wall is hidden here where the
// original paints the sprite over it - the same Tier B presentation difference the clouds already
// carry (docs/race-screen.md sections 10 and 12).
using System.Collections.Generic;
using Slipstream.Content;
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.Rendering;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Race pickups")]
    [DefaultExecutionOrder(100)] // after RaceCamera, which writes the camera pose in LateUpdate
    public sealed class RacePickups : MonoBehaviour
    {
        /// <summary>The draw body of a bonus pickup: `FUN_00042B99`, the sprite billboard.</summary>
        public const uint PickupDrawBody = 0x42B99u;

        /// <summary>The per-frame body of a bonus pickup (`FUN_00042BD5`, the lifetime countdown).</summary>
        public const uint PickupUpdateBody = 0x42BD5u;

        /// <summary>How many pictures the original loads: `BONUS0`..`BONUS5`.</summary>
        public const int PictureCount = 6;

        /// <summary>`+0x34` on every bonus: 0x1C98 = 7320, the camera-space half-size of the square.</summary>
        public const int DefaultHalfSize = 0x1C98;

        /// <summary>Entity positions are 16.16 guest units, and 65536 of those are one world unit.</summary>
        public const float PositionScale = 1f / 65536f;

        /// <summary>The sprite's pixels per unit, so a picture pixel is 1/100 of a world unit.</summary>
        public const float PixelsPerUnit = 100f;

        /// <summary>`[0x26628]`: the entity pool's base address; `[0x26632]`: its slot count.</summary>
        public const int PoolPointerAddress = 0x26628;
        public const int PoolCountAddress = 0x26632;

        /// <summary>A cap on `[0x26632]`, so a wild count word cannot ask for an unbounded read.</summary>
        public const int MaxRecords = 256;

        [SerializeField] RaceSession session;
        [SerializeField] Camera viewCamera;

        sealed class Picture
        {
            public Sprite Sprite;
            public Texture2D Texture;
            public int Width;
            public int Height;
        }

        readonly Picture[] _pictures = new Picture[PictureCount];
        readonly List<SpriteRenderer> _slots = new List<SpriteRenderer>();

        byte[] _records;
        int _recordCount;
        bool _buildTried;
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

        /// <summary>How many pictures were loaded from the archive (0 when the content is not up).</summary>
        public int PictureLoadedCount
        {
            get
            {
                int n = 0;
                foreach (Picture picture in _pictures)
                    if (picture != null) n++;
                return n;
            }
        }

        /// <summary>How many pool records the presenter looked at on the last draw.</summary>
        public int RecordCount => _recordCount;

        /// <summary>How many billboards the last draw enabled (one per live pickup record).</summary>
        public int VisibleCount
        {
            get
            {
                int n = 0;
                foreach (SpriteRenderer slot in _slots)
                    if (slot != null && slot.enabled) n++;
                return n;
            }
        }

        /// <summary>The billboard drawn for a record, or null when it has none yet.</summary>
        public SpriteRenderer Billboard(int record) =>
            record >= 0 && record < _slots.Count ? _slots[record] : null;

        /// <summary>The billboard's side in world units: `FUN_00019ACC` draws a square at ±half-size.</summary>
        public static float SideOf(int halfSize) => 2f * halfSize * PositionScale;

        /// <summary>
        /// The local scale that stretches a `width` x `height` picture to fill the square.  The
        /// original's quad is square whatever the picture's aspect, so the two axes differ.
        /// </summary>
        public static Vector3 ScaleFor(float side, int width, int height) =>
            new Vector3(side * PixelsPerUnit / width, side * PixelsPerUnit / height, 1f);

        /// <summary>The picture a bonus type draws: `BONUS&lt;type&gt;.SPR` (handle 0x13F + type).</summary>
        public static ContentId PictureOf(int type) => ContentId.FromEntry("BONUS" + type, ".SPR");

        /// <summary>
        /// Points the presenter at a block of 0xAE-byte records.  <see cref="TryReadRecords"/> calls it
        /// with the machine's pool every draw; the edit-mode test uses it to feed one record without a
        /// machine or a content store.
        /// </summary>
        public void LoadRecords(byte[] records, int count)
        {
            _records = records;
            _recordCount = records == null || records.Length < count * EntityRecordTable.Stride ? 0 : count;
        }

        /// <summary>Whether a record is one of these billboards: live, and its draw body is `0x42B99`.</summary>
        public bool IsPickup(int record) =>
            record >= 0 && record < _recordCount && Live(record) && DrawBody(record) == PickupDrawBody;

        /// <summary>`+0x34` of a record: the half-size the original draws it at (0x1C98 on a bonus).</summary>
        public int HalfSizeOf(int record) => SpriteHalfSize(record);

        /// <summary>`+0x60` of a record: the bonus type, 0..5 (the picture index).</summary>
        public int TypeOf(int record) => BonusType(record);

        /// <summary>The record's position in world units (the presentation's own mapping).</summary>
        public Vector3 PositionOf(int record) =>
            new Vector3(I32(record, 0x14) * PositionScale, I32(record, 0x18) * PositionScale,
                        I32(record, 0x1C) * PositionScale);

        void OnDestroy()
        {
            foreach (SpriteRenderer slot in _slots)
                if (slot != null) Destroy(slot.gameObject);
            _slots.Clear();
            foreach (Picture picture in _pictures)
            {
                if (picture == null) continue;
                if (picture.Sprite != null) Destroy(picture.Sprite);
                if (picture.Texture != null) Destroy(picture.Texture);
            }
        }

        void LateUpdate()
        {
            if (session == null) session = FindFirstObjectByType<RaceSession>();
            if (viewCamera == null) viewCamera = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();
            if (session == null || viewCamera == null)
            {
                HideAll();
                return;
            }

            if (!_buildTried) _buildTried = TryBuild();
            if (!_ready || session.State == null || !TryReadRecords())
            {
                HideAll();
                return;
            }

            Quaternion facing = viewCamera.transform.rotation;
            for (int record = 0; record < _recordCount; record++)
            {
                SpriteRenderer renderer = SlotFor(record);
                int type = IsPickup(record) ? BonusType(record) : -1;
                Picture picture = type >= 0 && type < PictureCount ? _pictures[type] : null;
                if (picture == null)
                {
                    renderer.enabled = false;
                    continue;
                }

                int half = SpriteHalfSize(record);
                if (half <= 0) half = DefaultHalfSize;

                Transform t = renderer.transform;
                t.position = PositionOf(record);
                t.rotation = facing;
                t.localScale = ScaleFor(SideOf(half), picture.Width, picture.Height);
                renderer.sprite = picture.Sprite;
                renderer.enabled = true;
            }
        }

        void HideAll()
        {
            foreach (SpriteRenderer slot in _slots)
                if (slot != null) slot.enabled = false;
        }

        SpriteRenderer SlotFor(int record)
        {
            while (_slots.Count <= record)
            {
                var go = new GameObject("Pickup " + _slots.Count);
                go.transform.SetParent(transform, false);
                var renderer = go.AddComponent<SpriteRenderer>();
                renderer.enabled = false;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                _slots.Add(renderer);
            }
            return _slots[record];
        }

        /// <summary>
        /// The records to present: the pool's own slots.  The simulation contract carries the first
        /// twenty (`RaceState.Entities`), but a Single Race builds ten cars and then the track's
        /// pickups, so on track 6 the fourteen bonuses live in records 11..24 - present them from the
        /// parked machine's pool.  A trace has no machine and falls back to the contract's twenty.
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

        /// <summary>Loads the six pictures once the content store is up.  False means "try again next frame".</summary>
        bool TryBuild()
        {
            if (!ContentRuntime.Ready || ContentRuntime.Store == null) return false;

            // The race's DAC holds the track's palette (docs/race-screen.md section 12), so the icons
            // resolve through it like the track's own textured surfaces do.
            int track = session != null ? session.TrackId : RaceSession.DefaultTrackId;
            PaletteFile palette = HudContent.Palette(
                ContentRequirements.TrackName(track).ToLowerInvariant() + ".pal");

            for (int type = 0; type < PictureCount; type++)
            {
                ContentId id = PictureOf(type);
                byte[] bytes;
                ContentProblem problem;
                if (!ContentRuntime.Store.TryRead(id, out bytes, out problem))
                {
                    Debug.LogWarning("RacePickups: cannot read " + id + " (" + problem + ")", this);
                    continue;
                }

                var parsed = SpriteFile.Parse(bytes, id.FileName);
                if (!parsed.Ok)
                {
                    Debug.LogWarning("RacePickups: " + id + ": " + parsed.Problem, this);
                    continue;
                }

                Texture2D texture = SpriteTexture.Build(parsed.Value, palette, id.FileName);
                if (texture == null) continue;
                Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height),
                                              new Vector2(0.5f, 0.5f), PixelsPerUnit, 0,
                                              SpriteMeshType.FullRect);
                sprite.name = id.FileName;
                _pictures[type] = new Picture
                {
                    Sprite = sprite,
                    Texture = texture,
                    Width = texture.width,
                    Height = texture.height,
                };
            }

            _ready = true;
            return true;
        }

        // --- the record's own words (0xAE-byte records, offsets from docs/formats/records.md) ------

        bool Live(int record) => U16(record, 0x00) != 0;
        uint DrawBody(int record) => U32(record, 0x3C);
        int SpriteHalfSize(int record) => I32(record, 0x34);
        int BonusType(int record) => I32(record, 0x60);

        int At(int record, int offset) => record * EntityRecordTable.Stride + offset;

        ushort U16(int record, int offset)
        {
            int at = At(record, offset);
            return (ushort)(_records[at] | (_records[at + 1] << 8));
        }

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
