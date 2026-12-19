// The race's two record arrays as *live* state (docs/formats/records.md), kept in the game's own
// byte layout rather than in a parallel C# struct.
//
// That is not a style choice: the simulation-state contract (docs/sim-contract.md) carries the
// driver and entity records byte for byte, so the bytes the rules read are the bytes the parity
// stream compares.  A field added to the layout is therefore already in the snapshot.
//
//   driver records: [0x592D0] = 0x54444 - a u16 count, then 0x4E-byte records from 0x54446
//   entity list   : [0x26628] = 0x8C32F0 - a head record, then 0xAE-byte records; a handle is a
//                   record's byte offset (0xAE = entity 1) and the list is circular
//
// Only fields the project has measured are exposed (docs/formats/records.md); everything else stays
// bytes.  The offsets are relative to the start of a record.
using System;

namespace Slipstream.Sim
{
    /// <summary>The ten driver records, in the game's 0x4E-byte layout.</summary>
    public sealed class DriverRecordTable
    {
        public const int MaxRecords = 10;
        public const int Stride = 0x4E;
        public const int Bytes = MaxRecords * Stride;      // 780, exactly the contract's array

        readonly byte[] _records = new byte[Bytes];

        /// <summary>The record count word at 0x54444 (1 in Practice, 10 in a full field).</summary>
        public ushort Count { get; set; }

        /// <summary>The raw array as the snapshot carries it (from 0x54446, 780 bytes).</summary>
        public byte[] Raw => _records;

        public int OffsetOf(int record)
        {
            if (record < 0 || record >= MaxRecords) throw new ArgumentOutOfRangeException(nameof(record));
            return record * Stride;
        }

        // --- the measured fields -------------------------------------------------------------------

        /// <summary>+0x00: the vehicle type in the low word (7 for the player's car), flags above.</summary>
        public uint Flags(int r) => U32(r, 0x00);
        public int VehicleType(int r) => (ushort)(Flags(r) & 0xFFFF);

        /// <summary>+0x02: the player slot - 0 player 1, 1 player 2, 2 an AI driver (0x584DE..0x58540,
        /// 0x58580; the loader at 0x588BC compares it with 0/1 to find the two players' records).</summary>
        public ushort PlayerSlot(int r) => U16(r, 0x02);

        /// <summary>The record of the human player <paramref name="player"/> (1 or 2), or -1.</summary>
        public int FindPlayerRecord(int player)
        {
            int count = System.Math.Min((int)Count, MaxRecords);
            for (int r = 0; r < count; r++)
                if (PlayerSlot(r) == player - 1) return r;
            return -1;
        }

        /// <summary>+0x04: cash, 750 in the shipped profile.</summary>
        public uint Cash(int r) => U32(r, 0x04);

        /// <summary>+0x08: the Championship points carried between races (0 to start with).</summary>
        public ushort Points(int r) => U16(r, 0x08);

        /// <summary>+0x0A: index in the field, 1-based (the player is 1 in Practice, 10 of 10).</summary>
        public ushort FieldIndex(int r) => U16(r, 0x0A);

        /// <summary>
        /// +0x0A after the Championship points step (FUN_000561cf): the 1-based position in
        /// the standings, which is also what the games' screens walk in order.
        /// </summary>
        public ushort Standing(int r) => FieldIndex(r);

        /// <summary>+0x4A: the AI aggression class (0..3; 3 on the two player records).</summary>
        public uint AiClass(int r) => U32(r, 0x4A);

        /// <summary>+0x42: the fitted turbo index, 0..4 or -1 for none.</summary>
        public int TurboIndex(int r) => I32(r, 0x42);

        /// <summary>+0x46: the systems mask (bit 0 Charger, bit 1 Targetter, bit 2 Loader).</summary>
        public uint SystemsMask(int r) => U32(r, 0x46);

        /// <summary>+0x0D: the finished byte, written by 0x5A676 and tested by 0x51549.</summary>
        public bool Finished(int r) => _records[OffsetOf(r) + 0x0D] != 0;

        /// <summary>+0x0E: lap time, ms.</summary>
        public ushort LapMs(int r) => U16(r, 0x0E);

        /// <summary>+0x12: total time, ms.</summary>
        public uint TotalMs(int r) => U32(r, 0x12);

        /// <summary>+0x16: best lap, ms.</summary>
        public ushort BestLapMs(int r) => U16(r, 0x16);

        /// <summary>+0x1A: the racer's entity handle (0xAE in Practice).</summary>
        public int EntityHandle(int r) => U16(r, 0x1A);

        /// <summary>+0x1C: progress along the course, from FUN_0003BD0D.</summary>
        public uint Progress(int r) => U32(r, 0x1C);

        /// <summary>+0x20: the lap counter, 0 -> 1 at the line.</summary>
        public ushort Lap(int r) => U16(r, 0x20);

        /// <summary>+0x22: the backwards-over-the-line flag (swallows a first -> last transition).</summary>
        public ushort Backwards(int r) => U16(r, 0x22);

        /// <summary>+0x24 and +0x26: the rank, carried twice by the game.</summary>
        public ushort Rank(int r) => U16(r, 0x24);
        public ushort Rank2(int r) => U16(r, 0x26);

        /// <summary>+0x28: the driver record's current track slot offset.</summary>
        public ushort Slot(int r) => U16(r, 0x28);

        /// <summary>+0x2A: engine damage, 16.16.</summary>
        public int EngineDamage(int r) => I32(r, 0x2A);

        /// <summary>+0x2E: control damage, 16.16.</summary>
        public int ControlDamage(int r) => I32(r, 0x2E);

        /// <summary>
        /// +0x32 / +0x36: the two weapon slots' **ids** as dwords (-1 = none) - the index into the
        /// 0x38-byte weapon table at 0x5D612 whose name FUN_0005C00F copies for the cockpit display
        /// (FUN_000521E4 reads them as dwords, `MOV EAX,dword [EBX+0x32]` / `[+0x36]`).  The four
        /// 0xFFFF words an earlier dump took for best-lap placeholders are the two ids followed by
        /// the two levels.
        /// </summary>
        public int WeaponId(int r, int slot) => I32(r, slot == 1 ? 0x32 : 0x36);

        /// <summary>+0x3A / +0x3E: the two weapon slots' levels, -1 when the slot is empty.</summary>
        public int WeaponLevel(int r, int slot) => I32(r, slot == 1 ? 0x3A : 0x3E);

        // --- the writes the rules make -------------------------------------------------------------

        public void SetFinished(int r, bool value) => _records[OffsetOf(r) + 0x0D] = value ? (byte)1 : (byte)0;
        public void SetLapMs(int r, ushort ms) => W16(r, 0x0E, ms);
        public void SetTotalMs(int r, uint ms) => W32(r, 0x12, ms);
        public void SetBestLapMs(int r, ushort ms) => W16(r, 0x16, ms);
        public void SetEntityHandle(int r, int handle) => W16(r, 0x1A, (ushort)handle);
        public void SetProgress(int r, uint progress) => W32(r, 0x1C, progress);
        public void SetLap(int r, ushort lap) => W16(r, 0x20, lap);
        public void SetBackwards(int r, ushort flag) => W16(r, 0x22, flag);
        public void SetRank(int r, ushort rank)
        {
            W16(r, 0x24, rank);
            W16(r, 0x26, rank);
        }

        public void SetSlot(int r, int slotOffset) => W16(r, 0x28, (ushort)slotOffset);
        public void SetEngineDamage(int r, int value) => W32(r, 0x2A, (uint)value);
        public void SetControlDamage(int r, int value) => W32(r, 0x2E, (uint)value);

        public void SetVehicleType(int r, int type) => W32(r, 0x00, (uint)type);
        public void SetCash(int r, uint cash) => W32(r, 0x04, cash);
        public void SetPoints(int r, ushort points) => W16(r, 0x08, points);
        public void SetFieldIndex(int r, ushort index) => W16(r, 0x0A, index);
        public void SetStanding(int r, ushort standing) => SetFieldIndex(r, standing);
        public void SetAiClass(int r, uint aiClass) => W32(r, 0x4A, aiClass);
        public void SetPlayerSlot(int r, ushort slot) => W16(r, 0x02, slot);
        public void SetWeaponId(int r, int slot, int id) => W32(r, slot == 1 ? 0x32 : 0x36, (uint)id);
        public void SetWeaponLevel(int r, int slot, int level) => W32(r, slot == 1 ? 0x3A : 0x3E, (uint)level);
        public void SetTurboIndex(int r, int value) => W32(r, 0x42, (uint)value);
        public void SetSystemsMask(int r, uint value) => W32(r, 0x46, value);

        /// <summary>
        /// The measured spawn dump's four 0xFFFF words at +0x32..+0x39: both weapon slots empty
        /// (id -1) and no upgrade level.  The cockpit then shows the slot's charge bar instead of a
        /// READY/LOADING line (docs/race-screen.md section 7).
        /// </summary>
        public void SetWeaponsAbsent(int r)
        {
            for (int i = 0; i < 4; i++) W16(r, 0x32 + 2 * i, 0xFFFF);
        }

        /// <summary>The whole array from bytes, e.g. one of the contract's 780-byte blocks.</summary>
        public void Load(byte[] block, int offset, ushort count)
        {
            if (block == null) throw new ArgumentNullException(nameof(block));
            if (offset < 0 || offset + Bytes > block.Length)
                throw new ArgumentOutOfRangeException(nameof(offset), "the block is " + block.Length + " bytes");
            Buffer.BlockCopy(block, offset, _records, 0, Bytes);
            Count = count;
        }

        ushort U16(int r, int off) => (ushort)(_records[OffsetOf(r) + off] | (_records[OffsetOf(r) + off + 1] << 8));
        uint U32(int r, int off) => (uint)(_records[OffsetOf(r) + off] | (_records[OffsetOf(r) + off + 1] << 8) |
                                           (_records[OffsetOf(r) + off + 2] << 16) | (_records[OffsetOf(r) + off + 3] << 24));
        int I32(int r, int off) => (int)U32(r, off);
        int I16(int r, int off) => (short)U16(r, off);

        void W16(int r, int off, ushort value)
        {
            _records[OffsetOf(r) + off] = (byte)value;
            _records[OffsetOf(r) + off + 1] = (byte)(value >> 8);
        }

        void W32(int r, int off, uint value)
        {
            _records[OffsetOf(r) + off] = (byte)value;
            _records[OffsetOf(r) + off + 1] = (byte)(value >> 8);
            _records[OffsetOf(r) + off + 2] = (byte)(value >> 16);
            _records[OffsetOf(r) + off + 3] = (byte)(value >> 24);
        }
    }

    /// <summary>The twenty entity records the contract carries, in the game's 0xAE-byte layout.</summary>
    public sealed class EntityRecordTable
    {
        public const int Records = 64;
        public const int Stride = 0xAE;
        public const int Bytes = Records * Stride;        // 11136, the contract's whole pool

        readonly byte[] _records = new byte[Bytes];

        /// <summary>The raw array as the snapshot carries it: the list head, then 19 records.</summary>
        public byte[] Raw => _records;

        /// <summary>A handle is the record's byte offset in the list (0xAE = entity 1).</summary>
        public static int HandleOf(int record) => record * Stride;

        public int OffsetOf(int record)
        {
            if (record < 0 || record >= Records) throw new ArgumentOutOfRangeException(nameof(record));
            return record * Stride;
        }

        // --- the list head (record 0) --------------------------------------------------------------

        /// <summary>The head's live count word.</summary>
        public ushort HeadLive => U16(0, 0x00);

        /// <summary>The head's next pointer: the first live record's address in guest RAM.</summary>
        public int HeadNext => I32(0, 0x04);

        // --- a record ------------------------------------------------------------------------------

        /// <summary>+0x04: the next record's guest address (0 in the last one).</summary>
        public int Next(int record) => I32(record, 0x04);

        /// <summary>+0x08: the previous record's guest address.</summary>
        public int Previous(int record) => I32(record, 0x08);

        /// <summary>+0x00: the record's live word (1 while allocated, 0 once it is freed).</summary>
        public bool Live(int record) => U16(record, 0x00) != 0;

        /// <summary>
        /// +0x30: the picture handle a sprite record draws.  `FUN_00042A9A` stores
        /// `word[0x42A5B + 2 * type]` here, and the six `BONUS*.SPR` entries that array holds were
        /// proved to load in numeric order (`0x13F` = BONUS0 ... `0x144` = BONUS5).
        /// </summary>
        public int SpriteHandle(int record) => I32(record, 0x30);

        /// <summary>
        /// +0x34: the sprite billboard's half-size in 16.16 - `0x1C98` (7320 = 0.1117 world units)
        /// on every bonus.  `FUN_00019ACC` draws a camera-space square at Â±this value around the
        /// position, so the billboard is `2 * this` across (docs/race-screen.md section 12).
        /// </summary>
        public int SpriteHalfSize(int record) => I32(record, 0x34);

        /// <summary>
        /// +0x60: the bonus type, 0..5, written by `FUN_00042A9A` after the `-1` random pick and the
        /// mode's two substitutions (type 4 -> 2 outside a Championship, 0 and 1 -> 2 in a two-player
        /// race).  It is also the index of the picture (`BONUS&lt;type&gt;.SPR`).  On a shot record the
        /// same dword is the weapon id (`ShotWeaponId`).
        /// </summary>
        public int BonusType(int record) => I32(record, 0x60);

        /// <summary>
        /// +0x60 on a shot record: the weapon id of the projectile (the fire helpers write the
        /// weapon-table index here; `FUN_0005D5F8` reads it back for the weapons monitor label).
        /// </summary>
        public int ShotWeaponId(int record) => I32(record, 0x60);

        /// <summary>
        /// +0x6A on a shot record: the entity handle that fired it - the fire helpers' SI argument,
        /// which `FUN_00043E92` compares with the player's handle `[0x543DD]` before storing the shot
        /// in `[0x43237]`.
        /// </summary>
        public int ShotOwner(int record) => U16(record, 0x6A);

        /// <summary>
        /// +0x64: the bonus lifetime in ms, `-1` = forever.  `FUN_00042BD5` (the record's `+0x38`
        /// body) subtracts the frame delta and frees the record when it goes negative; the race
        /// loader's own pickups pass `-1`, the ones the weapon-hit message spawns pass `0x3A98`.
        /// </summary>
        public int BonusLifetime(int record) => I32(record, 0x64);

        /// <summary>+0x14/+0x18/+0x1C: the world position, raw 16.16.</summary>
        public int X(int record) => I32(record, 0x14);
        public int Y(int record) => I32(record, 0x18);
        public int Z(int record) => I32(record, 0x1C);

        /// <summary>+0x2C: speed, as the vehicle update leaves it.</summary>
        public int Speed(int record) => I32(record, 0x2C);

        /// <summary>
        /// +0x48: the craft's **attitude**, nine signed 16-bit words with 0x4000 = 1.0, laid out as
        /// three basis rows - words 0..2 the right axis, 3..5 up, 6..8 forward.  Forward is the
        /// direction the vehicle update also writes at +0x5A..+0x5E (measured equal to within one
        /// unit a frame); <b>up</b> is what carries the bank, which is why the cockpit view copies
        /// these very bytes into its view entity (`FUN_0002723a` -> `0x27254` -> `FUN_00027152`)
        /// instead of rebuilding a level matrix from the direction.
        ///
        /// The vehicle update maintains it: `FUN_0002708f` rotates it about its own axes by up to
        /// four angles the physics computes (`FUN_00022b40`, `FUN_00022d61` - the roll, about the
        /// forward axis - `FUN_00022c11`, `FUN_00022eb1`) and `FUN_00023003` re-orthonormalises it.
        /// Measured with the stick held left: the player's craft read 0, 5.1, 11.7, 22.3, 29.9, 35.0,
        /// 38.3, 40.6, 41.9, 42.9, 43.6, 44.1 degrees of roll over twelve frames and settled near 45.
        /// </summary>
        /// <param name="index">0..8, row-major: 0..2 right, 3..5 up, 6..8 forward.</param>
        public int Attitude(int record, int index) => I16(record, 0x48 + index * 2);

        /// <summary>
        /// +0x5A/+0x5C/+0x5E: the craft's direction, three signed 16-bit components with
        /// 0x4000 = 1.0 (measured: over ten frames of a Single Race the normalised
        /// displacement agrees with this vector to a dot product of 0.99-1.00).  It is the
        /// attitude's forward row, kept beside the matrix.
        /// </summary>
        public int DirectionX(int record) => I16(record, 0x5A);
        public int DirectionY(int record) => I16(record, 0x5C);
        public int DirectionZ(int record) => I16(record, 0x5E);

        /// <summary>+0x38: the per-frame handler (0x5047C the player's car, 0x42BD5 an AI opponent).</summary>
        public uint Handler(int record) => U32(record, 0x38);

        /// <summary>
        /// +0xA0: the record's flag dword.  Bit 2 marks a craft the minimap draws a marker for - the
        /// original walks the entity list and tests `TEST dword[EDI+0xA0],4` at 0x3B1DC
        /// (docs/race-screen.md 13.4).
        /// </summary>
        public uint Flags(int record) => U32(record, 0xA0);

        /// <summary>+0x3C: the handler's EDX argument.</summary>
        public uint HandlerArgument(int record) => U32(record, 0x3C);

        /// <summary>+0x6C: the engine power the vehicle update writes.</summary>
        public int Power(int record) => I32(record, 0x6C);

        // --- the vehicle block at +0x60 (FUN_00026F95 returns record + 0x60) ------------------------
        //
        // FUN_000521E4 reads the cockpit's weapon display from there: the type at +0x14, the charge
        // of the type's own slot at +0x16/+0x18/+0x1A (and +0x32 for type 3), and the turbo lamp's
        // two flags at +0x2E/+0x34 - which is this record's +0x74, +0x76..+0x7A, +0x92, +0x8E and
        // +0x94 (docs/race-screen.md section 7).

        /// <summary>+0x74: the weapon type 0..3 the cockpit displays (0 = blaster, 3 = turbo).</summary>
        public int WeaponType(int record) => U16(record, 0x74);

        /// <summary>
        /// +0x7C: the vehicle block's <c>+0x1C</c> - the entity handle the aim scan picked, or 0.
        /// This is the original's own verdict (fn_00050dd5 writes it, FUN_000140BF computes it): the
        /// cockpit's lock (<c>FUN_000522C0</c> reads the same word, docs/race-screen.md section 7.3)
        /// shows the blinking TSIGHT sprite on that entity.  The sim contract carries it verbatim, so
        /// a presentation layer reads it instead of repeating the scan.
        /// </summary>
        public int TargetHandle(int record) => U16(record, 0x7C);

        /// <summary>+0x76: the type-0 charge, 1/0x4000 of the bar.</summary>
        public int BlasterCharge(int record) => U16(record, 0x76);

        /// <summary>+0x78: the type-1 (slot 1) charge.</summary>
        public int Slot1Charge(int record) => U16(record, 0x78);

        /// <summary>+0x7A: the type-2 (slot 2) charge.</summary>
        public int Slot2Charge(int record) => U16(record, 0x7A);

        /// <summary>+0x92: the type-3 ("Turbo") charge.</summary>
        public int TurboCharge(int record) => U16(record, 0x92);

        /// <summary>+0x8E and +0x94: the turbo lamp's two flags; either non-zero lights it.</summary>
        public int TurboLampA(int record) => U16(record, 0x8E);
        public int TurboLampB(int record) => U16(record, 0x94);

        /// <summary>+0x90 and +0x9C: the fire state.</summary>
        public uint Fire1(int record) => U32(record, 0x90);
        public uint Fire2(int record) => U32(record, 0x9C);

        /// <summary>
        /// +0x6C/+0x70/+0x74: the vehicle block's +0xC/+0x10/+0x14, where a *shot* stores the
        /// world position it was drawn at (the 0x105 branch of its body, 0x5C4F0), so the next
        /// frame's tracer starts there.  In 16.16 like the live position at +0x14/+0x18/+0x1C.
        /// </summary>
        public int ShotFromX(int record) => I32(record, 0x6C);
        public int ShotFromY(int record) => I32(record, 0x70);
        public int ShotFromZ(int record) => I32(record, 0x74);

        public void SetX(int record, int value) => W32(record, 0x14, (uint)value);
        public void SetY(int record, int value) => W32(record, 0x18, (uint)value);
        public void SetZ(int record, int value) => W32(record, 0x1C, (uint)value);
        public void SetSpeed(int record, int value) => W32(record, 0x2C, (uint)value);
        public void SetHandler(int record, uint handler) => W32(record, 0x38, handler);
        public void SetHandlerArgument(int record, uint value) => W32(record, 0x3C, value);
        public void SetPower(int record, int value) => W32(record, 0x6C, (uint)value);
        public void SetLive(int record, bool value) => W16(record, 0x00, (ushort)(value ? 1 : 0));
        public void SetShotWeaponId(int record, int value) => W32(record, 0x60, (uint)value);
        public void SetShotOwner(int record, int handle) => W16(record, 0x6A, (ushort)handle);
        public void SetAttitude(int record, int index, int value) =>
            W16(record, 0x48 + index * 2, (ushort)(short)value);

        /// <summary>The record a handle names (`handle = record * 0xAE`), or -1 when it is not one.</summary>
        public static int RecordOfHandle(int handle) =>
            handle > 0 && handle % Stride == 0 && handle / Stride < Records ? handle / Stride : -1;

        /// <summary>The whole array from bytes, e.g. one of the contract's 3480-byte blocks.</summary>
        public void Load(byte[] block, int offset)
        {
            if (block == null) throw new ArgumentNullException(nameof(block));
            if (offset < 0 || offset + Bytes > block.Length)
                throw new ArgumentOutOfRangeException(nameof(offset), "the block is " + block.Length + " bytes");
            Buffer.BlockCopy(block, offset, _records, 0, Bytes);
        }

        ushort U16(int r, int off) => (ushort)(_records[OffsetOf(r) + off] | (_records[OffsetOf(r) + off + 1] << 8));
        uint U32(int r, int off) => (uint)(_records[OffsetOf(r) + off] | (_records[OffsetOf(r) + off + 1] << 8) |
                                           (_records[OffsetOf(r) + off + 2] << 16) | (_records[OffsetOf(r) + off + 3] << 24));
        int I32(int r, int off) => (int)U32(r, off);
        int I16(int r, int off) => (short)U16(r, off);

        void W16(int r, int off, ushort value)
        {
            _records[OffsetOf(r) + off] = (byte)value;
            _records[OffsetOf(r) + off + 1] = (byte)(value >> 8);
        }

        void W32(int r, int off, uint value)
        {
            _records[OffsetOf(r) + off] = (byte)value;
            _records[OffsetOf(r) + off + 1] = (byte)(value >> 8);
            _records[OffsetOf(r) + off + 2] = (byte)(value >> 16);
            _records[OffsetOf(r) + off + 3] = (byte)(value >> 24);
        }
    }
}

