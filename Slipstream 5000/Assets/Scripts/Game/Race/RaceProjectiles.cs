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

        [SerializeField] RaceSession session;

        [Tooltip("The camera the view is drawn with; the tracers use its projection.")]
        [SerializeField] Camera view;

        [Tooltip("The RawImage the tracers are drawn into (320x200, transparent elsewhere).")]
        [SerializeField] RawImage target;

        [Tooltip("The race palette the ink indices are read from; empty = the track's own.")]
        [SerializeField] string paletteId = "";

        Color32[] _pixels;
        Color32[] _upload;
        Texture2D _texture;
        Color32 _ink = new Color32(255, 255, 0, 255);      // 0xFE: the stored end
        Color32 _tipInk = new Color32(255, 40, 40, 255);  // 0xFD: the live end
        bool _colours;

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

        void LateUpdate()
        {
            if (session == null) session = FindFirstObjectByType<RaceSession>();
            if (view == null) view = Camera.main;
            if (session == null || session.State == null) return;

            EnsureTexture();
            EnsureColours();
            if (_pixels == null || view == null) return;

            for (int i = 0; i < _pixels.Length; i++) _pixels[i] = default;

            EntityRecordTable entities = session.State.Entities;
            int drawn = 0;
            for (int record = 1; record < EntityRecordTable.Records; record++)
            {
                if (!entities.Live(record) || entities.Handler(record) != ShotBody) continue;
                if (Draw(entities, record)) drawn++;
            }

            if (drawn > 0) Upload();
            else if (target != null && target.color.a > 0f) target.color = new Color(1f, 1f, 1f, 0f);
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
            string id = string.IsNullOrEmpty(paletteId) ? null : paletteId;
            if (string.IsNullOrEmpty(id) && session != null)
                id = ContentRequirements.TrackName(session.TrackId) + ".pal";
            var palette = HudContent.Palette(id);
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
    }
}

