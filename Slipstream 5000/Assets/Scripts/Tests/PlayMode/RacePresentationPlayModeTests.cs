using System.Collections;
using NUnit.Framework;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.TestTools;

namespace Slipstream.PlayMode.Tests
{
    /// <summary>
    /// The race picture in a real play loop (docs/unity-plan.md D2, FrameTimeline).  Two things a
    /// render frame must see that the edit-mode tests cannot show:
    ///
    ///  * a race frame lasts 71-114 ms on the machine's clock, so most 60 fps draws have *no* new
    ///    original frame - and the picture must still move on those draws (the presentation clock);
    ///  * the view carries the craft's **bank**: the camera takes the entity's attitude matrix
    ///    (docs/formats/records.md, +0x48), whose up row is what the vehicle update rolls.
    ///
    /// Needs the user's copy (res/game) and the machine; where the machine cannot start the test
    /// says so instead of failing, because that is a missing install, not a defect.
    /// </summary>
    public class RacePresentationPlayModeTests
    {
        [UnityTest]
        public IEnumerator APictureWithoutANewOriginalFrameStillMoves()
        {
            var go = new GameObject("race presentation test");
            go.SetActive(false);
            var session = go.AddComponent<RaceSession>();
            session.Configure(RaceSession.DefaultTrackId, "", "racer0.art", "cars.mat", true);
            session.ConfigureSource(RaceBootMode.SingleRace, true);
            go.SetActive(true);

            var runner = session.Runner;
            Assert.IsNotNull(runner, "the session found a runner");

            // The simulation is stepped by hand: the edit-mode test loop runs with a few-millisecond
            // render delta, so leaving it to Update would make "one draw" mean "one sixth of a frame".
            float until = Time.realtimeSinceStartup + 60f;
            while (session.Source != RaceSource.Original && Time.realtimeSinceStartup < until)
            {
                runner.StepOnce();
                yield return null;
            }
            if (session.Source != RaceSource.Original)
            {
                Object.Destroy(go);
                Assert.Ignore("no original machine here: " + session.Status);
            }

            // the program's own autopilot flies the player's craft, so the picture has something to do
            Assert.IsNotNull(session.Machine, "the adopted race has a machine");
            session.Machine.Poke(session.Machine.Polls, MachineHost.AiPlayerAddress, 2, 1);
            for (int i = 0; i < 900; i++) runner.StepOnce();

            int entity = session.PlayerEntity;
            Assert.GreaterOrEqual(entity, 0, "the player's craft has an entity");

            int draws = 0, gaps = 0, gapsMoved = 0;
            float maxBank = 0f;
            Vector3 previousNewest = RaceSession.WorldOf(session.State, entity);
            Vector3 previousShown = session.PresentedWorld;
            for (int i = 0; i < 200; i++)
            {
                runner.StepOnce();
                yield return null;                          // a render frame: LateUpdate places the pose
                Vector3 newest = RaceSession.WorldOf(session.State, entity);
                Vector3 shown = session.PresentedWorld;
                draws++;
                if ((newest - previousNewest).sqrMagnitude < 1e-12f)
                {
                    gaps++;                                 // this draw saw no new original frame
                    if ((shown - previousShown).sqrMagnitude > 1e-10f) gapsMoved++;
                }
                maxBank = Mathf.Max(maxBank, Vector3.Angle(session.PresentedRotation * Vector3.up, Vector3.up));
                previousNewest = newest;
                previousShown = shown;
            }

            Debug.Log("presentation: " + draws + " draws, " + gaps + " without a new original frame, " +
                      gapsMoved + " of those moved; biggest bank " + maxBank.ToString("0.0") + " deg");
            if (gaps < 20)
            {
                Object.Destroy(go);
                Assert.Ignore("the machine kept up with the renderer (" + gaps + " gaps), nothing to say");
            }
            Assert.Greater(gapsMoved, gaps * 0.8f,
                           "a draw without a new original frame still moves the picture");
            Assert.Greater(maxBank, 5f,
                           "the view carries the craft's bank (the attitude matrix's up row), not the world's");

            Object.Destroy(go);
        }

        /// <summary>
        /// The pickups are entity records the *machine* builds from CAN's own 14-record table, and
        /// their billboards are the original's camera-facing squares (docs/race-screen.md section 12).
        /// The edit-mode test pins the record fields and the sizing; this one proves the wiring - the
        /// pool read, the six pictures from the archive and the fourteen billboards - on a running race.
        /// </summary>
        [UnityTest]
        public IEnumerator TheTrackTableBecomesFourteenBillboards()
        {
            var go = new GameObject("pickup presentation test");
            go.SetActive(false);
            var session = go.AddComponent<RaceSession>();
            session.Configure(RaceSession.DefaultTrackId, "", "racer0.art", "cars.mat", true);
            session.ConfigureSource(RaceBootMode.SingleRace, true);
            var cameraObject = new GameObject("pickup test camera");
            var camera = cameraObject.AddComponent<Camera>();
            var pickups = go.AddComponent<RacePickups>();
            pickups.Session = session;
            pickups.ViewCamera = camera;
            go.SetActive(true);

            var runner = session.Runner;
            Assert.IsNotNull(runner, "the session found a runner");

            // The pickups are built by the race body's setup, which runs after the adoption of the
            // fixture; 180 s is a boot plus the setup's own fades, not a frame rate assumption.
            float until = Time.realtimeSinceStartup + 180f;
            while (pickups.VisibleCount < 14 && Time.realtimeSinceStartup < until)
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

            Debug.Log("pickups: " + pickups.VisibleCount + " billboards, " + pickups.PictureLoadedCount +
                      " picture(s), " + pickups.RecordCount + " pool record(s)");
            Assert.AreEqual(6, pickups.PictureLoadedCount, "the six BONUS*.SPR pictures loaded");
            Assert.AreEqual(14, pickups.VisibleCount, "CAN's table has fourteen records");

            int billboards = 0;
            for (int record = 0; record < pickups.RecordCount; record++)
            {
                SpriteRenderer billboard = pickups.Billboard(record);
                if (billboard == null || !billboard.enabled) continue;
                billboards++;

                int type = pickups.TypeOf(record);
                Assert.AreEqual("BONUS" + type + ".SPR", billboard.sprite.name, "record " + record);
                Assert.AreEqual(pickups.PositionOf(record), billboard.transform.position,
                                "record " + record + " is drawn at its own position");
                // the world side is 2 * (+0x34) / 65536, whatever the picture's pixel size
                Vector3 scale = billboard.transform.localScale;
                Assert.AreEqual(RacePickups.SideOf(pickups.HalfSizeOf(record)),
                                scale.x * billboard.sprite.rect.width / RacePickups.PixelsPerUnit, 1e-4f,
                                "record " + record + " is 2r wide");
                Assert.AreEqual(scale.x * billboard.sprite.rect.width,
                                scale.y * billboard.sprite.rect.height, 1e-3f,
                                "record " + record + " fills the square in both axes");
            }
            Assert.AreEqual(14, billboards, "every visible record was checked");

            Object.Destroy(cameraObject);
            Object.Destroy(go);
        }
    }
}
