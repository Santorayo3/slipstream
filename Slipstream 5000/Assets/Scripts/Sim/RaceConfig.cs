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
//
// Two exceptions are written from the builder's own code instead of refused:
//   * the two-player split-screen race (<see cref="SplitScreen"/>): the plugin rebuilds the
//     driver records the way FUN_00058448 builds them for two players, so both vehicles are
//     writable there (docs/formats/race-config.md, "Two players");
//   * the Practice race (<see cref="Practice"/>): FUN_00058448 builds one record and its only
//     vehicle-dependent word is FUN_0005854F's AX (record +0x00, plus [0x543F8] for the
//     console), so the showroom's craft is written into that record;
//   * the attract race (<see cref="AttractRace"/>): the front end's idle timeout runs a one-lap
//     Single Race with the game's own AI at the player's controls and a random craft; its
//     vehicle is swapped into record 0 (the AI record that held it takes the fixture's
//     player vehicle and its weapon block) and its lap and attract words are written.
using System;

namespace Slipstream.Sim
{
    /// <summary>
    /// The garage's loadout as the player's driver record carries it (docs/formats/garage.md):
    /// the two pods' weapon ids and rounds (+0x32/+0x3A and +0x36/+0x3E), the fitted turbo
    /// (+0x42), the systems mask (+0x46: bit 0 Charger, bit 1 Targetter, bit 2 Loader) and the
    /// cash left (+0x04).  <see cref="Supplied"/> false means the fixture's record is kept.
    /// </summary>
    public readonly struct RaceLoadout
    {
        public RaceLoadout(int leftWeapon, int leftAmmo, int rightWeapon, int rightAmmo,
                           int turbo, int systems, int cash)
        {
            Supplied = true;
            LeftWeapon = leftWeapon;
            LeftAmmo = leftAmmo;
            RightWeapon = rightWeapon;
            RightAmmo = rightAmmo;
            Turbo = turbo;
            Systems = systems;
            Cash = cash;
        }

        public bool Supplied { get; }

        /// <summary>Record +0x32: weapon id 0..11, or -1 for an empty pod.</summary>
        public int LeftWeapon { get; }

        /// <summary>Record +0x3A: rounds in the left pod, -1 for the Blaster.</summary>
        public int LeftAmmo { get; }

        /// <summary>Record +0x36: weapon id 0..11, or -1 for an empty pod.</summary>
        public int RightWeapon { get; }

        /// <summary>Record +0x3E: rounds in the right pod, -1 for the Blaster.</summary>
        public int RightAmmo { get; }

        /// <summary>Record +0x42: fitted turbo index 0..4, or -1 for none.</summary>
        public int Turbo { get; }

        /// <summary>Record +0x46: bit 0 Charger, bit 1 Targetter, bit 2 Loader.</summary>
        public int Systems { get; }

        /// <summary>Record +0x04: the cash left after the purchases.</summary>
        public int Cash { get; }

        public static RaceLoadout None => default;
    }

    /// <summary>
    /// The measured race words (docs/formats/race-config.md): mode, vehicle, track.  Built
    /// through <see cref="Fixture"/> or <see cref="Track"/> so a value nobody measured has no
    /// way in.
    /// </summary>
    public readonly struct RaceConfig
    {
        RaceConfig(RaceBootMode mode, int trackId, int trackRow, int vehicle, RaceLoadout loadout,
                   bool twoPlayer, int secondVehicle, RaceLoadout secondLoadout, int field,
                   bool attract = false)
        {
            Mode = mode;
            TrackId = trackId;
            TrackRow = trackRow;
            Vehicle = vehicle;
            Loadout = loadout;
            TwoPlayer = twoPlayer;
            SecondVehicle = secondVehicle;
            SecondLoadout = secondLoadout;
            Field = field;
            Attract = attract;
        }

        /// <summary>[0x543F0] as the fixture recorded it - the mode this race is.</summary>
        public RaceBootMode Mode { get; }

        /// <summary>[0x543FC] the track id, 0 = the fixture's own.</summary>
        public int TrackId { get; }

        /// <summary>[0x5B358] the Choose Track row, 0 = not chosen by row.</summary>
        public int TrackRow { get; }

        /// <summary>[0x543F8] the vehicle, 0 = the fixture's own.</summary>
        public int Vehicle { get; }

        /// <summary>The garage's loadout to write into the player's driver record.</summary>
        public RaceLoadout Loadout { get; }

        /// <summary>[0x543F4] = 1 and [0x54402] = 1: the split-screen two-player race.</summary>
        public bool TwoPlayer { get; }

        /// <summary>[0x543FA] player 2's vehicle (two-player only).</summary>
        public int SecondVehicle { get; }

        /// <summary>Player 2's loadout, written into the record whose +0x02 is 1.</summary>
        public RaceLoadout SecondLoadout { get; }

        /// <summary>[0x54440]/[0x54444] the number of driver records: 2 for Head to Head, 10 for
        /// a full field, 0 = the fixture's own.</summary>
        public int Field { get; }

        /// <summary>
        /// True for the front end's attract race (FUN_000557B6's prologue at 0x5581A..0x558CB):
        /// Single Race, one lap, the player's craft on the game's own AI, the TV/external camera
        /// cycle and the race loop's quit keys ignored.  The race scene repeats the race when its
        /// loop returns normally and goes back to the menu on the quit path.
        /// </summary>
        public bool Attract { get; }

        /// <summary>The fixture's own race: nothing is written.</summary>
        public static RaceConfig Fixture(RaceBootMode mode) =>
            new RaceConfig(mode, 0, 0, 0, RaceLoadout.None, false, 0, RaceLoadout.None, 0);

        /// <summary>A race on another track, by the game's own track id (1..10).</summary>
        public static RaceConfig Track(RaceBootMode mode, int trackId) =>
            Track(mode, trackId, RaceLoadout.None);

        /// <summary>
        /// A race on another track with the garage's loadout written into the player's driver
        /// record before the original's setup runs.
        /// </summary>
        public static RaceConfig Track(RaceBootMode mode, int trackId, RaceLoadout loadout)
        {
            if (trackId < 1 || trackId > 10)
                throw new ArgumentOutOfRangeException(nameof(trackId), "a track id is 1..10");
            return new RaceConfig(mode, trackId, 0, 0, loadout, false, 0, RaceLoadout.None, 0);
        }

        /// <summary>
        /// The one-player Practice race (mode 0x11, docs/formats/race-config.md "Where the setup
        /// begins"): FUN_000557B6's Practice branch seeds the showroom, the track list, and
        /// FUN_00058448 builds one driver record, so the plugin writes the showroom's craft into
        /// record 0's vehicle word (+0x00, FUN_0005854F's AX) and [0x543F8].  There is no garage
        /// (the loadout stays the builder's empty weapon block), no countdown and no results
        /// screen.  A <paramref name="vehicle"/> of 0 keeps the fixture's own craft.
        /// </summary>
        public static RaceConfig Practice(int trackId, int vehicle)
        {
            if (trackId < 1 || trackId > 10)
                throw new ArgumentOutOfRangeException(nameof(trackId), "a track id is 1..10");
            if (vehicle < 0 || vehicle > 10)
                throw new ArgumentOutOfRangeException(nameof(vehicle), "a vehicle is 1..10");
            return new RaceConfig(RaceBootMode.Practice, trackId, 0, vehicle, RaceLoadout.None,
                                  false, 0, RaceLoadout.None, 0);
        }

        /// <summary>
        /// The attract race the front end runs when a menu list sits idle for 30 s
        /// (docs/formats/mainmenu.md, "The attract loop"; docs/formats/race-config.md "The
        /// attract race"): mode 0x12, one player, ten driver records, the random track and
        /// vehicle (1..10, neither the previous race's), one lap ([0x5440E] = 1), the player's
        /// craft on the game's own AI ([0x50254] = 1) and [0x54410] = [0x54414] = 1.  The
        /// plugin writes those words into the Single Race fixture (`race-0x12.slips32`).
        /// </summary>
        public static RaceConfig AttractRace(int trackId, int vehicle)
        {
            if (trackId < 1 || trackId > 10)
                throw new ArgumentOutOfRangeException(nameof(trackId), "a track id is 1..10");
            if (vehicle < 1 || vehicle > 10)
                throw new ArgumentOutOfRangeException(nameof(vehicle), "a vehicle is 1..10");
            return new RaceConfig(RaceBootMode.SingleRace, trackId, 0, vehicle, RaceLoadout.None,
                                  false, 0, RaceLoadout.None, 10, true);
        }

        /// <summary>
        /// The same race, chosen by the Choose Track row: the plugin maps it through the
        /// guest's own <c>byte[0x54E0F + row]</c>, so no row-to-id table lives here.
        /// </summary>
        public static RaceConfig Row(RaceBootMode mode, int row)
        {
            if (row < 1 || row > 10)
                throw new ArgumentOutOfRangeException(nameof(row), "a track row is 1..10");
            return new RaceConfig(mode, 0, row, 0, RaceLoadout.None, false, 0, RaceLoadout.None, 0);
        }

        /// <summary>
        /// The split-screen race the front end's Two Players -> Split Screen branch builds
        /// (docs/formats/race-config.md, "Two players"): mode 0x12, on a ten-record fixture (the
        /// Single Race one), player 1's craft and loadout in record 0 and player 2's in record 1,
        /// both starting from the same track.  <paramref name="field"/> is the number of driver
        /// records: 2 (Head to Head) or 10 (Single Race, the default).
        /// </summary>
        public static RaceConfig SplitScreen(RaceBootMode mode, int trackId, int vehicle,
                                             int secondVehicle, RaceLoadout loadout,
                                             RaceLoadout secondLoadout, int field = 10)
        {
            if (trackId < 1 || trackId > 10)
                throw new ArgumentOutOfRangeException(nameof(trackId), "a track id is 1..10");
            if (vehicle < 1 || vehicle > 10)
                throw new ArgumentOutOfRangeException(nameof(vehicle), "a vehicle is 1..10");
            if (secondVehicle < 1 || secondVehicle > 10)
                throw new ArgumentOutOfRangeException(nameof(secondVehicle), "a vehicle is 1..10");
            if (secondVehicle == vehicle)
                throw new ArgumentException("the two players cannot share a vehicle", nameof(secondVehicle));
            if (field != 2 && field != 10)
                throw new ArgumentOutOfRangeException(nameof(field), "the field is 2 or 10 driver records");
            if (mode != RaceBootMode.SingleRace)
                throw new ArgumentOutOfRangeException(nameof(mode), "two players is the Single Race mode 0x12");
            return new RaceConfig(mode, trackId, 0, vehicle, loadout, true, secondVehicle, secondLoadout, field);
        }

        /// <summary>[0x543F0] as the word the machine holds.</summary>
        public int ModeWord => (int)Mode;
    }
}
