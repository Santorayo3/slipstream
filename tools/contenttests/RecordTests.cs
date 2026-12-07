using System;
using System.IO;
using Slipstream.Content;
using Xunit;

namespace ContentTests
{
    /// <summary>
    /// The driver (0x4E) and entity (0xAE) record layouts (docs/formats/records.md).  The block is
    /// built from the documented values, so a wrong offset or width fails on the number the doc
    /// recorded - and a real dump can be pointed at with SLIP_DRIVER_DUMP / SLIP_ENTITY_DUMP.
    /// </summary>
    public class RecordTests
    {
        [Fact]
        public void DriverLayoutDecodesTheDocumentedRecord()
        {
            var block = new byte[2 + DriverRecord.Stride * 10];
            SyntheticContent.PutU16(block, 0, 10);
            int at = 2;   // the player is record 0 of 10 in the recorded dump
            SyntheticContent.PutU32(block, at + 0x00, 0x00000007);
            SyntheticContent.PutU32(block, at + 0x04, 750);
            SyntheticContent.PutU16(block, at + 0x0A, 10);
            block[at + 0x0D] = 1;
            SyntheticContent.PutU16(block, at + 0x0E, 5072);
            SyntheticContent.PutU32(block, at + 0x12, 103671);
            SyntheticContent.PutU16(block, at + 0x16, 38135);
            SyntheticContent.PutU16(block, at + 0x1A, 0x06CC);
            SyntheticContent.PutU32(block, at + 0x1C, 0x1234);
            SyntheticContent.PutU16(block, at + 0x20, 2);
            SyntheticContent.PutU16(block, at + 0x22, 1);
            SyntheticContent.PutU16(block, at + 0x24, 8);
            SyntheticContent.PutU16(block, at + 0x26, 8);
            SyntheticContent.PutU16(block, at + 0x28, 0x0836);
            SyntheticContent.PutU16(block, at + 0x2A, 0);
            SyntheticContent.PutU16(block, at + 0x2E, unchecked((ushort)-12600));
            SyntheticContent.PutU16(block, at + 0x4A, 3);

            var table = DriverRecordTable.Parse(block, "synthetic drivers");
            Assert.True(table.Ok, table.Problem?.ToString());
            Assert.Equal(10, table.Value.Records.Count);
            Assert.Equal(2, table.Value.FirstRecordOffset);

            var player = table.Value.Records[0];
            Assert.Equal(0x00000007u, player.Flags);
            Assert.Equal(750u, player.Cash);
            Assert.Equal(10, player.FieldIndex);
            Assert.True(player.Finished);
            Assert.Equal(5072, player.LapMs);
            Assert.Equal(103671u, player.TotalMs);
            Assert.Equal(38135, player.BestLapMs);
            Assert.Equal(0x06CC, player.EntityHandle);
            Assert.Equal(0x1234u, player.Progress);
            Assert.Equal(2, player.Lap);
            Assert.Equal(1, player.Backwards);
            Assert.Equal(8, player.Rank);
            Assert.Equal(8, player.Rank2);
            Assert.Equal(0x0836, player.Slot);
            Assert.Equal(0, player.EngineDamage);
            Assert.Equal(-12600, player.ControlDamage);
            Assert.Equal(3, player.FooterA);
        }

        [Fact]
        public void DriverCountThatDoesNotFitIsNamed()
        {
            var block = new byte[2 + DriverRecord.Stride * 2];
            SyntheticContent.PutU16(block, 0, 10);
            var result = DriverRecordTable.Parse(block, "synthetic drivers");
            Assert.False(result.Ok);
            Assert.Equal(ContentError.TooShort, result.Problem.Code);
            Assert.Contains("synthetic drivers", result.Problem.Path);
        }

        [Fact]
        public void EntityLayoutDecodesTheDocumentedRecord()
        {
            var block = new byte[EntityRecord.Stride * 3];
            int handle = EntityRecord.Stride;   // entity 1
            SyntheticContent.PutU16(block, 0, 2);
            SyntheticContent.PutU32(block, 4, 0x8C339E);
            SyntheticContent.PutU32(block, 8, 0x8C339E);

            SyntheticContent.PutU16(block, handle + 0x00, 0);
            SyntheticContent.PutU32(block, handle + 0x04, 0x8C344C);
            SyntheticContent.PutU32(block, handle + 0x08, 0x8C32F0);
            SyntheticContent.PutI32(block, handle + 0x14, (int)(74.969 * 65536));
            SyntheticContent.PutI32(block, handle + 0x18, (int)(17.270 * 65536));
            SyntheticContent.PutI32(block, handle + 0x1C, (int)(78.822 * 65536));
            SyntheticContent.PutU32(block, handle + 0x20, 0x54446);
            SyntheticContent.PutI32(block, handle + 0x2C, 0x1000);
            SyntheticContent.PutU32(block, handle + 0x30, 0x156);
            SyntheticContent.PutU32(block, handle + 0x38, 0x5047C);
            SyntheticContent.PutU32(block, handle + 0x3C, 0x54446);
            SyntheticContent.PutI32(block, handle + 0x6C, 0x2000);
            SyntheticContent.PutU32(block, handle + 0x90, 0x1F4);
            SyntheticContent.PutU32(block, handle + 0x9C, 1);

            var list = EntityRecordList.Parse(block, "synthetic entities");
            Assert.True(list.Ok, list.Problem?.ToString());
            Assert.Equal(2, list.Value.LiveCount);
            Assert.Equal(0x8C339Eu, list.Value.Next);
            Assert.Equal(2, list.Value.Records.Count);

            var entity = list.Value.RecordAt(handle);
            Assert.True(entity.Ok, entity.Problem?.ToString());
            Assert.Equal(0xAE, entity.Value.Handle);
            Assert.Equal(0x8C344Cu, entity.Value.Next);
            Assert.Equal(0x8C32F0u, entity.Value.Previous);
            Assert.Equal(74.969f, entity.Value.Position.X, 2);
            Assert.Equal(17.270f, entity.Value.Position.Y, 2);
            Assert.Equal(78.822f, entity.Value.Position.Z, 2);
            Assert.Equal(0x54446u, entity.Value.DriverRecord);
            Assert.Equal(0x1000, entity.Value.Speed);
            Assert.Equal(0x156u, entity.Value.State);
            Assert.Equal(0x5047Cu, entity.Value.Handler);
            Assert.Equal(0x54446u, entity.Value.HandlerArgument);
            Assert.Equal(0x2000, entity.Value.Power);
            Assert.Equal(0x1F4u, entity.Value.Fire1);
            Assert.Equal(1u, entity.Value.Fire2);

            Assert.False(list.Value.RecordAt(0x10).Ok);
        }

        [Fact]
        public void RealDumpsWhenTheEnvironmentPointsAtThem()
        {
            string drivers = Environment.GetEnvironmentVariable("SLIP_DRIVER_DUMP");
            if (!string.IsNullOrEmpty(drivers) && File.Exists(drivers))
            {
                var table = DriverRecordTable.Parse(File.ReadAllBytes(drivers), drivers);
                Assert.True(table.Ok, table.Problem?.ToString());
                Console.WriteLine("driver records in " + drivers + ": " + table.Value.Records.Count);
                foreach (var record in table.Value.Records)
                    Console.WriteLine("  #" + record.Index + " cash=" + record.Cash + " rank=" + record.Rank +
                                      " slot=0x" + record.Slot.ToString("x4") + " handle=0x" + record.EntityHandle.ToString("x"));
            }

            string entities = Environment.GetEnvironmentVariable("SLIP_ENTITY_DUMP");
            if (!string.IsNullOrEmpty(entities) && File.Exists(entities))
            {
                var list = EntityRecordList.Parse(File.ReadAllBytes(entities), entities);
                Assert.True(list.Ok, list.Problem?.ToString());
                Console.WriteLine("entity records in " + entities + ": " + list.Value.Records.Count);
            }
        }
    }
}
