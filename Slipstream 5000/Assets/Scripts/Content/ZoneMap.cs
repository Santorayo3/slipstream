// `.ZON` — the screen's clickable-zone map, as FUN_0005B801 walks it.
//
// The vehicle screen does not hit-test rectangles: CH_TEAMZ.ZON says, for every one of the 200
// screen rows, which zone the cursor is in at each x.  Measured from FUN_0005B801:
//
//   u16 rowCount                     ; 200
//   u16 offset[rowCount]             ; absolute offsets into the entry
//   row: u8 defaultZone
//        { u16 x; u8 zone } *         ; ascending x, each entry takes effect from x
//        u16 0xFFFF                   ; end of the row
//
// and the lookup is: start with the row's default, then for each entry stop when the cursor is left
// of its x, else take its zone - so a row is a run-length map across x.  The caller subtracts the
// screen's origin (the vehicle list's (41,54) or the panel's (27,10)) before asking.
using System;
using System.Text;

namespace Slipstream.Content
{
    /// <summary>A decoded `.ZON` zone map.</summary>
    public sealed class ZoneMap
    {
        public const int HeaderBytes = 2;

        readonly ushort[] _rows;
        readonly byte[] _data;

        ZoneMap(byte[] data, ushort[] rows)
        {
            _data = data;
            _rows = rows;
        }

        /// <summary>How many screen rows the map covers (200 for CH_TEAMZ.ZON).</summary>
        public int RowCount => _rows.Length;

        /// <summary>The zone at (x, y), or 0 when the row is outside the map.</summary>
        public int ZoneAt(int x, int y)
        {
            if (y < 0 || y >= _rows.Length) return 0;

            int at = _rows[y];
            if (at < 0 || at >= _data.Length) return 0;

            int zone = _data[at];
            at++;
            while (at + 2 < _data.Length)
            {
                int edge = _data[at] | (_data[at + 1] << 8);
                if (edge == 0xFFFF) break;
                if (x < edge) break;
                zone = _data[at + 2];
                at += 3;
            }
            return zone;
        }

        public static ContentResult<ZoneMap> Parse(byte[] bytes, string label = "zone map")
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            if (bytes.Length < HeaderBytes)
                return ContentResult<ZoneMap>.Fail(ContentError.TooShort,
                    "a zone map starts with its row count; the entry is " + bytes.Length + " bytes", label);

            int rows = bytes[0] | (bytes[1] << 8);
            if (rows <= 0 || HeaderBytes + rows * 2 > bytes.Length)
                return ContentResult<ZoneMap>.Fail(ContentError.BadHeader,
                    "the row count " + rows + " does not fit the entry", label);

            var offsets = new ushort[rows];
            for (int i = 0; i < rows; i++)
            {
                int at = HeaderBytes + i * 2;
                int offset = bytes[at] | (bytes[at + 1] << 8);
                if (offset < HeaderBytes + rows * 2 || offset >= bytes.Length)
                    return ContentResult<ZoneMap>.Fail(ContentError.EntryOutsideData,
                        "row " + i + " points at " + offset + ", outside the row block", label);
                offsets[i] = (ushort)offset;
            }

            // every row has to reach its terminator inside the entry
            for (int i = 0; i < rows; i++)
            {
                int at = offsets[i] + 1;
                while (true)
                {
                    if (at + 2 > bytes.Length)
                        return ContentResult<ZoneMap>.Fail(ContentError.SizeMismatch,
                            "row " + i + " runs past the end of the entry", label);
                    int edge = bytes[at] | (bytes[at + 1] << 8);
                    if (edge == 0xFFFF) break;
                    at += 3;
                }
            }

            return ContentResult<ZoneMap>.Success(new ZoneMap(bytes, offsets));
        }

        public override string ToString() => new StringBuilder("zone map, ").Append(_rows.Length)
            .Append(" rows, ").Append(_data.Length).Append(" bytes").ToString();
    }
}
