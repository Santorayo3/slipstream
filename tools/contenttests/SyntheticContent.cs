using System;
using System.Collections.Generic;
using System.Text;

namespace ContentTests
{
    /// <summary>
    /// Builds archives, track entries and ISO images for the rejection cases.  The writer is written
    /// from the format docs independently of the reader, so a reader that agrees with it is checking
    /// the documented layout and not itself.
    /// </summary>
    internal static class SyntheticContent
    {
        internal struct Entry
        {
            public string Name;
            public string Extension;
            public byte[] Data;
            public uint Type;

            public Entry(string name, string extension, byte[] data, uint type = 2)
            {
                Name = name;
                Extension = extension;
                Data = data;
                Type = type;
            }
        }

        public static readonly byte[] Key = Encoding.ASCII.GetBytes("SOFTWAREREFINERY");

        public static byte[] Archive(params Entry[] entries)
        {
            var payload = new List<byte>();
            var directory = new List<byte>();
            AddU32(directory, 0x80000000u | (uint)entries.Length);
            foreach (var entry in entries)
            {
                var record = new byte[0x1C];
                PutU32(record, 0x00, entry.Type);
                var name = Encoding.ASCII.GetBytes(entry.Name.PadRight(8).Substring(0, 8));
                var extension = Encoding.ASCII.GetBytes(entry.Extension.PadRight(4).Substring(0, 4));
                Array.Copy(name, 0, record, 0x04, 8);
                Array.Copy(extension, 0, record, 0x0C, 4);
                for (int i = 0; i < 16; i++) record[0x04 + i] ^= Key[i];
                PutU32(record, 0x14, (uint)payload.Count);
                PutU32(record, 0x18, (uint)entry.Data.Length);
                directory.AddRange(record);
                payload.AddRange(entry.Data);
            }

            var bytes = new byte[payload.Count + directory.Count + 4];
            payload.CopyTo(bytes, 0);
            directory.CopyTo(bytes, payload.Count);
            PutU32(bytes, bytes.Length - 4, (uint)payload.Count);
            return bytes;
        }

        public static int DirectoryOffset(byte[] archive) => (int)BitConverter.ToUInt32(archive, archive.Length - 4);

        public static int EntryOffset(byte[] archive, int index) => DirectoryOffset(archive) + 4 + index * 0x1C;

        public static void SetU32(byte[] bytes, int offset, uint value) => PutU32(bytes, offset, value);

        /// <summary>Sets one decrypted byte of an entry's name/extension field (the archive is encrypted).</summary>
        public static void CorruptNameByte(byte[] archive, int entryIndex, int nameByte, byte value)
        {
            archive[EntryOffset(archive, entryIndex) + 0x04 + nameByte] = (byte)(value ^ Key[nameByte]);
        }

        /// <summary>A minimal valid .TRD: the header, one slot with a single neighbour and the pool end.</summary>
        public static byte[] Trd(params int[] slotOffsets)
        {
            if (slotOffsets.Length == 0) slotOffsets = new[] { 0x12 };
            int length = 0x12 + slotOffsets.Length * 0x22;
            var bytes = new byte[length];
            PutU16(bytes, 0x00, (ushort)length);
            PutU16(bytes, 0x02, 0x000A);
            PutU16(bytes, 0x04, (ushort)slotOffsets[0]);
            PutU16(bytes, 0x06, (ushort)slotOffsets[slotOffsets.Length - 1]);
            PutU16(bytes, 0x08, (ushort)length);
            for (int i = 0; i < slotOffsets.Length; i++)
            {
                int at = slotOffsets[i];
                PutU16(bytes, at + 0x00, 1);
                PutU16(bytes, at + 0x02, 0x20);
                PutU16(bytes, at + 0x04, i + 1 < slotOffsets.Length ? (ushort)slotOffsets[i + 1] : (ushort)0);
                PutI32(bytes, at + 0x12, i * 65536 * 4);
                PutI32(bytes, at + 0x16, 0);
                PutI32(bytes, at + 0x1A, 0);
            }
            return bytes;
        }

        public static byte[] Trc(int boxPoolEnd = 0x12)
        {
            var bytes = new byte[Math.Max(boxPoolEnd, 0x12)];
            PutU16(bytes, 0x00, (ushort)bytes.Length);
            PutU16(bytes, 0x06, 0x000A);
            PutU16(bytes, 0x08, (ushort)boxPoolEnd);
            return bytes;
        }

        /// <summary>An ISO 9660 image with one file in the root directory.</summary>
        public static byte[] Iso(string name, byte[] content)
        {
            const int sector = 2048;
            const int rootSector = 18;
            const int dataSector = 20;
            int dataSectors = Math.Max(1, (content.Length + sector - 1) / sector);
            var image = new byte[(dataSector + dataSectors) * sector];

            // primary volume descriptor at sector 16
            int pvd = 16 * sector;
            image[pvd] = 1;
            Encoding.ASCII.GetBytes("CD001").CopyTo(image, pvd + 1);
            image[pvd + 6] = 1;
            int rootRecord = pvd + 156;
            image[rootRecord] = 34;
            PutU32(image, rootRecord + 2, rootSector);
            PutU32(image, rootRecord + 10, sector);
            image[rootRecord + 25] = 0x02;
            image[rootRecord + 32] = 1;

            // the root directory's own "." and ".." records, then the file
            int at = rootSector * sector;
            at += WriteRecord(image, at, rootSector, sector, 0x00);
            at += WriteRecord(image, at, rootSector, sector, 0x01);
            string stored = name + ";1";
            WriteRecord(image, at, dataSector, content.Length, null, stored);

            Array.Copy(content, 0, image, dataSector * sector, content.Length);
            return image;
        }

        static int WriteRecord(byte[] image, int at, long extent, long length, int? selfOrParent, string name = null)
        {
            byte[] nameBytes;
            bool directory = selfOrParent != null;
            if (name == null) nameBytes = new byte[] { (byte)selfOrParent.Value };
            else nameBytes = Encoding.ASCII.GetBytes(name);
            int recordLength = 33 + nameBytes.Length;
            if ((recordLength & 1) != 0) recordLength++;
            image[at] = (byte)recordLength;
            PutU32(image, at + 2, (uint)extent);
            PutU32(image, at + 10, (uint)length);
            image[at + 25] = (byte)(directory ? 0x02 : 0x00);
            image[at + 32] = (byte)nameBytes.Length;
            Array.Copy(nameBytes, 0, image, at + 33, nameBytes.Length);
            return recordLength;
        }

        public static void PutU16(byte[] b, int o, ushort v)
        {
            b[o] = (byte)v;
            b[o + 1] = (byte)(v >> 8);
        }

        public static void PutU32(byte[] b, int o, uint v)
        {
            b[o] = (byte)v;
            b[o + 1] = (byte)(v >> 8);
            b[o + 2] = (byte)(v >> 16);
            b[o + 3] = (byte)(v >> 24);
        }

        public static void PutI32(byte[] b, int o, int v) => PutU32(b, o, (uint)v);

        static void AddU32(List<byte> list, uint v)
        {
            list.Add((byte)v);
            list.Add((byte)(v >> 8));
            list.Add((byte)(v >> 16));
            list.Add((byte)(v >> 24));
        }
    }
}
