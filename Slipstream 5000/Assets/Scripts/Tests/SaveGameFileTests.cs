// SLIPSTRM.SAV and the Championship bridge (FUN_00053c1e / FUN_00053d37 / FUN_00053da9 /
// FUN_00053efb / FUN_00053b17, docs/formats/save-game.md).
using System;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Game;
using Slipstream.Sim;
using DriverRecordTable = Slipstream.Sim.DriverRecordTable;

namespace Slipstream.Tests
{
    public class SaveGameFileTests
    {
        string _path;

        [SetUp]
        public void SetUp()
        {
            _path = Path.Combine(Path.GetTempPath(), "slipstream-save-" + Guid.NewGuid().ToString("N") + ".sav");
            if (File.Exists(_path)) File.Delete(_path);
        }

        [TearDown]
        public void TearDown()
        {
            SaveGameFile.PathOverride = null;
            try { if (File.Exists(_path)) File.Delete(_path); }
            catch (IOException) { }
        }

        static SaveGamePayload Payload(int count, int round, int seed = 0)
        {
            var records = new SaveGameRecord[count];
            for (int r = 0; r < count; r++)
            {
                records[r] = new SaveGameRecord
                {
                    VehicleType = 1 + (r + seed) % 10,
                    PlayerSlot = r == 0 ? 0 : 2,
                    Cash = 750 + r * 100 + seed,
                    Points = r + seed,
                    Standing = r + 1,
                    Grid = 10 - r,
                    EngineDamage = r * 11 + seed,
                    ControlDamage = r * 13 + seed,
                    LeftWeapon = r == 0 ? 2 : -1,
                    RightWeapon = r == 0 ? 4 : -1,
                    LeftAmmo = 5,
                    RightAmmo = 7 + seed,
                    Turbo = r == 0 ? 3 : -1,
                    Systems = 5,
                    AiClass = r == 0 ? 3 : r % 4,
                };
            }
            return new SaveGamePayload { Round = round, Records = records, };
        }

        [Test]
        public void TheTemplateIsTheOriginalFourByteHeaderAndSixZeroSlots()
        {
            byte[] template = SaveGameFile.CreateTemplate();
            Assert.AreEqual(0xDC, template.Length, "4 + 6 * 0x24 = 220 bytes (0x53d37)");
            Assert.AreEqual(0x02, template[0]);
            Assert.AreEqual(0x00, template[1]);
            Assert.AreEqual(0x06, template[2]);
            Assert.AreEqual(0x00, template[3]);
            for (int i = 4; i < template.Length; i++)
                Assert.AreEqual(0, template[i], "slot byte " + i);

            var file = SaveGameFile.Parse(template);
            Assert.IsTrue(file.Valid);
            Assert.IsTrue(file.Exists);
            Assert.AreEqual(6, file.HeaderCount);
            Assert.AreEqual(6, file.Slots.Length);
            var names = file.DisplayNames();
            for (int i = 0; i < 6; i++)
            {
                Assert.IsFalse(file.Slots[i].Used);
                Assert.AreEqual(SaveGameFile.UnusedSlotText, names[i], "0x53efb's unused text");
                Assert.IsFalse(file.TryReadPayload(i, out _));
            }
        }

        [Test]
        public void ThePayloadIsCountRoundAndTheCompact0x32ByteRecords()
        {
            var payload = Payload(10, 4);
            byte[] bytes = payload.Serialize(out int checksum);
            Assert.AreEqual(4 + 10 * 0x32, bytes.Length);
            Assert.AreEqual(10, bytes[0] | (bytes[1] << 8), "count word is 10");
            Assert.AreEqual(4, bytes[2] | (bytes[3] << 8), "round word is the payload +2 u16");
            Assert.AreEqual(SaveGamePayload.Checksum(bytes, 0, bytes.Length), checksum);

            // spot-check the record offsets 0x53da9 writes
            var r0 = payload.Records[0];
            Assert.AreEqual(r0.VehicleType, bytes[4 + 0x00] | (bytes[4 + 0x01] << 8));
            Assert.AreEqual(r0.PlayerSlot, bytes[4 + 0x02] | (bytes[4 + 0x03] << 8));
            Assert.AreEqual(r0.Cash, BitConverter.ToInt32(bytes, 4 + 0x04));
            Assert.AreEqual(r0.Points, bytes[4 + 0x08] | (bytes[4 + 0x09] << 8));
            Assert.AreEqual(r0.Standing, bytes[4 + 0x0A] | (bytes[4 + 0x0B] << 8));
            Assert.AreEqual(r0.Grid, bytes[4 + 0x0C] | (bytes[4 + 0x0D] << 8));
            Assert.AreEqual(r0.EngineDamage, BitConverter.ToInt32(bytes, 4 + 0x0E));
            Assert.AreEqual(r0.ControlDamage, BitConverter.ToInt32(bytes, 4 + 0x12));
            Assert.AreEqual(r0.LeftWeapon, BitConverter.ToInt32(bytes, 4 + 0x16));
            Assert.AreEqual(r0.RightWeapon, BitConverter.ToInt32(bytes, 4 + 0x1A));
            Assert.AreEqual(r0.LeftAmmo, BitConverter.ToInt32(bytes, 4 + 0x1E));
            Assert.AreEqual(r0.RightAmmo, BitConverter.ToInt32(bytes, 4 + 0x22));
            Assert.AreEqual(r0.Turbo, BitConverter.ToInt32(bytes, 4 + 0x26));
            Assert.AreEqual(r0.Systems, BitConverter.ToInt32(bytes, 4 + 0x2A));
            Assert.AreEqual(r0.AiClass, BitConverter.ToInt32(bytes, 4 + 0x2E));

            Assert.IsTrue(SaveGamePayload.TryParse(bytes, 0, out var parsed, out string problem), problem);
            Assert.AreEqual(4, parsed.Round);
            Assert.AreEqual(10, parsed.Count);
            for (int r = 0; r < 10; r++)
            {
                var a = payload.Records[r];
                var b = parsed.Records[r];
                Assert.AreEqual(a.VehicleType, b.VehicleType);
                Assert.AreEqual(a.PlayerSlot, b.PlayerSlot);
                Assert.AreEqual(a.Cash, b.Cash);
                Assert.AreEqual(a.Points, b.Points);
                Assert.AreEqual(a.Standing, b.Standing);
                Assert.AreEqual(a.Grid, b.Grid);
                Assert.AreEqual(a.EngineDamage, b.EngineDamage);
                Assert.AreEqual(a.ControlDamage, b.ControlDamage);
                Assert.AreEqual(a.LeftWeapon, b.LeftWeapon);
                Assert.AreEqual(a.RightWeapon, b.RightWeapon);
                Assert.AreEqual(a.LeftAmmo, b.LeftAmmo);
                Assert.AreEqual(a.RightAmmo, b.RightAmmo);
                Assert.AreEqual(a.Turbo, b.Turbo);
                Assert.AreEqual(a.Systems, b.Systems);
                Assert.AreEqual(a.AiClass, b.AiClass);
            }
        }

        [Test]
        public void TheFirstSaveCreatesTheTemplateAndAppendsPayloadAt0xDC()
        {
            var payload = Payload(10, 3);
            Assert.IsTrue(SaveGameFile.TrySaveSlot(2, "Team Rocket", payload, out string problem, _path), problem);

            byte[] bytes = File.ReadAllBytes(_path);
            Assert.AreEqual(0xDC + 4 + 10 * 0x32, bytes.Length);
            Assert.AreEqual(0x02, bytes[0]);
            Assert.AreEqual(0x06, bytes[2]);

            int entry = 4 + 2 * 0x24;
            Assert.AreEqual(0xDC, bytes[entry] | (bytes[entry + 1] << 8), "payload offset in the slot at +0");
            Assert.AreEqual("Team Rocket", SaveGameFile.DecodeName(bytes, entry + 2, 0x20));
            int expectedChecksum = SaveGamePayload.Checksum(bytes, 0xDC, 4 + 10 * 0x32);
            Assert.AreEqual(expectedChecksum, bytes[entry + 0x22] | (bytes[entry + 0x23] << 8));
            Assert.AreEqual(0, bytes[entry + 2 + 11], "the 32-byte name is NUL padded");
            Assert.IsTrue(SaveGameFile.Parse(bytes).SlotChecksumMatches(2));

            var file = SaveGameFile.Load(_path);
            Assert.IsTrue(file.Valid);
            Assert.AreEqual("Team Rocket", SaveGameFile.SlotDisplayName(file.Slots[2]));
            Assert.AreEqual(SaveGameFile.UnusedSlotText, SaveGameFile.SlotDisplayName(file.Slots[0]));
            Assert.IsTrue(file.TryReadPayload(2, out var loaded));
            Assert.AreEqual(3, loaded.Round);
            Assert.AreEqual(10, loaded.Count);
            Assert.AreEqual(payload.Records[0].VehicleType, loaded.Records[0].VehicleType);
            Assert.AreEqual(payload.Records[9].AiClass, loaded.Records[9].AiClass);
            Assert.IsFalse(file.TryReadPayload(0, out _), "an unused slot has offset 0");
        }

        [Test]
        public void SavingAgainAppendsAnotherPayloadAndKeepsTheOldBlock()
        {
            var first = Payload(10, 1, 1);
            var second = Payload(10, 2, 5);
            Assert.IsTrue(SaveGameFile.TrySaveSlot(2, "First", first, out string problem, _path), problem);
            byte[] afterFirst = File.ReadAllBytes(_path);
            int oldOffset = 0xDC;

            Assert.IsTrue(SaveGameFile.TrySaveSlot(2, "Second", second, out problem, _path), problem);
            byte[] afterSecond = File.ReadAllBytes(_path);
            Assert.AreEqual(afterFirst.Length + 4 + 10 * 0x32, afterSecond.Length,
                            "0x53c1e appends at the old EOF and rewrites the whole file");

            for (int i = oldOffset; i < afterFirst.Length; i++)
                Assert.AreEqual(afterFirst[i], afterSecond[i], "the old payload block is kept at byte " + i);

            var file = SaveGameFile.Load(_path);
            Assert.AreEqual(afterFirst.Length, file.Slots[2].Offset,
                            "the slot entry now points at the appended payload");
            Assert.AreEqual("Second", file.Slots[2].Name);
            Assert.IsTrue(file.TryReadPayload(2, out var loaded));
            Assert.AreEqual(2, loaded.Round);
            Assert.AreEqual(second.Records[0].VehicleType, loaded.Records[0].VehicleType);
            Assert.IsTrue(SaveGamePayload.TryParse(afterSecond, oldOffset, out var old, out string oldProblem),
                          oldProblem);
            Assert.AreEqual(1, old.Round, "the old payload is still parseable at 0xDC");
        }

        [Test]
        public void TheLoadIgnoresTheChecksumLikeTheOriginal0x53c1c()
        {
            Assert.IsTrue(SaveGameFile.TrySaveSlot(0, "Checksum", Payload(10, 5), out string problem, _path), problem);
            var file = SaveGameFile.Load(_path);
            Assert.IsTrue(file.SlotChecksumMatches(0));

            byte[] bytes = File.ReadAllBytes(_path);
            int payloadOffset = file.Slots[0].Offset;
            bytes[payloadOffset + 6] ^= 0x5A;              // corrupt one compact-record byte
            File.WriteAllBytes(_path, bytes);

            var corrupt = SaveGameFile.Load(_path);
            Assert.IsTrue(corrupt.Valid);
            Assert.IsFalse(corrupt.SlotChecksumMatches(0), "the stored sum no longer matches");
            Assert.IsTrue(corrupt.TryReadPayload(0, out var loaded), "0x53b17 never calls 0x53c1c");
            Assert.AreEqual(5, loaded.Round);
            Assert.AreEqual(10, loaded.Count);
        }

        [Test]
        public void MissingCorruptAndOutOfRangeSlotsAreRejectedWithoutThrowing()
        {
            var missing = SaveGameFile.Load(_path);
            Assert.IsFalse(missing.Exists);
            Assert.IsFalse(missing.Valid);
            Assert.AreEqual(6, missing.Slots.Length);
            Assert.IsFalse(missing.TryReadPayload(0, out _));
            Assert.AreEqual(SaveGameFile.UnusedSlotText, SaveGameFile.SlotDisplayName(missing.Slots[0]));

            // wrong magic
            byte[] badMagic = SaveGameFile.CreateTemplate();
            badMagic[0] = 3;
            Assert.IsFalse(SaveGameFile.Parse(badMagic).Valid);
            Assert.IsFalse(SaveGameFile.Parse(badMagic).TryReadPayload(0, out _));

            // wrong slot count (the original's 0x4a986 fatal path; the port treats it as corrupt)
            byte[] badCount = SaveGameFile.CreateTemplate();
            badCount[2] = 5;
            Assert.IsFalse(SaveGameFile.Parse(badCount).Valid);

            // truncated header and truncated slot table
            Assert.IsFalse(SaveGameFile.Parse(new byte[] { 2, 0 }).Valid);
            byte[] truncatedTable = new byte[0x40];
            truncatedTable[0] = 2;
            truncatedTable[2] = 6;
            Assert.IsFalse(SaveGameFile.Parse(truncatedTable).Valid);

            // a valid header whose slot points outside the file, at count 0, at count 11 and at a
            // payload cut off by EOF
            byte[] bytes = SaveGameFile.CreateTemplate();
            bytes[4] = 0xFF;
            bytes[5] = 0x7F;                                // slot 0 offset 0x7FFF, past the end
            var outside = SaveGameFile.Parse(bytes);
            Assert.IsTrue(outside.Valid);
            Assert.IsFalse(outside.TryReadPayload(0, out _));

            byte[] block = new byte[10];
            block[0] = 10;                                  // count 10, no records follow
            Assert.IsFalse(SaveGamePayload.TryParse(block, 0, out _, out _));
            block[0] = 11;                                  // above the ten-record table
            Assert.IsFalse(SaveGamePayload.TryParse(block, 0, out _, out _));
            block[0] = 0;                                   // zero records is structurally valid
            Assert.IsTrue(SaveGamePayload.TryParse(block, 0, out var zero, out _));
            Assert.AreEqual(0, zero.Count);
        }

        [Test]
        public void NamesAreCp437UpTo31BytesAndAnEmptyUsedNameStaysEmpty()
        {
            var payload = Payload(1, 1);
            Assert.IsTrue(SaveGameFile.TrySaveSlot(1, "Café Über", payload, out string problem, _path), problem);
            var file = SaveGameFile.Load(_path);
            Assert.AreEqual("Café Über", file.Slots[1].Name);
            byte[] bytes = File.ReadAllBytes(_path);
            int entry = 4 + 1 * 0x24;
            Assert.AreEqual(0x82, bytes[entry + 2 + 3], "é in CP437 is 0x82 (C a f é)");
            Assert.AreEqual(0x9A, bytes[entry + 2 + 5], "Ü in CP437 is 0x9A");

            string longName = new string('A', 40);
            Assert.IsTrue(SaveGameFile.TrySaveSlot(0, longName, payload, out problem, _path), problem);
            var file2 = SaveGameFile.Load(_path);
            Assert.AreEqual(new string('A', 31), file2.Slots[0].Name, "the 32-byte name holds 31 characters");
            Assert.AreEqual(31, file2.Slots[0].Name.Length);

            // a used slot with an empty name is not shown as "[Unused Slot]": 0x53efb only tests
            // the offset word.
            Assert.IsTrue(SaveGameFile.TrySaveSlot(3, "", payload, out problem, _path), problem);
            var file3 = SaveGameFile.Load(_path);
            Assert.IsTrue(file3.Slots[3].Used);
            Assert.AreEqual("", SaveGameFile.SlotDisplayName(file3.Slots[3]));
            Assert.AreEqual(SaveGameFile.UnusedSlotText, SaveGameFile.SlotDisplayName(file3.Slots[4]));
        }

        [Test]
        public void ASaveToACorruptFileStartsFromAFreshTemplateInsteadOfWritingOutOfBounds()
        {
            File.WriteAllBytes(_path, new byte[] { 9, 9, 9, 9, 0, 1 });
            Assert.IsTrue(SaveGameFile.TrySaveSlot(4, "Recovered", Payload(2, 6), out string problem, _path), problem);
            var file = SaveGameFile.Load(_path);
            Assert.IsTrue(file.Valid);
            Assert.AreEqual("Recovered", file.Slots[4].Name);
            Assert.AreEqual(0xDC, file.Slots[4].Offset);
            Assert.IsTrue(file.TryReadPayload(4, out var loaded));
            Assert.AreEqual(6, loaded.Round);
            Assert.AreEqual(2, loaded.Count);
        }

        [Test]
        public void TheBridgeRoundTripsTheWholeChampionshipSeriesThroughSlots()
        {
            var series = ChampionshipSeries.NewGame(7);
            var drivers = new DriverRecordTable { Count = 10 };
            for (int r = 0; r < 10; r++)
            {
                drivers.SetVehicleType(r, r + 1);
                drivers.SetPlayerSlot(r, (ushort)(r == 0 ? 0 : 2));
                drivers.SetAiClass(r, r == 0 ? 3u : (uint)(r % 4));
                drivers.SetCash(r, (uint)(1000 + r * 25));
                drivers.SetPoints(r, (ushort)(r * 3));
                drivers.SetRank(r, (ushort)((r % 10) + 1));
                drivers.SetFinished(r, true);
                drivers.SetEngineDamage(r, 0x10203 + r);
                drivers.SetControlDamage(r, 0x40506 + r);
                drivers.SetWeaponId(r, 1, r == 0 ? 2 : -1);
                drivers.SetWeaponId(r, 2, r == 0 ? 4 : -1);
                drivers.SetWeaponLevel(r, 1, 5);
                drivers.SetWeaponLevel(r, 2, 7);
                drivers.SetTurboIndex(r, r == 0 ? 3 : -1);
                drivers.SetSystemsMask(r, 5);
            }
            series.ApplyRaceResult(drivers);
            series.Round = 4;
            series.AdvanceRound();                          // round 5, reversed grid
            series.Round = 5;

            var payload = SaveGameBridge.ToPayload(series);
            Assert.AreEqual(10, payload.Count);
            Assert.AreEqual(5, payload.Round);
            Assert.IsTrue(SaveGameFile.TrySaveSlot(5, "Season Five", payload, out string problem, _path), problem);

            var file = SaveGameFile.Load(_path);
            Assert.IsTrue(file.TryReadPayload(5, out var loaded));
            var restored = SaveGameBridge.FromPayload(loaded);

            Assert.AreEqual(5, restored.Round);
            Assert.AreEqual(10, restored.DriverCount);
            Assert.IsTrue(restored.RosterKnown);
            Assert.AreEqual(ChampionshipSeries.DefaultDifficulty, restored.Difficulty);
            Assert.AreEqual(series.PlayerVehicle, restored.PlayerVehicle);
            Assert.AreEqual(series.Loadout.LeftWeapon, restored.Loadout.LeftWeapon);
            Assert.AreEqual(series.Loadout.RightWeapon, restored.Loadout.RightWeapon);
            Assert.AreEqual(series.Loadout.LeftAmmo, restored.Loadout.LeftAmmo);
            Assert.AreEqual(series.Loadout.RightAmmo, restored.Loadout.RightAmmo);
            Assert.AreEqual(series.Loadout.Turbo, restored.Loadout.Turbo);
            Assert.AreEqual(series.Loadout.Systems, restored.Loadout.Systems);
            Assert.AreEqual(series.Loadout.Cash, restored.Loadout.Cash);
            Assert.AreEqual(0, restored.PlayerRecord);
            for (int r = 0; r < 10; r++)
            {
                var a = series.Entries[r];
                var b = restored.Entries[r];
                Assert.AreEqual(a.VehicleType, b.VehicleType, "vehicle " + r);
                Assert.AreEqual(a.PlayerSlot, b.PlayerSlot, "slot " + r);
                Assert.AreEqual(a.AiClass, b.AiClass, "ai " + r);
                Assert.AreEqual(a.Cash, b.Cash, "cash " + r);
                Assert.AreEqual(a.Points, b.Points, "points " + r);
                Assert.AreEqual(a.Standing, b.Standing, "standing " + r);
                Assert.AreEqual(a.Grid, b.Grid, "grid " + r);
                Assert.AreEqual(a.EngineDamage, b.EngineDamage, "engine damage " + r);
                Assert.AreEqual(a.ControlDamage, b.ControlDamage, "control damage " + r);
                Assert.AreEqual(a.LeftWeapon, b.LeftWeapon, "left weapon " + r);
                Assert.AreEqual(a.RightWeapon, b.RightWeapon, "right weapon " + r);
                Assert.AreEqual(a.LeftAmmo, b.LeftAmmo, "left ammo " + r);
                Assert.AreEqual(a.RightAmmo, b.RightAmmo, "right ammo " + r);
                Assert.AreEqual(a.Turbo, b.Turbo, "turbo " + r);
                Assert.AreEqual(a.Systems, b.Systems, "systems " + r);
            }
            Assert.AreEqual(10, restored.Standings().Count, "the restored series can draw its table");
        }

        [Test]
        public void ALoadedPayloadWithoutAPlayerRecordHasNoPlayer()
        {
            var records = new SaveGameRecord[]
            {
                new SaveGameRecord { VehicleType = 2, PlayerSlot = 2, Cash = 100 },
                new SaveGameRecord { VehicleType = 3, PlayerSlot = 1, Cash = 100 },
            };
            var restored = SaveGameBridge.FromPayload(new SaveGamePayload { Round = 2, Records = records });
            Assert.AreEqual(2, restored.DriverCount);
            Assert.AreEqual(-1, restored.PlayerRecord, "0x5596e's slot +0x02 == 0 scan finds nobody");
            Assert.IsFalse(restored.Loadout.Supplied);
        }

        [Test]
        public void PathOverrideControlsTheDefaultPath()
        {
            string previous = SaveGameFile.PathOverride;
            try
            {
                SaveGameFile.PathOverride = _path;
                Assert.AreEqual(_path, SaveGameFile.DefaultPath);
                Assert.IsTrue(SaveGameFile.TrySaveSlot(0, "Default path", Payload(1, 1), out string problem), problem);
                Assert.IsTrue(File.Exists(_path));
                Assert.IsTrue(SaveGameFile.Load().TryReadPayload(0, out var loaded));
                Assert.AreEqual("Default path", SaveGameFile.Load().Slots[0].Name);
                Assert.AreEqual(1, loaded.Round);
            }
            finally
            {
                SaveGameFile.PathOverride = previous;
            }
        }
    }
}
