// The track's sky billboards (the clouds), transcribed from the shipped executable
// (docs/race-screen.md section 10).
//
// The original does not have a sky texture: the per-track init routine loads a handful of .SPR pictures
// (0x4329C on CAN), builds a small table of billboard records from a static table in its own image
// (0x43274), and the track's draw callback (0x43321) walks them every frame:
//
//   0x12B8E  per race frame: advances two 16.16 angle accumulators, [0x12956] by (speed * deltaScale) << 2
//            and [0x1295A] by an eighth of that
//   0x12BF8  per list: rotate every record's direction about Y by the accumulator's whole part
//            (0x22BD9), transform it by the camera matrix (0x2723A, 0x22175) and draw the .SPR at the
//            projected point (0x1A421), at the picture's own pixel size
//   0x1CB9B  the projection: screenX = centreX + x * K / z, screenY = centreY - y * K / z, K = [0x18108]
//            (0x100 = 256 px per tan on the race screen), dropping a point outside [0x18144, 0x18148]
//
// A record is six bytes: u16 sprite index into the loaded handle array, then two 16-bit binary angles
// (0x10000 = one turn): azimuth about +Y and elevation.  The direction the original stores is
// (sin(az) cos(el), sin(el), cos(az) cos(el)) in 2.14 (0x4000 = 1.0); the per-frame accumulator simply
// adds to the azimuth.
//
// This file transcribes CAN, the track the race scene runs (Arizona, game id 6).  The other tracks'
// tables are in the same executable and are named in the document; they are not needed by a scene that
// does not load those tracks, so they are left out rather than guessed at.
using System.Collections.Generic;
using UnityEngine;

namespace Slipstream.Game
{
    /// <summary>One billboard record: a picture and the two angles that place it on the sky dome.</summary>
    public readonly struct SkyCell
    {
        public SkyCell(string spriteId, ushort azimuth, ushort elevation)
        {
            SpriteId = spriteId;
            Azimuth = azimuth;
            Elevation = elevation;
        }

        /// <summary>The .SPR the record draws (the handle the original's sprite loader produces).</summary>
        public string SpriteId { get; }

        /// <summary>Azimuth about +Y, in 16-bit binary angle units (0x10000 = one turn).</summary>
        public ushort Azimuth { get; }

        /// <summary>Elevation above the horizon, in the same units.</summary>
        public ushort Elevation { get; }
    }

    /// <summary>The sky billboards one track's init routine installs.</summary>
    public sealed class TrackSky
    {
        /// <summary>One turn, the unit the original's sine/cosine helpers take (0x23270/0x2329D).</summary>
        public const int FullTurn = 0x10000;

        /// <summary>
        /// The projection constant [0x18108] on the race screen: 256 pixels per tangent unit.  A picture's
        /// angular size is its pixel size over this, which is the size the port's dome reproduces.
        /// </summary>
        public const int ProjectionScale = 0x100;

        /// <summary>
        /// The palette index the cloud pictures paint their background in.  The sky's last band is the
        /// CAN.MAT "Sky" record's base (record 29, +0x10 = 144 = 0x90), and every record's elevation is
        /// above that band's 8.76 degrees, so the opaque rectangles are invisible against it in the
        /// original.  The port paints the same ramp (SkyRamp), and keys the index out as well, so the
        /// pictures also read over the light bands near the horizon.
        /// </summary>
        public const int CanBackgroundIndex = 0x90;

        TrackSky(IReadOnlyList<SkyCell> cells, int scrollSpeed, int backgroundIndex)
        {
            Cells = cells;
            ScrollSpeed = scrollSpeed;
            BackgroundIndex = backgroundIndex;
        }

        /// <summary>The list [0x12950] draws with the near accumulator [0x12958].</summary>
        public IReadOnlyList<SkyCell> Cells { get; }

        /// <summary>The value the init routine writes to [0x1295E] (0x10 on CAN).</summary>
        public int ScrollSpeed { get; }

        /// <summary>The palette index of the pictures' sky background, or -1 to keep the picture opaque.</summary>
        public int BackgroundIndex { get; }

        /// <summary>
        /// CAN, the data's name for Arizona (game id 6).  The six pictures are the two frames of
        /// "cancld*A.spr", "*B" and "*C" (0x43241, 0x4324E, 0x4325B, two each) and the records are the
        /// six at 0x43274, measured in the running game's billboard block as
        /// (0,4369,15790) (14635,4175,6061) (14091,4418,-7094) (-6081,3980,-14682) (-15575,4029,-3098)
        /// (-11272,3785,11271) 2.14, i.e. exactly these angles.
        /// </summary>
        public static readonly TrackSky Can = new TrackSky(
            new[]
            {
                new SkyCell("cancld1a.spr", 0x0000, 0x0B00),
                new SkyCell("cancld2a.spr", 0x3000, 0x0A80),
                new SkyCell("cancld1b.spr", 0x5300, 0x0B20),
                new SkyCell("cancld2b.spr", 0x9000, 0x0A00),
                new SkyCell("cancld1c.spr", 0xB800, 0x0A20),
                new SkyCell("cancld2c.spr", 0xE000, 0x0980),
            },
            0x10,
            CanBackgroundIndex);

        /// <summary>The sky for a track's archive name ("CAN", "NORWAY", ...), or null when it has none.</summary>
        public static TrackSky ForTrack(string dataName)
        {
            if (string.IsNullOrEmpty(dataName)) return null;
            switch (dataName.ToUpperInvariant())
            {
                case "CAN": return Can;
                default: return null;
            }
        }

        /// <summary>
        /// FUN_00012B8E: one frame of drift.  The 16-bit product is what the original keeps before the
        /// left shift, and the far layer gets an eighth of the near layer's step.
        /// </summary>
        public static void Advance(ref uint nearAccumulator, ref uint farAccumulator, int speed, uint deltaScale)
        {
            uint step = (uint)(ushort)(speed * (int)deltaScale) << 2;
            nearAccumulator += step;
            farAccumulator += step >> 3;
        }

        /// <summary>
        /// The world direction of a cell at a layer angle: the stored azimuth plus the accumulator's whole
        /// part, then the 2.14 direction the original's rotation matrix produces (0x22BD9's row 2 -
        /// (sin a cos b, sin b, cos a cos b) - with 0x4000 = 1.0, here normalised to 1).
        /// </summary>
        public static Vector3 Direction(SkyCell cell, ushort layerAngle)
        {
            ushort azimuth = (ushort)(cell.Azimuth + layerAngle);
            float az = azimuth * (2f * Mathf.PI / FullTurn);
            float el = cell.Elevation * (2f * Mathf.PI / FullTurn);
            float cosEl = Mathf.Cos(el);
            return new Vector3(Mathf.Sin(az) * cosEl, Mathf.Sin(el), Mathf.Cos(az) * cosEl);
        }
    }
}
