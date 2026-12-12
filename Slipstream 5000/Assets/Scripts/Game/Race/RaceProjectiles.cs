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
// So a shot is a tracer: a one-pixel line in the view's own colour, from the position stored for it
// last frame to the position it has now.  This component draws exactly that - one line per shot
// record, into a 320x200 surface on the HUD canvas, in the record's own ink.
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
// Its only call site is 0x3DCDC, inside the effect/model draw FUN_0003DB46, gated on bit 31 of the
// record's +0x2C (the "flame" flag) and on its +0x30 being 0.  Measured in the harness on the same
// race with and without the trigger held: FUN_00035DF3 28 vs 8 entries, FUN_00019ACC 212 vs 192 - one
// fire sprite per impact - and in the machine's own framebuffer the hit frame paints a 4x5 blob whose
// palette indices (5A..5E, A0..A3, 2E, 2F) are exactly FIRE1.SPR's.  The flash record itself lives
// inside the frame that draws it, so it is never in the pool at a frame boundary: the port therefore
// fires it where a shot record ends its flight, which is the same point.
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
using UnityEngine.UI;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Race projectiles")]
    [DisallowMultipleComponent]
    public sealed class RaceProjectiles : MonoBehaviour
    {
        /// <summary>+0x38 of a shot: the per-frame body the weapon record's +0x28 installs.</summary>
        public const int ShotBody = 0x5C481;

        /// <summary>0xFD00FE's low byte: the tracer's ink (palette index, the DAC's system tail).</summary>
        public const int ShotInk = 0xFE;

        /// <summary>0xFD00FE's high byte: the ink the hit/moved flag selects.</summary>
        public const int ShotHitInk = 0xFD;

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

        [Tooltip("The camera the view is drawn with; the tracers use its projection.")]
        [SerializeField] Camera view;

        [Tooltip("The RawImage the tracers are drawn into (320x200, transparent elsewhere).")]
        [SerializeField] RawImage target;

        [Tooltip("The race palette the ink indices are read from; empty = the track's own.")]
        [SerializeField] string paletteId = "";

        [Tooltip("Seconds an impact flash stays on screen.  The original paints it into one 70 Hz " +
                 "frame; the port holds the same picture long enough to read at a high frame rate.")]
        [SerializeField, Min(0.01f)] float flashSeconds = DefaultFlashSeconds;

        Color32[] _pixels;
        Color32[] _upload;
        Texture2D _texture;
        Color32 _ink = new Color32(255, 255, 0, 255);      // 0xFE: the stored end
        Color32 _tipInk = new Color32(255, 40, 40, 255);  // 0xFD: the live end
        bool _colours;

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

        public RawImage Target
        {
            get => target;
            set => target = value;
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

            EnsureTexture();
            EnsureColours();
            if (view == null) return;
            WarmFlashes();

            EntityRecordTable entities = session.State.Entities;
            _liveShot.Clear();
            int drawn = 0;
            if (_pixels != null)
                for (int i = 0; i < _pixels.Length; i++) _pixels[i] = default;
            for (int record = 1; record < EntityRecordTable.Records; record++)
            {
                if (!entities.Live(record) || entities.Handler(record) != ShotBody) continue;
                if (_pixels != null && Draw(entities, record)) drawn++;
                _liveShot.Add(record);
                _shotPosition[record] = new Vector3(entities.X(record) / 65536f,
                                                   entities.Y(record) / 65536f,
                                                   entities.Z(record) / 65536f);
            }

            SpawnFlashes();
            DrawFlashes();

            if (_pixels == null || target == null) return;
            if (drawn > 0) Upload();
            else if (target.color.a > 0f) target.color = new Color(1f, 1f, 1f, 0f);
        }

        /// <summary>
        /// `0x35DF3`'s flash, fired where a shot record ended its flight: the shot body frees the
        /// record on the frame it reports the hit (`0x5C599` -> `0x26D98`), so a record that was live
        /// on the last draw and is gone on this one stopped at the position it had then.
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

        /// <summary>One tracer: where the record was last frame to where it is now (0x5C4BB).</summary>
        bool Draw(EntityRecordTable entities, int record)
        {
            Vector2 from, to;
            if (!Pixel(entities.ShotFromX(record) / 65536f, entities.ShotFromY(record) / 65536f,
                       entities.ShotFromZ(record) / 65536f, out from)) return false;
            if (!Pixel(entities.X(record) / 65536f, entities.Y(record) / 65536f,
                       entities.Z(record) / 65536f, out to)) return false;

            // the queue entry's ink word is 0xFD00FE - one ink per end (0xFE stored, 0xFD live), which
            // is the two-tone streak the original's own screen shows: half in each colour
            Vector2 mid = (from + to) * 0.5f;
            RaceMinimap.Line(_pixels, Mathf.RoundToInt(from.x), Mathf.RoundToInt(from.y),
                             Mathf.RoundToInt(mid.x), Mathf.RoundToInt(mid.y), _ink);
            RaceMinimap.Line(_pixels, Mathf.RoundToInt(mid.x), Mathf.RoundToInt(mid.y),
                             Mathf.RoundToInt(to.x), Mathf.RoundToInt(to.y), _tipInk);
            return true;
        }

        /// <summary>The 320x200 pixel a world point projects to, or false behind the camera.</summary>
        bool Pixel(float x, float y, float z, out Vector2 pixel)
        {
            pixel = default;
            Vector3 point = view.WorldToViewportPoint(new Vector3(x, y, z));
            if (point.z <= 0f || point.x < 0f || point.x > 1f || point.y < 0f || point.y > 1f) return false;
            RectTransform area = CanvasRect();
            Vector2 size = area != null ? area.rect.size
                                        : new Vector2(RaceHud.ScreenWidth, RaceHud.ScreenHeight);
            pixel = new Vector2(point.x * size.x / RaceHud.PixelAspect, RaceHud.ScreenHeight - point.y * size.y);
            return true;
        }

        RectTransform CanvasRect()
        {
            Canvas canvas = target != null ? target.GetComponentInParent<Canvas>() : null;
            if (canvas == null) return null;
            return (RectTransform)canvas.rootCanvas.transform;
        }

        void EnsureColours()
        {
            if (_colours) return;
            var palette = HudContent.Palette(PaletteIdForTrack());
            if (palette == null) return;
            _ink = HudContent.Colour(palette, ShotInk, _ink);
            _tipInk = HudContent.Colour(palette, ShotHitInk, _tipInk);
            _colours = true;
        }

        void EnsureTexture()
        {
            if (_texture != null || target == null) return;
            int width = (int)RaceHud.ScreenWidth, height = (int)RaceHud.ScreenHeight;
            _pixels = new Color32[width * height];
            _upload = new Color32[_pixels.Length];
            _texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = "Slipstream projectiles",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            target.texture = _texture;
            target.color = new Color(1f, 1f, 1f, 0f);
        }

        void Upload()
        {
            int width = _texture.width, height = _texture.height;
            // a Texture2D's first row is the bottom one, the drawing is y-down
            for (int y = 0; y < height; y++)
                System.Array.Copy(_pixels, y * width, _upload, (height - 1 - y) * width, width);
            _texture.SetPixels32(_upload);
            _texture.Apply(false);
            if (target != null && target.color.a < 1f) target.color = Color.white;
        }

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
        }
    }
}

