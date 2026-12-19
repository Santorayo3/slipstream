// The Choose Track screen's measurable rules (docs/formats/track-select.md): the ten row rectangles
// FUN_0005b84e tests, the row-to-track permutation at 0x54e10, the labels at 0x54e21, the globe's two
// angles, the hover level's rate and the pictures' own places.
//
// The expected numbers are the original's own.  The rectangles are TRKBT_<n>.SPR's headers, which are
// what the loader copies into 0x5b362 (182, 25 + 17n) 132x15; the names' place was measured on a frame
// of the running game - "Arizona" occupies x 36..95, y 3..12 of row 1's 132x15 bitmap, centred because
// 36 = (132 - STARFONT's 60-pixel measure) / 2 - and London's angles were measured in guest RAM at
// 0x5b77b/0x5b77d (0x4600, 0x160b) on the same run.
using System;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Game;
using UnityEngine;

namespace Slipstream.Tests
{
    public class TrackSelectTests
    {
        [SetUp]
        public void UseDefaultLanguage()
        {
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            CheatState.Reset();
        }

        [TearDown]
        public void ResetCheat()
        {
            CheatState.Reset();
        }

        static string Archive()
        {
            string path = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game", "SLIPCD.RES");
            return File.Exists(path) ? path : null;
        }

        static void OpenContent()
        {
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-track-tests-" +
                                                              Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
        }

        static TrackSelectArt BuildArt()
        {
            OpenContent();
            var art = new TrackSelectArt();
            Assert.IsTrue(art.TryBuild(out var problem), problem?.ToString());
            return art;
        }

        // ---------------------------------------------------------------- the rows

        [Test]
        public void TheTenRowsAreTheSpriteRectangles()
        {
            // TRKBT_0.SPR's header: 132x15 at (182, 25); the next one is 17 rows lower
            Assert.AreEqual(new RectInt(182, 25, 132, 15), TrackSelect.RowRect(1));
            Assert.AreEqual(new RectInt(182, 42, 132, 15), TrackSelect.RowRect(2));
            Assert.AreEqual(new RectInt(182, 178, 132, 15), TrackSelect.RowRect(10));
            Assert.AreEqual(17, TrackSelect.RowPitch);
        }

        [Test]
        public void TheHitTestIsInclusiveAndSkipsTheGaps()
        {
            // FUN_0005b84e fails a rectangle only when CX < x1, x2 < CX, DX < y1 or y2 < DX
            Assert.AreEqual(1, TrackSelect.RowAt(182, 25));
            Assert.AreEqual(1, TrackSelect.RowAt(313, 39));
            Assert.AreEqual(1, TrackSelect.RowAt(250, 30));
            Assert.AreEqual(2, TrackSelect.RowAt(250, 42));
            Assert.AreEqual(10, TrackSelect.RowAt(250, 192));

            Assert.AreEqual(0, TrackSelect.RowAt(181, 30), "left of the column");
            Assert.AreEqual(0, TrackSelect.RowAt(314, 30), "right of the column");
            Assert.AreEqual(0, TrackSelect.RowAt(250, 24), "above the first row");
            Assert.AreEqual(0, TrackSelect.RowAt(250, 40), "the two-row gap between rows 1 and 2");
            Assert.AreEqual(0, TrackSelect.RowAt(250, 193), "below the last row");
        }

        [Test]
        public void TheRowToTrackMapIsThePermutationAt0x54e10()
        {
            int[] expected = { 6, 1, 7, 8, 4, 9, 5, 2, 3, 10 };
            for (int row = 1; row <= 10; row++) Assert.AreEqual(expected[row - 1], TrackSelect.TrackOf(row));

            Assert.AreEqual(0, TrackSelect.TrackOf(0));
            Assert.AreEqual(0, TrackSelect.TrackOf(11));
        }

        [Test]
        public void TheLabelsAreTheTrackNamesAt0x54e21()
        {
            string[] expected = { "Arizona", "Chicago", "Amazon", "London", "Norway",
                                  "Egypt", "France", "Hawaii", "Tokyo", "New York" };
            for (int row = 1; row <= 10; row++) Assert.AreEqual(expected[row - 1], TrackSelect.LabelOf(row));
        }

        [Test]
        public void TheGateAcceptsRowsUpToTheAllowedCount()
        {
            // 0x5b1b6 CMP AX,BX; JG: the hovered row is refused only when it is greater than the
            // count FUN_0005b339 answers, so equality is accepted.
            Assert.IsTrue(TrackSelect.IsRowAllowed(1, 1));
            Assert.IsFalse(TrackSelect.IsRowAllowed(2, 1));
            Assert.IsTrue(TrackSelect.IsRowAllowed(4, 4));
            Assert.IsFalse(TrackSelect.IsRowAllowed(5, 4));
            Assert.IsTrue(TrackSelect.IsRowAllowed(10, 0), "0 is the port's no-gate convention");
            Assert.IsFalse(TrackSelect.IsRowAllowed(0, 0));
            Assert.IsFalse(TrackSelect.IsRowAllowed(11, 10));

            Assert.IsTrue(TrackSelect.IsRowLocked(2, 1));
            Assert.IsFalse(TrackSelect.IsRowLocked(1, 1));
            Assert.IsFalse(TrackSelect.IsRowLocked(10, 0));
            Assert.IsFalse(TrackSelect.IsRowLocked(10, 10));
        }

        [Test]
        public void TheRefineryCheatBypassesTheGateButNotTheLockOverlay()
        {
            var host = new GameObject("track gate probe");
            try
            {
                var screen = host.AddComponent<TrackSelectScreen>();
                screen.AllowedRow = 1;
                Assert.IsFalse(screen.IsRowAllowed(2));
                Assert.IsTrue(screen.IsRowLocked(2));

                CheatState.Set(true);
                Assert.IsTrue(screen.IsRowAllowed(2), "0x5b1a4 skips the gate while [0x53fc8] is set");
                Assert.IsTrue(screen.IsRowAllowed(10));
                Assert.IsTrue(screen.IsRowLocked(2),
                              "the CHTRACKB setup pass still uses the count, not the cheat switch");
            }
            finally
            {
                CheatState.Reset();
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void TheRowsAboveTheGateCarryTheChtrackbOverlay()
        {
            var art = BuildArt();
            try
            {
                var row = art.Rows[0];
                Assert.AreNotSame(row.Normal, row.LockedNormal, "the locked row is a separate bitmap");
                Assert.AreNotSame(row.Highlight, row.LockedHighlight);

                // 0x5af4c..0x5afd0 stamps CHTRACKB.SPR (132x15, transparent 0, checkerboard 0x78)
                // over both the normal and the highlight bitmaps of every row above the gate.
                var overlay = ReadSprite(TrackSelect.LockOverlayId);
                Assert.AreEqual(TrackSelect.RowWidth, overlay.Width);
                Assert.AreEqual(TrackSelect.RowHeight, overlay.Height);
                Assert.AreEqual(0, overlay.TransparentIndex);
                Assert.AreEqual(120, overlay.IndexAt(1, 1), "CHTRACKB's checkerboard index 0x78");
                Assert.AreEqual(0, overlay.IndexAt(0, 0), "its border is transparent");

                int width = row.Width;
                int height = row.Height;
                int overPixel = (height - 1 - 1) * width + 1;   // file (1,1), texture runs bottom-up
                int clearPixel = (height - 1 - 0) * width + 0;  // file (0,0)

                Assert.IsTrue(art.Palette.TryComponent(120, out byte r, out byte g, out byte b));
                var expected = new Color32((byte)(r * 255 / 63), (byte)(g * 255 / 63),
                                           (byte)(b * 255 / 63), 255);

                var normal = row.Normal.texture.GetPixels32();
                var locked = row.LockedNormal.texture.GetPixels32();
                Assert.IsFalse(normal[overPixel].Equals(locked[overPixel]), "the overlay replaces the pixel");
                Assert.AreEqual(expected, locked[overPixel]);
                Assert.AreEqual(normal[clearPixel], locked[clearPixel], "transparent overlay pixels leave the row");

                var highlight = row.Highlight.texture.GetPixels32();
                var lockedHighlight = row.LockedHighlight.texture.GetPixels32();
                Assert.IsFalse(highlight[overPixel].Equals(lockedHighlight[overPixel]));
                Assert.AreEqual(expected, lockedHighlight[overPixel]);
                Assert.AreEqual(highlight[clearPixel], lockedHighlight[clearPixel]);
            }
            finally
            {
                art.Release();
            }
        }

        // ---------------------------------------------------------------- the globe

        [Test]
        public void LondonSitsAtTheAnglesMeasuredInGuestRam()
        {
            // 8 = London: (longitude, latitude) = (0, 59)
            Assert.AreEqual(0x4600, TrackSelect.YawOf(8));
            Assert.AreEqual(0x160b, TrackSelect.PitchOf(8));

            // row 1 is track 6, so the screen opens on Arizona's site
            Assert.AreEqual(6, TrackSelect.TrackOf(1));
            Assert.AreEqual(new TrackSite(-105, 39), TrackSelect.SiteOfRow(1));
        }

        [Test]
        public void TheAnglesAreDegreesTimes65536Over360()
        {
            // yaw = (lon + 180) * 0x10000 / 360 - 0x4000 + 0x600, one turn being 0x10000
            foreach (int track in new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 })
            {
                var site = TrackSelect.SiteOfTrack(track);
                int yaw = (site.Longitude + 0xb4) * 0x10000 / 0x168 - 0x4000 + 0x600;
                int pitch = (0x5a - site.Latitude) * 0x10000 / 0x168;
                Assert.AreEqual(yaw & 0xffff, TrackSelect.YawOf(track), "yaw of track " + track);
                Assert.AreEqual(pitch & 0xffff, TrackSelect.PitchOf(track), "pitch of track " + track);
            }
        }

        [Test]
        public void ThePoleIsTheTopOfTheGlobe()
        {
            // pitch 0 is the north pole: (sin 0 cos yaw, cos 0, sin 0 sin yaw) = +Y
            var north = TrackGlobeView.SiteDirection(new Vector2(123f, 0f));
            Assert.AreEqual(0f, north.x, 1e-4f);
            Assert.AreEqual(1f, north.y, 1e-4f);
            Assert.AreEqual(0f, north.z, 1e-4f);

            // and every site rides the sphere of radius 0x7d0
            foreach (int track in new[] { 1, 6, 8, 10 })
            {
                var site = TrackSelect.SiteDirection(track);
                Assert.AreEqual(1f, site.magnitude, 1e-4f, "track " + track + " is not on the unit sphere");
            }
        }

        [Test]
        public void TheFlagStandsOnTheSurfaceWithItsPoleRadial()
        {
            // FUN_0002260a builds the site's basis with row 2 = the site direction and row 0 = the
            // horizontal tangent (z, 0, -x) / |(x, z)|; FUN_00022b40 then turns it by 0xc000 so the flag's
            // own +Y - FLAG.SHP's pole, y 0..580 against x -2..441 - is the outward radial.
            foreach (int track in new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 })
            {
                var site = TrackSelect.SiteDirection(track);
                var stand = TrackGlobeView.SiteStand(site);

                var pole = stand * Vector3.up;
                Assert.AreEqual(site.x, pole.x, 1e-4f, "track " + track + " pole x");
                Assert.AreEqual(site.y, pole.y, 1e-4f, "track " + track + " pole y");
                Assert.AreEqual(site.z, pole.z, 1e-4f, "track " + track + " pole z");

                // the cloth lies in the surface: perpendicular to the radial, along (z, 0, -x)
                var cloth = stand * Vector3.right;
                Assert.AreEqual(0f, Vector3.Dot(cloth, site), 1e-4f, "track " + track + " cloth is not tangent");
                var tangent = new Vector3(site.z, 0f, -site.x).normalized;
                Assert.AreEqual(1f, Vector3.Dot(cloth, tangent), 1e-4f, "track " + track + " cloth direction");

                // and it is a rotation, not a mirror
                Assert.AreEqual(1f, (stand * Vector3.forward).magnitude, 1e-4f);
                Assert.AreEqual(1f, Quaternion.Dot(stand, stand), 1e-4f);
            }
        }

        [Test]
        public void TheFlagStandsUprightAtThePoleAndAtTheEquator()
        {
            // a site on the equator at the +Z meridian (yaw 90 degrees, pitch 90): the pole is +Z and the
            // cloth runs along +X, the direction FUN_0002260a's row 0 gives there
            var equator = TrackGlobeView.SiteDirection(new Vector2(90f, 90f));
            Assert.AreEqual(1f, equator.z, 1e-4f, "the site is on the +Z meridian");
            var stand = TrackGlobeView.SiteStand(equator);
            Assert.AreEqual(1f, Vector3.Dot(stand * Vector3.up, Vector3.forward), 1e-4f);
            Assert.AreEqual(1f, Vector3.Dot(stand * Vector3.right, Vector3.right), 1e-4f);

            // and at the north pole the pole is +Y with the cloth still horizontal: the basis row 0 falls
            // back to +X where (z, 0, -x) vanishes
            var pole = TrackGlobeView.SiteDirection(new Vector2(0f, 0f));
            var atPole = TrackGlobeView.SiteStand(pole);
            Assert.AreEqual(1f, Vector3.Dot(atPole * Vector3.up, Vector3.up), 1e-4f);
            Assert.AreEqual(0f, Vector3.Dot(atPole * Vector3.right, Vector3.up), 1e-4f);
        }

        [Test]
        public void AHoverTakesTheGlobeThroughItsWholeTurn()
        {
            // measured on the reference run: [0x5b4d0] runs 0 -> 0x4000 in 53 samples of 25 000 polls
            // (~25 ms) while the dissolve covers its 70 frames, so the ramp is ~1.33 s
            Assert.AreEqual(12365, TrackSelect.AdvanceLevel(0, 1000f));
            Assert.Less(TrackSelect.AdvanceLevel(0, 1300f), 0x4000);
            Assert.AreEqual(0x4000, TrackSelect.AdvanceLevel(0, 1330f), "the ramp is ~1325 ms");
            Assert.AreEqual(0x4000, TrackSelect.AdvanceLevel(0x4000, 1000f), "the clamp at 0x5b0e5");
            Assert.AreEqual(0f, TrackSelect.LevelPerMillisecond - 0x4000 / 1325f, 1e-4f);
        }

        [Test]
        public void TheSiteIsAboveAndLeftOfTheDiscCentre()
        {
            // the ten settled frames of the original put the hovered site up and to the left of the disc's
            // centre - never on it, which is why the flag is seen standing on the surface
            foreach (int track in new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 })
            {
                var site = TrackSelect.SiteDirection(track);
                var view = TrackGlobeView.SiteRotation(track) * site;

                Assert.AreEqual(1f, Vector3.Dot(view, TrackGlobeView.SiteViewDirection.normalized), 1e-3f,
                                "track " + track + " does not reach the measured direction");

                // the meridian's north tangent is the second measured constraint, so the roll is fixed too
                var north = TrackGlobeView.SiteRotation(track) * TrackGlobeView.NorthTangent(track);
                Assert.Greater(Vector3.Dot(north, TrackGlobeView.NorthViewDirection.normalized), 0.99f,
                               "track " + track + " does not reach the measured north");

                // and the pole follows from the site's latitude: it stays upright on screen
                Assert.Greater((TrackGlobeView.SiteRotation(track) * Vector3.up).y, 0.6f,
                               "track " + track + " is not upright");

                // project it the way the 3D pass does: centre + 256 * v / (6500 + vz)
                float depth = TrackSelect.GlobeDistance + TrackSelect.GlobeRadius * view.z;
                float px = TrackSelect.WindowCentreX + TrackSelect.FocalPixels * TrackSelect.GlobeRadius * view.x / depth;
                float py = TrackSelect.WindowCentreY - TrackSelect.FocalPixels * TrackSelect.GlobeRadius * view.y / depth;

                Assert.Less(px, TrackSelect.WindowCentreX, "track " + track + " is not left of the centre");
                Assert.Less(py, TrackSelect.WindowCentreY, "track " + track + " is not above the centre");
                Assert.Greater(px, 60f, "track " + track + " ran off the disc");
                Assert.Less(py, 85f, "track " + track + " sits too high");
            }
        }

        [Test]
        public void TheGlobeWindowIsTheProjectionCentre()
        {
            Assert.AreEqual(91, TrackSelect.WindowCentreX);
            Assert.AreEqual(109, TrackSelect.WindowCentreY);
            Assert.AreEqual(0x100, TrackSelect.FocalPixels);
            Assert.AreEqual(0x1964, TrackSelect.GlobeDistance);
            Assert.AreEqual(0x7d0, TrackSelect.GlobeRadius);
        }

        // ---------------------------------------------------------------- the earth's texture

        /// <summary>
        /// The original's own texture coordinate: FUN_0002D99C multiplies the face's word by
        /// <c>((size - 1) &lt;&lt; 16) | 0xFFFF</c> and shifts right 14, which reduces to
        /// <c>word * size * 4 - 1</c> - so word 0x4000 is the picture's last texel and an exact multiple of
        /// the word falls back into the texel below it.  Sampling the word as a plain 0..1 UV (and
        /// repeating at 1) is what put a one-texel column of the wrong edge of the picture on the globe.
        /// </summary>
        [Test]
        public void ThePictureStretchesOverItsQuadrant()
        {
            Assert.AreEqual(0, ShpMeshBuilder.TexelCoordinate16(0, 200));
            Assert.AreEqual(4 * 2048 * 200 - 1, ShpMeshBuilder.TexelCoordinate16(2048, 200));
            Assert.AreEqual(4 * 8192 * 200 - 1, ShpMeshBuilder.TexelCoordinate16(8192, 200));
            Assert.AreEqual(4 * 16384 * 200 - 1, ShpMeshBuilder.TexelCoordinate16(16384, 200));

            // the integer part is the sampled texel: 0..199 for a 200-wide picture, and 0x4000 is 199 not 0
            Assert.AreEqual(0, ShpMeshBuilder.TexelCoordinate16(0, 200) >> 16);
            Assert.AreEqual(24, ShpMeshBuilder.TexelCoordinate16(2048, 200) >> 16);
            Assert.AreEqual(99, ShpMeshBuilder.TexelCoordinate16(8192, 200) >> 16);
            Assert.AreEqual(199, ShpMeshBuilder.TexelCoordinate16(16384, 200) >> 16);

            // a coordinate is a Unity UV: word 0 is the picture's first column, 0x4000 its last one
            var first = ShpMeshBuilder.PictureCoordinate(0, 0, 200, 200);
            var last = ShpMeshBuilder.PictureCoordinate(16384, 16384, 200, 200);
            Assert.AreEqual(0f, first.x, 1e-6f);
            Assert.AreEqual(1f, first.y, 1e-6f, "V = 1 is the picture's first (top) row");
            Assert.AreEqual(1f, last.x, 1e-5f, "U just below 1 is the picture's last column");
            Assert.AreEqual(0f, last.y, 0.01f, "V = 0 is the picture's last (bottom) row");

            // and the point sampler lands on those texels rather than on a wrapped neighbour
            Assert.AreEqual(199, Mathf.FloorToInt(last.x * 200f));
            Assert.AreEqual(99, Mathf.FloorToInt(ShpMeshBuilder.PictureCoordinate(8192, 0, 200, 200).x * 200f));
        }

        /// <summary>
        /// `GLOBE.MAT`'s Earth1..4 are not four halves of one picture each: every quarter of the sphere
        /// carries one whole picture.  The mesh's own words say so - a material's faces all lie in one
        /// sign quadrant of the sphere, and their u spans the whole 0..0x4000 over that quarter's 180
        /// degrees while v spans the whole range too, from the quarter's pole (word 0, the picture's top
        /// row) to the equator (0x4000).  The two longitudes are mirrored: u runs one way on +X and the
        /// other way on -X, which is why the pictures join at both ends of the seam (EARTH1's last column
        /// meets EARTH2's first).
        /// </summary>
        [Test]
        public void EachGlobeQuarterCarriesOneWholePicture()
        {
            var globe = ReadGlobe();

            // material index -> (+x?, +y?) for every vertex of every face that names it
            var quarters = new[] { (1, true, true), (2, false, true), (3, true, false), (4, false, false) };
            foreach (var (material, positiveX, positiveY) in quarters)
            {
                int minU = int.MaxValue, maxU = int.MinValue, minV = int.MaxValue, maxV = int.MinValue;
                int faces = 0;
                foreach (var face in globe.Faces)
                {
                    if (face.MaterialIndex != material) continue;
                    faces++;
                    for (int v = 0; v < face.VertexCount; v++)
                    {
                        var vertex = globe.Vertices[face.Indices[v]];
                        if (positiveX) Assert.GreaterOrEqual(vertex.X, 0, "material " + material + " x");
                        else Assert.LessOrEqual(vertex.X, 0, "material " + material + " x");
                        if (positiveY) Assert.GreaterOrEqual(vertex.Y, 0, "material " + material + " y");
                        else Assert.LessOrEqual(vertex.Y, 0, "material " + material + " y");

                        var uv = face.TextureCoordinates[v];
                        minU = Mathf.Min(minU, uv.U); maxU = Mathf.Max(maxU, uv.U);
                        minV = Mathf.Min(minV, uv.V); maxV = Mathf.Max(maxV, uv.V);
                    }
                }

                Assert.Greater(faces, 0, "material " + material + " draws faces");
                Assert.AreEqual(0, minU, "material " + material + " starts its picture at u = 0");
                Assert.AreEqual(0x4000, maxU, "material " + material + " ends its picture at u = 0x4000");
                Assert.AreEqual(0, minV, "material " + material + " starts its picture at v = 0");
                Assert.AreEqual(0x4000, maxV, "material " + material + " ends its picture at v = 0x4000");
            }
        }

        /// <summary>
        /// The two pictures on one hemisphere join where the mesh's u ends: at the +Z vertex material 1's
        /// word is 0x4000 and material 2's is 0, so the original's picture table puts EARTH1's last column
        /// against EARTH2's first.  The files agree - measured on the four pictures, those columns differ
        /// by 3.7 palette steps, the same order as neighbouring columns inside one picture (4.4).
        /// </summary>
        [Test]
        public void TheQuarterPicturesMeetAtTheSeamMeridian()
        {
            var globe = ReadGlobe();
            int mat1AtPlusZ = -1, mat2AtPlusZ = -1;
            foreach (var face in globe.Faces)
            {
                for (int v = 0; v < face.VertexCount; v++)
                {
                    var vertex = globe.Vertices[face.Indices[v]];
                    if (vertex.X != 0 || vertex.Z <= 0) continue;   // the +Z meridian only
                    int u = face.TextureCoordinates[v].U;
                    if (face.MaterialIndex == 1) mat1AtPlusZ = Mathf.Max(mat1AtPlusZ, u);
                    if (face.MaterialIndex == 2) mat2AtPlusZ = mat2AtPlusZ < 0 ? u : Mathf.Min(mat2AtPlusZ, u);
                }
            }

            Assert.AreEqual(0x4000, mat1AtPlusZ, "EARTH1 ends at the +Z meridian");
            Assert.AreEqual(0, mat2AtPlusZ, "EARTH2 starts at the +Z meridian");

            // the north pole's word is v = 0, so the picture's first (top) row is the pole and the port
            // has to flip V for SpriteTexture's bottom-up upload
            var pole = ShpMeshBuilder.PictureCoordinate(0x4000, 0, 200, 200);
            Assert.AreEqual(1f, pole.y, 1e-6f);
        }

        static ShpFile ReadGlobe()
        {
            OpenContent();
            Assert.IsTrue(ContentId.TryParse("globe.shp", out ContentId id), "globe.shp");
            Assert.IsTrue(ContentRuntime.Store.TryRead(id, out byte[] bytes, out var problem), problem?.ToString());
            var parsed = ShpFile.Parse(bytes, "GLOBE.SHP");
            Assert.IsTrue(parsed.Ok, parsed.Problem?.ToString());
            return parsed.Value;
        }

        /// <summary>
        /// The port's own wiring, end to end: the globe's four groups get their corners projected against a
        /// 200x200 picture, so the +Z meridian's corners sample the picture's last column (not a wrapped
        /// first one) and the pole's corners sample its top row.  Corners whose face carries no texture
        /// coordinates are left alone (the flag's pole is the shipped example).
        /// </summary>
        [Test]
        public void TheGlobeMeshIsProjectedOntoItsOwnPictures()
        {
            OpenContent();
            Assert.IsTrue(ContentId.TryParse("globe.mat", out ContentId id), "globe.mat");
            Assert.IsTrue(ContentRuntime.Store.TryRead(id, out byte[] bytes, out var problem), problem?.ToString());
            var materials = MaterialFile.Parse(bytes, "GLOBE.MAT");
            Assert.IsTrue(materials.Ok, materials.Problem?.ToString());

            var built = ShpMeshBuilder.Build(ReadGlobe(), materials.Value, "GLOBE.SHP");
            var texture = new Texture2D(200, 200, TextureFormat.RGBA32, false);
            try
            {
                // every globe corner carries coordinates, and material 1 is the +X/+Y quarter
                for (int at = 0; at < built.CornerGroups.Length; at++)
                    Assert.That(built.CornerGroups[at], Is.InRange(0, 3));

                for (int group = 0; group < built.Groups.Count; group++)
                    ShipMeshHydrator.ProjectPicture(built, group, texture);

                var uvs = built.Mesh.uv;
                float maxU = 0f, maxV = 0f;
                for (int at = 0; at < uvs.Length; at++)
                {
                    Assert.That(uvs[at].x, Is.InRange(-1e-5f, 1f), "U stays inside the picture");
                    Assert.That(uvs[at].y, Is.InRange(-1e-5f, 1f), "V stays inside the picture");
                    if (built.CornerGroups[at] != 0) continue;
                    maxU = Mathf.Max(maxU, uvs[at].x);
                    maxV = Mathf.Max(maxV, uvs[at].y);
                }

                // EARTH1's +Z corners are the last texel column; its pole corners are the top row
                Assert.AreEqual(199, Mathf.Min(199, Mathf.FloorToInt(maxU * 200f)),
                                "the +Z meridian of EARTH1 is its last column");
                Assert.AreEqual(1f, maxV, 1e-5f, "the pole is the picture's top row (V = 1, clamped)");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(built.Mesh);
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        // ---------------------------------------------------------------- the pictures

        [Test]
        public void TheStarfieldCarriesTheScreensPalette()
        {
            var art = BuildArt();
            try
            {
                Assert.AreEqual(320, art.Backdrop.texture.width);
                Assert.AreEqual(200, art.Backdrop.texture.height);
                Assert.IsNotNull(art.Palette);
                Assert.AreEqual(248, art.Palette.Count);
                Assert.AreEqual(0, art.Palette.FirstIndex);
            }
            finally
            {
                art.Release();
            }
        }

        [Test]
        public void TheTitleIsChTrackWithChooseTrackCentredInIt()
        {
            var art = BuildArt();
            try
            {
                Assert.AreEqual("Choose Track", art.TitleText);
                Assert.AreEqual(176, art.Title.texture.width);
                Assert.AreEqual(15, art.Title.texture.height);

                // the line is the bar's own tag, centred over its 176 pixels at pen row 3; STARFONT
                // measures the nine characters 106 wide, so the pen lands on column 35 as on the frame
                var font = ScreenText.FontOf(TrackSelect.FontId);
                Assert.AreEqual(106, font.Measure("Choose Track"), "STARFONT's measure of the title");
                Assert.AreEqual(35, (TrackSelect.TitleWidth - font.Measure("Choose Track")) / 2,
                                "the title's pen column");
                Assert.AreEqual(3, TrackSelect.LabelTop, "the title's pen row");
            }
            finally
            {
                art.Release();
            }
        }

        [Test]
        public void EveryRowIsItsSpriteWithTheTrackNameCentredInIt()
        {
            var art = BuildArt();
            try
            {
                Assert.AreEqual(10, art.Rows.Length);
                for (int row = 1; row <= 10; row++)
                {
                    var built = art.Rows[row - 1];
                    Assert.IsTrue(built.IsValid, "row " + row);
                    Assert.AreEqual(182, built.X);
                    Assert.AreEqual(25 + 17 * (row - 1), built.Y);
                    Assert.AreEqual(132, built.Width);
                    Assert.AreEqual(15, built.Height);
                }

                // measured on the reference frame: "Arizona" at x 36..95, y 3..12 of row 1 - the name
                // centred in the 132-pixel template: 36 = (132 - STARFONT's 60) / 2, pen row 3
                var font = ScreenText.FontOf(TrackSelect.FontId);
                int measure = font.Measure(art.RowLabels[0]);
                Assert.AreEqual(60, measure, "STARFONT's measure of \"Arizona\"");
                Assert.AreEqual(36, (TrackSelect.RowWidth - measure) / 2, "the name's pen column");
                Assert.AreEqual(36 + measure - 1, 95, "the name's last inked column");
                Assert.AreEqual(3, TrackSelect.LabelTop, "the name's pen row");
                Assert.AreEqual(12, font.Height, "a STARFONT cell is 12 rows; \"Arizona\" inks 3..12 of them");
            }
            finally
            {
                art.Release();
            }
        }

        [Test]
        public void TheRowIdsAreTheTemplatesPatchedAt0x5b46c()
        {
            // "TRKBT??.SPR" with '_' then '0'..'9', then 'H' for the lit set
            Assert.AreEqual("trkbt_0.spr", TrackSelect.RowId(1));
            Assert.AreEqual("trkbt_9.spr", TrackSelect.RowId(10));
            Assert.AreEqual("trkbth0.spr", TrackSelect.RowHighlightId(1));
            Assert.AreEqual("trkbth9.spr", TrackSelect.RowHighlightId(10));
        }

        /// <summary>
        /// Where the stamped text landed: every texel whose colour is not the picture's own.  The
        /// original stamps *into* the bitmap (FUN_0005b9a4), so the label cannot be measured separately
        /// from the picture - only by comparing the two.
        /// </summary>
        static RectInt StampBounds(SpriteFile sprite, PaletteFile palette, Texture2D stamped)
        {
            byte[] rgb = sprite.ToRgb(palette);
            var pixels = stamped.GetPixels32();
            int width = sprite.Width;
            int height = sprite.Height;

            int minX = width, maxX = -1, minY = height, maxY = -1;
            for (int y = 0; y < height; y++)
            {
                int row = (height - 1 - y) * width;   // texture space runs bottom-up
                for (int x = 0; x < width; x++)
                {
                    int at = (y * width + x) * 3;
                    var pixel = pixels[row + x];
                    bool clear = pixel.a == 0;
                    if (!clear && pixel.r == rgb[at] && pixel.g == rgb[at + 1] && pixel.b == rgb[at + 2])
                        continue;

                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }

            return new RectInt(minX, minY, maxX - minX + 1, maxY - minY + 1);
        }

        static SpriteFile ReadSprite(string id)
        {
            Assert.IsTrue(MenuArt.TryRead(id, out byte[] bytes, out var problem), problem?.ToString());
            var parsed = SpriteFile.Parse(bytes, id);
            Assert.IsTrue(parsed.Ok, parsed.Problem?.ToString());
            return parsed.Value;
        }
    }
}
