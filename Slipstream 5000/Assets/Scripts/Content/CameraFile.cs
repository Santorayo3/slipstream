// The .CAM: the track's camera stations.  See docs/formats/cam.md.
//
// 720 bytes on every track = 60 records of 12 bytes, three i32 in 16.16 (x, y, z).  FUN_00043b4a
// copies the entry to 0x42E1C with a fixed `MOVSB.REP` of exactly 0x2D0 bytes, and FUN_00044ccc then
// walks all 60 records, skips the ones whose first dword is -1, and keeps the station nearest to the
// object it wants to show; the camera is placed there and turned towards that object.
using System;
using System.Collections.Generic;

namespace Slipstream.Content
{
    /// <summary>One camera station: either a 16.16 position or an empty slot.</summary>
    public readonly struct CameraStation
    {
        public CameraStation(int index, int offset, int rawX, int rawY, int rawZ)
        {
            Index = index;
            Offset = offset;
            RawX = rawX;
            RawY = rawY;
            RawZ = rawZ;
        }

        /// <summary>0..59 - the record number the game's walk uses.</summary>
        public int Index { get; }
        /// <summary>The record's offset in the entry.</summary>
        public int Offset { get; }
        public int RawX { get; }
        public int RawY { get; }
        public int RawZ { get; }

        /// <summary>True when the first dword is -1: the game skips the record.</summary>
        public bool IsEmpty => RawX == -1;

        public float X => RawX / 65536f;
        public float Y => RawY / 65536f;
        public float Z => RawZ / 65536f;

        public override string ToString() =>
            IsEmpty ? "#" + Index + " empty" : "#" + Index + " (" + X.ToString("F2") + ", " +
            Y.ToString("F2") + ", " + Z.ToString("F2") + ")";
    }

    /// <summary>The .CAM entry: a fixed array of camera stations.</summary>
    public sealed class CameraFile
    {
        public const int StationBytes = 12;
        public const int StationCount = 60;
        /// <summary>720 - what FUN_00043b4a copies, and the size of every shipped entry.</summary>
        public const int Bytes = StationCount * StationBytes;

        CameraFile(int size, IReadOnlyList<CameraStation> stations)
        {
            Size = size;
            Stations = stations;
        }

        public int Size { get; }
        public IReadOnlyList<CameraStation> Stations { get; }

        /// <summary>The stations that hold a position (the -1 records are empty slots).</summary>
        public int PlacedCount
        {
            get
            {
                int count = 0;
                foreach (var station in Stations) if (!station.IsEmpty) count++;
                return count;
            }
        }

        /// <summary>
        /// Parses a .CAM entry.  The length is fixed: the game copies exactly 720 bytes and then walks
        /// 60 records, so anything else cannot be one of these files.
        /// </summary>
        public static ContentResult<CameraFile> Parse(byte[] bytes, string label = "track cameras")
        {
            if (bytes == null)
                return ContentResult<CameraFile>.Fail(ContentError.TooShort, "no bytes", label);
            if (bytes.Length != Bytes)
                return ContentResult<CameraFile>.Fail(ContentError.SizeMismatch,
                    "a .CAM is " + Bytes + " bytes (60 records of 12); this entry is " + bytes.Length, label);

            var stations = new CameraStation[StationCount];
            for (int i = 0; i < StationCount; i++)
            {
                int at = i * StationBytes;
                stations[i] = new CameraStation(i, at, I32(bytes, at), I32(bytes, at + 4), I32(bytes, at + 8));
            }
            return ContentResult<CameraFile>.Success(new CameraFile(bytes.Length, stations));
        }

        /// <summary>
        /// The station FUN_00044ccc would pick for a position: the placed record with the smallest
        /// squared 16.16 distance, ties going to the lower index (the game keeps the first minimum).
        /// </summary>
        public CameraStation Nearest(int worldX, int worldY, int worldZ)
        {
            long best = long.MaxValue;
            CameraStation pick = default(CameraStation);
            bool any = false;
            foreach (var station in Stations)
            {
                if (station.IsEmpty) continue;
                long dx = (long)worldX - station.RawX;
                long dy = (long)worldY - station.RawY;
                long dz = (long)worldZ - station.RawZ;
                long distance = dx * dx + dy * dy + dz * dz;
                if (!any || distance < best)
                {
                    best = distance;
                    pick = station;
                    any = true;
                }
            }
            if (!any) throw new InvalidOperationException("the entry has no placed camera station");
            return pick;
        }

        static int I32(byte[] b, int o) => b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24);
    }
}
