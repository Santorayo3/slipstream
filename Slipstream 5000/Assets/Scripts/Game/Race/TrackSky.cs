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
// This file transcribes CAN (Arizona, game id 6: the six cloud pictures), HAWAII (game id 2: three near
// clouds and fifteen far horizon pictures) and NEWYORK (game id 10: the fourteen NYCL skyline pictures
// on the near list and the sun on the far list).  The other tracks' tables are in the same executable
// and are named in the document; they are not transcribed yet, so they answer null rather than a guess.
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

        TrackSky(IReadOnlyList<SkyCell> cells, int scrollSpeed, int backgroundIndex,
                 IReadOnlyList<SkyCell> farCells = null, IReadOnlyList<SkyCell> staticCells = null)
        {
            Cells = cells;
            FarCells = farCells ?? new SkyCell[0];
            StaticCells = staticCells ?? new SkyCell[0];
            ScrollSpeed = scrollSpeed;
            BackgroundIndex = backgroundIndex;
        }

        /// <summary>The list [0x12950] draws with the near accumulator [0x12958].</summary>
        public IReadOnlyList<SkyCell> Cells { get; }

        /// <summary>
        /// The second list in the same table (at the first list's end, `0x12AA9`): `[0x12952]`, drawn
        /// *before* the near list with the far accumulator `[0x1295C]` (an eighth of the near step,
        /// `0x12BAB`).  On CAN the table has none; on NEWYORK it holds the sun (`NYSUNS`, azimuth 0x5000
        /// on the horizon).
        /// </summary>
        public IReadOnlyList<SkyCell> FarCells { get; }

        /// <summary>
        /// The static list (`FUN_0001298E`'s third argument, `EBX`; `[0x12954]`, drawn between the far and
        /// near lists by `0x12CE6` with no drift).  CAN's is the zero word at `0x4329C` and NEWYORK's the
        /// zero word at `0x43AA8`: neither track uses one (NORWAY's and EGYPT's horizon lists do).
        /// </summary>
        public IReadOnlyList<SkyCell> StaticCells { get; }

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

        /// <summary>
        /// NEWYORK, game id 10: the init routine at `0x43AAA` loads `NYSUNS.spr` into handle 0
        /// (`0x43AAB`..`0x43AB7`, stored at `0x43A2C`) and the fourteen `NYCL**.spr` skyline pictures into
        /// handles 1..14 (`0x43ABE`..`0x43AD7`, the wildcard loader called with count 0xE and first index
        /// 1), then hands `FUN_0001298E` speed 0 (it does not drift the city), the record table at
        /// `0x43A4A`, the handle array at `0x43A2C`, and the empty static list at `0x43AA8`.
        ///
        /// The table's near list is 14 records (`0x43A4C`..) naming the skyline pictures around the
        /// horizon; the list that follows it (`0x43AA0`) holds one record, sprite 0 = the sun, at azimuth
        /// 0x5000 and elevation 0 - the far layer, which drifts at an eighth of the near step.  The
        /// pictures are opaque rectangles whose background is palette index 0xB8, NEWYORK.MAT's flat
        /// "Sky" record (184), so the key is 0xB8.
        /// </summary>
        public static readonly TrackSky NewYork = new TrackSky(
            new[]
            {
                new SkyCell("nycl08.spr", 0xEB12, 0x0100),
                new SkyCell("nycl01.spr", 0x7C00, 0x0A30),
                new SkyCell("nycl02.spr", 0x8D00, 0x0178),
                new SkyCell("nycl03.spr", 0x9B23, 0x0500),
                new SkyCell("nycl04.spr", 0xAA45, 0x0780),
                new SkyCell("nycl05.spr", 0xBB12, 0x0312),
                new SkyCell("nycl06.spr", 0xCA12, 0x0300),
                new SkyCell("nycl07.spr", 0xDC45, 0x0670),
                new SkyCell("nycl09.spr", 0xFCFF, 0x00D0),
                new SkyCell("nycl10.spr", 0x0C22, 0x0800),
                new SkyCell("nycl11.spr", 0x1C56, 0x0689),
                new SkyCell("nycl12.spr", 0x2023, 0x0130),
                new SkyCell("nycl13.spr", 0x8200, 0x0C00),
                new SkyCell("nycl14.spr", 0x9700, 0x0B00),
            },
            0x00,
            0xB8,
            new[] { new SkyCell("nysuns.spr", 0x5000, 0x0000) });

        /// <summary>
        /// HAWAII, game id 2: `0x4345A` loads `hawcld*A.spr` into handles 0..1 (`0x433C6`, count 2), the
        /// seven `hawcld*B.spr` into handles 2..8 (`0x433CA`) and the eight `hawcld*C.spr` into handles
        /// 9..16 (`0x433D8`), then hands `FUN_0001298E` speed 0x80, the table at `0x433E8` (its near list
        /// has three records at `0x433EA`, the far list fifteen at `0x433FC`) and the empty static list at
        /// `0x43458`.  The pictures carry transparent index 0 (their header), so no opaque sky index has to
        /// be keyed out: BackgroundIndex is -1.
        /// </summary>
        public static readonly TrackSky Hawaii = new TrackSky(
            new[]
            {
                new SkyCell("hawcld1a.spr", 0x0000, 0x0D00),
                new SkyCell("hawcld2a.spr", 0x3000, 0x0D00),
                new SkyCell("hawcld1a.spr", 0x8000, 0x0A00),
            },
            0x80,
            -1,
            new[]
            {
                new SkyCell("hawcld1b.spr", 0x0000, 0x0200),
                new SkyCell("hawcld2b.spr", 0x2000, 0x0200),
                new SkyCell("hawcld3b.spr", 0x4000, 0x0200),
                new SkyCell("hawcld4b.spr", 0x6000, 0x0200),
                new SkyCell("hawcld5b.spr", 0x8000, 0x0200),
                new SkyCell("hawcld6b.spr", 0xA000, 0x0200),
                new SkyCell("hawcld7b.spr", 0xC000, 0x0200),
                new SkyCell("hawcld1c.spr", 0x1000, 0x0700),
                new SkyCell("hawcld2c.spr", 0x3000, 0x0720),
                new SkyCell("hawcld3c.spr", 0x5000, 0x0740),
                new SkyCell("hawcld4c.spr", 0x7000, 0x0700),
                new SkyCell("hawcld5c.spr", 0x9000, 0x0720),
                new SkyCell("hawcld6c.spr", 0xB000, 0x0740),
                new SkyCell("hawcld7c.spr", 0xD000, 0x0680),
                new SkyCell("hawcld8c.spr", 0xF000, 0x06B0),
            });

        /// <summary>The sky for a track's archive name ("CAN", "NORWAY", ...), or null when it has none.</summary>
        public static TrackSky ForTrack(string dataName)
        {
            if (string.IsNullOrEmpty(dataName)) return null;
            switch (dataName.ToUpperInvariant())
            {
                case "CAN": return Can;
                case "HAWAII": return Hawaii;
                case "NEWYORK": return NewYork;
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
