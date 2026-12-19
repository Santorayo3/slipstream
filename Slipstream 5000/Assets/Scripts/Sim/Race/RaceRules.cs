// The race rules that are measured and frozen: the start countdown, the lap transition and the
// contact damage.  Each one names the site it comes from, and each is proved by a test that reads
// the same numbers back out of the measurements (docs/formats/constants.md, docs/formats/records.md,
// tools/README.md "the course, the lap counter and the Practice mode").
//
// What is deliberately *not* here:
//   * the lap-time arithmetic (`+0x0E`/`+0x12`/`+0x16`) - it lives in FUN_0005A4EC, whose body is
//     not transcribed yet; this file classifies the crossing and updates the slot and the counter,
//     which are the parts the dumps and watchpoints pin down;
//   * the vehicle update, the AI controller, the weapons and the race-over tail (Step 3/4 work).
using System;

namespace Slipstream.Sim
{
    /// <summary>What a slot change did to the race.</summary>
    public enum LapCrossing
    {
        /// <summary>The craft is in the same slot, or in a slot that is not a finish slot.</summary>
        None = 0,
        /// <summary>last -> first with no backwards flag: the lap counter increments.</summary>
        Lap = 1,
        /// <summary>first -> last: the craft bounced backwards over the line; the flag is set.</summary>
        Backwards = 2,
        /// <summary>last -> first while the flag is set: the bounce is swallowed, no lap.</summary>
        Swallowed = 3,
    }

    /// <summary>The start countdown FUN_00057A79 runs ([0x54408], [0x5440A]).</summary>
    public struct CountdownState
    {
        /// <summary>[0x54408]: the number of seconds left; 0 when the craft may be driven.</summary>
        public ushort Count;
        /// <summary>[0x5440A]: the milliseconds left of the current second.</summary>
        public ushort Timer;

        /// <summary>
        /// A countdown with a full first second.  The race load writes both words itself (the
        /// counter at 0x57C36 and the timer from the loaded race data at 0x57C44), so the starting
        /// values are an argument, not a constant of the rule.
        /// </summary>
        public static CountdownState Start(ushort count = (ushort)GameplayConstants.CountdownStart,
                                           ushort timer = (ushort)GameplayConstants.CountdownStepMs) =>
            new CountdownState { Count = count, Timer = timer };
    }

    public static class RaceRules
    {
        /// <summary>
        /// One frame of FUN_00057A79: while the counter is not zero, subtract the frame delta from the
        /// 1000 ms step; when it underflows, add 1000 and decrement the counter.  The subtraction is
        /// the game's 16-bit unsigned one, so the test is "timer &lt; delta", not "&lt;= 0".
        /// </summary>
        public static bool AdvanceCountdown(ref CountdownState state, uint deltaMs)
        {
            if (state.Count == 0) return false;

            if (state.Timer < deltaMs)
            {
                state.Timer = (ushort)(state.Timer - deltaMs + GameplayConstants.CountdownStepMs);
                state.Count--;
            }
            else
            {
                state.Timer -= (ushort)deltaMs;
            }
            return true;
        }

        /// <summary>
        /// FUN_0005A4EC's crossing test for one driver record: compare the slot the craft has just
        /// entered with the one the record holds.  Writes the record's slot (+0x28), the backwards
        /// flag (+0x22) and, on a lap, the lap counter (+0x20) - the three writes the watchpoints at
        /// 0x5446E/0x54466 measured.  The lap-time writes stay with the untranscribed body.
        /// </summary>
        public static LapCrossing ObserveSlot(DriverRecordTable drivers, int record, TrackModel track, int newSlot)
        {
            if (drivers == null) throw new ArgumentNullException(nameof(drivers));
            if (track == null) throw new ArgumentNullException(nameof(track));

            int previous = drivers.Slot(record);
            if (newSlot == previous) return LapCrossing.None;

            drivers.SetSlot(record, newSlot);

            bool leftLine = previous == track.LastSlot && newSlot == track.FirstSlot;
            bool crossedBackwards = previous == track.FirstSlot && newSlot == track.LastSlot;

            if (crossedBackwards)
            {
                drivers.SetBackwards(record, 1);
                return LapCrossing.Backwards;
            }

            if (!leftLine) return LapCrossing.None;

            if (drivers.Backwards(record) != 0)
            {
                drivers.SetBackwards(record, 0);
                return LapCrossing.Swallowed;
            }

            drivers.SetLap(record, (ushort)(drivers.Lap(record) + 1));
            return LapCrossing.Lap;
        }

        /// <summary>
        /// FUN_00052035's Damage gate (`0x5205b..0x5206b`): the word at driver record +0x02 is
        /// the player slot (0 player 1, 1 player 2, 2 an AI driver).  AI drivers skip the setting
        /// test and always take damage; human drivers take none while the Damage row is Off.
        /// </summary>
        public static bool ContactDamageAllowed(int playerSlot, bool damageEnabled) =>
            playerSlot == 2 || damageEnabled;

        /// <summary>
        /// FUN_00052035's two damage writes: add the contact's amounts (16.16) and clamp to
        /// [0, 0x640000] (100.0).  A value at the clamp destroys the craft; that branch needs
        /// FUN_0004F414 and is not part of this step.  <paramref name="damageEnabled"/> is the
        /// Difficulty panel's Damage row (FUN_00049dc7).
        /// </summary>
        public static void ApplyContact(DriverRecordTable drivers, int record, int engine, int control,
                                        bool damageEnabled = true)
        {
            if (drivers == null) throw new ArgumentNullException(nameof(drivers));
            if (!ContactDamageAllowed(drivers.PlayerSlot(record), damageEnabled)) return;
            drivers.SetEngineDamage(record, Clamp(drivers.EngineDamage(record) + engine));
            drivers.SetControlDamage(record, Clamp(drivers.ControlDamage(record) + control));
        }

        /// <summary>The contact's cooldown, entity +0x24.</summary>
        public const int ContactCooldownMs = GameplayConstants.ContactCooldownMs;

        static int Clamp(int value)
        {
            if (value < 0) return 0;
            if (value > GameplayConstants.DamageClamp) return GameplayConstants.DamageClamp;
            return value;
        }
    }
}
