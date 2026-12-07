// The frozen gameplay constants of Slipstream 5000 v1 (docs/formats/constants.md).
//
// Two kinds live here:
//
//   * scalars the program compares or stores (angles, button bits, damage steps, the
//     countdown, the AI's thresholds).  These are *code*, not content, so they live in
//     C# and the doc-read test checks every one back against the table in constants.md;
//   * the layout of the per-vehicle and per-track parameter tables.  Their values are
//     original content that ships inside SLIPSTRM.EXE, so they are never embedded here:
//     GameplayData reads them from the extracted executable image at content-build time,
//     the same way the trig tables are hydrated from MATHS.BIN.
//
// The addresses are guest linear addresses of the flat image (the image is the program
// loaded at base 0); docs/formats/constants.md names the instruction that reads each one.
using System;

namespace Slipstream.Sim
{
    /// <summary>Scalars the simulation compares or stores, frozen against constants.md.</summary>
    public static class GameplayConstants
    {
        // --- angles: 1/65536 of a turn ---
        public const int QuarterTurn = 0x4000;        //  90 degrees
        public const int HalfTurn = 0x8000;           // 180 degrees
        public const int EighthTurn = 0x2000;         //  45 degrees
        public const int SinOne = 16384;              // sin(90) and the asin/atan 90-degree output
        public const int AsinDirectLimit = 0x2D42;    // 11586: largest |v| served without the sqrt ladder
        public const int AsinUnitSquared = 0x10000000;// 16384^2, 1.0 in the asin ladder

        // --- race modes ([0x543f0]) ---
        public const int RaceModePractice = 0x11;
        public const int RaceModeSingleRace = 0x12;
        public const int RaceModeChampionship = 0x13;

        // --- controls ([0x54420], [0x54422], [0x54424]) ---
        public const int AxisFullScale = 0x4000;      // one axis is clamped to +/- 1.0
        public const int AxisRampShift = 2;           // axis step per frame = delta_scale << 2
        public const int ButtonThrottle = 1;          // bit 0 -> the drive branch of the thrust rule
        public const int ButtonFire = 2;              // bit 1 -> the shot
        public const int ButtonSelectWeapon = 4;      // bit 2 -> FUN_00051248
        public const int ButtonPause = 8;             // bit 3 -> the pause/end test at 0x58D58

        // --- start countdown ([0x54408], [0x5440a]) ---
        public const int CountdownStart = 5;          // written at the race load
        public const int CountdownStepMs = 1000;      // one step per second

        // --- contact damage (driver record +0x2a / +0x2e, 16.16) ---
        public const int DamageEnginePerContact = 0x20000;  // 2.0
        public const int DamageControlPerContact = 0x10000; // 1.0
        public const int DamageClamp = 0x640000;            // 100.0, above it the craft is destroyed
        public const int ContactCooldownMs = 3000;          // entity +0x24 after a contact

        // --- AI controller (FUN_00051363) ---
        public const int AiFireThreshold = 0x2001;    // random < this -> set the fire bit
        public const int AiRangeThreshold = 0x17D40;  // compared with [0x51350]
        public const int AiNearThreshold = 0x7723F;   // compared with the distance at [0x51354]
        public const int AiControlSlow = 0xA00;       // descent control word when the target is far
        public const int AiControlFast = 0x6000;      // ... when it is near

        // --- weapons (driver record +0x14 is the selected slot) ---
        public const int WeaponStateMax = 3;          // slots 1..3, 0 = none

        // --- per-vehicle parameter table (0x502d0 -> 0x502f8, stride 0x1c) ---
        public const int VehicleTableBase = 0x502D0;  // 10 pointers, type 1..10 at +4*(type-1)
        public const int VehicleBlockBase = 0x502F8;
        public const int VehicleBlockStride = 0x1C;
        public const int VehicleCount = 10;
        public const int VehicleFields = 7;

        // --- per-track parameter tables (three classes of ten tracks, four dwords each) ---
        public const int TrackClassTableBase = 0x5409C;   // 3 pointers to per-track pointer arrays
        public const int TrackClassBlockBase = 0x54120;   // class c starts at +0xA0*c
        public const int TrackClassStride = 0xA0;
        public const int TrackBlockStride = 0x10;
        public const int TrackClassCount = 3;
        public const int TrackCount = 10;
        public const int TrackFields = 4;

        // --- per-track engine offset: dword[0x5040c + 4*track], tracks 1..10 ---
        public const int TrackPowerOffsetBase = 0x5040C;

        // --- rank-indexed power bonus (11 dwords, applied when [0x54404] != 0) ---
        public const int RankPowerBonusBase = 0x50252;
        public const int RankPowerBonusCount = 11;

        // --- Choose Track list: rect table filled at run time by the screen (0x5B360) ---
        public const int TrackMenuRectBase = 0x5B360;   // u16 count, then count * 8-byte records
        public const int TrackMenuRows = 10;
        public const int TrackMenuRectX1 = 182;         // all ten rows share the same x band
        public const int TrackMenuRectX2 = 313;
        public const int TrackMenuRectY0 = 25;          // row 1: y0 = 25, y2 = 39
        public const int TrackMenuRectPitch = 17;
        public const int TrackMenuRectHeight = 14;

        // --- the confirm gate: [0x5B35E] is the row under the mouse, [0x54008] the only
        //     row that may be confirmed (the config int written back as "allowedtrack") ---
        public const int AllowedTrackAddress = 0x54008;
        public const int AllowedTrackDefault = 1;
        public const int TrackMenuMapBase = 0x54E0F;    // byte[row] = track id, rows 1..10
    }

    /// <summary>
    /// The per-vehicle and per-track parameter blocks, read from the extracted executable
    /// image.  The reader checks the pointer arrays against the documented layout, so a
    /// different release either reads and runs or fails with a named error.
    /// </summary>
    public sealed class GameplayData
    {
        public readonly int[][] Vehicle;        // [VehicleCount][VehicleFields]
        public readonly int[][][] Track;        // [class][track-1][field]
        public readonly int[] TrackPowerOffset; // [track-1]
        public readonly int[] RankPowerBonus;   // [rank]
        public readonly int[] TrackMenuOrder;   // [row-1] = track id shown on that row

        GameplayData(int[][] vehicle, int[][][] track, int[] trackPowerOffset, int[] rankPowerBonus,
                     int[] trackMenuOrder)
        {
            Vehicle = vehicle;
            Track = track;
            TrackPowerOffset = trackPowerOffset;
            RankPowerBonus = rankPowerBonus;
            TrackMenuOrder = trackMenuOrder;
        }

        public static GameplayData FromImage(byte[] image)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            if (image.Length < GameplayConstants.TrackClassBlockBase +
                                GameplayConstants.TrackClassStride * GameplayConstants.TrackClassCount)
                throw new InvalidOperationException("image is too short for the gameplay tables: " + image.Length + " bytes");

            var vehicle = new int[GameplayConstants.VehicleCount][];
            for (int v = 0; v < GameplayConstants.VehicleCount; v++)
            {
                int ptr = ReadI32(image, GameplayConstants.VehicleTableBase + 4 * v);
                int expected = GameplayConstants.VehicleBlockBase + GameplayConstants.VehicleBlockStride * v;
                if (ptr != expected)
                    throw new InvalidOperationException("vehicle parameter " + v + " points at 0x" + ptr.ToString("x") +
                                                        ", the layout says 0x" + expected.ToString("x"));
                vehicle[v] = new int[GameplayConstants.VehicleFields];
                for (int f = 0; f < GameplayConstants.VehicleFields; f++)
                    vehicle[v][f] = ReadI32(image, ptr + 4 * f);
            }

            var track = new int[GameplayConstants.TrackClassCount][][];

            int blockBase = GameplayConstants.TrackClassBlockBase;
            for (int c = 0; c < GameplayConstants.TrackClassCount; c++)
            {
                int pointers = ReadI32(image, GameplayConstants.TrackClassTableBase + 4 * c);
                track[c] = new int[GameplayConstants.TrackCount][];
                for (int t = 0; t < GameplayConstants.TrackCount; t++)
                {
                    int ptr = ReadI32(image, pointers + 4 * t);
                    int expected = blockBase + GameplayConstants.TrackBlockStride * t;
                    if (ptr != expected)
                        throw new InvalidOperationException("track class " + c + " track " + t +
                                                            " points at 0x" + ptr.ToString("x") +
                                                            ", the layout says 0x" + expected.ToString("x"));
                    track[c][t] = new int[GameplayConstants.TrackFields];
                    for (int f = 0; f < GameplayConstants.TrackFields; f++)
                        track[c][t][f] = ReadI32(image, ptr + 4 * f);
                }
                blockBase += GameplayConstants.TrackClassStride;
            }

            var power = new int[GameplayConstants.TrackCount];
            for (int t = 0; t < GameplayConstants.TrackCount; t++)
                power[t] = ReadI32(image, GameplayConstants.TrackPowerOffsetBase + 4 * (t + 1));

            var rank = new int[GameplayConstants.RankPowerBonusCount];
            for (int r = 0; r < rank.Length; r++)
                rank[r] = ReadI32(image, GameplayConstants.RankPowerBonusBase + 4 * r);

            var menu = new int[GameplayConstants.TrackMenuRows];
            for (int r = 0; r < menu.Length; r++)
                menu[r] = image[GameplayConstants.TrackMenuMapBase + r + 1];

            return new GameplayData(vehicle, track, power, rank, menu);
        }

        static int ReadI32(byte[] b, int o)
        {
            if (o < 0 || o + 4 > b.Length)
                throw new InvalidOperationException("read past the end of the image at 0x" + o.ToString("x"));
            return b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24);
        }
    }
}
