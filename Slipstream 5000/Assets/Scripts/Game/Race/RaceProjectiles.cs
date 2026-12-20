// The weapons' projectiles, transcribed from the shot body (docs/race-screen.md section 7.4).
//
// A shot is an ordinary entity record whose per-frame body is 0x5C481 - measured in the pool right
// after a trigger pull: +0x38 = 0x5C481, +0x3C (draw body) and +0x30 (picture) are 0, which is why
// the sprite pass FUN_00026BA1 (it requires both) never draws one.  Instead the shot's own body
// serves the race loop's second pass: FUN_00026967 walks the entity list and sends message 0x105 to
// every record that has a body, and the shot's 0x105 branch (0x5C4BB) projects the record and queues
// a 0x1C-byte entry in FUN_0003D4B7's draw queue (0x30 slots, 6 dwords + one word).  That word is
// 0xFD00FE: palette index 0xFE (yellow) normally and 0xFD (red) when the shot's hit/moved flag
// (0x5C656 / 0x5C65C) is set.  The two position triples are the shot where it was and where it is -
// the branch writes the record's world position back into the vehicle block's +0xC/+0x10/+0x14
// (entity +0x6C/+0x70/+0x74) as it goes, so the next frame's line starts there.
//
// So a shot is a tracer: a stripe in the view's own colours, from the position stored for it last
// frame to the position it has now.  This component draws exactly that: one **stripe** per live shot
// record in the view's own plane, made of the ink word's two ends - a red row above and below a
// yellow one, which is the picture the original's 320x200 frame paints (0xFD and 0xFE are both used
// at once: red, yellow, red).  The pairs the two muzzles fire converge on the sight because the
// records do.
//
// The stripe is world geometry, not a 320x200 picture.  The original's line is three rows of its
// 200-row frame, so the stripe is LineWidthFraction of the view's height - with a CoreWidthFraction
// yellow core - whatever resolution the port renders at (a smooth polygon instead of an upscaled
// pixel run), and it is depth-tested against the track like the rest of the scene, so a wall in
// front of a shot hides it.  A screen-space overlay can be neither.  Both ends are blended between
// the two original frames the picture is drawn from (RaceSession.PresentedFrames, the same bracket
// the craft's pose uses), so a bolt slides at the render's frame rate rather than stepping at the
// machine's own 71-114 ms frame.
//
// **The impact is a Fire*.SPR sprite** (docs/race-screen.md section 7.6).  The family is loaded once
// per race by FUN_0004FB76 (0x4FC1E: the name "Fire*.SPR" at 0x4F13F, four frames, table 0x4F25E),
// registered beside the other effect families by FUN_00035DE6 (the pointer lands in 0x35DED), and the
// **only** routine that draws one is FUN_00035DF3:
//
//   PUSHAD; if ([0x35DED] == 0) return
//   EBX = the running frame index 0x35DF1; CALL 0x35E2B -> the next frame's handle; store it back
//   EDX = 0xA00                               <- the half-size the square is drawn at
//   CALL FUN_00019ACC                         <- the camera-facing sprite square (the pickups' primitive)
//
// Its only call site is 0x3DCDC, inside the 3D line draw FUN_0003DB46, gated on bit 31 of the
// queued line's +0x2C ink word and on its +0x30 being 0.  That line record is identified: the shot
// body's 0x105 branch above queues it through FUN_0003D4B7, sets bit 31 when the shot hit or moved
// (0x5C581), and FUN_0003E26C copies the ink and the second endpoint into the 0x34-byte draw entry
// with +0x30 = 0 when the segment stays in one slot.  So the flame is the **head of the shot's own
// tracer segment**, drawn at its second endpoint (0x3E218..0x3E220, the shot's current position).
// Measured in the harness on the same race with and without the trigger held: FUN_00035DF3 28 vs 8
// entries, FUN_00019ACC 212 vs 192 - one fire sprite per shot segment/impact - and in the machine's
// own framebuffer the hit frame paints a 4x5 blob whose palette indices (5A..5E, A0..A3, 2E, 2F) are
// exactly FIRE1.SPR's.  The flash record itself lives inside the frame that draws it, so it is never
// in the pool at a frame boundary: the port therefore fires it where a shot record ends its flight,
// at the same second endpoint.
//
// One original frame is 1/70 s, which a 60 fps (or faster) renderer can straddle, and it is short
// enough that a hit reads as a single flicker at a high frame rate.  The port therefore shows the
// picture for a presentation duration instead (FlashSeconds, a third of a second by default): the
// sprite is the original's own frame, the time it stays is a presentation choice
// (<see cref="FlashExpired"/>).
using System.Collections.Generic;
using Slipstream.Content;
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.Rendering;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Race projectiles")]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(100)] // after RaceCamera, which writes the camera pose in LateUpdate
    public sealed class RaceProjectiles : MonoBehaviour
    {
        /// <summary>+0x38 of a shot: the per-frame body the weapon record's +0x28 installs.</summary>
        public const int ShotBody = 0x5C481;

        /// <summary>0xFD00FE's low byte: the stripe's core (palette index, the DAC's system tail).</summary>
        public const int ShotInk = 0xFE;

        /// <summary>0xFD00FE's high byte: the rows above and below the core.</summary>
        public const int ShotHitInk = 0xFD;

        /// <summary>Entity positions are 16.16 guest units; 65536 of them are one world unit.</summary>
        public const float PositionScale = 1f / 65536f;

        /// <summary>
        /// The stripe's full width: the original draws the tracer as three rows of its 200-row frame -
        /// a red row above and below a yellow one - so the port's stripe is the same fraction of the
        /// view's height at any resolution and any field of view.
        /// </summary>
        public const float LineWidthFraction = 3f / 200f;

        /// <summary>The yellow row in the middle of the three.</summary>
        public const float CoreWidthFraction = 1f / 200f;

        /// <summary>
        /// How many of its own frame-lengths behind the newer frame's stored point a shot may be and
        /// still be the same bolt.  The two bracket frames are about two machine frames apart, so a
        /// bolt lies a couple of flights back along its own line; a record slot a newly fired shot took
        /// over is nowhere near it, and blending across that gap would draw a line from one bolt to
        /// the other.
        /// </summary>
        public const float SameBoltFlights = 6f;

        /// <summary>The shader the bands are drawn with (a Resources asset, so a build can find it).</summary>
        public const string TracerShader = "Slipstream/Tracer";

        /// <summary>
        /// `FUN_00035DF3` passes this as the sprite square's half-size: `EDX = 0xA00` (0.039 world
        /// units, the same order as the impact primitives), so the square is 2 * 0xA00 / 65536 across.
        /// </summary>
        public const int FlashHalfSize = 0xA00;

        /// <summary>The `Fire*.SPR` family is four frames; `0x35DF1` is the index they cycle on.</summary>
        public const int FlashFrames = 4;

        /// <summary>
        /// How long a flash stays on screen: the original paints one into a single 70 Hz frame
        /// (14 ms), which at a modern frame rate reads as one flicker, so the port holds the same
        /// picture for a presentation duration instead.
        /// </summary>
        public const float DefaultFlashSeconds = 1f / 3f;

        [SerializeField] RaceSession session;

        [Tooltip("The camera the view is drawn with; the bands live in its own plane.")]
        [SerializeField] Camera view;

        [Tooltip("The race palette the ink indices are read from; empty = the track's own.")]
        [SerializeField] string paletteId = "";

        [Tooltip("Seconds an impact flash stays on screen.  The original paints it into one 70 Hz " +
                 "frame; the port holds the same picture long enough to read at a high frame rate.")]
        [SerializeField, Min(0.01f)] float flashSeconds = DefaultFlashSeconds;

        Color32 _ink = new Color32(255, 255, 0, 255);      // 0xFE: the stripe's core
        Color32 _edgeInk = new Color32(255, 40, 40, 255);  // 0xFD: the rows around it
        bool _colours;

        GameObject _streakObject;
        MeshFilter _streakFilter;
        MeshRenderer _streakRenderer;
        Mesh _streakMesh;
        Material _streakMaterial;
        readonly List<Vector3> _streakVertices = new List<Vector3>();
        readonly List<Color32> _streakColours = new List<Color32>();
        readonly List<int> _streakTriangles = new List<int>();
        readonly Vector3[] _band = new Vector3[4];

        sealed class Flash
        {
            public Vector3 Position;
            public bool Drawn;
            public int Frame;
            public float CreatedAt;
            public SpriteRenderer Renderer;
        }

        readonly List<Flash> _flashes = new List<Flash>();
        readonly List<SpriteRenderer> _flashRenderers = new List<SpriteRenderer>();
        readonly Dictionary<int, Vector3> _shotPosition = new Dictionary<int, Vector3>();
        readonly List<int> _trackedShot = new List<int>();
        readonly List<int> _liveShot = new List<int>();
        readonly Sprite[] _flashSprites = new Sprite[FlashFrames];
        int _flashFrame;
        bool _flashWarm;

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

        /// <summary>Seconds a flash stays on screen (the original's picture, held for presentation).</summary>
        public float FlashSeconds
        {
            get => flashSeconds;
            set => flashSeconds = Mathf.Max(0.01f, value);
        }

        void LateUpdate()
        {
            if (session == null) session = FindFirstObjectByType<RaceSession>();
            if (view == null) view = Camera.main;
            if (session == null || session.State == null) return;
            if (view == null)
            {
                HideStreaks();
                return;
            }

            WarmFlashes();

            // the same two original frames the craft's pose is blended from: a race frame lasts
            // 71-114 ms, so the stripes have to move on the render clock or they step at ~12 Hz
            session.PresentedFrames(out RaceState older, out RaceState newer, out float alpha);
            Draw(older != null ? older.Entities : null,
                 newer != null ? newer.Entities : session.State.Entities, alpha);
            SpawnFlashes();
            DrawFlashes();
        }

        /// <summary>
        /// `0x35DF3`'s flash, fired where a shot record ended its flight: the shot body queues the
        /// hit-frame segment (0x5C587), sets the +0x2C bit 31 that opens 0x3DCDC's gate, then frees
        /// the record (0x5C599 -> 0x26D98).  The second endpoint of that segment is the position
        /// stored on the last live draw.
        /// </summary>
        void SpawnFlashes()
        {
            for (int i = 0; i < _trackedShot.Count; i++)
            {
                int record = _trackedShot[i];
                if (_liveShot.Contains(record)) continue;
                Vector3 at;
                if (_shotPosition.TryGetValue(record, out at)) AddFlash(at);
                _shotPosition.Remove(record);
            }

            _trackedShot.Clear();
            _trackedShot.AddRange(_liveShot);
        }

        void AddFlash(Vector3 position)
        {
            // 0x35DF3 advances the family's shared index on every sprite it draws
            _flashFrame = (_flashFrame + 1) % FlashFrames;
            _flashes.Add(new Flash
            {
                Position = position,
                Frame = _flashFrame,
                CreatedAt = Time.time,
            });
        }

        void DrawFlashes()
        {
            Quaternion facing = view != null ? view.transform.rotation : Quaternion.identity;
            // exactly the live flashes get a renderer this pass, so a removed one cannot leave a ghost
            for (int i = 0; i < _flashRenderers.Count; i++)
                if (_flashRenderers[i] != null) _flashRenderers[i].enabled = false;
            for (int i = _flashes.Count - 1; i >= 0; i--)
            {
                Flash flash = _flashes[i];
                if (FlashExpired(flash.Drawn, Time.time - flash.CreatedAt, flashSeconds))
                {
                    _flashes.RemoveAt(i);
                    continue;
                }

                Sprite sprite = FlashSprite(flash.Frame);
                if (sprite == null)
                {
                    flash.Drawn = true;
                    continue;
                }

                SpriteRenderer renderer = RendererFor(i);
                Transform t = renderer.transform;
                float side = RacePickups.SideOf(FlashHalfSize);
                // the square is centred half its own width in front of the point: a billboard that
                // lands exactly on a wall's face would be lost to the depth test, while the original's
                // own blit draws after the polygons and wins it
                Vector3 toView = view.transform.position - flash.Position;
                float distance = toView.magnitude;
                t.position = distance > 1e-4f ? flash.Position + toView / distance * (side * 0.5f)
                                              : flash.Position;
                t.rotation = facing;   // FUN_00019ACC builds the square in the camera's own axes
                float grow = RaceEffects.SizeFloor(side, distance, view.fieldOfView) / side;
                t.localScale = RacePickups.ScaleFor(side, sprite.texture.width, sprite.texture.height) * grow;
                renderer.sprite = sprite;
                renderer.color = Color.white;
                renderer.enabled = true;
                flash.Renderer = renderer;
                flash.Drawn = true;
            }
        }

        /// <summary>
        /// Whether a flash must go: it stays on screen for <paramref name="seconds"/> and is never
        /// dropped in the same pass it was created, so at any frame rate it is seen at least once.
        /// </summary>
        public static bool FlashExpired(bool drawn, double age, float seconds) => drawn && age >= seconds;

        /// <summary>
        /// Decodes the family and builds the renderer pool while the race is still starting, so the
        /// first impact does not pay for four sprite decodes and the sprite shader's first use inside
        /// the frame that reports the hit.  Content that is not readable yet returns null, and the
        /// warm-up retries on the next draw.
        /// </summary>
        void WarmFlashes()
        {
            if (_flashWarm) return;
            for (int i = 0; i < FlashFrames; i++) FlashSprite(i);
            if (_flashSprites[0] == null) return;
            _flashWarm = true;
            RendererFor(0);
            RendererFor(1);
        }

        /// <summary>`FUN_00019ACC`'s picture: `FIRE<frame>.SPR`, the family `0x4F25E` holds.</summary>
        Sprite FlashSprite(int frame)
        {
            if (frame < 0 || frame >= _flashSprites.Length) return null;
            if (_flashSprites[frame] != null) return _flashSprites[frame];
            _flashSprites[frame] = HudContent.Sprite("fire" + (frame + 1) + ".spr", PaletteIdForTrack());
            return _flashSprites[frame];
        }

        SpriteRenderer RendererFor(int index)
        {
            while (_flashRenderers.Count <= index) _flashRenderers.Add(null);
            SpriteRenderer renderer = _flashRenderers[index];
            if (renderer != null) return renderer;

            // no parent: the square is placed in world space and a canvas' scale would distort it
            var go = new GameObject("Impact flash " + index);
            renderer = go.AddComponent<SpriteRenderer>();
            renderer.enabled = false;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            _flashRenderers[index] = renderer;
            return renderer;
        }

        /// <summary>The palette the flash's picture indices resolve through, as the track names it.</summary>
        string PaletteIdForTrack()
        {
            if (!string.IsNullOrEmpty(paletteId)) return paletteId;
            int track = session != null ? session.TrackId : RaceSession.DefaultTrackId;
            return ContentRequirements.TrackName(track) + ".pal";
        }

        /// <summary>
        /// The frame's stripes: one per live shot, from where the shot body stored it last frame to
        /// where it is now (0x5C4BB), in the ink word's two ends - the red-and-yellow stripe the
        /// original's own screen shows.  Both ends are blended from <paramref name="older"/> towards
        /// <paramref name="newer"/> by <paramref name="alpha"/> (FrameTimeline), so the stripe slides on
        /// the render clock instead of stepping at the machine's frame rate; a shot the older frame does
        /// not have has nothing to blend from and is drawn as <paramref name="newer"/> has it.  This is
        /// the whole of the picture the component makes, so a test or a tool can draw record tables
        /// without a race.
        /// </summary>
        public void Draw(EntityRecordTable older, EntityRecordTable newer, float alpha)
        {
            EnsureColours();
            Matrix4x4 toView = view.transform.worldToLocalMatrix;
            _liveShot.Clear();
            _streakVertices.Clear();
            _streakColours.Clear();
            _streakTriangles.Clear();

            for (int record = 1; record < EntityRecordTable.Records; record++)
            {
                if (!newer.Live(record) || newer.Handler(record) != ShotBody) continue;
                _liveShot.Add(record);

                Vector3 head = PositionOf(newer, record);
                Vector3 tail = StoredOf(newer, record);
                _shotPosition[record] = head;        // where the impact flash goes, unblended

                // is the older frame drawn from this same bolt, or from the shot that held the slot
                // before it?  A bolt lies a couple of its own flights back along its line
                bool sameBolt = false;
                if (older != null)
                {
                    float flight = (head - tail).magnitude;
                    sameBolt = flight > 1e-4f &&
                               (PositionOf(older, record) - tail).sqrMagnitude <
                                   SameBoltFlights * SameBoltFlights * flight * flight;
                }
                if (sameBolt && alpha < 1f &&
                    older.Live(record) && older.Handler(record) == ShotBody)
                {
                    head = Vector3.Lerp(PositionOf(older, record), head, alpha);
                    tail = Vector3.Lerp(StoredOf(older, record), tail, alpha);
                }

                // in the view's own plane the screen-space line is a band, at any distance
                Vector3 fromView = toView.MultiplyPoint3x4(tail);
                Vector3 toViewPoint = toView.MultiplyPoint3x4(head);

                // the stripe, in the view's own plane: the red rows first, the yellow core over them
                // (one mesh, one submesh: the later triangles are the ones that win the blend)
                AppendBand(fromView, toViewPoint, LineWidthFraction, _edgeInk);
                AppendBand(fromView, toViewPoint, CoreWidthFraction, _ink);
            }

            UploadStreaks();
        }

        /// <summary>The record's world position in one frame (entity +0x14/+0x18/+0x1C, 16.16).</summary>
        static Vector3 PositionOf(EntityRecordTable entities, int record) =>
            new Vector3(entities.X(record) * PositionScale, entities.Y(record) * PositionScale,
                        entities.Z(record) * PositionScale);

        /// <summary>The world position the shot body stored for it last frame (entity +0x6C..+0x74).</summary>
        static Vector3 StoredOf(EntityRecordTable entities, int record) =>
            new Vector3(entities.ShotFromX(record) * PositionScale,
                        entities.ShotFromY(record) * PositionScale,
                        entities.ShotFromZ(record) * PositionScale);

        /// <summary>Appends the camera-facing quad between two points of the view's own plane.</summary>
        void AppendBand(Vector3 from, Vector3 to, float widthFraction, Color32 ink)
        {
            if (!Band(from, to, view.fieldOfView, widthFraction, _band)) return;
            int first = _streakVertices.Count;
            for (int i = 0; i < 4; i++)
            {
                // the corners are in the view's plane; the mesh is in world space (the renderer has
                // no parent and no pose of its own)
                _streakVertices.Add(view.transform.TransformPoint(_band[i]));
                _streakColours.Add(ink);
            }
            _streakTriangles.Add(first);
            _streakTriangles.Add(first + 1);
            _streakTriangles.Add(first + 2);
            _streakTriangles.Add(first);
            _streakTriangles.Add(first + 2);
            _streakTriangles.Add(first + 3);
        }

        /// <summary>
        /// The four corners of the camera-facing band between two points of the view's own plane
        /// (x right, y up, z forward), in the order from-left, from-right, to-right, to-left.  The
        /// stripe follows the line **as the view sees it**: both ends are projected (`x/z`, `y/z`) and
        /// the edge is offset perpendicular to that projected direction by <see cref="HalfWidth"/> of
        /// each end's own depth, so the band covers `widthFraction` of the view's height at any
        /// distance and any field of view - the original's rows - and stays square to the line on
        /// screen whatever the camera's roll.
        ///
        /// The direction has to come from the *projection*: a shot flies away from the eye, so its two
        /// ends sit at different depths and the difference of their view-space positions
        /// (`to.xy - from.xy`) points somewhere else entirely - a shot straight down the line of sight
        /// has no such difference at all while it crosses the screen from the muzzle to the sight.
        /// Ends behind the eye are clipped at the near plane; false when the two points project to one
        /// spot, which is a shot with no length on screen.
        /// </summary>
        public static bool Band(Vector3 from, Vector3 to, float fieldOfView, float widthFraction,
                                Vector3[] corners)
        {
            const float near = NearPlane;
            if (from.z < near && to.z < near) return false;
            if (from.z < near) from = OnNearPlane(from, to, near);
            if (to.z < near) to = OnNearPlane(to, from, near);

            var axis = new Vector2(to.x / to.z - from.x / from.z, to.y / to.z - from.y / from.z);
            if (axis.sqrMagnitude < 1e-12f) return false;
            axis.Normalize();
            var normal = new Vector2(-axis.y, axis.x);
            float fromHalf = HalfWidth(from.z, fieldOfView, widthFraction);
            float toHalf = HalfWidth(to.z, fieldOfView, widthFraction);
            corners[0] = new Vector3(from.x - normal.x * fromHalf, from.y - normal.y * fromHalf, from.z);
            corners[1] = new Vector3(from.x + normal.x * fromHalf, from.y + normal.y * fromHalf, from.z);
            corners[2] = new Vector3(to.x + normal.x * toHalf, to.y + normal.y * toHalf, to.z);
            corners[3] = new Vector3(to.x - normal.x * toHalf, to.y - normal.y * toHalf, to.z);
            return true;
        }

        /// <summary>Depth below which an end cannot be projected (world units; the view's own z).</summary>
        public const float NearPlane = 1e-3f;

        /// <summary>Where the segment from <paramref name="behind"/> to <paramref name="ahead"/> crosses the near plane.</summary>
        static Vector3 OnNearPlane(Vector3 behind, Vector3 ahead, float near)
        {
            float depth = ahead.z - behind.z;
            if (Mathf.Abs(depth) < 1e-9f) return ahead;
            return Vector3.Lerp(behind, ahead, Mathf.Clamp01((near - behind.z) / depth));
        }

        /// <summary>
        /// Half the band's width at a depth of the view: half the height of a perspective view at depth
        /// z is `z * tan(fov/2)` world units, and the band is `widthFraction` of the whole height, so
        /// its half-width is `z * tan(fov/2) * widthFraction`.
        /// </summary>
        public static float HalfWidth(float viewDepth, float fieldOfView, float widthFraction) =>
            Mathf.Max(0f, viewDepth) * Mathf.Tan(fieldOfView * 0.5f * Mathf.Deg2Rad) * widthFraction;

        void EnsureColours()
        {
            if (_colours) return;
            var palette = HudContent.Palette(PaletteIdForTrack());
            if (palette == null) return;
            _ink = HudContent.Colour(palette, ShotInk, _ink);
            _edgeInk = HudContent.Colour(palette, ShotHitInk, _edgeInk);
            _colours = true;
        }

        /// <summary>
        /// The frame's bands live in one mesh, rebuilt in place: a shot's position is simulation state,
        /// so what is drawn is a presentation of that frame and nothing is kept between frames.
        /// </summary>
        void UploadStreaks()
        {
            if (_streakVertices.Count == 0)
            {
                HideStreaks();
                return;
            }

            EnsureStreakMesh();
            _streakMesh.Clear();
            _streakMesh.SetVertices(_streakVertices);
            _streakMesh.SetColors(_streakColours);
            _streakMesh.SetTriangles(_streakTriangles, 0);
            _streakMesh.RecalculateBounds();
            _streakRenderer.enabled = true;
        }

        void HideStreaks()
        {
            if (_streakRenderer != null) _streakRenderer.enabled = false;
        }

        /// <summary>
        /// The one renderer the bands are drawn with.  Its material is the tracer shader: unlit,
        /// vertex-coloured, alpha-blended and **depth-tested** (`ZTest LEqual`, no depth write), which is
        /// what makes a wall in front of a shot hide it instead of the tracer painting over the scene.
        /// </summary>
        void EnsureStreakMesh()
        {
            if (_streakMesh != null) return;

            Shader shader = Shader.Find(TracerShader);
            if (shader == null) shader = Shader.Find("Sprites/Default");
            if (shader != null) _streakMaterial = new Material(shader) { name = "Projectile tracers" };

            // no parent: the vertices are world-space and a canvas' scale would distort them
            _streakObject = new GameObject("Projectile tracers");
            _streakFilter = _streakObject.AddComponent<MeshFilter>();
            _streakRenderer = _streakObject.AddComponent<MeshRenderer>();
            _streakRenderer.sharedMaterial = _streakMaterial;
            _streakRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _streakRenderer.receiveShadows = false;
            _streakRenderer.lightProbeUsage = LightProbeUsage.Off;
            _streakRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            _streakRenderer.enabled = false;

            _streakMesh = new Mesh { name = "Projectile tracers" };
            _streakMesh.MarkDynamic();
            _streakFilter.sharedMesh = _streakMesh;
        }

        /// <summary>
        /// How many bands the last draw left in the mesh - two per live shot (the red stripe and its
        /// yellow core), and fewer when a shot has not moved yet.
        /// </summary>
        public int BandCount => _streakVertices.Count / 4;

        /// <summary>The bands of the last draw, for a test or a tool.</summary>
        public Mesh StreakMesh => _streakMesh;

        /// <summary>How many impact flashes are on screen after the last draw.</summary>
        public int FlashCount => _flashes.Count;

        /// <summary>The position of a live impact flash, for a test or a tool.</summary>
        public Vector3 FlashPositionOf(int index) =>
            index >= 0 && index < _flashes.Count ? _flashes[index].Position : Vector3.zero;

        void OnDestroy()
        {
            foreach (SpriteRenderer renderer in _flashRenderers)
                if (renderer != null) Destroy(renderer.gameObject);
            _flashRenderers.Clear();
            _flashes.Clear();
            if (_streakObject != null) Destroy(_streakObject);
            if (_streakMesh != null) Destroy(_streakMesh);
            if (_streakMaterial != null) Destroy(_streakMaterial);
        }
    }
}

