// The stable name of one archive entry, and the deterministic GUID the Editor derives from it
// (docs/content-pipeline.md, section 5).  A scene stores only the string; the GUID exists so an
// editor-only reference reconnects on every machine without repair.
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace Slipstream.Content
{
    public readonly struct ContentId : IEquatable<ContentId>, IComparable<ContentId>
    {
        readonly string _value;

        ContentId(string canonical)
        {
            _value = canonical;
        }

        /// <summary>The canonical lowercase form, e.g. "can.trd" or "maths.bin".</summary>
        public string Value => _value ?? "";

        public bool IsEmpty => string.IsNullOrEmpty(_value);

        /// <summary>The entry name without its extension, upper case: "CAN".</summary>
        public string Name
        {
            get
            {
                string v = Value;
                int dot = v.LastIndexOf('.');
                return dot < 0 ? v.ToUpperInvariant() : v.Substring(0, dot).ToUpperInvariant();
            }
        }

        /// <summary>The extension with its dot, upper case: ".TRD".</summary>
        public string Extension
        {
            get
            {
                string v = Value;
                int dot = v.LastIndexOf('.');
                return dot < 0 ? "" : v.Substring(dot).ToUpperInvariant();
            }
        }

        /// <summary>The extracted file's name: "CAN.TRD".</summary>
        public string FileName => Name + Extension;

        /// <summary>
        /// The first 16 bytes of SHA-256("slipstream:" + Value) as a version-5 style GUID.  Same id,
        /// same GUID, on every machine and every run.
        /// </summary>
        public Guid Guid => GuidFor(Value);

        /// <summary>
        /// A deterministic GUID for any stable key - an id, or an id plus a role such as
        /// <c>"norway.pal#cars.mat#RedMetal"</c> for one baked material.  Same key, same GUID.
        /// </summary>
        public static Guid GuidFor(string key)
        {
            if (string.IsNullOrEmpty(key)) return Guid.Empty;
            byte[] hash;
            using (var sha = SHA256.Create())
                hash = sha.ComputeHash(Encoding.UTF8.GetBytes("slipstream:" + key));
            var b = new byte[16];
            Array.Copy(hash, b, 16);
            b[6] = (byte)((b[6] & 0x0F) | 0x50);
            b[8] = (byte)((b[8] & 0x3F) | 0x80);
            return new Guid(b);
        }

        /// <summary>Builds the id from an archive entry's raw name and extension.</summary>
        public static ContentId FromEntry(string name, string extension)
        {
            if (name == null) throw new ArgumentNullException(nameof(name));
            if (extension == null) throw new ArgumentNullException(nameof(extension));
            string n = name.TrimEnd(' ', '\0');
            string e = extension.TrimEnd('\0', ' ');
            if (n.Length == 0) throw new ArgumentException("an entry name may not be empty", nameof(name));
            if (e.Length > 0 && e[0] != '.') e = "." + e;
            return new ContentId((n + e).ToLowerInvariant());
        }

        public static bool TryParse(string value, out ContentId id)
        {
            id = default(ContentId);
            if (string.IsNullOrEmpty(value)) return false;
            var parsed = new ContentId(value.Trim().ToLowerInvariant());
            if (parsed.IsEmpty) return false;
            id = parsed;
            return true;
        }

        public static ContentId Parse(string value)
        {
            ContentId id;
            if (!TryParse(value, out id)) throw new FormatException("not a content id: " + value);
            return id;
        }

        public bool Equals(ContentId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);
        public override bool Equals(object obj) => obj is ContentId id && Equals(id);
        public override int GetHashCode() => Value.GetHashCode();
        public override string ToString() => Value;
        public int CompareTo(ContentId other) => string.CompareOrdinal(Value, other.Value);

        public static bool operator ==(ContentId a, ContentId b) => a.Equals(b);
        public static bool operator !=(ContentId a, ContentId b) => !a.Equals(b);
    }

    /// <summary>An id-keyed lookup with a stable enumeration order, used by the tests and the wizard.</summary>
    public sealed class ContentIdComparer : IEqualityComparer<ContentId>, IComparer<ContentId>
    {
        public static readonly ContentIdComparer Instance = new ContentIdComparer();
        public bool Equals(ContentId x, ContentId y) => x.Equals(y);
        public int GetHashCode(ContentId obj) => obj.GetHashCode();
        public int Compare(ContentId x, ContentId y) => x.CompareTo(y);
    }
}
