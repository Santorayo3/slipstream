// The race's two record arrays (docs/formats/records.md).  They are runtime state, not archive
// content, but the layouts belong with the readers so a dump can be decoded with the same field
// names the simulation uses.
//
//   driver records [0x592D0] = 0x54444: u16 count, then 0x4E-byte records
//   entity list    [0x26628] = 0x8C32F0: a head at 0, then 0xAE-byte records; a handle is a
//                  record's byte offset (0xAE = entity 1) and byte 10 is the player (0x6CC)
using System;
using System.Collections.Generic;

namespace Slipstream.Content
{
    public readonly struct DriverRecord
    {
        public const int Stride = 0x4E;

        public int Index { get; }
        public uint Flags { get; }
        public uint Cash { get; }
        public ushort FieldIndex { get; }
        public bool Finished { get; }
        public ushort LapMs { get; }
        public uint TotalMs { get; }
        public ushort BestLapMs { get; }
        public int EntityHandle { get; }
        public uint Progress { get; }
        public ushort Lap { get; }
        public ushort Backwards { get; }
        public ushort Rank { get; }
        public ushort Rank2 { get; }
        public ushort Slot { get; }
        /// <summary>Engine damage, 16.16.</summary>
        public int EngineDamage { get; }
        /// <summary>Control damage, 16.16.</summary>
        public int ControlDamage { get; }
        /// <summary>The +0x4A word: 3 on the player, 0 on the opponents.</summary>
        public ushort FooterA { get; }

        public DriverRecord(int index, uint flags, uint cash, ushort fieldIndex, bool finished, ushort lapMs,
                            uint totalMs, ushort bestLapMs, int entityHandle, uint progress, ushort lap,
                            ushort backwards, ushort rank, ushort rank2, ushort slot, int engineDamage,
                            int controlDamage, ushort footerA)
        {
            Index = index;
            Flags = flags;
            Cash = cash;
            FieldIndex = fieldIndex;
            Finished = finished;
            LapMs = lapMs;
            TotalMs = totalMs;
            BestLapMs = bestLapMs;
            EntityHandle = entityHandle;
            Progress = progress;
            Lap = lap;
            Backwards = backwards;
            Rank = rank;
            Rank2 = rank2;
            Slot = slot;
            EngineDamage = engineDamage;
            ControlDamage = controlDamage;
            FooterA = footerA;
        }
    }

    public sealed class DriverRecordTable
    {
        DriverRecordTable(List<DriverRecord> records, int firstRecordOffset)
        {
            Records = records;
            FirstRecordOffset = firstRecordOffset;
        }

        public IReadOnlyList<DriverRecord> Records { get; }
        /// <summary>0x54446: the count word is two bytes and the first record follows it.</summary>
        public int FirstRecordOffset { get; }

        public static ContentResult<DriverRecordTable> Parse(byte[] block, string label = "driver records")
        {
            if (block == null) throw new ArgumentNullException(nameof(block));
            if (block.Length < 2)
                return ContentResult<DriverRecordTable>.Fail(ContentError.TooShort,
                    "a driver record block starts with a two-byte count; the dump is " + block.Length + " bytes", label);
            int count = TrackSlotGraph.U16(block, 0);
            if (count <= 0)
                return ContentResult<DriverRecordTable>.Fail(ContentError.BadHeader,
                    "the count word is " + count, label);
            long needed = 2L + (long)count * DriverRecord.Stride;
            if (needed > block.Length)
                return ContentResult<DriverRecordTable>.Fail(ContentError.TooShort,
                    count + " records need " + needed + " bytes; the dump is " + block.Length, label);

            var records = new List<DriverRecord>(count);
            for (int i = 0; i < count; i++)
            {
                int o = 2 + i * DriverRecord.Stride;
                records.Add(new DriverRecord(
                    i,
                    flags: (uint)TrackSlotGraph.I32(block, o + 0x00),
                    cash: (uint)TrackSlotGraph.I32(block, o + 0x04),
                    fieldIndex: (ushort)TrackSlotGraph.U16(block, o + 0x0A),
                    finished: block[o + 0x0D] != 0,
                    lapMs: (ushort)TrackSlotGraph.U16(block, o + 0x0E),
                    totalMs: (uint)TrackSlotGraph.I32(block, o + 0x12),
                    bestLapMs: (ushort)TrackSlotGraph.U16(block, o + 0x16),
                    entityHandle: TrackSlotGraph.U16(block, o + 0x1A),
                    progress: (uint)TrackSlotGraph.I32(block, o + 0x1C),
                    lap: (ushort)TrackSlotGraph.U16(block, o + 0x20),
                    backwards: (ushort)TrackSlotGraph.U16(block, o + 0x22),
                    rank: (ushort)TrackSlotGraph.U16(block, o + 0x24),
                    rank2: (ushort)TrackSlotGraph.U16(block, o + 0x26),
                    slot: (ushort)TrackSlotGraph.U16(block, o + 0x28),
                    engineDamage: (short)TrackSlotGraph.U16(block, o + 0x2A),
                    controlDamage: (short)TrackSlotGraph.U16(block, o + 0x2E),
                    footerA: (ushort)TrackSlotGraph.U16(block, o + 0x4A)));
            }
            return ContentResult<DriverRecordTable>.Success(new DriverRecordTable(records, 2));
        }
    }

    public readonly struct EntityRecord
    {
        public const int Stride = 0xAE;

        /// <summary>The record's byte offset in the list: the handle the driver record stores.</summary>
        public int Handle { get; }
        public ushort LiveCount { get; }
        public uint Next { get; }
        public uint Previous { get; }
        public TrackVector3 Position { get; }
        public uint DriverRecord { get; }
        /// <summary>speed, fixed point as the vehicle update leaves it.</summary>
        public int Speed { get; }
        public uint State { get; }
        /// <summary>The per-entity update body (0x5047C the player's car, 0x42BD5 the AI).</summary>
        public uint Handler { get; }
        /// <summary>The handler's EDX argument.</summary>
        public uint HandlerArgument { get; }
        public int Power { get; }
        public uint Fire1 { get; }
        public uint Fire2 { get; }

        public EntityRecord(int handle, ushort liveCount, uint next, uint previous, TrackVector3 position,
                            uint driverRecord, int speed, uint state, uint handler, uint handlerArgument,
                            int power, uint fire1, uint fire2)
        {
            Handle = handle;
            LiveCount = liveCount;
            Next = next;
            Previous = previous;
            Position = position;
            DriverRecord = driverRecord;
            Speed = speed;
            State = state;
            Handler = handler;
            HandlerArgument = handlerArgument;
            Power = power;
            Fire1 = fire1;
            Fire2 = fire2;
        }
    }

    public sealed class EntityRecordList
    {
        readonly byte[] _block;

        EntityRecordList(byte[] block, ushort liveCount, uint next, uint previous, List<EntityRecord> records)
        {
            _block = block;
            LiveCount = liveCount;
            Next = next;
            Previous = previous;
            Records = records;
        }

        /// <summary>The head's live count / flags word.</summary>
        public ushort LiveCount { get; }
        public uint Next { get; }
        public uint Previous { get; }
        /// <summary>Every record the dump holds, in list order (handle 0xAE upward).</summary>
        public IReadOnlyList<EntityRecord> Records { get; }

        public static ContentResult<EntityRecordList> Parse(byte[] block, string label = "entity list")
        {
            if (block == null) throw new ArgumentNullException(nameof(block));
            if (block.Length < EntityRecord.Stride)
                return ContentResult<EntityRecordList>.Fail(ContentError.TooShort,
                    "an entity list dump needs at least one 0xAE-byte record; it is " + block.Length + " bytes", label);

            var records = new List<EntityRecord>();
            for (int handle = EntityRecord.Stride; handle + EntityRecord.Stride <= block.Length; handle += EntityRecord.Stride)
            {
                int o = handle;
                records.Add(new EntityRecord(
                    handle,
                    liveCount: (ushort)TrackSlotGraph.U16(block, o + 0x00),
                    next: (uint)TrackSlotGraph.I32(block, o + 0x04),
                    previous: (uint)TrackSlotGraph.I32(block, o + 0x08),
                    position: new TrackVector3(TrackSlotGraph.I32(block, o + 0x14), TrackSlotGraph.I32(block, o + 0x18),
                                               TrackSlotGraph.I32(block, o + 0x1C)),
                    driverRecord: (uint)TrackSlotGraph.I32(block, o + 0x20),
                    speed: TrackSlotGraph.I32(block, o + 0x2C),
                    state: (uint)TrackSlotGraph.I32(block, o + 0x30),
                    handler: (uint)TrackSlotGraph.I32(block, o + 0x38),
                    handlerArgument: (uint)TrackSlotGraph.I32(block, o + 0x3C),
                    power: TrackSlotGraph.I32(block, o + 0x6C),
                    fire1: (uint)TrackSlotGraph.I32(block, o + 0x90),
                    fire2: (uint)TrackSlotGraph.I32(block, o + 0x9C)));
            }

            return ContentResult<EntityRecordList>.Success(new EntityRecordList(
                block,
                (ushort)TrackSlotGraph.U16(block, 0x00),
                (uint)TrackSlotGraph.I32(block, 0x04),
                (uint)TrackSlotGraph.I32(block, 0x08),
                records));
        }

        public ContentResult<EntityRecord> RecordAt(int handle)
        {
            if (handle <= 0 || handle % EntityRecord.Stride != 0 || handle + EntityRecord.Stride > _block.Length)
                return ContentResult<EntityRecord>.Fail(ContentError.BadHeader,
                    "handle 0x" + handle.ToString("x") + " is not a record of this " + _block.Length + "-byte dump");
            foreach (var record in Records)
                if (record.Handle == handle)
                    return ContentResult<EntityRecord>.Success(record);
            return ContentResult<EntityRecord>.Fail(ContentError.BadHeader,
                "handle 0x" + handle.ToString("x") + " is not a record of this dump");
        }
    }
}
