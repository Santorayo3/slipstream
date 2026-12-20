// One race, stepped one original frame at a time (docs/unity-plan.md, D1).
//
// The frame order is the original's race loop, as far as it is transcribed:
//
//   1. copy the sampled controls into [0x54420]/[0x54422]/[0x54424]   (FUN_00059869)
//   2. while the countdown runs, clear the throttle/fire bits and both axes (0x51169),
//      then advance the countdown itself                                (FUN_00057A79)
//   3. run the per-entity update: the vehicle model sees the step      (FUN_00051B0A, FUN_000512D9)
//   4. re-derive every driver record's slot from its entity position    (FUN_00034BE0/FUN_000384ED)
//      and classify the crossing                                       (FUN_0005A4EC)
//
// Step 3 stops short of 3: the vehicle update is a 277-instruction body over a global 3D
// transform library, so it is a seam (<see cref="IRaceVehicleModel"/>) rather than a guess.  With
// no model attached the craft does not move and the class still executes the parts that are
// transcribed - which is what makes the race scene, the HUD and the state stream real today.
using System;

namespace Slipstream.Sim
{
    /// <summary>The per-entity update the race loop runs once per frame.</summary>
    public interface IRaceVehicleModel
    {
        /// <summary>Advance the craft state by this frame.  Must not read the renderer.</summary>
        void Step(RaceSimulation race, RaceInput input, in SimFrame frame);
    }

    /// <summary>The vehicle model of a race whose physics is not transcribed yet: it moves nothing.</summary>
    public sealed class ParkedVehicleModel : IRaceVehicleModel
    {
        public void Step(RaceSimulation race, RaceInput input, in SimFrame frame) { }
    }

    /// <summary>A race: the track, the state, and the control sample of the frame being run.</summary>
    public sealed class RaceSimulation
    {
        /// <summary>The player is driver record 0 (the last record in a full field).</summary>
        public const int PlayerRecord = 0;

        readonly TrackModel _track;

        public RaceSimulation(TrackModel track, RaceState state)
        {
            _track = track;
            State = state ?? new RaceState();
        }

        /// <summary>The track's gameplay graph, or null for a state-only replay.</summary>
        public TrackModel Track => _track;

        public RaceState State { get; }

        /// <summary>The rule layer's seam for step 3: null (parked) until the vehicle update lands.</summary>
        public IRaceVehicleModel Vehicle { get; set; } = new ParkedVehicleModel();

        /// <summary>The control word of the frame being run (input, not state - see sim-contract.md).</summary>
        public RaceInput Input { get; private set; }

        /// <summary>[0x5440A], the countdown's millisecond remainder.  Input of the rule, not state.</summary>
        public CountdownState Countdown;

        /// <summary>[0x492EA]: configured Difficulty (0 Easy, 1 Normal, 2 Hard) for the AI class table.</summary>
        public int Difficulty { get; set; } = 1;

        /// <summary>[0x492EE]: configured contact Damage (false = Off; AI drivers still take damage).</summary>
        public bool DamageEnabled { get; set; } = true;

        /// <summary>
        /// FUN_00052035's damage step for one contact.  The vehicle update that detects contacts and
        /// supplies the amounts is not transcribed yet; this seam keeps the configured Damage word
        /// on the same path as the rest of the transcribed rules.
        /// </summary>
        public void ApplyContact(int record, int engine, int control) =>
            RaceRules.ApplyContact(State.Drivers, record, engine, control, DamageEnabled);

        /// <summary>The slot crossing the last step produced for the player (diagnostics and HUD).</summary>
        public LapCrossing LastCrossing { get; private set; }

        /// <summary>Starts the countdown a race mode runs ([0x54408] = 5 at the race load).</summary>
        public void StartCountdown(int seconds = GameplayConstants.CountdownStart)
        {
            State.Countdown = (ushort)seconds;
            Countdown = CountdownState.Start((ushort)seconds);
        }

        /// <summary>Runs one original frame with the controls the caller sampled for it.</summary>
        public void Step(RaceInput input, in SimFrame frame)
        {
            State.GameClock = frame.Accumulator;
            State.FrameDelta = frame.Delta;
            State.DeltaScale = frame.DeltaScale;
            State.InverseDelta = frame.InverseDelta;

            // 1. the live input copy (FUN_00059869)
            State.AxisYaw = input.Yaw;
            State.AxisPitch = input.Pitch;
            State.AxisRoll = input.Roll;
            Input = input;

            // 2. the countdown gate and the countdown itself (0x51169, FUN_00057A79)
            if (State.Countdown != 0)
            {
                Countdown.Count = State.Countdown;
                Input = new RaceInput(0, 0, 0,
                    input.Buttons & ~(GameplayConstants.ButtonThrottle | GameplayConstants.ButtonFire));
                State.AxisYaw = 0;
                State.AxisPitch = 0;
                if (RaceRules.AdvanceCountdown(ref Countdown, frame.Delta))
                    State.Countdown = Countdown.Count;
            }

            // 3. the per-entity update
            Vehicle?.Step(this, Input, frame);

            // 4. the slot each driver record is in, and the finish-line crossing (FUN_0005A4EC)
            LastCrossing = LapCrossing.None;
            if (_track != null)
                for (int r = 0; r < State.Drivers.Count && r < DriverRecordTable.MaxRecords; r++)
                {
                    int entity = EntityIndexOf(State.Drivers.EntityHandle(r));
                    if (entity < 0) continue;

                    int slot = State.Drivers.Slot(r);
                    int next = _track.StepSlot(slot, State.Entities.X(entity), State.Entities.Y(entity),
                                               State.Entities.Z(entity));
                    if (next == slot) continue;

                    var crossing = RaceRules.ObserveSlot(State.Drivers, r, _track, next);
                    if (r == PlayerRecord) LastCrossing = crossing;
                }
        }

        /// <summary>The entity table index a handle names (handle 0xAE is record 1), or -1.</summary>
        public static int EntityIndexOf(int handle)
        {
            if (handle <= 0 || handle % EntityRecordTable.Stride != 0) return -1;
            int record = handle / EntityRecordTable.Stride;
            return record < EntityRecordTable.Records ? record : -1;
        }
    }
}
