// The DOS directory the original machine runs in (docs/content-pipeline.md section 6).
//
// The guest executable resolves its files against one directory (dos32.c: every name by its last
// component under resRoot) and asks for six of them: CONFIG.INI (the installer's parameter file -
// the program refuses to start without it: "ERROR: The file CONFIG.INI is missing. Please run
// INSTALL."), the two SOS drivers HMIDRV.386 (Sound Blaster 16) and HMIMDRV.386 (AdLib), the
// installed archive SLIPSTRM.RES, the CD archive SLIPCD.RES (which is where MATHS.BIN lives) and
// SLIPSTRM.CFG (the saved configuration).  Measured in the harness (2026-12-21): with the drivers
// missing the guest prints "ERROR: Couldn't initialise sound driver: HMI*.386 File Open Failure."
// and exits; with SLIPSTRM.RES missing it prints "CD or file is missing. Please correct problem
// and try again." and exits.
//
// A player supplies SLIPCD.RES, SLIPSTRM.EXE and the two drivers.  The rest the port makes:
//
// * CONFIG.INI is written here with the reference install's settings (the sound card and port the
//   machine models: SB16 at 0x220/IRQ7/DMA1, AdLib at 0x388).  The guest's INI reader needs CRLF
//   line endings: the same text with bare LF parses as no settings at all - the sound card stays 0,
//   the guest skips the SOS sound install (no HMI drivers opened, no sound voices) and keeps its
//   Joystick 1 control record, which was the "no sound and no steering" of the 2026-12-21 build.
// * the installed archive is the player's SLIPCD.RES under the name the guest opens - the two
//   archives differ by one entry (MATHS.BIN), and a copy of the CD archive boots and runs as the
//   installed one (measured in the harness: 3 M-poll boot and a 58 M-poll front-end walk match the
//   shipped pair).
// * SLIPSTRM.CFG is the machine's saved configuration: the 0x64D-byte block at 0x4924D of the
//   player's own image (the header text, the options and the fastest-lap tables this port does not
//   otherwise import) with the two control records rewritten to the port's keyboard records and the
//   CRC-16 the guest validates appended (0x8408 reflected, init 0xFFFF, stored low byte first).
//   Without that file - or with a bad CRC - the guest keeps the image's Joystick 1 record at
//   0x492BA and reads its stick from port 0x201, which the machine answers as "no joystick"
//   (runtime32.c), so nothing the host sends can move the craft; the keyboard records are what
//   MachineHost's key delivery (Space/Alt/Ctrl/arrows) drives.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Slipstream.Content;
using Slipstream.Sim;
using UnityEngine;

namespace Slipstream.Game
{
    public static class MachineRoot
    {
        /// <summary>The folder under the content cache root the machine runs in.</summary>
        public const string FolderName = "machine";

        public const string ExecutableFile = "SLIPSTRM.EXE";
        public const string ConfigFile = "CONFIG.INI";
        public const string MachineConfigFile = "SLIPSTRM.CFG";
        public const string SoundDriverFile = "HMIDRV.386";
        public const string MusicDriverFile = "HMIMDRV.386";
        public const string CdArchiveFile = "SLIPCD.RES";
        public const string InstalledArchiveFile = "SLIPSTRM.RES";

        /// <summary>The original binaries the machine loads and runs; a player has to supply them.</summary>
        public static readonly string[] DriverFiles = { SoundDriverFile, MusicDriverFile };

        /// <summary>Where the image's saved-configuration block lives (flat address = image offset).</summary>
        public const int ConfigBlockOffset = 0x4924D;
        /// <summary>The block's length before the CRC word the file appends (0x64D bytes, to 0x4989A).</summary>
        public const int ConfigBlockLength = 0x64D;
        /// <summary>Player 1's record inside the block (0x492BA - 0x4924D); player 2's is 0x10 further.</summary>
        public const int Player1RecordOffset = 0x6D;
        public const int Player2RecordOffset = 0x7D;

        /// <summary>
        /// The installer's parameter file with the shipped values (docs/formats/constants.md
        /// section 11): the reference GOG install's CONFIG.INI, which holds no gameplay or debug
        /// keys.  SourcePath is where the CD archive is looked for.  CRLF endings, as the guest's
        /// reader expects them (230 bytes, the shipped file's size).
        /// </summary>
        public const string ConfigText =
            ";\r\n" +
            "; Config file for Slipstream\r\n" +
            ";\r\n" +
            "\r\n" +
            "Language=English\r\n" +
            "SourcePath=C:\\\r\n" +
            "DestinationPath=C:\\\r\n" +
            "Installation=Maximum\r\n" +
            "CDTransferRate=1618\r\n" +
            "SoundCard=0xe015\r\n" +
            "SoundPort=0x220\r\n" +
            "SoundIRQ=7\r\n" +
            "SoundDMA=1\r\n" +
            "MusicCard=0xa002\r\n" +
            "MusicPort=0x388\r\n";

        /// <summary>Where the prepared machine folder lives: <c>machine</c> under the content cache root.</summary>
        public static string Root() => Path.Combine(ContentPaths.DefaultRoot(), FolderName);

        /// <summary>The drivers of <see cref="DriverFiles"/> that the source folder does not hold.</summary>
        public static List<string> MissingDrivers(string source)
        {
            var missing = new List<string>();
            string folder = FolderOf(source);
            foreach (string name in DriverFiles)
            {
                if (string.IsNullOrEmpty(folder) || !File.Exists(Path.Combine(folder, name))) missing.Add(name);
            }
            return missing;
        }

        /// <summary>
        /// Prepares the machine folder from <paramref name="source"/> (a content folder, or an
        /// archive file whose folder holds the drivers) and returns it; null when the source, the
        /// executable or a driver is missing.  Idempotent: a file already matching its source is
        /// left alone.
        /// </summary>
        public static string Prepare(string source)
        {
            string folder = FolderOf(source);
            if (string.IsNullOrEmpty(folder)) return null;
            string archive = ArchiveOf(source);
            if (string.IsNullOrEmpty(archive)) return null;

            string exe = Path.Combine(folder, ExecutableFile);
            if (!File.Exists(exe)) return null;

            try
            {
                string root = Root();
                Directory.CreateDirectory(root);
                WriteIfDifferent(Path.Combine(root, ConfigFile), System.Text.Encoding.UTF8.GetBytes(ConfigText));

                byte[] image = OriginalMachine.BuildImage(exe);
                byte[] machineConfig = BuildMachineConfig(image);
                if (machineConfig == null)
                {
                    Debug.LogError("MachineRoot: " + ExecutableFile + " gave no image to build " + MachineConfigFile);
                    return null;
                }
                WriteIfDifferent(Path.Combine(root, MachineConfigFile), machineConfig);

                if (!LinkOrCopy(archive, Path.Combine(root, CdArchiveFile))) return null;

                // the installed archive the guest opens by name: the player's own when present,
                // otherwise the CD archive (identical apart from MATHS.BIN)
                string installed = Path.Combine(folder, InstalledArchiveFile);
                if (!LinkOrCopy(File.Exists(installed) ? installed : archive,
                                Path.Combine(root, InstalledArchiveFile)))
                    return null;

                foreach (string name in DriverFiles)
                {
                    string from = Path.Combine(folder, name);
                    if (!File.Exists(from)) return null;
                    if (!LinkOrCopy(from, Path.Combine(root, name))) return null;
                }
                return root;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException ||
                                      e is ArgumentException || e is NotSupportedException)
            {
                Debug.LogError("MachineRoot: " + e.Message);
                return null;
            }
        }

        /// <summary>
        /// The machine's SLIPSTRM.CFG from the flat image of the player's executable: the
        /// configuration block at <see cref="ConfigBlockOffset"/> (header, options, fastest-lap
        /// tables - the image's own defaults) with the two control records replaced by the port's
        /// keyboard records and the CRC-16 the guest checks appended.  Null when the image is too
        /// short to hold the block.
        /// </summary>
        public static byte[] BuildMachineConfig(byte[] image)
        {
            if (image == null || image.Length < ConfigBlockOffset + ConfigBlockLength) return null;
            var block = new byte[ConfigBlockLength + 2];
            Array.Copy(image, ConfigBlockOffset, block, 0, ConfigBlockLength);
            WriteRecord(block, Player1RecordOffset, ControlBinding.Player1KeyboardDefault());
            WriteRecord(block, Player2RecordOffset, ControlBinding.Player2Default());
            ushort crc = Crc16(block, ConfigBlockLength);
            block[ConfigBlockLength] = (byte)(crc & 0xFF);
            block[ConfigBlockLength + 1] = (byte)(crc >> 8);
            return block;
        }

        /// <summary>
        /// The guest's own CRC-16 over the configuration block (FUN_00018034 / FUN_00018063):
        /// the reflected polynomial 0x8408, initial value 0xFFFF, no final inversion.
        /// </summary>
        public static ushort Crc16(byte[] data, int length)
        {
            ushort crc = 0xFFFF;
            for (int i = 0; i < length; i++)
            {
                crc ^= data[i];
                for (int bit = 0; bit < 8; bit++)
                    crc = (crc & 1) != 0 ? (ushort)((crc >> 1) ^ 0x8408) : (ushort)(crc >> 1);
            }
            return crc;
        }

        static void WriteRecord(byte[] block, int offset, ControlBinding binding)
        {
            int at = offset;
            ushort[] words =
            {
                (ushort)binding.scheme, (ushort)binding.left, (ushort)binding.right, (ushort)binding.up,
                (ushort)binding.down, (ushort)binding.accel, (ushort)binding.fire, (ushort)binding.select,
            };
            foreach (ushort word in words)
            {
                block[at++] = (byte)(word & 0xFF);
                block[at++] = (byte)(word >> 8);
            }
        }

        /// <summary>The folder a content source names: the folder itself, or the folder of a file source.</summary>
        public static string FolderOf(string source)
        {
            if (string.IsNullOrEmpty(source)) return null;
            try
            {
                if (Directory.Exists(source)) return source;
                return Path.GetDirectoryName(Path.GetFullPath(source));
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException)
            {
                return null;
            }
        }

        /// <summary>The archive a content source resolves to (the CD archive for a folder).</summary>
        public static string ArchiveOf(string source)
        {
            if (string.IsNullOrEmpty(source)) return null;
            var located = ContentSource.Locate(source);
            if (!located.Ok) return null;
            string archive = located.Value.ArchivePath;
            return !string.IsNullOrEmpty(archive) && File.Exists(archive) ? archive : null;
        }

        static void WriteIfDifferent(string path, byte[] bytes)
        {
            if (File.Exists(path))
            {
                var existing = File.ReadAllBytes(path);
                if (existing.Length == bytes.Length)
                {
                    bool same = true;
                    for (int i = 0; i < bytes.Length; i++)
                        if (existing[i] != bytes[i]) { same = false; break; }
                    if (same) return;
                }
            }
            File.WriteAllBytes(path, bytes);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CreateHardLink(string fileName, string existingFileName, IntPtr securityAttributes);

        static bool LinkOrCopy(string from, string to)
        {
            var src = new FileInfo(from);
            var dst = new FileInfo(to);
            if (dst.Exists && dst.Length == src.Length && dst.LastWriteTimeUtc == src.LastWriteTimeUtc) return true;
            if (dst.Exists) dst.Delete();
            if (TryHardLink(to, from)) return true;
            File.Copy(from, to, true);
            File.SetLastWriteTimeUtc(to, src.LastWriteTimeUtc);
            return File.Exists(to);
        }

        static bool TryHardLink(string to, string from)
        {
            try { return CreateHardLink(to, from, IntPtr.Zero); }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException)
            {
                return false;
            }
        }
    }
}
