// Which screen's palette a `.FNT`'s indices resolve through.
//
// A glyph byte is not a mask: the blitter at 0x32A92 copies it straight into the framebuffer, so the
// letter is a run of palette indices - a white face, a grey anti-aliasing ramp and a coloured drop
// shadow painted into the cell.  The same font therefore looks different on every screen, because each
// front-end screen carries its own palette (measured: two screens share at most 95 of 768 components).
//
// The bake resolves the indices through the palette named here and stores the colours in the atlas RGB;
// the player rebuilds the atlas the same way, from the same name, so both sides agree.  A font with no
// entry bakes as white ink - correct for the seven fonts whose cells hold a single value, and a
// documented gap for the shaded ones until their screen is named (see docs/formats/fnt.md).
using System;
using System.Collections.Generic;

namespace Slipstream.Game
{
    public static class FontPaletteTable
    {
        static readonly Dictionary<string, string> Screens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // proven against the original: the main menu's "One Player" pixels in the mode 13h page are
            // exactly these indices resolved through MAINMENU.SPR's palette (0xa5 -> 252,252,252;
            // 0x88 -> 100,100,156; 0x47 -> 164,176,228)
            { "menufont.fnt", "mainmenu.spr" },

            // the cockpit's weapon line and READY/LOADING (docs/race-screen.md section 7): SMALLEST's
            // two ink indices, 0x88 and 0x8D, are the same orange ramp in every track palette (measured
            // on CAN, NORWAY, CAVE, EGYPT, LONDON), so a track palette stands in for "the race palette"
            { "smallest.fnt", SpritePaletteTable.TrackPalette },

            // the opponent comment's rank line (docs/race-screen.md section 16): drawn during a race
            // in ink 0xFE, i.e. the track palette's system tail
            { "small.fnt", SpritePaletteTable.TrackPalette },

            // the track preview's caption (docs/race-screen.md / track-preview.md): SHADE.FNT's
            // glyphs are palette indices into the selected track's palette; the preview screen
            // overrides this per track, and this row is the fallback for a baked label
            { "shade.fnt", SpritePaletteTable.TrackPalette },

            // the Configuration screen's font (docs/formats/configuration.md): CNFFONT's glyph bytes
            // are indices into GARAGEA.SPR's palette - the face 0xB1 is VGA (60,60,63), the drop
            // shadow 0x72 is (5,10,13) and the highlight 0x2A is (54,54,54) (measured in the
            // archive's own GARAGEA palette block; GARAGEB carries the same 248 entries)
            { "cnffont.fnt", "garagea.spr" },

            // the results screen's two fonts (docs/formats/results.md): RESULTSA.FNT draws the AI
            // drivers (and the title/buttons) and RESULTSB.FNT the human players, both in the
            // palette RACERES.SPR carries
            { "resultsa.fnt", "raceres.spr" },
            { "resultsb.fnt", "raceres.spr" },

            // the Best Drivers screen's font: BESTDRV.FNT's shaded glyphs are indices into
            // BESTBACK.SPR's palette (RESULTS.FNT on that screen is drawn in solid ink 0xFF, so it
            // stays white here)
            { "bestdrv.fnt", "bestback.spr" },

            // the Software Refinery credits screen (FUN_00056766): SHADE1.FNT is drawn after
            // SOFTLOGO.SPR's palette is uploaded (0x56813) and its glyph indices resolve through it
            { "shade1.fnt", "softlogo.spr" },
        };

        /// <summary>The `.SPR` whose palette this font's indices were authored against, or null.</summary>
        public static string ScreenFor(string fontId)
        {
            if (string.IsNullOrEmpty(fontId)) return null;
            string screen;
            return Screens.TryGetValue(fontId, out screen) ? screen : null;
        }
    }
}
