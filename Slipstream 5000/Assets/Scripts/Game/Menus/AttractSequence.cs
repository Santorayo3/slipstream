// The front end's attract race picks (FUN_000557B6's prologue, 0x5581A..0x558CB): when the menu
// tree returns -1 - the list widget's 30 s idle timer underflowing - the front end runs a one-lap
// Single Race with the player's craft on the game's own AI.
//
// The track and vehicle are random: EAX = 9; CALL FUN_000242C0; INC EAX, repeated while the
// result equals the word it replaces ([0x543FC] the track id, [0x543F8] the vehicle).  FUN_000242C0
// is the game's 16-bit add-with-carry generator FUN_0002428D scaled to 0..9:
// (draw * (range + 1)) >> 16.  The port's front end is C# and has no guest RNG, so the generator
// restarts from the three-word state the shipped image holds (0x24254..0x24259); the original's
// state at that point is whatever its own menu path left, which the fixture-free front end cannot
// reproduce.
using Slipstream.Sim;

namespace Slipstream.Game
{
    /// <summary>The attract race's track and vehicle picks, and the words the last pick replaced.</summary>
    public sealed class AttractSequence
    {
        /// <summary>The draw's range word: EAX = 9 (0x55860 / 0x5587A), then INC EAX gives 1..10.</summary>
        public const int DrawRange = 9;

        ushort _r0 = 0x5A4A;    // [0x24254] as the shipped image holds it
        ushort _r1 = 0x0248;    // [0x24256]
        ushort _r2 = 0xB753;    // [0x24258]

        /// <summary>The track id the last pick wrote ([0x543FC]); 0 before the first pick.</summary>
        public int Track { get; private set; }

        /// <summary>The vehicle the last pick wrote ([0x543F8]); 0 before the first pick.</summary>
        public int Vehicle { get; private set; }

        /// <summary>
        /// Draws the next track and then the next vehicle (each different from the word it
        /// replaces) and returns the race's configuration.
        /// </summary>
        public RaceConfig NextRace()
        {
            Track = NextWord(Track);
            Vehicle = NextWord(Vehicle);
            return RaceConfig.AttractRace(Track, Vehicle);
        }

        /// <summary>EAX = 9; CALL 0x242C0; INC EAX; repeat while AX equals the current word (1..10).</summary>
        int NextWord(int current)
        {
            int value = 1 + (int)(((uint)NextRandom() * (uint)(DrawRange + 1)) >> 16);
            while (value == current)
                value = 1 + (int)(((uint)NextRandom() * (uint)(DrawRange + 1)) >> 16);
            return value;
        }

        /// <summary>0x2428D: the game's 16-bit add-with-carry state, returned in AX.</summary>
        ushort NextRandom()
        {
            ushort ax = _r0;
            ushort bx = _r1;
            _r0 = bx;
            ax = unchecked((ushort)(ax + bx));
            bx = _r2;
            _r1 = ax;
            ax = unchecked((ushort)(ax + bx));
            _r2 = ax;
            return ax;
        }
    }
}
