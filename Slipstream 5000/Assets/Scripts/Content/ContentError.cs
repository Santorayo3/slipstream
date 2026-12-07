// Named errors for every reader in this assembly (docs/content-pipeline.md, section 2).
//
// User-supplied bytes are never trusted: a reader returns a ContentResult and never throws on bad
// data.  Exceptions are reserved for programmer errors (a null argument) and for I/O failures the
// operating system reports.  Every problem carries the code, the offending path, the entry name and
// the entry index, so a failure names one thing and not "invalid data".
using System;

namespace Slipstream.Content
{
    public enum ContentError
    {
        None = 0,
        NotFound,
        TooShort,
        BadTrailer,
        BadDirectory,
        BadHeader,
        SlotOutOfRange,
        BoxOutOfRange,
        EntryCountImplausible,
        EntryOutsideData,
        EntriesNotContiguous,
        LastEntryNotAtDirectory,
        NameNotPrintable,
        UnknownExtension,
        DuplicateName,
        UnsupportedEntryType,
        SizeMismatch,
        BadFormat,
        ValueOutOfRange,
        MissingEntry,
        SourceUnsupported,
        IsoNotIso9660,
        IsoEntryMissing,
        CacheIncomplete,
        ManifestCorrupt,
        CacheWriteFailed,
    }

    public sealed class ContentProblem
    {
        public ContentError Code { get; }
        public string Message { get; }
        public string Path { get; }
        public string EntryName { get; }
        public int EntryIndex { get; }

        public ContentProblem(ContentError code, string message, string path = null,
                              string entryName = null, int entryIndex = -1)
        {
            Code = code;
            Message = message ?? "";
            Path = path;
            EntryName = entryName;
            EntryIndex = entryIndex;
        }

        public override string ToString()
        {
            var s = Code + ": " + Message;
            if (!string.IsNullOrEmpty(Path)) s += " [" + Path + "]";
            if (!string.IsNullOrEmpty(EntryName)) s += " <" + EntryName + ">";
            if (EntryIndex >= 0) s += " #" + EntryIndex;
            return s;
        }
    }

    public readonly struct ContentResult<T>
    {
        readonly T _value;
        readonly ContentProblem _problem;

        ContentResult(T value, ContentProblem problem)
        {
            _value = value;
            _problem = problem;
        }

        public bool Ok => _problem == null;
        public ContentProblem Problem => _problem;

        public T Value
        {
            get
            {
                if (_problem != null)
                    throw new InvalidOperationException("the result is a failure: " + _problem);
                return _value;
            }
        }

        public static ContentResult<T> Success(T value) => new ContentResult<T>(value, null);

        public static ContentResult<T> Fail(ContentProblem problem)
        {
            if (problem == null) throw new ArgumentNullException(nameof(problem));
            return new ContentResult<T>(default(T), problem);
        }

        public static ContentResult<T> Fail(ContentError code, string message, string path = null,
                                            string entryName = null, int entryIndex = -1)
            => Fail(new ContentProblem(code, message, path, entryName, entryIndex));

        public bool TryGet(out T value, out ContentProblem problem)
        {
            value = _value;
            problem = _problem;
            return _problem == null;
        }
    }
}
