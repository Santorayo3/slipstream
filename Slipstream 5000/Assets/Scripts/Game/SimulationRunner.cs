using System;
using Slipstream.Sim;
using UnityEngine;

namespace Slipstream.Game
{
    /// <summary>What the simulation exposes to the runner: one call per original frame.</summary>
    public interface ISimulationStep
    {
        void Step(in SimFrame frame);
    }

    /// <summary>
    /// The fixed-step driver (docs/unity-plan.md, D1).  The renderer runs at whatever rate the
    /// display has; this component consumes real time and runs whole simulation frames of the
    /// original's length, so a render frame runs 0, 1 or N steps.  Nothing here reads the
    /// render state back into the simulation.
    ///
    /// A frame is one 70 Hz retrace by default (the reference run's most common frame); the
    /// step is configurable so a 2-retrace frame can be reproduced when comparing with a
    /// specific tape.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    [DisallowMultipleComponent]
    public sealed class SimulationRunner : MonoBehaviour
    {
        [SerializeField, Min(1)] int _retracesPerStep = SimulationClock.DefaultStepRetraces;
        [SerializeField, Min(2)] int _snapshotCapacity = 8;
        [SerializeField, Min(1)] int _maxStepsPerFrame = 8;

        SimulationClock _clock = new SimulationClock();
        SimFrame[] _frames;
        int _head;
        int _count;
        double _accumulator;
        ISimulationStep _simulation;

        /// <summary>The time base the steps advance.</summary>
        public SimulationClock Clock => _clock;

        /// <summary>Original frames simulated since the runner started.</summary>
        public long StepCount => _clock.Retraces;

        public int RetracesPerStep
        {
            get => _retracesPerStep;
            set => _retracesPerStep = Mathf.Max(1, value);
        }

        /// <summary>How far the last rendered moment sits between the last two steps, 0..1.</summary>
        public float Alpha { get; private set; }

        /// <summary>One step in milliseconds - the length of the original frame this runner asks for.</summary>
        public double StepMilliseconds => StepSeconds * 1000.0;

        public void Attach(ISimulationStep simulation) => _simulation = simulation;

        void Awake() => EnsureRing();

        void EnsureRing()
        {
            int capacity = Mathf.Max(2, _snapshotCapacity);
            if (_frames == null || _frames.Length != capacity) _frames = new SimFrame[capacity];
        }

        double StepSeconds => _retracesPerStep / (double)SimulationClock.RetracesPerSecond;

        void Update()
        {
            EnsureRing();
            _accumulator += Time.deltaTime;

            int steps = 0;
            while (_accumulator >= StepSeconds && steps < _maxStepsPerFrame)
            {
                _accumulator -= StepSeconds;
                StepOnce();
                steps++;
            }

            // A hitch must not turn into a burst of steps: drop the backlog, keep the phase.
            if (steps == _maxStepsPerFrame) _accumulator = Math.Min(_accumulator, StepSeconds);
            Alpha = (float)Math.Min(1.0, _accumulator / StepSeconds);
        }

        /// <summary>Run exactly one original frame.  Public so tests and tools can drive it.</summary>
        public SimFrame StepOnce()
        {
            EnsureRing();
            uint delta = _clock.Advance(_retracesPerStep);
            var frame = new SimFrame(_clock.Retraces, _clock.Milliseconds, delta, _clock.DeltaScale,
                                     _clock.InverseDelta, _clock.Accumulator);

            _head = (_head + 1) % _frames.Length;
            _frames[_head] = frame;
            if (_count < _frames.Length) _count++;

            _simulation?.Step(frame);
            return frame;
        }

        /// <summary>The most recent step.</summary>
        public bool TryGetLatest(out SimFrame frame) => TryGetFromNewest(0, out frame);

        /// <summary>The step before the most recent one (for interpolation).</summary>
        public bool TryGetPrevious(out SimFrame frame) => TryGetFromNewest(1, out frame);

        bool TryGetFromNewest(int age, out SimFrame frame)
        {
            if (_frames == null || age >= _count)
            {
                frame = default;
                return false;
            }
            frame = _frames[(_head - age + _frames.Length) % _frames.Length];
            return true;
        }

        /// <summary>Reset the clock and the history (a new race, a load).</summary>
        public void Restart()
        {
            _clock.Reset();
            _count = 0;
            _head = 0;
            _accumulator = 0;
            Alpha = 0f;
        }
    }
}
