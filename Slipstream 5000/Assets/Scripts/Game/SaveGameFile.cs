// The Saved Game file SLIPSTRM.SAV, transcribed from the original's save/load routines
// (docs/formats/save-game.md).
//
// Layout (little-endian, 8.3 name, in the folder beside the executable - the project folder in
// the Editor, where slipstream-config.json lives):
//
//   +0x00  u16 magic = 2
//   +0x02  u16 slotCount = 6
//   +0x04  6 x 0x24-byte slot entries:
//            +0x00 u16 payload offset (0 = unused)
//            +0x02 char[32] name, CP437, NUL-padded
//            +0x22 u16 checksum (16-bit byte sum of the payload; never verified on load)
//   payload blocks, appended at the old end of the file on every save (0x53c1e -> 0x1ecf8 /
//   0x1eeb5 / 0x1ed4c):
//            +0x00 u16 driver record count
//            +0x02 u16 round ([0x543fe])
//            count x 0x32-byte compact driver records
//
// 0x53d37 creates the 0xDC-byte template (magic, six zero slots) only when the file cannot be
// opened.  0x53e96 clears a slot's offset word but 0x53c1e immediately replaces the whole
// entry, so the old payload stays in the file and the new one is appended after it.  0x53c1c
// is `CLC; RET`, so a checksum mismatch is ignored - the port keeps that rule and validates
// only the bounds the original does not, so a corrupt or truncated file cannot escape the
// managed reader.
using System;
using System.IO;
using Slipstream.Content;
using Slipstream.Sim;
using UnityEngine;

namespace Slipstream.Game
{
    /// <summary>One driver record in the save's 0x32-byte compact form.</summary>
    public sealed class SaveGameRecord
    {
        /// <summary>Compact +0x00 (u16) -> driver record +0x00 low word.</summary>
        public int VehicleType;
        /// <summary>Compact +0x02 (u16) -> driver record +0x02.</summary>
        public int PlayerSlot;
        /// <summary>Compact +0x04 (u32) -> driver record +0x04.</summary>
        public int Cash;
        /// <summary>Compact +0x08 (u16) -> driver record +0x08.</summary>
        public int Points;
        /// <summary>Compact +0x0A (u16) -> driver record +0x0A (standing / field index).</summary>
        public int Standing;
        /// <summary>Compact +0x0C (u16) -> driver record +0x24 (grid rank).</summary>
        public int Grid;
        /// <summary>Compact +0x0E (u32) -> driver record +0x2A.</summary>
        public int EngineDamage;
        /// <summary>Compact +0x12 (u32) -> driver record +0x2E.</summary>
        public int ControlDamage;
        /// <summary>Compact +0x16 (u32) -> driver record +0x32 (left pod weapon id).</summary>
        public int LeftWeapon = -1;
        /// <summary>Compact +0x1A (u32) -> driver record +0x36 (right pod weapon id).</summary>
        public int RightWeapon = -1;
        /// <summary>Compact +0x1E (u32) -> driver record +0x3A (left rounds/level).</summary>
        public int LeftAmmo;
        /// <summary>Compact +0x22 (u32) -> driver record +0x3E (right rounds/level).</summary>
        public int RightAmmo;
        /// <summary>Compact +0x26 (u32) -> driver record +0x42 (turbo index).</summary>
        public int Turbo = -1;
        /// <summary>Compact +0x2A (u32) -> driver record +0x46 (systems mask).</summary>
        public int Systems;
        /// <summary>Compact +0x2E (u32) -> driver record +0x4A (AI class).</summary>
        public int AiClass;
    }

    /// <summary>One 0x24-byte slot entry of the SLIPSTRM.SAV header table.</summary>
    public sealed class SaveGameSlot
    {
        public int Index;
        /// <summary>+0x00: payload offset from the start of the file; 0 means unused.</summary>
        public int Offset;
        /// <summary>+0x02: the name, CP437 up to the first NUL.</summary>
        public string Name = "";
        /// <summary>+0x22: the stored checksum (ignored by the original's loader).</summary>
        public int Checksum;

        public bool Used => Offset != 0;
    }

    /// <summary>The payload block a slot points at: the record count, round and compact records.</summary>
    public sealed class SaveGamePayload
    {
        public const int HeaderBytes = 4;
        public const int RecordBytes = 0x32;
        public const int MaxRecords = ChampionshipSeries.FieldSize;

        /// <summary>Payload +0x02: the Championship round [0x543FE] as the original's u16.</summary>
        public int Round;

        /// <summary>The driver records; their count is payload +0x00 (normally 10).</summary>
        public SaveGameRecord[] Records = new SaveGameRecord[0];

        public int Count => Records != null ? Records.Length : 0;

        /// <summary>The payload bytes and their 16-bit byte-sum checksum (0x53da9).</summary>
        public byte[] Serialize(out int checksum)
        {
            int count = Count;
            if (count < 0 || count > MaxRecords)
                throw new InvalidOperationException("a save payload carries 0.." + MaxRecords +
                                                    " driver records, not " + count);

            var bytes = new byte[HeaderBytes + count * RecordBytes];
            WriteU16(bytes, 0, (ushort)count);
            WriteU16(bytes, 2, (ushort)Round);
            for (int r = 0; r < count; r++)
            {
                var record = Records[r] ?? new SaveGameRecord();
                int o = HeaderBytes + r * RecordBytes;
                WriteU16(bytes, o + 0x00, (ushort)record.VehicleType);
                WriteU16(bytes, o + 0x02, (ushort)record.PlayerSlot);
                WriteU32(bytes, o + 0x04, (uint)record.Cash);
                WriteU16(bytes, o + 0x08, (ushort)record.Points);
                WriteU16(bytes, o + 0x0A, (ushort)record.Standing);
                WriteU16(bytes, o + 0x0C, (ushort)record.Grid);
                WriteU32(bytes, o + 0x0E, (uint)record.EngineDamage);
                WriteU32(bytes, o + 0x12, (uint)record.ControlDamage);
                WriteU32(bytes, o + 0x16, (uint)record.LeftWeapon);
                WriteU32(bytes, o + 0x1A, (uint)record.RightWeapon);
                WriteU32(bytes, o + 0x1E, (uint)record.LeftAmmo);
                WriteU32(bytes, o + 0x22, (uint)record.RightAmmo);
                WriteU32(bytes, o + 0x26, (uint)record.Turbo);
                WriteU32(bytes, o + 0x2A, (uint)record.Systems);
                WriteU32(bytes, o + 0x2E, (uint)record.AiClass);
            }

            checksum = Checksum(bytes, 0, bytes.Length);
            return bytes;
        }

        /// <summary>Parses a payload that begins at <paramref name="offset"/> in <paramref name="bytes"/>.</summary>
        public static bool TryParse(byte[] bytes, int offset, out SaveGamePayload payload, out string problem)
        {
            payload = null;
            problem = null;
            if (bytes == null)
            {
                problem = "no payload bytes";
                return false;
            }
            if (offset < 0 || offset + HeaderBytes > bytes.Length)
            {
                problem = "the payload header is past the end of the file";
                return false;
            }

            int count = U16(bytes, offset);
            if (count > MaxRecords)
            {
                problem = "the payload claims " + count + " driver records (maximum " + MaxRecords + ")";
                return false;
            }

            long needed = HeaderBytes + (long)count * RecordBytes;
            if (offset + needed > bytes.Length)
            {
                problem = "the " + count + "-record payload needs " + needed + " bytes; " +
                          (bytes.Length - offset) + " remain";
                return false;
            }

            var records = new SaveGameRecord[count];
            for (int r = 0; r < count; r++)
            {
                int o = offset + HeaderBytes + r * RecordBytes;
                records[r] = new SaveGameRecord
                {
                    VehicleType = U16(bytes, o + 0x00),
                    PlayerSlot = U16(bytes, o + 0x02),
                    Cash = (int)U32(bytes, o + 0x04),
                    Points = U16(bytes, o + 0x08),
                    Standing = U16(bytes, o + 0x0A),
                    Grid = U16(bytes, o + 0x0C),
                    EngineDamage = (int)U32(bytes, o + 0x0E),
                    ControlDamage = (int)U32(bytes, o + 0x12),
                    LeftWeapon = (int)U32(bytes, o + 0x16),
                    RightWeapon = (int)U32(bytes, o + 0x1A),
                    LeftAmmo = (int)U32(bytes, o + 0x1E),
                    RightAmmo = (int)U32(bytes, o + 0x22),
                    Turbo = (int)U32(bytes, o + 0x26),
                    Systems = (int)U32(bytes, o + 0x2A),
                    AiClass = (int)U32(bytes, o + 0x2E),
                };
            }

            payload = new SaveGamePayload
            {
                Round = U16(bytes, offset + 2),
                Records = records,
            };
            return true;
        }

        public static int Checksum(byte[] bytes, int offset, int count)
        {
            int sum = 0;
            for (int i = 0; i < count; i++)
                sum = (sum + bytes[offset + i]) & 0xFFFF;
            return sum;
        }

        static ushort U16(byte[] b, int o) => (ushort)(b[o] | (b[o + 1] << 8));
        static uint U32(byte[] b, int o) => (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
        static void WriteU16(byte[] b, int o, ushort v)
        {
            b[o] = (byte)v;
            b[o + 1] = (byte)(v >> 8);
        }
        static void WriteU32(byte[] b, int o, uint v)
        {
            b[o] = (byte)v;
            b[o + 1] = (byte)(v >> 8);
            b[o + 2] = (byte)(v >> 16);
            b[o + 3] = (byte)(v >> 24);
        }
    }

    /// <summary>The parsed contents of SLIPSTRM.SAV.</summary>
    public sealed class SaveGameFile
    {
        public const string FileName = "SLIPSTRM.SAV";
        public const int Magic = 2;
        public const int SlotCount = 6;
        public const int HeaderBytes = 4;
        public const int SlotBytes = 0x24;
        public const int SlotTableBytes = SlotCount * SlotBytes;
        public const int TemplateBytes = HeaderBytes + SlotTableBytes; // 0xDC = 220
        public const int NameBytes = 0x20;
        public const int MaxNameLength = 31;
        public const string UnusedSlotText = "[Unused Slot]";

        /// <summary>Test aid: when set, every default-path read/write goes here.</summary>
        public static string PathOverride { get; set; }

        /// <summary>Beside slipstream-config.json (the project folder in the Editor).</summary>
        public static string DefaultPath
        {
            get
            {
                if (!string.IsNullOrEmpty(PathOverride)) return PathOverride;
                string config = ConfigurationSettings.DefaultPath;
                string folder = null;
                try { folder = Path.GetDirectoryName(config); }
                catch (ArgumentException) { folder = null; }
                return string.IsNullOrEmpty(folder) ? FileName : Path.Combine(folder, FileName);
            }
        }

        public bool Exists { get; private set; }
        /// <summary>Magic == 2, slotCount == 6 and the whole 0xDC-byte template present.</summary>
        public bool Valid { get; private set; }
        /// <summary>The header's slot count word (0 when the file is absent or too short).</summary>
        public int HeaderCount { get; private set; }
        public byte[] Raw { get; private set; }
        public SaveGameSlot[] Slots { get; private set; } = NewSlots();

        static SaveGameSlot[] NewSlots()
        {
            var slots = new SaveGameSlot[SlotCount];
            for (int i = 0; i < SlotCount; i++) slots[i] = new SaveGameSlot { Index = i };
            return slots;
        }

        /// <summary>The template 0x53d37 writes: 02 00 06 00 then six 0x24-byte zero slots.</summary>
        public static byte[] CreateTemplate()
        {
            var bytes = new byte[TemplateBytes];
            bytes[0] = (byte)Magic;
            bytes[1] = (byte)(Magic >> 8);
            bytes[2] = (byte)SlotCount;
            bytes[3] = (byte)(SlotCount >> 8);
            return bytes;
        }

        /// <summary>Loads the file at <paramref name="path"/> (or <see cref="DefaultPath"/>).</summary>
        public static SaveGameFile Load(string path = null)
        {
            string file = string.IsNullOrEmpty(path) ? DefaultPath : path;
            byte[] bytes = null;
            bool exists = false;
            try
            {
                if (File.Exists(file))
                {
                    exists = true;
                    bytes = File.ReadAllBytes(file);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException ||
                                      e is ArgumentException || e is NotSupportedException)
            {
                Debug.LogWarning("SaveGameFile: could not read " + file + ": " + e.Message);
                bytes = null;
            }

            return Parse(bytes, exists);
        }

        /// <summary>Parses the file bytes (for tests and the reader).</summary>
        public static SaveGameFile Parse(byte[] bytes, bool exists = true)
        {
            var file = new SaveGameFile { Exists = exists && bytes != null, Raw = bytes };
            if (bytes == null || bytes.Length < HeaderBytes) return file;

            file.HeaderCount = U16(bytes, 2);
            if (U16(bytes, 0) != Magic) return file;
            if (file.HeaderCount != SlotCount) return file;
            if (bytes.Length < TemplateBytes) return file;

            file.Valid = true;
            for (int i = 0; i < SlotCount; i++)
            {
                int e = HeaderBytes + i * SlotBytes;
                file.Slots[i].Offset = U16(bytes, e);
                file.Slots[i].Name = DecodeName(bytes, e + 2, NameBytes);
                file.Slots[i].Checksum = U16(bytes, e + 0x22);
            }
            return file;
        }

        /// <summary>The slot's player-visible name: "[Unused Slot]" when its offset word is 0.</summary>
        public static string SlotDisplayName(SaveGameSlot slot) =>
            slot == null || slot.Offset == 0 ? UnusedSlotText : slot.Name ?? "";

        /// <summary>The six names the original's 0x53efb writes into its name buffer.</summary>
        public string[] DisplayNames()
        {
            var names = new string[SlotCount];
            for (int i = 0; i < SlotCount; i++) names[i] = SlotDisplayName(Slots[i]);
            return names;
        }

        /// <summary>Reads the payload a slot points at; false for an empty/corrupt/truncated slot.</summary>
        public bool TryReadPayload(int slot, out SaveGamePayload payload)
        {
            payload = null;
            if (!Valid || slot < 0 || slot >= SlotCount || Raw == null) return false;
            int offset = Slots[slot].Offset;
            if (offset == 0 || offset >= Raw.Length) return false;
            return SaveGamePayload.TryParse(Raw, offset, out payload, out _);
        }

        /// <summary>True when the slot's stored checksum matches its payload (not a load rule).</summary>
        public bool SlotChecksumMatches(int slot)
        {
            if (!Valid || slot < 0 || slot >= SlotCount || !TryReadPayload(slot, out var payload)) return false;
            int offset = Slots[slot].Offset;
            int count = SaveGamePayload.HeaderBytes + payload.Count * SaveGamePayload.RecordBytes;
            return SaveGamePayload.Checksum(Raw, offset, count) == (Slots[slot].Checksum & 0xFFFF);
        }

        /// <summary>The CP437 name bytes of a slot entry, up to the first NUL.</summary>
        public static string DecodeName(byte[] bytes, int offset, int count)
        {
            if (bytes == null || offset < 0 || count <= 0 || offset >= bytes.Length) return "";
            int length = 0;
            while (length < count && offset + length < bytes.Length && bytes[offset + length] != 0) length++;
            return Cp437.Decode(bytes, offset, length);
        }

        static void WriteName(byte[] bytes, int offset, string name)
        {
            for (int i = 0; i < NameBytes; i++) bytes[offset + i] = 0;
            if (string.IsNullOrEmpty(name)) return;
            int n = 0;
            for (int i = 0; i < name.Length && n < MaxNameLength; i++)
            {
                char c = name[i];
                if (c == '\0') break;
                bytes[offset + n++] = Cp437.TryEncode(c, out byte code) ? code : (byte)'?';
            }
        }

        /// <summary>
        /// 0x53c1e: ensure the template exists, append the serialized driver payload at the old
        /// end of the file and rewrite the whole file with the slot entry naming that offset,
        /// its checksum and the 32-byte CP437 name.  Existing payload blocks are kept.
        /// </summary>
        public static bool TrySaveSlot(int slot, string name, SaveGamePayload payload, out string problem,
                                       string path = null)
        {
            problem = null;
            if (slot < 0 || slot >= SlotCount)
            {
                problem = "slot " + slot + " is outside 0.." + (SlotCount - 1);
                return false;
            }
            if (payload == null)
            {
                problem = "no payload";
                return false;
            }
            if (payload.Count > SaveGamePayload.MaxRecords)
            {
                problem = "the payload has " + payload.Count + " records (maximum " +
                          SaveGamePayload.MaxRecords + ")";
                return false;
            }

            string file = string.IsNullOrEmpty(path) ? DefaultPath : path;
            byte[] current = null;
            try
            {
                if (File.Exists(file)) current = File.ReadAllBytes(file);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException ||
                                      e is ArgumentException || e is NotSupportedException)
            {
                problem = "could not read " + file + ": " + e.Message;
                return false;
            }

            // 0x53d37 creates only when the file is missing.  For an unreadable/corrupt file the
            // original would write at an unchecked offset; the port starts a fresh template so
            // the write stays in bounds.
            bool validTemplate = current != null && current.Length >= TemplateBytes &&
                                 U16(current, 0) == Magic && U16(current, 2) == SlotCount;
            byte[] before = validTemplate ? current : CreateTemplate();

            byte[] payloadBytes = payload.Serialize(out int checksum);
            int payloadOffset = before.Length;
            if (payloadOffset > 0xFFFF)
            {
                problem = "the save file is too large for a 16-bit payload offset";
                return false;
            }

            var bytes = new byte[payloadOffset + payloadBytes.Length];
            Array.Copy(before, 0, bytes, 0, before.Length);
            Array.Copy(payloadBytes, 0, bytes, payloadOffset, payloadBytes.Length);

            int entry = HeaderBytes + slot * SlotBytes;
            WriteU16(bytes, entry, (ushort)payloadOffset);
            WriteName(bytes, entry + 2, name);
            WriteU16(bytes, entry + 0x22, (ushort)checksum);

            try
            {
                File.WriteAllBytes(file, bytes);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException ||
                                      e is ArgumentException || e is NotSupportedException)
            {
                problem = "could not write " + file + ": " + e.Message;
                return false;
            }
            return true;
        }

        static ushort U16(byte[] b, int o) => (ushort)(b[o] | (b[o + 1] << 8));
        static void WriteU16(byte[] b, int o, ushort v)
        {
            b[o] = (byte)v;
            b[o + 1] = (byte)(v >> 8);
        }
    }

    /// <summary>Maps the Championship series to and from the save's compact records.</summary>
    public static class SaveGameBridge
    {
        /// <summary>FUN_00053da9's payload from the series' carried records.</summary>
        public static SaveGamePayload ToPayload(ChampionshipSeries series)
        {
            if (series == null) throw new ArgumentNullException(nameof(series));
            int count = Math.Min(Math.Max(series.DriverCount, 0),
                                 series.Entries != null ? series.Entries.Length : 0);
            var records = new SaveGameRecord[count];
            for (int r = 0; r < count; r++)
            {
                var e = series.Entries[r] ?? new ChampionshipSeries.Entry();
                records[r] = new SaveGameRecord
                {
                    VehicleType = e.VehicleType,
                    PlayerSlot = e.PlayerSlot,
                    Cash = e.Cash,
                    Points = e.Points,
                    Standing = e.Standing,
                    Grid = e.Grid,
                    EngineDamage = e.EngineDamage,
                    ControlDamage = e.ControlDamage,
                    LeftWeapon = e.LeftWeapon,
                    RightWeapon = e.RightWeapon,
                    LeftAmmo = e.LeftAmmo,
                    RightAmmo = e.RightAmmo,
                    Turbo = e.Turbo,
                    Systems = e.Systems,
                    AiClass = e.AiClass,
                };
            }
            return new SaveGamePayload { Round = series.Round & 0xFFFF, Records = records };
        }

        /// <summary>
        /// Restores the series a loaded payload carries: its round, ten records and the player's
        /// craft/loadout (read from the record whose +0x02 is 0, as 0x5596e does).
        /// </summary>
        public static ChampionshipSeries FromPayload(SaveGamePayload payload,
                                                      int difficulty = ChampionshipSeries.DefaultDifficulty)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            var series = ChampionshipSeries.NewGame(0, difficulty);
            series.Round = payload.Round & 0xFFFF;
            int count = Math.Min(Math.Max(payload.Count, 0), ChampionshipSeries.FieldSize);
            series.DriverCount = count;
            series.RosterKnown = count == ChampionshipSeries.FieldSize;

            int player = -1;
            for (int r = 0; r < ChampionshipSeries.FieldSize; r++)
            {
                var e = series.Entries[r];
                if (r >= count)
                {
                    e.PlayerSlot = 2;
                    continue;
                }

                var rec = payload.Records[r] ?? new SaveGameRecord();
                e.VehicleType = rec.VehicleType;
                e.PlayerSlot = rec.PlayerSlot;
                e.Cash = rec.Cash;
                e.Points = rec.Points;
                e.Standing = rec.Standing;
                e.Grid = rec.Grid;
                e.EngineDamage = rec.EngineDamage;
                e.ControlDamage = rec.ControlDamage;
                e.LeftWeapon = rec.LeftWeapon;
                e.RightWeapon = rec.RightWeapon;
                e.LeftAmmo = rec.LeftAmmo;
                e.RightAmmo = rec.RightAmmo;
                e.Turbo = rec.Turbo;
                e.Systems = rec.Systems;
                e.AiClass = rec.AiClass;
                if (player < 0 && rec.PlayerSlot == 0) player = r;
            }

            if (player < 0)
            {
                series.PlayerVehicle = 0;
                series.Loadout = RaceLoadout.None;
                return series;
            }

            var p = series.Entries[player];
            series.PlayerVehicle = p.VehicleType;
            series.Loadout = new RaceLoadout(p.LeftWeapon, p.LeftAmmo, p.RightWeapon, p.RightAmmo,
                                             p.Turbo, p.Systems, p.Cash);
            return series;
        }
    }
}
