// The original's own name for a loaded picture handle - the resource manager's index, read out of
// the running machine instead of guessed.
//
// A handle is not an archive index and not stable between sessions: it is a **slot** in the table
// [0x2433C].  FUN_000248A5 (and the name thunk at 0x24841 next to it) scales SI by 0x10, adds that
// table, and reads the slot's +0xC - the byte offset of the resource's directory entry inside the
// decrypted directory at [0x244CC].  The in-memory directory is packed, one entry per resource:
//
//   +0x00  u16  the handle the entry belongs to
//   +0x02  u16  the entry's own size, its ASCIIZ name included
//   +0x04  ...  the name, e.g. "EXPL1.SPR" / "R0FRG50.SHP"
//
// A slot's +0xC is -1 (0xFFFFFFFF) when the resource was never loaded.  Measured on the running
// translation at poll 67 108 864 (a ten-car Arizona race):
//
//   0x13F "BONUS0.SPR"   0x22F "EXPL1.SPR"   0x23B "SMKBLK1.SPR"   0x259 "FIRE1.SPR"
//   0x169 "R1FRG50.SHP"  0x187 "R2FRG50.SHP" 0x4F "CAR4_FR1.SPR"
//
// The same handle read 0x4F = "CAR4_FR1.SPR" earlier in the same run and 0x4F = "SPARK" once the
// race's own loader had run - the numbering is the load order, which is why an effect record's
// picture has to be resolved through these tables and never by a constant (docs/race-screen.md 7.5).
using Slipstream.Sim;

namespace Slipstream.Game
{
    public static class GameResourceTable
    {
        /// <summary>[0x2433C]: the base of the 0x10-byte slot records, indexed by picture handle.</summary>
        public const uint SlotTableAddress = 0x2433C;

        /// <summary>[0x244CC]: the base of the decrypted directory the slot offsets are relative to.</summary>
        public const uint DirectoryAddress = 0x244CC;

        public const int SlotStride = 0x10;
        public const int SlotEntryOffset = 0xC;

        /// <summary>A handle above this is a pointer (a car's +0x30 is its assembly), not a slot.</summary>
        public const int MaxHandle = 0xFFF;

        /// <summary>The name of the resource a handle names, or null when the handle has none.</summary>
        public static string NameOf(OriginalMachine machine, int handle)
        {
            if (machine == null || handle <= 0 || handle > MaxHandle) return null;

            byte[] slotRoot = machine.Read(SlotTableAddress, 4);
            byte[] directoryRoot = machine.Read(DirectoryAddress, 4);
            if (slotRoot == null || directoryRoot == null) return null;
            int slots = I32(slotRoot, 0), directory = I32(directoryRoot, 0);
            if (slots <= 0 || directory <= 0) return null;

            byte[] slot = machine.Read((uint)(slots + SlotStride * handle), SlotStride);
            if (slot == null) return null;
            int entry = I32(slot, SlotEntryOffset);
            if (entry < 0) return null;

            byte[] head = machine.Read((uint)(directory + entry), 4);
            if (head == null) return null;
            int size = U16(head, 2);
            // the entry's own handle word is the check that the offset pointed at this resource's entry
            if (U16(head, 0) != handle || size < 6 || size > 64) return null;

            byte[] name = machine.Read((uint)(directory + entry + 4), size - 4);
            return name == null ? null : Text(name);
        }

        /// <summary>The ASCIIZ bytes of a directory name, or null when they are not printable.</summary>
        public static string Text(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return null;
            int length = 0;
            while (length < bytes.Length && bytes[length] != 0) length++;
            if (length < 5) return null;

            var text = new char[length];
            for (int i = 0; i < length; i++)
            {
                byte c = bytes[i];
                if (c <= 0x20 || c >= 0x7F) return null;
                text[i] = (char)c;
            }
            string name = new string(text);
            return name.IndexOf('.') < 0 ? null : name;
        }

        static int U16(byte[] bytes, int at) => bytes[at] | (bytes[at + 1] << 8);

        static int I32(byte[] bytes, int at) =>
            bytes[at] | (bytes[at + 1] << 8) | (bytes[at + 2] << 16) | (bytes[at + 3] << 24);
    }
}
