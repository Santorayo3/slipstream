// The registry: every archive entry under its stable id (docs/content-pipeline.md, section 5).
// A scene stores only the id string; this maps it to the entry's offset, size and deterministic
// GUID without loading any of the original bytes.
using System;
using System.Collections.Generic;

namespace Slipstream.Content
{
    public sealed class ContentRegistry
    {
        readonly Dictionary<ContentId, ContentEntryInfo> _entries;
        readonly List<ContentId> _ids;

        ContentRegistry(Dictionary<ContentId, ContentEntryInfo> entries, List<ContentId> ids)
        {
            _entries = entries;
            _ids = ids;
        }

        public static ContentRegistry FromArchive(ResArchive archive)
        {
            if (archive == null) throw new ArgumentNullException(nameof(archive));
            return FromEntries(archive.Entries);
        }

        public static ContentRegistry FromEntries(IEnumerable<ContentEntryInfo> entries)
        {
            if (entries == null) throw new ArgumentNullException(nameof(entries));
            var map = new Dictionary<ContentId, ContentEntryInfo>();
            var ids = new List<ContentId>();
            foreach (var entry in entries)
            {
                if (map.ContainsKey(entry.Id))
                    throw new ArgumentException("duplicate content id '" + entry.Id + "'", nameof(entries));
                map.Add(entry.Id, entry);
                ids.Add(entry.Id);
            }
            return new ContentRegistry(map, ids);
        }

        public int Count => _ids.Count;

        /// <summary>Every id, in the archive's own order.</summary>
        public IReadOnlyList<ContentId> Ids => _ids;

        public bool TryGet(ContentId id, out ContentEntryInfo entry) => _entries.TryGetValue(id, out entry);

        public ContentEntryInfo Get(ContentId id)
        {
            ContentEntryInfo entry;
            if (!_entries.TryGetValue(id, out entry))
                throw new KeyNotFoundException("no content entry named '" + id + "'");
            return entry;
        }

        public bool Contains(ContentId id) => _entries.ContainsKey(id);

        public IReadOnlyList<ContentId> Missing(IEnumerable<ContentId> required) =>
            ContentRequirements.Missing(this, required);
    }
}
