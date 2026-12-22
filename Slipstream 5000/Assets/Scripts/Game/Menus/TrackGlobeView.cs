// The globe the Choose Track screen turns - FUN_0005b4d2's object pass.
//
// The original loads GLOBE.SHP with its material library GLOBE.MAT (seven records: Dummy, Earth1..4
// carrying EARTH1..4.SPR, Flagpole, Flag carrying eartflag.spr) and draws it once per frame at
// (0, 0, 0x1964) - 6500 distance units down the view axis (0x5b4d2's no-track branch passes exactly
// those arguments, and 0x5b5c2's <c>ECX + 0x1964</c> is where every other pass adds the same depth).
// The 3D window's centre is (0x5b, 0x6d) = (91, 109) (0x5b066) and the focal is [0x18108] = 0x100, so
// the sphere's own radius - GLOBE.SHP is 31.234375 mesh units across at the 64:1 scale the assembler
// bakes with, i.e. 0x7d0 = 2000 distance units - projects to a disc 83 pixels across at that distance.
// Measured on the reference frame: x 7..174 of the 320 row, centre (91, 109), radius 84.
//
// The orientation is *measured*, not read: ten settled frames of the original (one per row) put the
// hovered site up and to the left of the disc's centre - (-0.16, 0.36, -0.86) in view space, ~21 degrees
// above and ~9 left - with the meridian's north tangent at (0.17, 0.94, 0.31); SiteRotation carries those
// two directions to the site's own frame, which reproduces the ten fitted rotations to a mean of 23.6
// degrees.  Hovering another row resets the level [0x5b4d0] to 0 and the globe turns from the orientation
// it had to the new site's while the level ramps to 0x4000 in ~1.33 s (0x5b128 resets it, 0x5b0d9
// advances it; the rate is measured against the screen's own 70-frame dissolve).
//
// The flag stands on the surface at the same site (radius 0x7d0) and is pushed into the sphere by
// (0x4000 - level) * 0x280 >> 14 distance units while the level ramps (DAT_0005b6b0, used by
// 0x5b62d..0x5b669), so it rises out of the globe as the turn finishes.  Its frame is the code's own:
// FUN_0002260a builds the site's basis there - row 2 is the outward radial (x, y, z), row 0 the
// horizontal tangent (z, 0, -x)/|(x, z)| and row 1 their cross product - and FUN_00022b40 rotates it by
// 0xc000 (-90 degrees, 0x5b5ec) so the flag's own +Y - its pole, FLAG.SHP's bounds are y 0..580 against
// x -2..441 - stands along the radial and the lift the code subtracts runs along row 1, i.e. up the
// pole.  That is why it is a 3D object standing on the sphere and turning with it, not a billboard.
using System;
using System.Collections.Generic;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Track globe view")]
    public sealed class TrackGlobeView : MonoBehaviour
    {
        /// <summary>Render texture pixels per original pixel (Tier B: the resolution is a free choice).</summary>
        public const int RenderScale = 4;

        const float Near = 1f;
        const float Far = 20000f;

        /// <summary>
        /// A `.SHP` vertex is 1/64 of a `.TRC` pool word (the same rule VehicleModelView states), so the
        /// 3D pass works in pool units: 6500 distance units are 101.5625 of them.
        /// </summary>
        const float MeshUnitsPerDistanceUnit = 1f / 64f;

        /// <summary>0x5b4d2 moves the flag by at most 0x280 = 640 distance units while the level ramps.</summary>
        const int FlagPush = 0x280;

        /// <summary>The palette id used when no override reaches the hydrator.</summary>
        public const string TrackFallbackPalette = "norway.pal";

        Camera _camera;
        Quaternion _current = Quaternion.identity;
        RenderTexture _texture;
        GameObject _root;
        Transform _globe;
        Transform _flag;

        public Camera Camera => _camera;
        public RenderTexture Texture => _texture;
        public bool Visible { get; private set; }

        /// <summary>The orientation the globe is showing.</summary>
        public Quaternion Orientation => _current;

        /// <summary>The yaw of the idle turn, in degrees - the globe keeps spinning while no row is hovered.</summary>
        public float IdleYaw { get; private set; }

        /// <summary>True once the globe's assembly came out of the archive.</summary>
        public bool Ready { get; private set; }

        /// <summary>Why the globe could not be assembled; null when it could.</summary>
        public string Problem { get; private set; }

        /// <summary>
        /// Builds the globe and the flag.  <paramref name="palette"/> is the screen's DAC - STARS.SPR's
        /// own block - which the earth's material ramps 0x01..0x7f resolve through (0x5b00b uploads it
        /// before the first globe frame).
        /// </summary>
        public bool SetUp(PaletteFile palette)
        {
            Ready = false;
            Problem = null;
            EnsureCamera();

            _root = new GameObject("Globe");
            _root.transform.SetParent(null, false);

            _globe = MakeObject("GLOBE", TrackSelect.GlobeMeshId, TrackSelect.GlobeMaterialId, palette);
            if (_globe == null) return false;

            _globe.localPosition = new Vector3(0f, 0f, TrackSelect.GlobeDistance * MeshUnitsPerDistanceUnit);
            _globe.localRotation = Quaternion.identity;

            _flag = MakeObject("Flag", TrackSelect.FlagMeshId, TrackSelect.GlobeMaterialId, palette);
            if (_flag == null) return false;

            // the flag rides the globe, so the site's place is a local coordinate of the sphere
            _flag.SetParent(_globe, false);

            // The 3D pass has to light itself: Slipstream/PaletteTexturedLit is a ForwardBase pass, so
            // without a directional light the earth's materials render black.  The light is a child of the
            // globe's own hierarchy and comes from the upper left, which is the shading the reference
            // frames show; its direction is a Tier B choice like the track scenery's own constant light.
            var lightObject = new GameObject("Globe light");
            lightObject.transform.SetParent(_root.transform, false);
            lightObject.transform.rotation = Quaternion.Euler(40f, 150f, 0f);
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = Color.white;
            light.intensity = 1.15f;
            light.shadows = LightShadows.None;

            Visible = true;
            Ready = true;
            return true;
        }

        Transform MakeObject(string name, string meshId, string materialId, PaletteFile palette)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root.transform, false);

            var hydrator = go.AddComponent<ShipMeshHydrator>();
            hydrator.ForceRuntimePath = true;
            hydrator.PaletteOverride = palette;
            hydrator.Configure(meshId, materialId, TrackGlobeView.TrackFallbackPalette);
            hydrator.LoadContentAsync().GetAwaiter().GetResult();

            if (hydrator.LastProblem != null || hydrator.BuiltMesh == null)
            {
                Problem = name + " did not assemble: " +
                          (hydrator.LastProblem != null ? hydrator.LastProblem.ToString()
                                                        : "no mesh in " + meshId);
                return null;
            }

            return go.transform;
        }

        /// <summary>
        /// One frame.  <paramref name="track"/> is the hovered row's track id (0 = nothing hovered),
        /// <paramref name="level"/> is [0x5b4d0] (0..0x4000) and <paramref name="deltaTime"/> drives the
        /// idle turn.
        ///
        /// With no row hovered the globe turns about its poles by itself - the object's own tick, one turn
        /// per 16 384 ms (the same message-0x104 step the View panel's model uses, `(0x4000 * delta) >> 14`).
        /// Hovering a row blends the orientation toward that track's site: the per-frame fraction is the
        /// level's own step, `(0x4000 - level) * 0x280 >> 14` over 0x4000 = up to 3.9 % of the remaining
        /// angle at level 0, snapping onto the site when the level arrives.  That reproduces the measured
        /// sweep (most of the turn in the first third of the ramp, settled exactly at 0x4000).
        /// </summary>
        public void Show(int track, int level, float deltaTime)
        {
            if (_globe == null) return;

            int step = (TrackSelect.LevelTarget - level) * FlagPush >> 14;

            if (track <= 0)
            {
                IdleYaw += 360f * deltaTime / TrackSelect.IdleTurnSeconds;
                if (IdleYaw >= 360f) IdleYaw -= 360f;
                _current = Quaternion.Euler(0f, -IdleYaw, 0f);
            }
            else
            {
                var target = SiteRotation(track);
                _current = level >= TrackSelect.LevelTarget
                    ? target
                    : Quaternion.Slerp(_current, target, step / (float)TrackSelect.LevelTarget);
            }

            _globe.localRotation = _current;

            if (_flag != null)
            {
                // the flag rises out of the globe as the level runs: at level 0 it stands the step's worth
                // inside the surface, at 0x4000 exactly on it
                var site = SiteDirection(track > 0 ? OrientationFor(track) : new Vector2(0f, 90f));
                float radius = TrackSelect.GlobeRadius * MeshUnitsPerDistanceUnit;
                float outward = radius - step * MeshUnitsPerDistanceUnit;

                _flag.localPosition = site * outward;
                _flag.localRotation = SiteStand(site);
            }
        }

        /// <summary>Starts a turn: the globe keeps the orientation it has and blends from it.</summary>
        public void BeginTurn()
        {
        }

        /// <summary>Jump straight to a track's orientation (used when the screen opens on a site).</summary>
        public void SnapTo(int track)
        {
            if (track > 0)
            {
                _current = SiteRotation(track);
                IdleYaw = 0f;
            }
            else
            {
                _current = Quaternion.identity;
            }

            if (_globe != null) _globe.localRotation = _current;
        }

        /// <summary>The site's angles in degrees: (yaw, pitch) from 0x5b6d6's two words.</summary>
        public static Vector2 OrientationFor(int track) =>
            new Vector2(TrackSelect.Degrees(TrackSelect.YawOf(track)),
                        TrackSelect.Degrees(TrackSelect.PitchOf(track)));

        /// <summary>Zeros again - the screen's first frame, with nothing hovered and the globe unrotated.</summary>
        public void Reset()
        {
            IdleYaw = 0f;
            _current = Quaternion.identity;
            if (_globe != null) _globe.localRotation = _current;
        }

        /// <summary>
        /// Where the hovered site is put in the 3D window's own frame: up and a little to the left of the
        /// disc's centre, never on it.
        ///
        /// <para><b>Measured, not read.</b>  Ten settled frames of the original - one per row, each
        /// captured after its turn had finished - were fitted with a CPU rasterizer of the same mesh,
        /// projection and texel rule.  The site's direction in view space came out at (-0.16, 0.36,
        /// -0.86) on average over the nine frames that fitted well (Amazon and New York run off the disc
        /// and scatter much more).  In pixels that is ~21 degrees above the disc's centre and ~9 to the
        /// left, which is what the flags in those frames show: the site sits at the upper left, half-way
        /// out to the limb, so the flag is seen standing on the surface instead of from straight above.
        /// The identity object matrix the draw is handed (0x5b4be) and the measured turn do not fit
        /// together yet, so the rule that produces this direction is still owed; this is the measured
        /// direction itself, applied to every track.</para>
        /// </summary>
        public static readonly Vector3 SiteViewDirection = new Vector3(-0.16f, 0.36f, -0.86f);

        /// <summary>
        /// Where the globe's north - the tangent along the meridian at the site - is put: nearly upright
        /// and leaning ~18 degrees away from the viewer, the same measurement as
        /// <see cref="SiteViewDirection"/> (mean of the per-frame fitted tangents, (0.17, 0.94, 0.31)).
        /// The two measured directions come out 4.4 degrees from perpendicular, which is the fits' own
        /// accuracy; together they fix the roll as well as the aim.
        /// </summary>
        public static readonly Vector3 NorthViewDirection = new Vector3(0.17f, 0.94f, 0.31f);

        /// <summary>
        /// The mesh-space tangent pointing north along the site's meridian - the second row of the basis
        /// FUN_0002260a builds, <c>(-xy/L, L, -yz/L)</c>, which is this vector exactly.
        /// </summary>
        public static Vector3 NorthTangent(int track)
        {
            var orientation = OrientationFor(track);
            float yaw = orientation.x * Mathf.Deg2Rad;
            float pitch = orientation.y * Mathf.Deg2Rad;
            float cosPitch = Mathf.Cos(pitch);
            return new Vector3(-cosPitch * Mathf.Cos(yaw), Mathf.Sin(pitch), -cosPitch * Mathf.Sin(yaw));
        }

        /// <summary>
        /// The globe's rotation for a track: it carries the site to <see cref="SiteViewDirection"/> and the
        /// meridian's north tangent to <see cref="NorthViewDirection"/>; the pole's own direction then
        /// follows from the site's latitude, as it must.
        ///
        /// <para><b>Prototype.</b>  Both directions are measured off the original's own frames, but the
        /// rest of the rule is not read: FUN_0005b4d2 is handed EDI = 0x5b4be, the identity matrix, and
        /// nothing writes it, yet the picture demonstrably turns to the hovered site, so the turn happens
        /// downstream of the object matrix - in the projection or the span fill - and that stage has not
        /// been followed.</para>
        /// </summary>
        public static Quaternion SiteRotation(int track)
        {
            var from = Quaternion.LookRotation(SiteDirection(OrientationFor(track)), NorthTangent(track));
            var to = Quaternion.LookRotation(SiteViewDirection.normalized, NorthViewDirection.normalized);
            return to * Quaternion.Inverse(from);
        }

        /// <summary>
        /// The frame the flag stands in at a site: its own +Y (the pole) along the outward radial, its +X
        /// (the cloth) along FUN_0002260a's row 0, the horizontal tangent (z, 0, -x) / |(x, z)|.
        ///
        /// <para>Read from the original: FUN_0002260a builds that basis at 0x5b6b2 with row 2 = the site
        /// direction, and FUN_00022b40 then rotates it by 0xc000 (-90 degrees, 0x5b5ec) so the mesh's +Y -
        /// FLAG.SHP's pole runs from y = 0 up to y = 580 - is the radial, which is also why the level's
        /// lift (0x5b62d..0x5b669) moves the flag along row 1 of the composed matrix, i.e. up the pole.</para>
        /// </summary>
        public static Quaternion SiteStand(Vector3 site)
        {
            var up = site.normalized;
            var cloth = new Vector3(up.z, 0f, -up.x);
            cloth = cloth.sqrMagnitude > 1e-12f ? cloth.normalized : Vector3.right;
            return Quaternion.LookRotation(Vector3.Cross(cloth, up), up);
        }

        /// <summary>The mesh-space direction of an (yaw, pitch) pair - the same spherical form 0x5b6d6 builds.</summary>
        public static Vector3 SiteDirection(Vector2 orientation)
        {
            float yaw = orientation.x * Mathf.Deg2Rad;
            float pitch = orientation.y * Mathf.Deg2Rad;
            float sinPitch = Mathf.Sin(pitch);
            return new Vector3(sinPitch * Mathf.Cos(yaw), Mathf.Cos(pitch), sinPitch * Mathf.Sin(yaw));
        }

        public void SetVisible(bool visible)
        {
            Visible = visible;
            if (_camera != null) _camera.enabled = visible;
            if (_root != null) _root.SetActive(visible);
        }

        /// <summary>
        /// The 3D pass lives outside the UI hierarchy: a ScreenSpaceOverlay canvas carries the
        /// CanvasScaler's scale (measured 3.3 on this screen), and a globe inheriting it would be 3.3
        /// times its coded radius - larger than the 6500/64 units to the eye, so the camera would end up
        /// inside the sphere.  The render texture is what the canvas shows; the world does not have to
        /// hang off it.
        /// </summary>
        Transform UnscaledParent() => null;

        /// <summary>
        /// The 3D pass must not inherit a canvas's layout scale: the screen rect is stretched by the CRT
        /// pixel aspect (1/0.8333) and by the CanvasScaler, which would scale the globe against the
        /// camera's own projection.
        /// </summary>
        public void Hide()
        {
            Visible = false;
            if (_camera != null) _camera.enabled = false;
        }

        void OnDestroy()
        {
            // the 3D pass is detached from the canvas, so it is not torn down with it
            if (_root != null) Discard(_root);
            if (_camera != null) Discard(_camera.gameObject);
            if (_texture == null) return;
            if (Application.isPlaying) Destroy(_texture);
            else DestroyImmediate(_texture);
            _texture = null;
        }

        static void Discard(UnityEngine.Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) Destroy(value);
            else DestroyImmediate(value);
        }

        void EnsureCamera()
        {
            int width = TrackSelect.ScreenWidth * RenderScale;
            int height = TrackSelect.ScreenHeight * RenderScale;

            if (_texture == null || _texture.width != width || _texture.height != height)
            {
                if (_texture != null) Destroy(_texture);
                _texture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
                {
                    name = "track globe",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    antiAliasing = Mathf.Max(1, QualitySettings.antiAliasing),
                };
            }

            if (_camera == null)
            {
                var go = new GameObject("Globe camera");
                go.transform.SetParent(null, false);
                _camera = go.AddComponent<Camera>();
                _camera.clearFlags = CameraClearFlags.SolidColor;
                _camera.backgroundColor = new Color(0f, 0f, 0f, 0f);   // the starfield shows through
                _camera.allowHDR = false;
                _camera.allowMSAA = true;
                _camera.useOcclusionCulling = false;
                _camera.nearClipPlane = Near;
                _camera.farClipPlane = Far;
                _camera.cullingMask = ~0;
            }

            _camera.transform.position = Vector3.zero;
            _camera.transform.rotation = Quaternion.identity;
            _camera.enabled = true;
            _camera.targetTexture = _texture;
            UpdateProjection();
        }

        /// <summary>
        /// The 3D library's projection: <c>screen = centre + v * focal / depth</c> with the centre at
        /// (0x5b, 0x6d) and the focal at 0x100 - an off-centre frustum, which a Unity field of view (a
        /// centred principal point) cannot express, so the matrix is written out by hand.
        /// </summary>
        void UpdateProjection()
        {
            float focal = TrackSelect.FocalPixels;
            float columns = TrackSelect.ScreenWidth;
            float rows = TrackSelect.ScreenHeight;
            float centreX = TrackSelect.WindowCentreX;
            float centreY = TrackSelect.WindowCentreY;

            var projection = new Matrix4x4();
            projection[0, 0] = 2f * focal / columns;
            // a point on the axis has to land at (91, 109) of the 320x200 frame: ndcX = 1 - 2*91/320
            // (the x column mirrors, the y column does not - measured on the render texture)
            projection[0, 2] = 1f - 2f * centreX / columns;
            projection[1, 1] = 2f * focal / rows;
            projection[1, 2] = 2f * centreY / rows - 1f;
            projection[2, 2] = -(Far + Near) / (Far - Near);
            projection[2, 3] = -2f * Far * Near / (Far - Near);
            projection[3, 2] = -1f;

            _camera.projectionMatrix = projection;
        }
    }
}
