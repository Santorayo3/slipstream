using NUnit.Framework;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;

namespace Slipstream.Tests
{
    /// <summary>
    /// The composition, not the arithmetic: the detailed clock and tape assertions live in
    /// tools/simtests, which runs without Unity (and therefore in CI).  What is checked here is
    /// that the runner really drives the clock one original frame at a time and that its history
    /// is usable for interpolation.
    /// </summary>
    public class SimulationRunnerTests
    {
        GameObject _go;
        SimulationRunner _runner;

        [SetUp]
        public void SetUp()
        {
            _go = new GameObject("runner test");
            _runner = _go.AddComponent<SimulationRunner>();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_go);
        }

        [Test]
        public void StepOnceAdvancesOneRetraceAndAlternates1415()
        {
            var deltas = new int[8];
            for (int i = 0; i < deltas.Length; i++) deltas[i] = (int)_runner.StepOnce().Delta;

            CollectionAssert.AreEqual(new[] { 14, 14, 14, 15, 14, 14, 14, 15 }, deltas);
            Assert.AreEqual(8L, _runner.StepCount);
            Assert.AreEqual(114u, _runner.Clock.Milliseconds);
        }

        [Test]
        public void HistoryKeepsTheLatestAndThePreviousFrame()
        {
            for (int i = 0; i < 5; i++) _runner.StepOnce();

            Assert.IsTrue(_runner.TryGetLatest(out SimFrame latest));
            Assert.IsTrue(_runner.TryGetPrevious(out SimFrame previous));
            Assert.AreEqual(5L, latest.Retraces);
            Assert.AreEqual(4L, previous.Retraces);
            Assert.AreEqual(latest.Milliseconds - previous.Milliseconds, latest.Delta);
        }

        [Test]
        public void RestartClearsTheClockAndTheHistory()
        {
            _runner.StepOnce();
            _runner.StepOnce();
            _runner.Restart();

            Assert.AreEqual(0L, _runner.StepCount);
            Assert.AreEqual(0u, _runner.Clock.Milliseconds);
            Assert.IsFalse(_runner.TryGetLatest(out _));
            Assert.AreEqual(14u, _runner.StepOnce().Delta);
        }

        [Test]
        public void TwoRetraceStepsReproduceThe2829Pair()
        {
            _runner.RetracesPerStep = 2;
            var deltas = new int[4];
            for (int i = 0; i < deltas.Length; i++) deltas[i] = (int)_runner.StepOnce().Delta;

            CollectionAssert.AreEqual(new[] { 28, 29, 28, 29 }, deltas);
            Assert.AreEqual(8L, _runner.StepCount, "four steps of two retraces");
        }
    }
}
