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
    }
}
