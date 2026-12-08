// The `.MAT` texture names are *families*: a record stores e.g. "candk1*.spr", and the archive holds
// the members of that family as separate entries (CANDK11, CANDK1A1, ...).  The `*` is the variable
// part; the record itself does not say which member a panel draws.
//
// Which member a panel picks is the one part of the texture pass that is still open
// (docs/formats/trc-geometry.md, "still open"): the panel's +0x09 byte and the slot's own index are
// the candidates, and neither is proved.  What *is* known is that every member is a picture of the
// same surface, so this resolver picks the lexicographically first member - deterministically, and
// the same answer in the Editor and in the player.  A later session that proves the selector changes
// this one call.
using System;

namespace Slipstream.Content
{
    public static class TextureFamily
    {
        /// <summary>The wildcard the .MAT records use ("canpan*.spr").</summary>
        public const char Wildcard = '*';

        /// <summary>True when a .MAT texture name names a family rather than one file.</summary>
        public static bool IsFamily(string name) => !string.IsNullOrEmpty(name) && name.IndexOf(Wildcard) >= 0;

        /// <summary>
        /// Resolves a family to one concrete id: the first archive entry whose name starts with the
        /// family's prefix and whose extension matches ("canrc1a*.spr" -> CANRC1A1.SPR).  A name without
        /// a wildcard resolves to itself when the registry holds it.
        /// </summary>
        public static ContentId? Resolve(ContentRegistry registry, string name)
        {
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            if (string.IsNullOrEmpty(name)) return null;

            if (!IsFamily(name))
            {
                ContentId direct;
                return ContentId.TryParse(name, out direct) && registry.Contains(direct) ? direct : (ContentId?)null;
            }

            int star = name.IndexOf(Wildcard);
            string prefix = name.Substring(0, star).Trim();
            string extension = name.Substring(star + 1).Trim();
            if (extension.Length == 0) extension = ".SPR";
            if (extension[0] != '.') extension = "." + extension;

            ContentId best = default;
            bool found = false;
            for (int i = 0; i < registry.Ids.Count; i++)
            {
                var id = registry.Ids[i];
                if (!string.Equals(id.Extension, extension, StringComparison.OrdinalIgnoreCase)) continue;
                if (!id.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                if (found && string.CompareOrdinal(id.Name, best.Name) >= 0) continue;
                best = id;
                found = true;
            }
            return found ? best : (ContentId?)null;
        }
    }
}
