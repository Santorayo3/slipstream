// The projectiles' rule (docs/race-screen.md section 7.4): a shot is an entity record whose
// per-frame body is 0x5C481, and it is drawn as a tracer from the position stored for it last frame
// to the position it has now, in the ink word 0xFD00FE (the red rows above and below a yellow core) -
// which is why the sprite pass never draws one.  The port draws that line as a stripe of world
// geometry with the original's fixed 16.16 view-space half-widths (0xA0 outer, 0x3C core), so it
// narrows with distance and is occluded by the track like any other world geometry.
using NUnit.Framework;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;

namespace Slipstream.Tests
{
    public class ProjectileTests
    {
        static void Put(byte[] raw, int offset, int value)
        {
            raw[offset] = (byte)value;
            raw[offset + 1] = (byte)(value >> 8);
            raw[offset + 2] = (byte)(value >> 16);
            raw[offset + 3] = (byte)(value >> 24);
        }

        [Test]
        public void AShotIsTheRecordWhoseBodyIsTheShotBody()
        {
            // measured in the pool right after a trigger pull: body 0x5C481, draw body and picture 0
            Assert.AreEqual(0x5C481, RaceProjectiles.ShotBody);
            var entities = new EntityRecordTable();
            int record = 25;
            int offset = record * EntityRecordTable.Stride;
            entities.Raw[offset] = 1;
            Put(entities.Raw, offset + 0x38, RaceProjectiles.ShotBody);

            Assert.IsTrue(entities.Live(record));
            Assert.AreEqual(RaceProjectiles.ShotBody, entities.Handler(record));
            Assert.AreEqual(0, entities.SpriteHandle(record), "a shot has no picture");
            Assert.AreEqual(0u, entities.HandlerArgument(record), "and no sprite draw body");
        }

        [Test]
        public void TheTracerRunsFromTheStoredPositionToTheLiveOne()
        {
            // the shot body's draw branch writes the record's world position into the vehicle
            // block's +0xC/+0x10/+0x14 (entity +0x6C/+0x70/+0x74) - the next frame's line starts there
            var entities = new EntityRecordTable();
            int record = 25;
            int offset = record * EntityRecordTable.Stride;
            Put(entities.Raw, offset + 0x14, 4 * 65536);
            Put(entities.Raw, offset + 0x18, 2 * 65536);
            Put(entities.Raw, offset + 0x1C, 9 * 65536);
            Put(entities.Raw, offset + 0x6C, 4 * 65536);
            Put(entities.Raw, offset + 0x70, 2 * 65536);
            Put(entities.Raw, offset + 0x74, 6 * 65536);

            Assert.AreEqual(4f, entities.X(record) / 65536f, 1e-4f);
            Assert.AreEqual(6f, entities.ShotFromZ(record) / 65536f, 1e-4f);
            Assert.AreEqual(9f, entities.Z(record) / 65536f, 1e-4f);
        }

        [Test]
        public void TheTracerUsesTheInkWordTheShotBodyQueues()
        {
            // 0xFD00FE: low byte 0xFE (yellow), high byte 0xFD (red, when the hit/moved flag is set)
            Assert.AreEqual(0xFE, RaceProjectiles.ShotInk);
            Assert.AreEqual(0xFD, RaceProjectiles.ShotHitInk);
        }

        [Test]
        public void TheTracerIsARedStripeAroundAYellowCore()
        {
            // 0x3db46 offsets the red quad by -0xA0/+0xA0 and the yellow core by -0x3C/+0x3C
            Assert.AreEqual(0xA0, RaceProjectiles.OuterHalfWidth);
            Assert.AreEqual(0x3C, RaceProjectiles.CoreHalfWidth);
            Assert.AreEqual(0xA0 / 65536f, RaceProjectiles.OuterHalfWidthWorld, 1e-9f);
            Assert.AreEqual(0x3C / 65536f, RaceProjectiles.CoreHalfWidthWorld, 1e-9f);

            var corners = new Vector3[4];
            Assert.IsTrue(RaceProjectiles.Band(new Vector3(0f, 0f, 10f), new Vector3(2f, 0f, 10f),
                                               RaceProjectiles.OuterHalfWidthWorld, corners),
                          "a shot that has moved gives a band");

            // row0 = normalize(viewForward x dir): a horizontal shot gets a vertical band, of the
            // original's fixed world width (it does not grow with depth)
            float half = RaceProjectiles.OuterHalfWidthWorld;
            Assert.AreEqual(0f, corners[0].x, 1e-6f);
            Assert.AreEqual(-half, corners[0].y, 1e-6f);
            Assert.AreEqual(half, corners[1].y, 1e-6f);
            Assert.AreEqual(2f, corners[2].x, 1e-6f);
            Assert.AreEqual(10f, corners[3].z, 1e-6f, "the band keeps the endpoints' own depth");

            Assert.IsTrue(RaceProjectiles.Band(new Vector3(0f, 0f, 20f), new Vector3(2f, 0f, 20f),
                                               RaceProjectiles.OuterHalfWidthWorld, corners));
            Assert.AreEqual(-half, corners[0].y, 1e-6f,
                            "the half-width is the same world offset at any depth");
            Assert.IsFalse(RaceProjectiles.Band(new Vector3(1f, 2f, 5f), new Vector3(1f, 2f, 5f),
                                                RaceProjectiles.OuterHalfWidthWorld, corners),
                           "a shot that has not moved yet has no stripe");
        }

        /// <summary>
        /// The offsets are applied in view space at each endpoint's own depth, so the projected streak
        /// narrows as the shot flies away - the original's distance scaling.  Because row0 is the cross
        /// of the view forward and the shot direction, rolling the camera turns the band with it, and a
        /// shot straight down the view axis uses the original's `0x211bc` identity fallback (row0 = right).
        /// </summary>
        [Test]
        public void TheStripeNarrowsWithDistanceAndRollsWithTheView()
        {
            var corners = new Vector3[4];
            var from = new Vector3(0f, 0f, 2f);
            var to = new Vector3(0f, 0f, 4f);
            Assert.IsTrue(RaceProjectiles.Band(from, to, RaceProjectiles.OuterHalfWidthWorld, corners),
                          "a shot straight away from the eye still gets a band");
            for (int i = 0; i < 4; i++)
                Assert.AreEqual(RaceProjectiles.OuterHalfWidthWorld * ((i == 1 || i == 2) ? 1f : -1f),
                                corners[i].x, 1e-6f,
                                "the zero-cross fallback offsets along the view's right axis");
            Assert.AreEqual(from.z, corners[0].z, 1e-6f);
            Assert.AreEqual(to.z, corners[2].z, 1e-6f);

            System.Func<Vector3, Vector2> project = v => new Vector2(v.x / v.z, v.y / v.z);
            float nearWidth = (project(corners[1]) - project(corners[0])).magnitude;
            float farWidth = (project(corners[3]) - project(corners[2])).magnitude;
            Assert.AreEqual(2f * RaceProjectiles.OuterHalfWidthWorld / 2f, nearWidth, 1e-6f);
            Assert.AreEqual(nearWidth * 0.5f, farWidth, 1e-6f,
                            "the fixed world width projects half as wide at twice the depth");

            var sideFrom = new Vector3(0f, 0f, 10f);
            var sideTo = new Vector3(2f, 0f, 10f);
            Assert.IsTrue(RaceProjectiles.Band(sideFrom, sideTo, RaceProjectiles.OuterHalfWidthWorld, corners));
            Vector2 across = (project(corners[1]) - project(corners[0])).normalized;
            Assert.AreEqual(0f, across.x, 1e-5f, "a horizontal shot's band is vertical");

            // roll the view 30 degrees: the endpoints and row0 turn about the view axis together
            Quaternion roll = Quaternion.Euler(0f, 0f, 30f);
            Assert.IsTrue(RaceProjectiles.Band(roll * sideFrom, roll * sideTo,
                                               RaceProjectiles.OuterHalfWidthWorld, corners));
            Vector2 rolled = (project(corners[1]) - project(corners[0])).normalized;
            Assert.AreEqual(Mathf.Cos(30f * Mathf.Deg2Rad), Vector2.Dot(rolled, across), 1e-4f,
                            "the stripe follows the camera's bank");
        }

        /// <summary>
        /// The stripe is real geometry at the render's own resolution, three rows thick with the
        /// yellow row in the middle, and it is depth-tested: the shot shows until the track puts a
        /// surface in front of it, and then the surface wins.  A 320x200 picture on a screen-space
        /// canvas could be neither sharp nor occluded, which is what this replaces.
        ///
        /// Everything sits far from the world origin and above the track, so a stripe left in the
        /// view's own coordinates (the bug this test exists for) lands nowhere near the camera, and
        /// the only thing in the frame is the stripe and the wall.
        /// </summary>
        [Test]
        public void TheStripeIsRedAroundAYellowCoreAndTheSceneInFrontOfItHidesIt()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("no graphics device to draw with");

            const float eyeY = 5000f;
            const float eyeZ = -0.2f;                  // close enough for the fixed 0.0049-unit band to show
            var cameraObject = new GameObject("tracer test camera");
            var camera = cameraObject.AddComponent<Camera>();
            camera.transform.position = new Vector3(-300f, eyeY, eyeZ);   // looking down +z
            camera.transform.rotation = Quaternion.identity;
            camera.fieldOfView = 60f;
            camera.aspect = 1f;
            camera.nearClipPlane = 0.01f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;

            var rig = new GameObject("tracer test");
            var projectiles = rig.AddComponent<RaceProjectiles>();
            projectiles.View = camera;

            // one shot at the eye's own height whose stored (tail) position is two units away, so the
            // stripe crosses the view's centre row
            EntityRecordTable entities = Shot(-300f, -298f, eyeY);

            const int size = 1024;
            projectiles.Draw(null, entities, 1f);
            Assert.AreEqual(2, projectiles.BandCount, "one live shot: the red stripe and its yellow core");

            Color32[] pixels = Render(camera, size);
            int middle = size / 2;
            int column = middle + 64;                // inside the stripe, away from its end
            int rows = 0, columns = 0;
            for (int y = 0; y < size; y++)
                if (Bright(pixels[y * size + column])) rows++;
            for (int x = 0; x < size; x++)
                if (Bright(pixels[middle * size + x])) columns++;
            Assert.Greater(columns, 8, "the stripe is drawn");
            // fixed world width at the shot's depth, projected through the camera's 60-degree view
            float depth = -eyeZ;
            float viewHeight = 2f * depth * Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            Assert.AreEqual(size * (2f * RaceProjectiles.OuterHalfWidthWorld) / viewHeight, rows, 2f,
                            "the band is the original's fixed 0xA0 world half-width");

            // and the yellow row is inside the red ones
            int bottom = -1, top = -1;
            for (int y = 0; y < size; y++)
                if (Bright(pixels[y * size + column]))
                {
                    if (bottom < 0) bottom = y;
                    top = y;
                }
            Color32 edge = pixels[bottom * size + column];
            bool core = false;
            for (int y = bottom; y <= top; y++)
                if (pixels[y * size + column].g > edge.g) core = true;
            Assert.IsTrue(core, "the yellow core is inside the red band");

            // the track's surface, between the eye and the shot (the eye is at z - 5, the shot at z 0)
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.transform.position = new Vector3(-300f, eyeY, eyeZ + 0.1f);
            wall.transform.localScale = new Vector3(10f, 10f, 0.01f);
            var wallMaterial = new Material(Shader.Find("Unlit/Color"));
            if (wallMaterial.HasProperty("_Color")) wallMaterial.color = Color.green;
            wall.GetComponent<MeshRenderer>().sharedMaterial = wallMaterial;

            pixels = Render(camera, size);
            Assert.Greater((int)pixels[middle * size + column].g, 30,
                           "the wall in front of the shot is what is seen");
            Assert.Less((int)pixels[middle * size + column].r, 30, "and the shot does not paint over it");

            Object.DestroyImmediate(wall);
            Object.DestroyImmediate(wallMaterial);
            Object.DestroyImmediate(rig);
            Object.DestroyImmediate(cameraObject);
        }

        static bool Bright(Color32 pixel) => (int)pixel.r + pixel.g + pixel.b > 30;

        /// <summary>
        /// The picture is blended between the two original frames the render moment brackets
        /// (FrameTimeline): a race frame lasts 71-114 ms, so a stripe drawn from one frame steps at
        /// ~12 Hz.  Both ends move on that clock - the head towards where the shot is now, the tail
        /// towards where the body stored it - which keeps the stripe's length at one frame of travel.
        /// </summary>
        [Test]
        public void TheStripeIsBlendedBetweenTheTwoFramesThePictureIsDrawnFrom()
        {
            var cameraObject = new GameObject("blend test camera");
            var camera = cameraObject.AddComponent<Camera>();
            camera.transform.position = new Vector3(-300f, 5000f, -5f);
            camera.transform.rotation = Quaternion.identity;
            camera.fieldOfView = 60f;

            var rig = new GameObject("blend test");
            var projectiles = rig.AddComponent<RaceProjectiles>();
            projectiles.View = camera;

            EntityRecordTable older = Shot(-300f, -301f, 5000f);   // head -300, tail -301
            EntityRecordTable newer = Shot(-298f, -300f, 5000f);   // head -298, tail -300

            projectiles.Draw(older, newer, 0.5f);
            Bounds blended = projectiles.StreakMesh.bounds;
            Assert.AreEqual(-299f, blended.max.x, 1e-3f, "the head is halfway between the frames");
            Assert.AreEqual(-300.5f, blended.min.x, 1e-3f, "and the tail with it");

            projectiles.Draw(null, newer, 1f);
            Bounds newest = projectiles.StreakMesh.bounds;
            Assert.AreEqual(-298f, newest.max.x, 1e-3f, "with no older frame the newest one is drawn");
            Assert.AreEqual(-300f, newest.min.x, 1e-3f);

            // a record slot a newly fired shot took over holds a different bolt: the older frame's
            // live point is nowhere near the newer frame's stored one, so there is nothing to blend
            EntityRecordTable reused = Shot(-200f, -201f, 5000f);
            projectiles.Draw(reused, newer, 0.5f);
            Bounds replaced = projectiles.StreakMesh.bounds;
            Assert.AreEqual(-298f, replaced.max.x, 1e-3f, "a reused slot is drawn as the newest frame has it");
            Assert.AreEqual(-300f, replaced.min.x, 1e-3f);

            Object.DestroyImmediate(rig);
            Object.DestroyImmediate(cameraObject);
        }

        /// <summary>One record table holding a single shot from <paramref name="tailX"/> to
        /// <paramref name="headX"/> at the given height.</summary>
        static EntityRecordTable Shot(float headX, float tailX, float y)
        {
            var entities = new EntityRecordTable();
            int offset = 25 * EntityRecordTable.Stride;
            entities.Raw[offset] = 1;
            Put(entities.Raw, offset + 0x38, RaceProjectiles.ShotBody);
            Put(entities.Raw, offset + 0x14, (int)(headX * 65536));
            Put(entities.Raw, offset + 0x18, (int)(y * 65536));
            Put(entities.Raw, offset + 0x6C, (int)(tailX * 65536));
            Put(entities.Raw, offset + 0x70, (int)(y * 65536));
            return entities;
        }

        static Color32[] Render(Camera camera, int size)
        {
            var texture = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32);
            RenderTexture previous = RenderTexture.active;
            camera.targetTexture = texture;
            camera.Render();
            RenderTexture.active = texture;
            var read = new Texture2D(size, size, TextureFormat.RGBA32, false);
            read.ReadPixels(new Rect(0, 0, size, size), 0, 0);
            read.Apply();
            Color32[] pixels = read.GetPixels32();
            RenderTexture.active = previous;
            camera.targetTexture = null;
            Object.DestroyImmediate(read);
            Object.DestroyImmediate(texture);
            return pixels;
        }

        [Test]
        public void TheImpactIsAFireSpriteHeldForAPresentationDuration()
        {
            // FUN_00035DF3 draws the Fire*.SPR family through FUN_00019ACC with EDX = 0xA00 as the
            // half-size, cycling the family's four frames on the shared index 0x35DF1.
            Assert.AreEqual(0xA00, RaceProjectiles.FlashHalfSize, "the sprite square's half-size");
            Assert.AreEqual(4, RaceProjectiles.FlashFrames, "the family is four frames");

            // the original paints the picture into one 70 Hz frame; the port shows the same picture
            // for a third of a second, and never drops it in the pass that created it
            Assert.AreEqual(1f / 3f, RaceProjectiles.DefaultFlashSeconds, 1e-6f, "a third of a second");
            float held = RaceProjectiles.DefaultFlashSeconds;
            Assert.IsFalse(RaceProjectiles.FlashExpired(false, 10.0, held), "not dropped before it was drawn");
            Assert.IsFalse(RaceProjectiles.FlashExpired(true, 0.0, held), "it is drawn on its own frame");
            Assert.IsFalse(RaceProjectiles.FlashExpired(true, held * 0.99, held), "it stays for the duration");
            Assert.IsTrue(RaceProjectiles.FlashExpired(true, held, held), "and goes when the time is up");
        }
    }
}
