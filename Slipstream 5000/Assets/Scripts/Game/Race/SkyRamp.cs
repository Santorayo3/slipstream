﻿// The colour the track's sky draw callback paints behind the scenery, transcribed from the shipped
// executable (docs/race-screen.md section 11).
//
// The game has no sky texture.  Each track's draw callback fills the sky with the palette's ramp in
// bands parallel to the horizon, and the clouds (TrackSky) are drawn over it:
//
//   0x43321  PUSHAD
//   0x4332F  SUB EBX,0x1DC900    ; the eye's height over the track's ground plane
//   0x43335  MOV EAX,0x3120388   ; the anchor's fixed-point scale (it cancels out of the offsets)
//   0x4333A  MOV EBP,0x600       ; the shade the band geometry is scaled by
//   0x4333F  MOV CX,[0x42C9C]    ; the material record "Sky", looked up by name in the track's .MAT
//   0x43346  MOV DL,0x10         ; 16 levels
//   0x43348  MOV DH,0x1          ; one layer
//   0x4334A  MOV SI,[0x42C9A]    ; the material record "Ground"
//   0x43351  CALL 0x1A40F        ; FUN_0001D242 -> FUN_0001D6F7, then FUN_0001D3B6's band fills
//
// FUN_0001D6F7 reads the runtime entry's two indices (CAN's +0x10 = 144 and +0x14 = 159, the
// palette's own 16-entry blue ramp, (23,30,56) to (38,45,63)) and gives each level a colour and a
// screen offset measured *perpendicular to the horizon*:
//
//   angle_k = k * 0x200                  ; the sine table's quadrant is 0x4000 = 90 deg
//   V_k     = 48 * tan^2(angle_k)        ; pixels, truncated to a whole pixel
//
// (0x1D7E5 IMUL AX squares the tangent, 0x1D7ED MUL [0x1D948] = the projection constant 0x100,
// 0x1D7FC IMUL [0x1D886] = 2 * EBP = 0xC00, each product keeping 14 fraction bits, so
// 0x100 * 0xC00 / 0x4000 = 48 px at the race screen's 256 px per tangent unit.)  Level 0 sits on the
// horizon with the record's *top* (+0x14 = 159, the lightest entry) and level 15, 39 px up, reaches
// the base (+0x10 = 144); everything above it is 144.  FUN_0001D665 anchors the bands on the horizon
// line the camera matrix gives, so they stay parallel to the horizon and roll with the camera;
// 0x1D894 fills each band with its index.
//
// The callback's constants are what differ between the ten tracks - the material record is looked up
// by *name* in each track's own .MAT, so its two indices are data:
//
//   track    draw callback  EBP     V_k (pixels)          Sky record (base, top)
//   CHICAGO  0x43368        0x600   48 * tan^2             144, 159
//   HAWAII   0x434D8        0x1800  192 * tan^2            144, 159
//   TOKYO    0x43698        1       (a rectangle fill)     not read: index 1
//   NORWAY   0x437F2        0xC00   96 * tan^2             144, 159
//   CAVE     0x43368        0x600   48 * tan^2             144, 159
//   CAN      0x43321        0x600   48 * tan^2             144, 159
//   AMAZON   0x439CD        0x1200  144 * tan^2            144, 159
//   LONDON   0x43652        0x1200  144 * tan^2            144, 159
//   EGYPT    0x436AA        0x600   48 * tan^2             144, 159
//   NEWYORK  0x43B0A        0x1200  144 * tan^2            184, 184
//
// (the draw callbacks are the table at 0x42C18 indexed by game id - 1, beside the .CAM names at
// 0x430F8; CAN's is 0x43321 and its record is CAN.MAT's 29th).  CHICAGO and CAVE share one callback,
// and NEWYORK's Sky record has R == G (184,184), so its ramp is one flat index - a night sky.
//
// Measured on the shipping game (a canyon frame in which the bands cross the corner at exactly 45
// degrees, changing colour on the lines x+y = 224, 220, 214, 208, 202, 194 and 184 for the eight
// bands 0x97 down to 0x90): the perpendicular distances from the fitted horizon line x+y = 239.5 are
// this table's V_k to within the original's own one-pixel quantisation.
//
// The offsets only become elevations because a pinhole camera puts a ray at elevation e at
// V = K * tan(e).  Dividing by K leaves tan(elevation_k) = 2 * EBP / 0x4000 * tan^2(angle_k), which
// is what a port with another field of view and another resolution has to use; the shader
// (PaletteSky) computes the elevation of the ray through each pixel and applies the same ramp.
using System;
using UnityEngine;

namespace Slipstream.Game
{
    /// <summary>The track sky's palette ramp: the material's indices and the level geometry.</summary>
    public sealed class SkyRamp
    {
        /// <summary>The sine table's quadrant, [0x4000] = 90 degrees (FUN_00023231, FUN_00024226).</summary>
        public const int Quadrant = 0x4000;

        /// <summary>The level table covers 0x2000 of the table: 45 degrees, and 0x200 per level at 16.</summary>
        public const int LevelSpan = 0x2000;

        /// <summary>One level of the ramp in the same units: 0x200 = 45/16 degrees.</summary>
        public const int LevelAngle = LevelSpan / GradientLevels;

        /// <summary>The race screen's projection constant [0x18108], 256 pixels per tangent unit.</summary>
        public const int ProjectionScale = 0x100;

        /// <summary>The level count every gradient callback sets in DL (0x10).</summary>
        public const int GradientLevels = 0x10;

        readonly float[] _tangents;

        SkyRamp(string track, string paletteId, int topIndex, int baseIndex, int shade, int levels,
                int groundIndex)
        {
            Track = track;
            PaletteId = paletteId;
            TopIndex = topIndex;
            BaseIndex = baseIndex;
            Shade = shade;
            Levels = levels;
            GroundIndex = groundIndex;
            _tangents = new float[Levels];
            for (int level = 0; level < Levels; level++)
                _tangents[level] = Compression * Mathf.Pow(Mathf.Tan(LevelRadians(level)), 2f);
        }

        /// <summary>The data's name for the track ("CAN"), as the init routine receives it.</summary>
        public string Track { get; }

        /// <summary>The track's own palette, whose entries the ramp's indices name.</summary>
        public string PaletteId { get; }

        /// <summary>The material's +0x14: the index level 0 paints, on the horizon (159 on CAN).</summary>
        public int TopIndex { get; }

        /// <summary>The material's +0x10: the index above the last band (144 on CAN).</summary>
        public int BaseIndex { get; }

        /// <summary>The callback's EBP, the shade the band geometry is scaled by (0x600 on CAN).</summary>
        public int Shade { get; }

        /// <summary>The callback's DL, the number of ramp levels (16 on every gradient callback).</summary>
        public int Levels { get; }

        /// <summary>
        /// What the fill paints **below** the horizon: the palette index of the track's "ground" material
        /// record (`FUN_0001D584`/`FUN_0001D614` read the record `[0x1D954]` the callback looked up by the
        /// name "Ground" at `0x43BD6`, at the mode's shade 0x1000 - every track's record has
        /// `base == top`, so it is the record's base index; LONDON's 16..19 with shift 2 is 16 as well).
        /// The callback's sky fill is two fills: `FUN_0001D3B6` paints the ramp above the horizon and
        /// `FUN_0001D3F8` paints the quad below the horizon with this index.  NEWYORK's is 175.
        /// </summary>
        public int GroundIndex { get; }

        /// <summary>
        /// True when the callback paints one index rather than a ramp.  Tokyo's 0x43698 never builds a
        /// level table: it fills the viewport with palette index 1 through FUN_0002CC14.
        /// </summary>
        public bool IsFlat => Levels <= 1;

        /// <summary>2 * EBP / 0x4000: what turns a squared tangent into a tangent (0.1875 on CAN).</summary>
        public float Compression => 2f * Shade / Quadrant;

        /// <summary>The angle of a level above the horizon, in radians (45/16 degrees at 16 levels).</summary>
        public float LevelRadians(int level) =>
            level * ((LevelSpan / (float)Levels) / Quadrant) * (Mathf.PI * 0.5f);

        /// <summary>V_k: the level's offset from the horizon, in the original's pixels (0..39.4 on CAN).</summary>
        public float Offset(int level) => ProjectionScale * _tangents[level];

        /// <summary>V_k the way the original keeps it: whole pixels (0,0,0,1,1,3,4,6,8,10,13,17,21,26,32,39).</summary>
        public int IntegerOffset(int level) => (int)Offset(level);

        /// <summary>tan(elevation) of the level's lower edge: V_k / K, which no field of view can change.</summary>
        public float Tangent(int level) => _tangents[level];

        /// <summary>
        /// The palette index a ray with <paramref name="tangent"/> = tan(elevation above the horizon)
        /// reads.  Below the horizon it is level 0's index (the original paints no sky there); above the
        /// last level it is the base index.
        /// </summary>
        public int IndexAtTangent(float tangent)
        {
            int level = 0;
            while (level + 1 < Levels && tangent >= _tangents[level + 1]) level++;
            return TopIndex + (int)Math.Floor(level * (double)(BaseIndex - TopIndex) / Math.Max(1, Levels - 1));
        }

        /// <summary>The same, from an elevation in radians above the horizon.</summary>
        public int IndexAtElevation(float elevationRadians) => IndexAtTangent(Mathf.Tan(elevationRadians));

        /// <summary>
        /// CHICAGO, game id 1: the callback 0x43368 (shared with CAVE) at shade 0x600, and CHICAGO.MAT's
        /// 65th record, "sky": the palette's 144..159 ramp.
        /// </summary>
        public static readonly SkyRamp Chicago = new SkyRamp("CHICAGO", "chicago.pal", 0x9F, 0x90, 0x600, GradientLevels, 124);

        /// <summary>HAWAII, game id 2: 0x434D8, shade 0x1800, HAWAII.MAT's 25th record.</summary>
        public static readonly SkyRamp Hawaii = new SkyRamp("HAWAII", "hawaii.pal", 0x9F, 0x90, 0x1800, GradientLevels, 169);

        /// <summary>
        /// TOKYO, game id 3: 0x43698 sets EBP = 1 and calls FUN_0002CC14, the rectangle filler, with the
        /// viewport the view globals hold - no material record and no level table.  Its sky is palette
        /// index 1, (1,2,3) in TOKYO.PAL: a night sky with no ramp.
        /// </summary>
        public static readonly SkyRamp Tokyo = new SkyRamp("TOKYO", "tokyo.pal", 0x01, 0x01, 0x01, 1, 0x01);

        /// <summary>NORWAY, game id 4: 0x437F2, shade 0xC00, NORWAY.MAT's 31st record.</summary>
        public static readonly SkyRamp Norway = new SkyRamp("NORWAY", "norway.pal", 0x9F, 0x90, 0xC00, GradientLevels, 159);

        /// <summary>CAVE (the screen's *France*), game id 5: 0x43368 as CHICAGO, CAVE.MAT's 36th record.</summary>
        public static readonly SkyRamp Cave = new SkyRamp("CAVE", "cave.pal", 0x9F, 0x90, 0x600, GradientLevels, 190);

        /// <summary>
        /// CAN, the data's name for Arizona (game id 6).  The callback 0x43321 at shade 0x600, and
        /// CAN.MAT's 29th record, "Sky": the palette's 144..159 ramp.
        /// </summary>
        public static readonly SkyRamp Can = new SkyRamp("CAN", "can.pal", 0x9F, 0x90, 0x600, GradientLevels, 159);

        /// <summary>AMAZON, game id 7: 0x439CD, shade 0x1200, AMAZON.MAT's 26th record.</summary>
        public static readonly SkyRamp Amazon = new SkyRamp("AMAZON", "amazon.pal", 0x9F, 0x90, 0x1200, GradientLevels, 177);

        /// <summary>LONDON, game id 8: 0x43652, shade 0x1200, LONDON.MAT's 105th record.</summary>
        public static readonly SkyRamp London = new SkyRamp("LONDON", "london.pal", 0x9F, 0x90, 0x1200, GradientLevels, 16);

        /// <summary>EGYPT, game id 9: 0x436AA, shade 0x600, EGYPT.MAT's 19th record (a grey horizon).</summary>
        public static readonly SkyRamp Egypt = new SkyRamp("EGYPT", "egypt.pal", 0x9F, 0x90, 0x600, GradientLevels, 189);

        /// <summary>
        /// NEWYORK, game id 10: 0x43B0A, shade 0x1200, and NEWYORK.MAT's 63rd record holds R == G == 184,
        /// so every level is palette index 184 - the same flat night sky through the ramp path.  Its
        /// "ground" record (65) is 175, (4,7,10) - the dark ground plane the fill paints below the horizon.
        /// </summary>
        public static readonly SkyRamp NewYork = new SkyRamp("NEWYORK", "newyork.pal", 0xB8, 0xB8, 0x1200, GradientLevels, 175);

        /// <summary>The sky fill for a track's archive name ("CAN", "NORWAY", ...), or null when it has none.</summary>
        public static SkyRamp ForTrack(string dataName)
        {
            if (string.IsNullOrEmpty(dataName)) return null;
            switch (dataName.ToUpperInvariant())
            {
                case "CHICAGO": return Chicago;
                case "HAWAII": return Hawaii;
                case "TOKYO": return Tokyo;
                case "NORWAY": return Norway;
                case "CAVE": return Cave;
                case "CAN": return Can;
                case "AMAZON": return Amazon;
                case "LONDON": return London;
                case "EGYPT": return Egypt;
                case "NEWYORK": return NewYork;
                default: return null;
            }
        }
    }
}