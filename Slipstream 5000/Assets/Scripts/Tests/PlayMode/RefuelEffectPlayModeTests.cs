using System.Collections;
using NUnit.Framework;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.TestTools;

namespace Slipstream.PlayMode.Tests
{
    /// <summary>
    /// The refuel tunnel's lightning wiring on a running race: a driver record whose slot is the
    /// track's refuel slot gets FUN_0003d8c0's eight bolts, and the mesh is filled with the
    /// eight-piece ribbons; leaving the slot takes them away again.
    /// </summary>
    public class RefuelEffectPlayModeTests
    {
        [UnityTest]
        public IEnumerator APlayerInTheRefuelSlotGetsEightBolts()
        {
            var go = new GameObject("refuel effect test");
            go.SetActive(false);
            var session = go.AddComponent<RaceSession>();
            // CHICAGO is track id 1, the track whose refuel slot is 0x1A42
            session.Configure(1, "", "racer0.art", "cars.mat", true);
            session.ConfigureSource(RaceBootMode.SingleRace, true);

            var cameraObject = new GameObject("refuel test camera");
            var camera = cameraObject.AddComponent<Camera>();
            camera.transform.position = new Vector3(0f, 2f, 0f);
            camera.transform.rotation = Quaternion.identity;
            camera.fieldOfView = 68f;

            var fx = go.AddComponent<RaceRefuelEffect>();
            fx.Session = session;
            fx.View = camera;
            go.SetActive(true);

            var runner = session.Runner;
            Assert.IsNotNull(runner, "the session found a runner");

            float until = Time.realtimeSinceStartup + 180f;
            while (session.Source != RaceSource.Original && Time.realtimeSinceStartup < until)
            {
                runner.StepOnce();
                yield return null;
            }
            if (session.Source != RaceSource.Original)
            {
                Object.Destroy(go);
                Object.Destroy(cameraObject);
                Assert.Ignore("no original machine here: " + session.Status);
            }

            session.Machine.Poke(session.Machine.Polls, MachineHost.AiPlayerAddress, 2, 2);
            for (int i = 0; i < 900; i++) runner.StepOnce();
            yield return null;                              // RaceSession places the crafts

            int record = session.PlayerRecordOf(1);
            Assert.GreaterOrEqual(record, 0, "the race has a player record");
            int entity = session.PlayerEntity;
            Assert.GreaterOrEqual(entity, 0, "the player's craft has an entity");
            Assert.IsNotNull(session.CraftOf(entity), "the player's craft is placed");
            int refuel = session.Track.RefuelSlot;
            Assert.AreEqual(0x1A42, refuel, "CHICAGO's refuel slot");

            runner.StepOnce();
            session.State.Drivers.SetSlot(record, refuel);
            yield return null;                              // the effect regenerates for this frame

            Assert.AreEqual(RaceRefuelEffect.BoltsPerCraft, fx.SpawnedBoltCount, "eight queue entries per craft");
            Assert.AreEqual(RaceRefuelEffect.BoltsPerCraft - 1, fx.BoltCount,
                            "the fourth direction (pitch 199, yaw -6) is within 0x3FFD of view forward and rejected");
            Assert.IsTrue(fx.RefuelOccupied, "the slot light is drawn while the slot is occupied");
            Assert.AreEqual(603, fx.RefuelLight,
                            "the LFSR's 41st draw (after the 40 direction draws) & 0x3FFF");
            Assert.Greater(fx.QuadCount, 0, "the ribbons are in the mesh");
            Assert.IsNotNull(fx.BoltMesh);
            Assert.Greater(fx.BoltMesh.vertexCount, 0);
            Assert.Greater(fx.BoltMesh.colors32.Length, 0, "the quads carry the palette ink");

            // and the next frame without the slot has no bolts
            runner.StepOnce();
            yield return null;
            Assert.AreEqual(0, fx.SpawnedBoltCount, "outside the refuel slot no entries are queued");
            Assert.AreEqual(0, fx.BoltCount, "outside the refuel slot the bolts are gone");
            Assert.IsFalse(fx.RefuelOccupied, "the refuel slot light is no longer drawn");
            Assert.AreEqual(0, fx.QuadCount);

            Object.Destroy(go);
            Object.Destroy(cameraObject);
        }
    }
}
