// The front-end walk into a race, as the harness delivers it (docs/unity-plan.md Step 5 is
// the Unity front end; until it exists the original's own menus are driven through the same
// click script the captures use).
//
// The numbers are not invented: they are the script in tools/README.md "A real Single Race
// through the menus" and build32/capture-practice.ps1, which the reference builds run to
// reach a race at parity.  Polls are the machine's poll clock (SLIP_PRESS/SLIP_MOUSE); the
// mouse deltas are relative to the driver's current position, so the whole sequence is
// replayed verbatim rather than recomputed.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Slipstream.Sim
{
    /// <summary>The one-player modes the race-type list writes into [0x543F0].</summary>
    public enum RaceBootMode
    {
        Practice = 0x11,
        SingleRace = 0x12,
        Championship = 0x13,
    }

    /// <summary>One scheduled key press: the make at <see cref="At"/>, the break at <see cref="ReleaseAt"/>.</summary>
    public readonly struct MachinePressEvent
    {
        public readonly ulong At, ReleaseAt;
        public readonly int Scan;
        public MachinePressEvent(ulong at, ulong releaseAt, int scan)
        {
            At = at; ReleaseAt = releaseAt; Scan = scan;
        }
    }

    /// <summary>One scheduled mouse event (1 = move, 2 = left down, 4 = left up).</summary>
    public readonly struct MachineMouseEvent
    {
        public readonly ulong At;
        public readonly int Event, Dx, Dy;
        public MachineMouseEvent(ulong at, int ev, int dx, int dy)
        {
            At = at; Event = ev; Dx = dx; Dy = dy;
        }
    }

    public static class OriginalRaceScript
    {
        // The credits and menu confirmations: Enter (0x1C) and Space (0x39), 100 000 polls held.
        static readonly MachinePressEvent[] Screens =
        {
            new MachinePressEvent(0x400000, 0x500000, 0x1c),
            new MachinePressEvent(0x600000, 0x700000, 0x39),
            new MachinePressEvent(0x800000, 0x900000, 0x1c),
            new MachinePressEvent(0xe00000, 0xf00000, 0x1c),
            new MachinePressEvent(0x1100000, 0x1200000, 0x1c),
            new MachinePressEvent(0x1600000, 0x1700000, 0x1c),
            new MachinePressEvent(0x1d00000, 0x1e00000, 0x1c),
            new MachinePressEvent(0x2200000, 0x2300000, 0x1c),
        };

        /// <summary>The presses every boot makes (the credits, the menus' confirmations).</summary>
        public static IReadOnlyList<MachinePressEvent> Presses => Screens;

        /// <summary>
        /// The clicks into a race: One Player (60,33), the race-type row, the vehicle row,
        /// Accept on the Cobra card, the first Choose Track row (Arizona, track 6) and Start
        /// Race (60,176).  (60,55) is Single Race, (60,38) Practice, (60,73) Championship -
        /// the list widget takes the row under the pointer and Enter confirms it.
        /// </summary>
        public static IReadOnlyList<MachineMouseEvent> Clicks(RaceBootMode mode)
        {
            int rowY = mode == RaceBootMode.Practice ? 5 : mode == RaceBootMode.SingleRace ? 22 : 40;
            int vehicleY = mode == RaceBootMode.Practice ? 57 : mode == RaceBootMode.Championship ? 22 : 40;
            int startDy = mode == RaceBootMode.Championship ? 148 : 143;
            return new[]
            {
                new MachineMouseEvent(0xc90000, 1, -100, -67),        // One Player (60,33)
                new MachineMouseEvent(0xcb0000, 2, 0, 0),
                new MachineMouseEvent(0xcd0000, 4, 0, 0),
                new MachineMouseEvent(0xd00000, 1, 0, rowY),          // -> the race-type row
                new MachineMouseEvent(0xe00000, 2, 0, 0),
                new MachineMouseEvent(0xe40000, 4, 0, 0),
                new MachineMouseEvent(0x1500000, 1, -15, vehicleY),   // the vehicle
                new MachineMouseEvent(0x1510000, 2, 0, 0),
                new MachineMouseEvent(0x1520000, 4, 0, 0),
                new MachineMouseEvent(0x1a00000, 1, 213, 60),         // Accept (258,155)
                new MachineMouseEvent(0x1a10000, 2, 0, 0),
                new MachineMouseEvent(0x1a20000, 4, 0, 0),
                new MachineMouseEvent(0x1c00000, 1, -25, -122),       // Arizona (233,33)
                new MachineMouseEvent(0x1c10000, 2, 0, 0),
                new MachineMouseEvent(0x1c20000, 4, 0, 0),
                new MachineMouseEvent(0x2100000, 1, -173, startDy),   // Start Race (60,176)
                new MachineMouseEvent(0x2110000, 2, 0, 0),
                new MachineMouseEvent(0x2120000, 4, 0, 0),
            };
        }

        /// <summary>Enqueues the measured walk to a race in <paramref name="mode"/>.</summary>
        public static void Enqueue(OriginalMachine machine, RaceBootMode mode)
        {
            if (machine == null) throw new ArgumentNullException(nameof(machine));
            foreach (var p in Screens) machine.Press(p.At, p.ReleaseAt, p.Scan);
            foreach (var c in Clicks(mode)) machine.Mouse(c.At, c.Event, c.Dx, c.Dy);
        }

        /// <summary>The harness's SLIP_PRESS string for the same script.</summary>
        public static string PressSpec()
        {
            var sb = new StringBuilder();
            foreach (var p in Screens)
            {
                if (sb.Length > 0) sb.Append(',');
                sb.Append(p.At.ToString("x", CultureInfo.InvariantCulture)).Append(':')
                  .Append(p.Scan.ToString("x", CultureInfo.InvariantCulture)).Append(':')
                  .Append((p.ReleaseAt - p.At).ToString("x", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        /// <summary>The harness's SLIP_MOUSE string for the same script.</summary>
        public static string MouseSpec(RaceBootMode mode)
        {
            var sb = new StringBuilder();
            foreach (var c in Clicks(mode))
            {
                if (sb.Length > 0) sb.Append(',');
                sb.Append(c.At.ToString("x", CultureInfo.InvariantCulture)).Append(':')
                  .Append(c.Event.ToString(CultureInfo.InvariantCulture)).Append(':')
                  .Append(c.Dx.ToString(CultureInfo.InvariantCulture)).Append(':')
                  .Append(c.Dy.ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }
    }
}
