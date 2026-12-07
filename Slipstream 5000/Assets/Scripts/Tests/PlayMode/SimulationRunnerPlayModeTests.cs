using System.Collections;
using NUnit.Framework;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.TestTools;

namespace Slipstream.PlayMode.Tests
{
    /// <summary>
    /// The runner in a real play loop: it must consume real time and run whole original frames,
    /// which is the one thing an EditMode test cannot show.
    /// </summary>
    public class SimulationRunnerPlayModeTests
    {
        [UnityTest]
        public IEnumerator RunnerStepsWholeFramesFromRealTime()
        {
            var go = new GameObject("playmode runner");
            var runner = go.AddComponent<SimulationRunner>();
            runner.Restart();

            float until = Time.realtimeSinceStartup + 0.3f;
            while (Time.realtimeSinceStartup < until) yield return null;

            Assert.Greater(runner.StepCount, 0L, "a third of a second runs at least one frame");
            Assert.LessOrEqual(runner.StepCount, 40L, "and the step is not the render frame");
            Assert.IsTrue(runner.TryGetLatest(out SimFrame frame));
            Assert.GreaterOrEqual(frame.Delta, SimulationClock.MinDelta);
            Assert.LessOrEqual(frame.Delta, SimulationClock.MaxDelta);

            Object.Destroy(go);
        }
    }
}
