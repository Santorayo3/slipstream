// Which palette a palette-less .SPR resolves through (docs/formats/spr.md).
//
// A `.SPR` byte is an index into the *active* palette, exactly like a `.FNT` glyph: the screens carry
// their own palette and the track scenery is drawn through the track `.PAL`.  The archive is grouped
// in load order, so a screen's small sprites follow that screen (BESTF* follow BESTBACK, MAINBT*
// follow MAINMENU, DRIVER0A follows DRIVER0).  The baker keeps the nearest preceding embedded palette
// for the groups this table does not name, and this table names the groups that need a direct answer
// (and gives the runtime hydrator the same default without the archive order).
//
// The mappings are an Editor/runtime *default*, not a proven per-screen table: a scene can override
// paletteId on SpriteHydrator.  The track prefixes are the track `.PAL` names; generic effects
// (SMK/EXPL/FIRE/...) use DefaultPalette and should be overridden with the active track palette.
using System;
using Slipstream.Content;

namespace Slipstream.Game
{
    public static class SpritePaletteTable
    {
        /// <summary>The palette generic effects and unnamed screen groups use when nothing else applies.</summary>
        public const string DefaultPalette = TrackPalette;

        /// <summary>
        /// Any track palette: entries 6..37 are the console's grey ramp in all ten (measured), so a
        /// track palette is the right answer for the race HUD's own pictures even though one baked
        /// preview cannot follow the track the player chooses.
        /// </summary>
        public const string TrackPalette = "norway.pal";

        /// <summary>The palette source (a .SPR with an embedded palette, or a .PAL) for this sprite, or null.</summary>
        public static string SourceFor(ContentId id)
        {
            string name = id.Name;

            // the race HUD's own groups (docs/race-screen.md section 5): drawn through the active
            // track palette, so they bake through a track palette too
            if (Starts(name, "POS") && name.Length > 3 && char.IsDigit(name[3])) return TrackPalette;
            if (Starts(name, "CONS_")) return TrackPalette;
            if (Starts(name, "CON") && name.Length > 3 && char.IsDigit(name[3])) return TrackPalette;
            if (Starts(name, "TURBO_")) return TrackPalette;
            if (Starts(name, "TSIGHT") || Starts(name, "NSIGHT")) return TrackPalette;
            // the opponent comments' portraits: drawn in a race, over the track's DAC (race-screen 16)
            if (Starts(name, "GAMEF")) return TrackPalette;

            // front-end groups
            if (Starts(name, "BEST")) return "bestback.spr";
            if (Starts(name, "MAIN") || Starts(name, "LINK")) return "mainmenu.spr";
            if (Starts(name, "CAR") || Starts(name, "CH_")) return "ch_team.spr";
            if (Starts(name, "GAR")) return "garagea.spr";
            if (Starts(name, "RES")) return "res_game.spr";
            if (Starts(name, "FMOUTH") || Starts(name, "FEYES") ||
                Starts(name, "FBROWS") || Starts(name, "FLIDS")) return "fface.spr";
            if (Starts(name, "MOUTH") || Starts(name, "EYES") ||
                Starts(name, "BROWS") || Starts(name, "LIDS")) return "face.spr";
            if (Starts(name, "FFACE")) return "fface.spr";
            if (Starts(name, "FACE")) return "face.spr";

            string driver;
            if (TryDriver(name, out driver)) return driver;

            // track scenery prefixes
            if (Starts(name, "NY")) return "newyork.pal";
            if (Starts(name, "AMAC") || Starts(name, "AMAT")) return "amazon.pal";
            if (Starts(name, "NOR")) return "norway.pal";
            if (Starts(name, "HAW")) return "hawaii.pal";
            if (Starts(name, "CAN")) return "can.pal";
            if (Starts(name, "EG")) return "egypt.pal";
            if (Starts(name, "LON")) return "london.pal";
            if (Starts(name, "TOK")) return "tokyo.pal";
            if (Starts(name, "CHIC") || Starts(name, "CHCT")) return "chicago.pal";
            if (Starts(name, "CAV")) return "cave.pal";

            return null;
        }

        static bool Starts(string name, string prefix) =>
            name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

        /// <summary>DRIVER0A/DRIVER9C -> driver0.spr/driver9.spr; DRIVER0..9 -> the same name.</summary>
        static bool TryDriver(string name, out string source)
        {
            source = null;
            if (!Starts(name, "DRIVER") || name.Length < 7 || !char.IsDigit(name[6])) return false;
            source = "driver" + name[6] + ".spr";
            return true;
        }
    }
}
