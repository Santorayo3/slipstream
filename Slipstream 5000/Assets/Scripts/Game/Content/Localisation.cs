// The three localised string tables of the original front end (`docs/formats/st.md`).
//
// Every screen's `.ST0` / `.ST1` / `.ST2` entry carries the same tag set: the language word
// `[0x492E8]` (0 English, 1 French, 2 German, cycled by the configuration screen's General panel)
// picks the entry `FUN_000285f5` opens.  This is the one place that turns that word into an archive
// id and reads a tag, so every screen follows the same rule and live changes go through
// `ConfigurationSettings.Changed`.
using System;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    public static class Localisation
    {
        public const int LanguageCount = 3;

        public const string TableExtension = ".st";

        /// <summary>The language the saved configuration currently selects (0, 1 or 2).</summary>
        public static int Language
        {
            get
            {
                var settings = ConfigurationSettings.EnsureLoaded();
                return Clamp(settings != null ? settings.language : 0);
            }
        }

        public static int Clamp(int language) => Mathf.Clamp(language, 0, LanguageCount - 1);

        /// <summary>The archive id of a screen's table in one language, e.g. "mainmenu.st1".</summary>
        public static string TableId(string stem, int language) =>
            (stem ?? "") + TableExtension + Clamp(language);

        /// <summary>The archive id of a screen's table in the current language.</summary>
        public static string TableId(string stem) => TableId(stem, Language);

        /// <summary>
        /// Rewrites a `.ST0`/`.ST1`/`.ST2` id to the current language, leaving other ids alone.  The
        /// scene's preview hydrators name the English table; in a player they must read the chosen one.
        /// </summary>
        public static string ResolveTableId(string id)
        {
            if (!TrySplitTableId(id, out string stem)) return id;
            return TableId(stem, Language);
        }

        /// <summary>True for an archive id that names one of the three language tables.</summary>
        public static bool TrySplitTableId(string id, out string stem)
        {
            stem = null;
            if (string.IsNullOrEmpty(id) || id.Length < 4) return false;

            int at = id.Length - 4;
            if (string.Compare(id, at, TableExtension, 0, TableExtension.Length, StringComparison.OrdinalIgnoreCase) != 0)
                return false;

            char digit = id[at + 3];
            if (digit < '0' || digit > '0' + LanguageCount - 1) return false;

            stem = id.Substring(0, at);
            return true;
        }

        /// <summary>Reads a screen's table for one language from the user's archive.</summary>
        public static bool TryReadTable(string stem, int language, out StringTableFile table,
                                        out ContentProblem problem)
        {
            table = null;
            if (string.IsNullOrEmpty(stem))
            {
                problem = new ContentProblem(ContentError.MissingEntry, "no string table stem was given");
                return false;
            }

            string id = TableId(stem, language);
            if (!MenuArt.TryRead(id, out byte[] bytes, out problem)) return false;

            var parsed = StringTableFile.Parse(bytes, id);
            if (!parsed.Ok)
            {
                problem = parsed.Problem;
                return false;
            }

            table = parsed.Value;
            problem = null;
            return true;
        }

        /// <summary>Reads a screen's table for the current language.</summary>
        public static bool TryReadTable(string stem, out StringTableFile table, out ContentProblem problem) =>
            TryReadTable(stem, Language, out table, out problem);

        /// <summary>Reads one tag out of a screen's table for one language.</summary>
        public static bool TryReadText(string stem, int language, string tag, out string text,
                                       out ContentProblem problem)
        {
            text = null;
            if (!TryReadTable(stem, language, out var table, out problem)) return false;

            string found;
            if (!table.TryGet(tag, out found) || string.IsNullOrEmpty(found))
            {
                problem = new ContentProblem(ContentError.MissingEntry,
                    "the string table has no tag \"" + tag + "\"", TableId(stem, language));
                return false;
            }

            text = found;
            problem = null;
            return true;
        }

        /// <summary>Reads one tag out of a screen's table for the current language.</summary>
        public static bool TryReadText(string stem, string tag, out string text, out ContentProblem problem) =>
            TryReadText(stem, Language, tag, out text, out problem);
    }
}
