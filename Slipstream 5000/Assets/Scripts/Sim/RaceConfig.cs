// The race configuration: the typed mirror of docs/formats/race-config.md.
//
// A race is a few words of configuration plus the original's loader, not a recorded route
// through menus (docs/unity-plan.md section 0c).  This struct carries the words a caller
// may author; the plugin writes them into the machine *after* a fixture is applied and
// *before* the guest runs (slip_race_config_set), so the original's own setup builds the
// race from them.
//
// Only what was measured is here.  The track is settable because the setup reads [0x543FC]
// after the fixture's entry; the mode and the vehicle are carried so a caller can state what
// it asked for, and the plugin refuses them when they differ from the fixture's - those
// words are consumed before that entry (the countdown and the driver records are already
// built).  A field left 0 means "the fixture's own value".
using System;

namespace Slipstream.Sim
{
    /// <summary>
    /// The measured race words (docs/formats/race-config.md): mode, vehicle, track.  Built
    /// through <see cref="Fixture"/> or <see cref="Track"/> so a value nobody measured has no
    /// way in.
    /// </summary>
    public readonly struct RaceConfig
    {
        RaceConfig(RaceBootMode mode, int trackId, int trackRow, int vehicle)
        {
            Mode = mode;
            TrackId = trackId;
            TrackRow = trackRow;
            Vehicle = vehicle;
        }

        /// <summary>[0x543F0] as the fixture recorded it - the mode this race is.</summary>
        public RaceBootMode Mode { get; }

        /// <summary>[0x543FC] the track id, 0 = the fixture's own.</summary>
        public int TrackId { get; }

        /// <summary>[0x5B358] the Choose Track row, 0 = not chosen by row.</summary>
        public int TrackRow { get; }

        /// <summary>[0x543F8] the vehicle, 0 = the fixture's own.</summary>
        public int Vehicle { get; }

        /// <summary>The fixture's own race: nothing is written.</summary>
        public static RaceConfig Fixture(RaceBootMode mode) => new RaceConfig(mode, 0, 0, 0);

        /// <summary>A race on another track, by the game's own track id (1..10).</summary>
        public static RaceConfig Track(RaceBootMode mode, int trackId)
        {
            if (trackId < 1 || trackId > 10)
                throw new ArgumentOutOfRangeException(nameof(trackId), "a track id is 1..10");
            return new RaceConfig(mode, trackId, 0, 0);
        }

        /// <summary>
        /// The same race, chosen by the Choose Track row: the plugin maps it through the
        /// guest's own <c>byte[0x54E0F + row]</c>, so no row-to-id table lives here.
        /// </summary>
        public static RaceConfig Row(RaceBootMode mode, int row)
        {
            if (row < 1 || row > 10)
                throw new ArgumentOutOfRangeException(nameof(row), "a track row is 1..10");
            return new RaceConfig(mode, 0, row, 0);
        }

        /// <summary>[0x543F0] as the word the machine holds.</summary>
        public int ModeWord => (int)Mode;
    }
}
