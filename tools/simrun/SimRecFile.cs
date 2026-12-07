using System;
using System.Collections.Generic;
using System.IO;
using Slipstream.Sim;

namespace SimRun
{
    /// <summary>
    /// Just enough of the .simrec reader to compare the time base: the header, the field table (for
    /// the offsets) and the fields this tool checks.  The full differ is `build32\simdiff.exe`.
    /// </summary>
    internal sealed class SimRecFile
    {
        static readonly byte[] Magic = { (byte)'S', (byte)'L', (byte)'I', (byte)'P', (byte)'S', (byte)'I', (byte)'M', 0 };

        readonly Dictionary<string, uint> _offsets = new Dictionary<string, uint>(StringComparer.Ordinal);

        public uint Version { get; private set; }
        public int RecordSize { get; private set; }
        public int RecordCount { get; private set; }
        byte[] _records = Array.Empty<byte>();
        int _dataStart;

        public static SimRecFile Load(string path)
        {
            var file = new SimRecFile();
            file.Parse(File.ReadAllBytes(path));
            return file;
        }

        void Parse(byte[] b)
        {
            if (b.Length < 24) throw new InvalidDataException("simrec is " + b.Length + " bytes, the header alone is 24");
            for (int i = 0; i < Magic.Length; i++)
                if (b[i] != Magic[i]) throw new InvalidDataException("not a state stream: magic mismatch");

            Version = BitConverter.ToUInt32(b, 0x08);
            RecordSize = (int)BitConverter.ToUInt32(b, 0x0C);
            int fieldCount = (int)BitConverter.ToUInt32(b, 0x10);
            if (RecordSize <= 0) throw new InvalidDataException("the stream declares a record size of " + RecordSize);

            int p = 24;
            for (int i = 0; i < fieldCount; i++)
            {
                if (p + 12 > b.Length) throw new InvalidDataException("the field table runs past the end of the file");
                uint offset = BitConverter.ToUInt32(b, p + 4);
                int nameLength = BitConverter.ToUInt16(b, p + 8);
                string name = System.Text.Encoding.ASCII.GetString(b, p + 12, nameLength);
                _offsets[name] = offset;
                p += 12 + nameLength;
                p += (4 - (p & 3)) & 3;
            }

            _dataStart = p;
            RecordCount = (b.Length - p) / RecordSize;
            _records = b;
        }

        public uint OffsetOf(string field)
        {
            if (!_offsets.TryGetValue(field, out uint o))
                throw new InvalidDataException("the stream has no field named \"" + field + "\"");
            return o;
        }

        int At(int index) => _dataStart + index * RecordSize;

        public ulong GameClock(int index) => BitConverter.ToUInt64(_records, At(index) + (int)OffsetOf("game_clock"));
        public uint FrameDelta(int index) => BitConverter.ToUInt32(_records, At(index) + (int)OffsetOf("frame_delta"));
        public uint DeltaScale(int index) => BitConverter.ToUInt32(_records, At(index) + (int)OffsetOf("delta_scale"));
        public uint InverseDelta(int index) => BitConverter.ToUInt32(_records, At(index) + (int)OffsetOf("inverse_delta"));

        /// <summary>The record's step index, so a stream that starts later can still be compared.</summary>
        public uint Step(int index) => BitConverter.ToUInt32(_records, At(index) + (int)OffsetOf("step"));
    }
}
