// The moving doors on a running original-machine race (docs/formats/doors.md): the track's TOKYO
// geometry has five flag-0x20 panels, `RaceSession.ShowTrackObject` attaches `RaceDoors`, the
// content table builds five renderers, and each renderer follows the live scene-object position
// and matrix in the machine's pool plus the live record's template extents and clip plane instead
// of a static or guessed transform.
using System.Collections;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.TestTools;

namespace Slipstream.PlayMode.Tests
{
    public class RaceDoorsPlayModeTests
    {
        [UnityTest]
        public IEnumerator TokyoDoorsRenderAtTheMachinesPoolPositions()
        {
            var go = new GameObject("door presentation test");
            go.SetActive(false);
            var session = go.AddComponent<RaceSession>();
            session.Configure(3, "", "racer0.art", "cars.mat", true); // id 3 is TOKYO
            session.ConfigureSource(RaceBootMode.SingleRace, true);
            go.SetActive(true);

            var runner = session.Runner;
            Assert.IsNotNull(runner, "the session found a runner");

            RaceDoors doors = null;
            float until = Time.realtimeSinceStartup + 180f;
            while (Time.realtimeSinceStartup < until)
            {
                runner.StepOnce();
                yield return null;
                doors = Object.FindFirstObjectByType<RaceDoors>(FindObjectsInactive.Include);
                if (session.Source == RaceSource.Original && doors != null && doors.Ready &&
                    doors.VisibleCount == 5)
                    break;
            }
            if (session.Source != RaceSource.Original)
            {
                Object.Destroy(go);
                Assert.Ignore("no original machine here: " + session.Status);
            }

            Assert.IsNotNull(doors, "the track object carries RaceDoors");
            // `yield return null` resumes in Update, before the LateUpdate that places the renderers;
            // let one LateUpdate run after the door table became visible.
            yield return null;
            Assert.AreEqual(5, doors.DoorCount, "TOKYO has five door panels");
            Assert.AreEqual(5, doors.VisibleCount, "all five are drawn once the race is setup");

            var machine = session.Machine;
            Assert.IsNotNull(machine, "the original machine runs the race");
            byte[] count = machine.Read(RaceDoors.DoorCountAddress, 2);
            Assert.IsNotNull(count);
            Assert.AreEqual(5, count[0] | (count[1] << 8));

            byte[] records = new byte[5 * TrackDoorTable.RecordBytes];
            Assert.IsTrue(machine.Read(RaceDoors.DoorTableAddress, records, records.Length));
            byte[] pointer = machine.Read(RaceDoors.PoolPointerAddress, 4);
            Assert.IsNotNull(pointer);
            int poolBase = I32(pointer, 0);
            Assert.AreNotEqual(0, poolBase);

            byte[] viewBytes = new byte[12];
            Assert.IsTrue(machine.Read((uint)(poolBase + RaceDoors.ObjectPositionOffset), viewBytes, 12),
                          "root scene object 0 (camera) is in the pool");
            Vector3 viewWorld = new Vector3(I32(viewBytes, 0) * RaceDoors.PositionScale,
                                            I32(viewBytes, 4) * RaceDoors.PositionScale,
                                            I32(viewBytes, 8) * RaceDoors.PositionScale);

            for (int i = 0; i < 5; i++)
            {
                int record = i * TrackDoorTable.RecordBytes;
                int handle = records[record + RaceDoors.ObjectHandleOffset] |
                             (records[record + RaceDoors.ObjectHandleOffset + 1] << 8);
                byte[] position = new byte[12];
                Assert.IsTrue(machine.Read((uint)(poolBase + handle + RaceDoors.ObjectPositionOffset),
                                           position, 12), "door " + i + " object is in the pool");
                Vector3 expected = new Vector3(I32(position, 0) * RaceDoors.PositionScale,
                                               I32(position, 4) * RaceDoors.PositionScale,
                                               I32(position, 8) * RaceDoors.PositionScale);
                var renderer = doors.RendererOf(i);
                Assert.IsNotNull(renderer, "door " + i + " renderer");
                Assert.IsTrue(renderer.enabled);
                Assert.AreEqual(expected.x, renderer.transform.position.x, 1e-4f, "door " + i + " x");
                Assert.AreEqual(expected.y, renderer.transform.position.y, 1e-4f, "door " + i + " y");
                Assert.AreEqual(expected.z, renderer.transform.position.z, 1e-4f, "door " + i + " z");

                byte[] objectBytes = new byte[RaceDoors.ObjectReadBytes];
                Assert.IsTrue(machine.Read((uint)(poolBase + handle + RaceDoors.ObjectPositionOffset),
                                           objectBytes, objectBytes.Length));
                // FUN_0003C2EA negates row0/row2 x/z before drawing the source-side node; the
                // neighbour node calls FUN_0003C22A directly.  Which sector's node is used is
                // selected by the camera's side of the panel plane.
                bool sourceSide = RaceDoors.IsOnSourceSide(doors.Doors.Doors[i], viewWorld);
                float sign = sourceSide ? -1f : 1f;
                Vector3 fwd = new Vector3(sign * I16(objectBytes, RaceDoors.ObjectMatrixInRead + 12),
                                          sign * I16(objectBytes, RaceDoors.ObjectMatrixInRead + 14),
                                          sign * I16(objectBytes, RaceDoors.ObjectMatrixInRead + 16)).normalized;
                Vector3 up = new Vector3(I16(objectBytes, RaceDoors.ObjectMatrixInRead + 6),
                                         I16(objectBytes, RaceDoors.ObjectMatrixInRead + 8),
                                         I16(objectBytes, RaceDoors.ObjectMatrixInRead + 10)).normalized;
                Quaternion expectedRotation = Quaternion.LookRotation(fwd, up);
                Assert.Less(Quaternion.Angle(expectedRotation, renderer.transform.rotation), 0.05f,
                            "door " + i + " rotation matches the guest object matrix + draw flip");

                int halfWidth = I32(records, record + 0x3C);
                int halfHeight = I32(records, record + 0x48);
                int motionX = I16(records, record + 0x5E);
                int motionY = I16(records, record + 0x60);
                int motionZ = I16(records, record + 0x62);
                int sx = halfWidth, sy = halfHeight;
                if (motionY == 0) { int swap = sx; sx = sy; sy = swap; }
                sx = (sx >> 6) << 6;
                sy = (sy >> 6) << 6;
                Vector3 expectedScale = new Vector3(sx * 2f * RaceDoors.PositionScale,
                                                     sy * 2f * RaceDoors.PositionScale, 1f);
                Assert.AreEqual(expectedScale.x, renderer.transform.localScale.x, 1e-5f,
                                "door " + i + " template width");
                Assert.AreEqual(expectedScale.y, renderer.transform.localScale.y, 1e-5f,
                                "door " + i + " template height");

                Vector3 normal = new Vector3(-motionX, -motionY, -motionZ).normalized;
                Vector3 point = new Vector3(I32(records, record + 0x18) * RaceDoors.PositionScale,
                                            I32(records, record + 0x1C) * RaceDoors.PositionScale,
                                            I32(records, record + 0x20) * RaceDoors.PositionScale);
                float w = -Vector3.Dot(normal, point);
                var doorMesh = renderer.GetComponent<UnityEngine.MeshFilter>().sharedMesh;
                Assert.AreEqual(4, doorMesh.uv2.Length, "door quad carries TEXCOORD1 (paint=0)");
                Assert.AreEqual(4, doorMesh.uv3.Length, "door quad carries TEXCOORD2 (recess=0)");
                for (int v = 0; v < 4; v++)
                {
                    Assert.AreEqual(Vector2.zero, doorMesh.uv2[v]);
                    Assert.AreEqual(Vector2.zero, doorMesh.uv3[v]);
                }
                var block = new MaterialPropertyBlock();
                renderer.GetPropertyBlock(block);
                Assert.AreEqual(1f, block.GetFloat("_SlipClipActive"), 1e-6f,
                                "door " + i + " clip plane active");
                Vector4 clip = block.GetVector("_SlipClipPlane");
                Assert.AreEqual(normal.x, clip.x, 1e-4f, "door " + i + " clip normal x");
                Assert.AreEqual(normal.y, clip.y, 1e-4f, "door " + i + " clip normal y");
                Assert.AreEqual(normal.z, clip.z, 1e-4f, "door " + i + " clip normal z");
                Assert.AreEqual(w, clip.w, 1e-3f, "door " + i + " clip offset");

                Assert.IsNotNull(renderer.sharedMaterial);
                Assert.AreEqual("Slipstream/PaletteTexturedLit", renderer.sharedMaterial.shader.name);
                Assert.IsNotNull(renderer.sharedMaterial.GetTexture("_MainTex"));
            }

            Vector3 before = doors.RendererOf(0).transform.position;
            bool moved = false;
            for (int i = 0; i < 120 && !moved; i++)
            {
                runner.StepOnce();
                yield return null;
                moved = (doors.RendererOf(0).transform.position - before).sqrMagnitude > 1e-10f;
            }
            Assert.IsTrue(moved, "the running race moves a door through its pool position");

            Object.Destroy(go);
        }

        static int I32(byte[] bytes, int offset) =>
            bytes[offset] | (bytes[offset + 1] << 8) | (bytes[offset + 2] << 16) | (bytes[offset + 3] << 24);

        static int I16(byte[] bytes, int offset) =>
            (short)(bytes[offset] | (bytes[offset + 1] << 8));
    }
}
