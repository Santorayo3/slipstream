// The per-vehicle music themes (docs/formats/hmp.md, docs/formats/vehicle-select.md).
//
// FUN_00055EFC - the vehicle panel's theme select - takes the craft's zone (1..10, 0 when the
// panel closes) and reads table 0x55F24: one value per zone, 0x3F for 0.  The HMI driver stores
// it and, at the next controller 119 trigger, jumps every track of the playing sequence to the
// branch record whose id is 0x80 | value - the ten sections 0xB5..0xBE of INTRO.HMP and the
// default 0xBF.  The table is not in zone order: zone 1 is 0x38, zone 10 is 0x36.
namespace Slipstream.Game
{
    public static class VehicleThemes
    {
        /// <summary>The branch id the table names for "no craft selected" (0x3F, record id 0xBF).</summary>
        public const int Default = 0xBF;

        /// <summary>Table 0x55F24 (zones 1..10) as HMI branch record ids: 0x80 | the table's value.</summary>
        static readonly int[] ZoneBranches = { 0xB8, 0xBB, 0xB7, 0xBA, 0xBE, 0xB5, 0xBC, 0xB9, 0xBD, 0xB6 };

        /// <summary>The craft's theme branch id; <see cref="Default"/> for zone 0 or anything out of range.</summary>
        public static int ForZone(int zone) =>
            zone >= 1 && zone <= ZoneBranches.Length ? ZoneBranches[zone - 1] : Default;
    }
}
