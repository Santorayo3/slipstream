// The DOS directory the original machine runs in (docs/content-pipeline.md section 6).
//
// The guest executable resolves its files against one directory (dos32.c: every name by its last
// component under resRoot) and asks for five of them: CONFIG.INI (the installer's parameter file -
// the program refuses to start without it: "ERROR: The file CONFIG.INI is missing. Please run
// INSTALL."), the two SOS drivers HMIDRV.386 (Sound Blaster 16) and HMIMDRV.386 (AdLib), the
// installed archive SLIPSTRM.RES and the CD archive SLIPCD.RES (which is where MATHS.BIN lives).
// Measured in the harness (2026-12-21): with the drivers missing the guest prints "ERROR: Couldn't
// initialise sound driver: HMI*.386 File Open Failure." and exits; with SLIPSTRM.RES missing it
// prints "CD or file is missing. Please correct problem and try again." and exits.
//
// A player supplies SLIPCD.RES, SLIPSTRM.EXE and the two drivers.  The other two the port makes:
// CONFIG.INI is written here with the reference install's settings (the sound card and port the
// machine models: SB16 at 0x220/IRQ7/DMA1, AdLib at 0x388), and the installed archive is the
// player's SLIPCD.RES under the name the guest opens - the two archives differ by one entry
// (MATHS.BIN), and a copy of the CD archive boots and runs as the installed one (measured in the
// harness: 3 M-poll boot and a 58 M-poll front-end walk match the shipped pair).
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    public static class MachineRoot
    {
        /// <summary>The folder under the content cache root the machine runs in.</summary>
        public const string FolderName = "machine";

        public const string ConfigFile = "CONFIG.INI";
        public const string SoundDriverFile = "HMIDRV.386";
        public const string MusicDriverFile = "HMIMDRV.386";
        public const string CdArchiveFile = "SLIPCD.RES";
        public const string InstalledArchiveFile = "SLIPSTRM.RES";

        /// <summary>The original binaries the machine loads and runs; a player has to supply them.</summary>
        public static readonly string[] DriverFiles = { SoundDriverFile, MusicDriverFile };

        /// <summary>
        /// The installer's parameter file with the shipped values (docs/formats/constants.md
        /// section 11): the reference GOG install's CONFIG.INI, which holds no gameplay or debug
        /// keys.  SourcePath is where the CD archive is looked for; the guest's own CONFIG.INI
        /// reader takes the keys in this order and tolerates the `;` comment lines.
        /// </summary>
        public const string ConfigText =
            ";\n" +
            "; Config file for Slipstream\n" +
            ";\n" +
            "\n" +
            "Language=English\n" +
            "SourcePath=C:\\\n" +
            "DestinationPath=C:\\\n" +
            "Installation=Maximum\n" +
            "CDTransferRate=1618\n" +
            "SoundCard=0xe015\n" +
            "SoundPort=0x220\n" +
            "SoundIRQ=7\n" +
            "SoundDMA=1\n" +
            "MusicCard=0xa002\n" +
            "MusicPort=0x388\n";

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
        /// archive file whose folder holds the drivers) and returns it; null when the source or a
        /// driver is missing.  Idempotent: a file already matching its source is left alone.
        /// </summary>
        public static string Prepare(string source)
        {
            string folder = FolderOf(source);
            if (string.IsNullOrEmpty(folder)) return null;
            string archive = ArchiveOf(source);
            if (string.IsNullOrEmpty(archive)) return null;

            try
            {
                string root = Root();
                Directory.CreateDirectory(root);
                WriteIfDifferent(Path.Combine(root, ConfigFile), ConfigText);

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

        static void WriteIfDifferent(string path, string text)
        {
            if (File.Exists(path) && File.ReadAllText(path) == text) return;
            File.WriteAllText(path, text, new System.Text.UTF8Encoding(false));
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
