using System.Collections;
using NUnit.Framework;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.TestTools;

namespace Slipstream.PlayMode.Tests
{
    /// <summary>
    /// The loading cover over the machine's boot and spawn pass: the player's craft has no
    /// position until the original's spawn writes it, so the race must stay covered until
    /// PlayerAtStart and then fade out.
    /// </summary>
    public class RaceLoadingPlayModeTests
    {
        [UnityTest]
        public IEnumerator TheCoverLiftsOnlyOnceThePlayerIsPlaced()
        {
            var go = new GameObject("race loading test");
            go.SetActive(false);
            var session = go.AddComponent<RaceSession>();
            session.Configure(RaceSession.DefaultTrackId, "", "racer0.art", "cars.mat", false);
            session.ConfigureSource(RaceBootMode.SingleRace, true);
            go.SetActive(true);

            var loading = go.GetComponent<RaceLoadingScreen>();
            Assert.IsNotNull(loading, "the race session installs its loading cover");
            Assert.IsTrue(loading.IsShowing, "the cover is drawn from the first frame");
            Assert.IsFalse(loading.IsFading);
            Assert.IsFalse(session.PlayerAtStart);

            var runner = session.Runner;
            Assert.IsNotNull(runner);
            bool adopted = false;
            int stepsAfterAdoption = 0;
            float until = Time.realtimeSinceStartup + 180f;
            while (!session.PlayerAtStart && Time.realtimeSinceStartup < until)
            {
                runner.StepOnce();
                if (session.Source == RaceSource.Original)
                {
                    if (adopted) stepsAfterAdoption++;
                    adopted = true;
                }
                yield return null;
                if (!session.PlayerAtStart) Assert.IsFalse(loading.IsFading, "the cover stays until the player is placed");
            }
            if (!session.PlayerAtStart)
            {
                Object.Destroy(go);
                Assert.Ignore("no original machine here: " + session.Status);
            }

            // The spawn frame is the start of the race timeline: the loader frame must not
            // poison pacing or the presentation delay and hold the cover for seconds.
            Assert.LessOrEqual(stepsAfterAdoption, 30,
                               "the cover lifts on the spawn frame, not after the load frame's clock jump");
            yield return null;
            int entity = session.PlayerEntity;
            Assert.GreaterOrEqual(entity, 0);
            Vector3 shown = session.PresentedWorld;
            Vector3 statePosition = RaceSession.WorldOf(session.State, entity);
            Assert.LessOrEqual((shown - statePosition).sqrMagnitude, 1e-4f,
                               "the loaded view is at the spawned position, not an older blend frame");
            Assert.IsTrue(loading.IsFading, "the cover starts fading as soon as the player is placed");

            until = Time.realtimeSinceStartup + 5f;
            while (loading.IsShowing && Time.realtimeSinceStartup < until) yield return null;
            Assert.IsFalse(loading.IsShowing, "the cover is gone after its quick fade");

            Object.Destroy(go);
        }
    }
}
