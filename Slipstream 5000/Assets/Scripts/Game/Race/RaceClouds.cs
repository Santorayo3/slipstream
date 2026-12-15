// The race screen's sky billboards (docs/race-screen.md section 10).  The data is the shipped
// executable's (TrackSky); this component only places the pictures where the original's projection
// puts them.
//
// The original draws each record as a .SPR at
//   screenX = centreX + x * 256 / z,  screenY = centreY - y * 256 / z
// with the camera matrix applied to the record's world direction, at the picture's own pixel size and
// with the rect's bottom-centre on that point (0x1A421 builds it from (-w/2, -h) to (w/2, 0)).
// A Unity camera renders the same thing if each picture is a billboard on a dome around the eye: at
// radius R a picture of W pixels occupies W * R / 256 world units, which is the angular size the race
// screen's K = 256 gives it.  The port's field of view is its own (Tier B), so the composition differs
// from the 320x200 screen; the directions, the pictures, their order, their anchor and their angular
// sizes do not.
//
// The pictures are **not** screen-aligned: the sky callback builds a 2x2 rotation out of the camera
// matrix - 0x1d2ff normalises the matrix's [0][1] and [1][1] (the world's up axis seen in the screen's
// own x/y), 0x1d30c..0x1d32c store it as (cos, sin) - and FUN_0001a600 rotates every corner offset by
// it, so a picture's up is the world's up seen on screen: the sunset and the clouds **bank with the
// horizon**, like the ramp bands behind them, instead of staying level on a rolled camera.  A billboard
// that faces the eye with the world's up as its up (BillboardRotation) is that rotation.
//
// The pictures are opaque rectangles whose background is the sky index (0x90 on CAN) and the sky's
// last band is painted in that index, so it is keyed out here - the port's own sky (SkyRamp) paints
// the same entries, so the key and the band behind the pictures are the same colour.
using System.Collections.Generic;
using Slipstream.Content;
using UnityEngine;
using UnityEngine.Rendering;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Race clouds")]
    [DefaultExecutionOrder(100)] // after RaceCamera, which writes the camera pose in LateUpdate
    public sealed class RaceClouds : MonoBehaviour
    {
        /// <summary>How far the dome sits from the eye, in world units (inside the scene camera's far plane).</summary>
        public const float DomeRadius = 1200f;

        /// <summary>
        /// The rotation a picture is drawn with when its centre is in <paramref name="direction"/> from the
        /// eye: it faces the eye with the **world's** up as its up, which is the rotation the original
        /// applies to every billboard corner (`FUN_0001a600` with the (cos, sin) `0x1d2ff` builds out of
        /// the camera matrix).  A screen-aligned billboard - the camera's own rotation - would keep the
        /// sunset and the clouds level on a banked camera, where the original tilts them with the horizon.
        /// </summary>
        public static Quaternion BillboardRotation(Vector3 direction)
        {
            if (direction.sqrMagnitude < 1e-12f) return Quaternion.identity;
            // straight up or down there is no horizon to line the picture up with: keep it level on screen
            if (Mathf.Abs(direction.normalized.y) > 0.999f) return Quaternion.LookRotation(direction, Vector3.forward);
            return Quaternion.LookRotation(direction, Vector3.up);
        }

        [SerializeField] RaceSession session;
        [SerializeField] Camera viewCamera;

        [Tooltip("Dome radius in world units.  The pictures' world size follows it, so the angular size stays the original's.")]
        [SerializeField] float radius = DomeRadius;

        [Tooltip("[0x492F4]: the original draws the sky billboards only when this word is set (1 on load).")]
        [SerializeField] bool drawClouds = true;

        /// <summary>The three lists `0x12BB6` draws, in its order: far (`[0x12952]`), static (`0x12CE6`), near (`[0x12950]`).</summary>
        public enum SkyLayer
        {
            Far = 0,
            Static = 1,
            Near = 2,
        }

        sealed class Cloud
        {
            public SkyCell Cell;
            public SkyLayer Layer;
            public SpriteRenderer Renderer;
            public Sprite Sprite;
            public Texture2D Texture;
        }

        readonly List<Cloud> _clouds = new List<Cloud>();
        bool _buildTried;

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

        public float Radius
        {
            get => radius;
            set => radius = Mathf.Max(1f, value);
        }

        /// <summary>How many pictures the dome holds (0 before the content is ready or on a track with no sky).</summary>
        public int CloudCount => _clouds.Count;

        void OnDestroy()
        {
            foreach (var cloud in _clouds)
            {
                if (cloud.Renderer != null) Destroy(cloud.Renderer.gameObject);
                if (cloud.Sprite != null) Destroy(cloud.Sprite);
                if (cloud.Texture != null) Destroy(cloud.Texture);
            }
            _clouds.Clear();
        }

        void LateUpdate()
        {
            if (session == null) session = FindFirstObjectByType<RaceSession>();
            if (viewCamera == null) viewCamera = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();
            if (session == null || viewCamera == null)
            {
                SetVisible(false);
                return;
            }

            if (!_buildTried) _buildTried = TryBuild();
            if (!_buildTried || !drawClouds || session.Sky == null)
            {
                SetVisible(false);
                return;
            }

            Vector3 origin = viewCamera.transform.position;
            // The sprite is built at 100 pixels per unit, so this scale gives a picture pixel the angular
            // size R / K (the race screen's 256 pixels per tangent unit).
            float spriteScale = radius * 100f / TrackSky.ProjectionScale;

            for (int i = 0; i < _clouds.Count; i++)
            {
                Cloud cloud = _clouds[i];
                if (cloud.Renderer == null) continue;
                // 0x12BB6 hands each list its own accumulator whole part: the far list [0x1295C], the
                // static list none (0x12CE6 never rotates), the near list [0x12958].
                ushort angle = cloud.Layer == SkyLayer.Far ? session.SkyFarAngle
                             : cloud.Layer == SkyLayer.Near ? session.SkyNearAngle
                             : (ushort)0;
                Vector3 direction = TrackSky.Direction(cloud.Cell, angle);
                Transform t = cloud.Renderer.transform;
                // the picture is upright in the world, so it banks with the horizon
                Quaternion facing = BillboardRotation(direction);
                Vector3 up = facing * Vector3.up;
                // 0x1A421 builds the blit rectangle from (-w/2, -h) to (w/2, 0): the projected point is
                // the picture's bottom-centre, so the billboard's centre sits half a picture above it -
                // along the picture's own up, which the roll turns with it.
                float halfHeight = cloud.Texture.height * radius / TrackSky.ProjectionScale * 0.5f;
                t.position = origin + direction * radius + up * halfHeight;
                t.rotation = facing;
                t.localScale = new Vector3(spriteScale, spriteScale, 1f);
                cloud.Renderer.enabled = true;
            }
        }

        void SetVisible(bool visible)
        {
            foreach (var cloud in _clouds)
                if (cloud.Renderer != null) cloud.Renderer.enabled = visible;
        }

        /// <summary>
        /// Builds the billboards once the content store is up.  False means "try again next frame"; after
        /// the first successful attempt the list is final.
        /// </summary>
        bool TryBuild()
        {
            if (!ContentRuntime.Ready || ContentRuntime.Store == null) return false;

            TrackSky table = session.Sky;
            if (table == null) return true;

            // 0x12BB6's order: the far list first, then the static one (0x12CE6), then the near list.
            var layers = new[]
            {
                new KeyValuePair<SkyLayer, IReadOnlyList<SkyCell>>(SkyLayer.Far, table.FarCells),
                new KeyValuePair<SkyLayer, IReadOnlyList<SkyCell>>(SkyLayer.Static, table.StaticCells),
                new KeyValuePair<SkyLayer, IReadOnlyList<SkyCell>>(SkyLayer.Near, table.Cells),
            };
            for (int layerIndex = 0; layerIndex < layers.Length; layerIndex++)
            {
                SkyLayer layer = layers[layerIndex].Key;
                IReadOnlyList<SkyCell> cells = layers[layerIndex].Value;
                for (int i = 0; i < cells.Count; i++)
                {
                    SkyCell cell = cells[i];
                    Sprite sprite;
                    Texture2D texture;
                    if (!TryLoad(cell.SpriteId, table.BackgroundIndex, out sprite, out texture))
                    {
                        Debug.LogWarning("RaceClouds: cannot load " + cell.SpriteId + " for track " + session.TrackId, this);
                        continue;
                    }

                    var go = new GameObject(layer + " " + i + " " + cell.SpriteId);
                    go.transform.SetParent(transform, false);
                    var renderer = go.AddComponent<SpriteRenderer>();
                    renderer.sprite = sprite;
                    renderer.sortingOrder = 1000 + _clouds.Count; // the original paints the lists in order, no depth buffer
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;

                    _clouds.Add(new Cloud
                    {
                        Cell = cell,
                        Layer = layer,
                        Renderer = renderer,
                        Sprite = sprite,
                        Texture = texture,
                    });
                }
            }

            return true;
        }

        bool TryLoad(string id, int backgroundIndex, out Sprite sprite, out Texture2D texture)
        {
            sprite = null;
            texture = null;

            ContentId contentId;
            if (!ContentId.TryParse(id, out contentId)) return false;

            byte[] bytes;
            ContentProblem problem;
            if (!ContentRuntime.Store.TryRead(contentId, out bytes, out problem)) return false;

            var parsed = SpriteFile.Parse(bytes, contentId.FileName);
            if (!parsed.Ok) return false;

            SpriteFile picture = parsed.Value;
            PaletteFile palette = picture.Palette;
            if (palette == null)
            {
                string paletteSource = SpritePaletteTable.SourceFor(contentId);
                if (!string.IsNullOrEmpty(paletteSource)) palette = HudContent.Palette(paletteSource);
            }

            texture = SpriteTexture.Build(picture, palette, contentId.FileName, backgroundIndex);
            if (texture == null) return false;
            // a centred pivot: the original places the picture's centre, unlike the blitter's top-left
            sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height),
                                   new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            sprite.name = contentId.FileName;
            return true;
        }
    }
}
