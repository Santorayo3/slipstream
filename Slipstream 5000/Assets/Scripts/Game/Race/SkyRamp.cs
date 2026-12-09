// The colour the track's sky draw callback paints behind the scenery, transcribed from the shipped
// executable (docs/race-screen.md section 11).
//
// The game has no sky texture.  CAN's draw callback (0x43321) fills the sky with the palette's ramp in
// bands parallel to the horizon, and the clouds (TrackSky) are drawn over it:
//
//   0x4330F  MOV EAX,0x3120388   ; the anchor's fixed-point scale (it cancels out of the offsets)
//   0x43315  SUB EBX,0x1DC900    ; the eye's height over the track's ground plane
//   0x4331B  MOV CX,[0x42C9C]    ; material record 29, "Sky"
//   0x43321  MOV DL,0x10         ; 16 levels
//   0x43326  MOV DH,0x1          ; one layer
//   0x4332B  MOV EBP,0x600       ; the shade the band geometry is scaled by
//   0x43330  MOV SI,[0x42C9A]    ; 0x30
//   0x43334  CALL 0x1A40F        ; FUN_0001D242 -> FUN_0001D6F7, then FUN_0001D3B6's band fills
//
// FUN_0001D6F7 reads the record's two indices (CAN's record 29 has +0x10 = 144 and +0x14 = 159, the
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

        /// <summary>One level of the ramp in the same units: 0x200 = 45/16 degrees.</summary>
        public const int LevelAngle = 0x200;

        /// <summary>The race screen's projection constant [0x18108], 256 pixels per tangent unit.</summary>
        public const int ProjectionScale = 0x100;

        /// <summary>The caller's level count (DL = 0x10).</summary>
        public const int Levels = 16;

        readonly float[] _tangents;

        SkyRamp(string track, string paletteId, int topIndex, int baseIndex, int shade)
        {
            Track = track;
            PaletteId = paletteId;
            TopIndex = topIndex;
            BaseIndex = baseIndex;
            Shade = shade;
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

        /// <summary>2 * EBP / 0x4000: what turns a squared tangent into a tangent (0.1875 on CAN).</summary>
        public float Compression => 2f * Shade / Quadrant;

        /// <summary>The angle of a level above the horizon, in radians (45/16 degrees on CAN).</summary>
        public static float LevelRadians(int level) => level * LevelAngle / (float)Quadrant * Mathf.PI * 0.5f;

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
            return TopIndex + (int)Math.Floor(level * (double)(BaseIndex - TopIndex) / (Levels - 1));
        }

        /// <summary>The same, from an elevation in radians above the horizon.</summary>
        public int IndexAtElevation(float elevationRadians) => IndexAtTangent(Mathf.Tan(elevationRadians));

        /// <summary>
        /// CAN, the data's name for Arizona (game id 6).  The record is CAN.MAT's 29th, "Sky": the
        /// palette's 144..159 ramp, and the callback's 16 levels at shade 0x600.
        /// </summary>
        public static readonly SkyRamp Can = new SkyRamp("CAN", "can.pal", 0x9F, 0x90, 0x600);

        /// <summary>The sky fill for a track's archive name ("CAN", "NORWAY", ...), or null when its callback is not read.</summary>
        public static SkyRamp ForTrack(string dataName)
        {
            if (string.IsNullOrEmpty(dataName)) return null;
            switch (dataName.ToUpperInvariant())
            {
                case "CAN": return Can;
                default: return null;
            }
        }
    }
}
