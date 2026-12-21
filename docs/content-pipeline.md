# The content pipeline: readers, source picker, cache, registry, audit

Step 2 of [unity-plan.md](./unity-plan.md).  This page is the **design of record** for the first
slice: the Tier A readers, the source picker, the extraction cache, the ID registry skeleton and the
build audit.  The Tier B decoders (`.PAL`, `.SHP`, `.MAT`, `.SPR`, `.TRK`, `.CAM`, `.FNT`, `.SMP`)
are the second slice and are planned separately in [formats/tier-b-plan.md](./formats/tier-b-plan.md).

Two decisions here are expensive to undo, so they are stated first and justified:

1. **The cache is a directory tree outside the project, keyed by the archive's SHA-256**, described
   by a small line-based manifest.  Nothing in the game's content path ever writes into `Assets/`.
2. **The registry is a plain `ContentId` (a string) to entry map, and the store is async-shaped but
   synchronous underneath.**  No Addressables, no GUID-based asset database at runtime; the
   deterministic GUID exists only so the *Editor* can reconnect authoring references.

Everything in `Slipstream.Content` is engine-free (`noEngineReferences`, and
[tools/contenttests](../tools/contenttests) compiles the same sources with no Unity assemblies at
all).  Unity types appear only in `Slipstream.Game` (hydration) and `Slipstream.Editor` (audit,
wizard).

## 1. Assembly split

| assembly | what lives there | Unity types? |
|---|---|---|
| `Slipstream.Content` | `.RES` reader, `.TRD`/`.TRC` readers, record layouts, ISO 9660 reader, source picker, cache + manifest, registry, store | no |
| `Slipstream.Sim` | `GameplayTables` (the MATHS.BIN layout - **the only** MATHS.BIN parser), gameplay constants | no |
| `Slipstream.Game` | `ContentSettings` (the ScriptableObject that stores paths), `ContentRuntime`, `ContentHydrator` | yes |
| `Slipstream.Editor` | `BuildAudit`, the content wizard window, the track/ship viewer (second slice) | yes |
| `Slipstream.Tests` | EditMode: audit (both directions), reader smoke, cache, registry over the real archive | yes |

`GameplayTables` stays in `Sim`: the registry resolves the `maths.bin` entry to *bytes*, and the
simulation-side caller parses them with `GameplayTables.TryFromMathsBin`.  The layout is documented
once, in [formats/constants.md](./formats/constants.md); the content layer never re-implements it.

## 2. Reader API and error codes

User-supplied bytes are never trusted, so every reader **returns a result and does not throw on bad
data**.  Exceptions are reserved for programmer errors (a null argument) and I/O failures from the
operating system.

```csharp
public enum ContentError
{
    None = 0,
    NotFound,              // the path does not exist or is not a file
    TooShort,              // shorter than the format's smallest legal structure
    BadTrailer,            // the last dword does not name a directory inside the file
    BadDirectory,          // the count/directory does not fit between the directory word and EOF
    BadHeader,             // a track/record header word is impossible (no first slot, no records)
    SlotOutOfRange,        // a slot neighbour points outside the slot pool
    BoxOutOfRange,         // a box reference or chain leaves the .TRC entry
    EntryCountImplausible, // 0 entries, or more than the directory can hold (cap 65535)
    EntryOutsideData,      // an entry's offset + size leaves the data area [0, directoryOffset)
    EntriesNotContiguous,  // the payload is flat: entry[i].offset must equal entry[i-1].end
    LastEntryNotAtDirectory, // the last entry must end exactly at the directory offset
    NameNotPrintable,      // a decrypted name/extension is not a legal 8.3 ASCII name
    UnknownExtension,      // an extension outside the known catalogue
    DuplicateName,         // two entries resolve to the same id
    UnsupportedEntryType,  // the type word is not 2 (the only value the shipped archives use)
    SizeMismatch,          // the header's size word disagrees with the entry's length
    BadFormat,             // a track header word is not the documented value
    ValueOutOfRange,       // a value outside its field's range (e.g. a palette component > 0x3F)
    MissingEntry,          // a required entry is absent (names the entry)
    SourceUnsupported,     // a directory without an archive, an unknown file, an ISO without SLIPCD.RES
    IsoNotIso9660,         // no primary volume descriptor at sector 16
    IsoEntryMissing,       // the ISO has no such 8.3 name in its root directory
    CacheIncomplete,       // a manifest exists but a listed file is missing or its size changed
    ManifestCorrupt,       // the manifest's own grammar does not parse
    CacheWriteFailed,      // the cache could not be written (I/O)
}

public sealed class ContentProblem   // the structured answer to "why"
{
    public ContentError Code { get; }
    public string Message { get; }        // human text, always contains the path/entry
    public string Path { get; }           // the offending file, if any
    public string EntryName { get; }      // the offending entry, if any
    public int EntryIndex { get; }        // -1 when not an entry
}

public readonly struct ContentResult<T>  // Ok / Problem, never both
{
    public bool Ok { get; }
    public T Value { get; }
    public ContentProblem Problem { get; }
}
```

### `ResArchive` - the `.RES` container

```csharp
public sealed class ResArchive : IDisposable
{
    public static ContentResult<ResArchive> Open(string path);
    public static ContentResult<ResArchive> Open(Stream stream, long baseOffset, long length, string label,
                                                 IDisposable owner = null);   // an ISO extent
    public static ContentResult<int> Detect(string path);                     // the audit's structural test
    public string Label { get; }              // file name or the ISO's 8.3 name
    public long Length { get; }               // the archive region's length
    public long DirectoryOffset { get; }      // == base + the trailer's offset
    public int Count { get; }
    public bool NamesEncrypted { get; }
    public IReadOnlyList<ContentEntryInfo> Entries { get; }

    public ContentEntryInfo? Find(ContentId id);
    public ContentResult<byte[]> Read(ContentEntryInfo entry);
    public ContentResult<byte[]> Read(ContentId id);
    public ContentResult<string> ComputeSha256();   // hex of the archive region only
}

public readonly struct ContentEntryInfo
{
    public ContentId Id { get; }        // "can.trd"
    public string Name { get; }         // "CAN     " - the eight raw bytes, space padded
    public string Extension { get; }    // ".TRD"
    public uint Type { get; }           // 2
    public uint Offset { get; }         // relative to the archive's start
    public uint Size { get; }
    public string FileName { get; }     // "CAN.TRD"
}
```

**Validation order** (each step returns the first failure, with the index/offset in the message):

1. the file exists and is at least 8 bytes (`TooShort`);
2. the trailer dword is `>= 8` and `<= Length - 4`, and 4-aligned (`BadTrailer`);
3. the directory word's count is 1..65535 and `DirectoryOffset + 4 + 0x1C * count <= Length`
   (`BadDirectory`, `EntryCountImplausible`);
4. per entry: decrypt the 16 bytes at `+0x04` with `SOFTWAREFINERY` when bit 31 of the count word is
   set; the 8 name bytes must be printable ASCII, non-empty after trimming, with no path separator
   and no dot; bytes 8..11 must be one of the known extensions; bytes 12..15 must decrypt to zero
   (`NameNotPrintable`, `UnknownExtension`, and `UnsupportedEntryType` for `type != 2`);
5. duplicates are rejected (`DuplicateName`);
6. the data area is flat and complete: entries are contiguous in directory order starting at 0 and
   the last entry ends exactly at `DirectoryOffset` (`EntriesNotContiguous`,
   `LastEntryNotAtDirectory`, `EntryOutsideData`).

The known extension catalogue (19 values, measured on `SLIPCD.RES` and `SLIPSTRM.RES`):

```
.SMP 980  .SPR 886  .SHP 280  .ST0 52  .ST1 52  .ST2 52  .ANN 32  .MAT 23  .FNT 18  .ART 11
.TRC 10   .TRD 10   .TRK 10   .CAM 10  .PAL 10  .HMP 7   .BNK 2   .ZON 2   .BIN 1 (`SLIPCD` only)
```

Structure measurements the tests assert (`SLIPCD.RES`, the CD archive, is the one the game uses):

| file | bytes | directory | entries | notes |
|---|---:|---:|---:|---|
| `SLIPCD.RES` | 58 778 788 | `0x37FD8DC` | 2 448 | the only archive with `MATHS   .BIN` (40 972 = `0xA00C` bytes) |
| `SLIPSTRM.RES` | 58 737 788 | `0x37F38D0` | 2 447 | identical minus MATHS.BIN |
| `SLIPMED.RES` | 14 531 362 | `0xDD1806` | 1 491 | 24 `.SMP` of 980 |
| `SLIPMIN.RES` | 11 592 | `0x2D08` | 2 | two `.FNT` |

### `TrackSlotGraph` / `TrackBoxTable` - `.TRD`/`.TRC`

```csharp
public static ContentResult<TrackSlotGraph> TrackSlotGraph.Parse(byte[] trd);
public static ContentResult<TrackBoxTable>  TrackBoxTable.Parse(byte[] trc);

public sealed class TrackSlotGraph
{
    public int Size, Format;            // == entry size, 0x000A
    public ushort First, Last, PoolEnd;
    public IReadOnlyList<TrackSlot> Slots;          // every 0x22-aligned record inside [pool start, PoolEnd)
    public TrackSlot SlotAt(int offset);
    public List<int> WalkRoute();                   // the documented heading walk, offsets
    public ContentResult<int> Validate(int boxTableLength);  // offsets and box references in range
}

public readonly struct TrackSlot
{
    public int Offset, Type;  public ushort BoxOffset;
    public int Neighbour0, Neighbour1, Neighbour2;         // slot offsets, 0 = none
    public int NeighbourMesh0, NeighbourMesh1, NeighbourMesh2;
    public TrackVector3 Origin;                            // x, y, z as raw 16.16 ints
    public ushort TrailingOffset, Flags;
}

public sealed class TrackBoxTable
{
    public int Size, Format, BoxPoolEnd;
    public TrackBox BoxAt(int offset);
    public ContentResult<int> Validate();
}

public readonly struct TrackBox
{
    public int Offset; public ushort Size, VertexPoolOffset, PanelOffset, Unknown6;
    public short XLo, XHi, YLo, YHi, ZLo, ZHi;   // 1/64 of a 1/1024 world unit
}
```

Three further measured corrections, encoded in the readers: the `.TRD` word at `+0x02` is the
**offset of the group table's count** (`+0x02` was read as a "format word" - it only equals `0x000A`
because the header is ten bytes), the group records are variable-size and one per `.TRK` scenery leaf
(`TrackGroupTable`, 330 groups, 1 206 slot records), and the `.TRC` word at `+0x06` is likewise the
offset of a **variable-size box table** (1 211 boxes, tiling every box pool exactly - HAWAII's table is
at `0x2EEA`, not `0x0A`).

The walk is the one proven in [formats/track.md](./formats/track.md) and against the running game:
pick the unused neighbour with the highest dot product against the current heading (a visited
candidate is penalised by 0.5).  The reader's proof is that NORWAY's route reproduces the recorded
59-slot route character for character and CAN's walk ends at `0x10CE`.

Two measured corrections to the byte map, both encoded in the reader:

* the slot type is not `0..5`: the ten tracks use `0..31`;
* the `.TRC` word at `+0x06` is `0x000A` on nine tracks and `0x2EEA` on HAWAII, whose boxes parse
  with the same layout, so the reader records it (`Format`) and does not gate on it.  The size word,
  the box-pool end and every referenced box still have to hold together (`SizeMismatch`,
  `BoxOutOfRange`).

### `TrackGeometry` - the `.TRC` geometry a box points at

The box table says *where* each box is; the box's own two offsets say what it looks like.  They were
read as "next box" / "mesh offset" until the geometry was decoded - a watchpoint on the NORWAY copy
named the culling walker (`fn_0003c324`) and the vertex reader `FUN_00038867` reads a vertex out of
`word[box+2]`.  The reader is the only way in, because the pools are **not** a flat array:

```csharp
public static ContentResult<TrackGeometry> TrackGeometry.Parse(
    byte[] trc, IReadOnlyList<int> boxOffsets, string label = "track geometry");  // the slots' boxes

public sealed class TrackGeometry
{
    public IReadOnlyDictionary<int, TrackBoxGeometry> Boxes;   // keyed by the box offset
    public int PanelCount, VertexCount;                        // 8 850 / 10 992 over the ten tracks
}
public readonly struct TrackBoxGeometry
{
    public TrackVertexPool Pool;        // +0x02: u16 count + count x 6-byte i16 x,y,z (1/1024)
    public IReadOnlyList<TrackPanel> Panels;   // +0x04: u16 count + count panels
}
```

A panel is `u16 kind` (bit 15 = wide/textured corners, low 15 bits = how many), three `i16` normal
components in 1/16384, a flags byte, a `.MAT` record index and the corners at `+0x0C`.  The corner
payload is `count` u16 vertex indices **followed by** `count` (i16 u, i16 v) texture coordinates in
1/16384 - two parallel arrays, not `count` records of `(index, u, v)`; every index is inside the box's
own pool and every coordinate inside `[0, 0x4000]` across 8 850 panels.  [TrackMeshBuilder](../../Slipstream%205000/Assets/Scripts/Game/Content/TrackMeshBuilder.cs)
turns those into one `Mesh` per track - see [formats/trc-geometry.md](./formats/trc-geometry.md),
"the corner payload" and "the mesh".

### `TrackTree` - the `.TRK` scenery tree

The fourth track file is the binary tree the renderer culls:
[formats/trk.md](./formats/trk.md).

```csharp
public static ContentResult<TrackTree> TrackTree.Parse(byte[] trk, string label = "track scenery");

public sealed class TrackTree
{
    public int Size, BoxTableOffset, VertexTableOffset;
    public int Unknown02, Unknown04, Unknown06, Unknown08, Unknown0A, Unknown10;   // kept verbatim
    public TrackVector3 Facing;                 // +0x12: unit vector in 1/16384
    public IReadOnlyList<TrackVector3> Grid;    // +0x18: the ten 16.16 starting positions
    public byte[] UnknownMid;                   // +0x90: 32 bytes, not decoded
    public IReadOnlyList<TrackVector3> StartLine;  // +0xB0: the segment through grid slot 0
    public IReadOnlyList<TrackTreeNode> Nodes;  // 24-byte records, in file order
    public IReadOnlyList<TrackVertex> Vertices; // 8-byte records, in file order
    public TrackTreeNode NodeAt(int offset);
    public IReadOnlyList<TrackVertex> CornersOf(TrackTreeNode node);
}
```

`Parse` refuses a tree that does not tile the entry, a corner that is not a vertex record, and a node
that a branch reaches twice or not at all - the three assumptions the game's own walkers make.  The
vertices are **lattice indices**, not positions: the renderer resolves them through a table it builds
per frame, so the reader hands back the indices and never invents world coordinates.

### `CameraFile` - the `.CAM` camera stations

Every track carries 720 bytes: 60 records of three `i32` 16.16 positions, a first dword of `-1` marking
an empty slot ([formats/cam.md](./formats/cam.md)).  The race view copies the entry to `0x42E1C` with a
fixed `0x2D0`-byte move and then keeps the station nearest the subject, so the reader is small and
does the same: `CameraFile.Parse(byte[])` plus `Nearest(x, y, z)`.

### Records - `0x4E` driver, `0xAE` entity

```csharp
public static ContentResult<DriverRecordTable> DriverRecordTable.Parse(byte[] block); // count + stride
public readonly struct DriverRecord
{
    public int Index;                 // 0-based record number
    public uint Flags, Cash;          // +0x00, +0x04
    public ushort FieldIndex;         // +0x0A
    public bool Finished;             // +0x0D
    public ushort LapMs;              // +0x0E
    public uint TotalMs;              // +0x12
    public ushort BestLapMs;          // +0x16
    public int EntityHandle;          // +0x1A
    public uint Progress;             // +0x1C
    public ushort Lap, Backwards, Rank, Rank2, Slot;
    public int EngineDamage, ControlDamage;   // 16.16, +0x2A/+0x2E
    public ushort FooterA;            // +0x4A
}

public static ContentResult<EntityRecordList> EntityRecordList.Parse(byte[] block); // head + 0xAE stride
public readonly struct EntityRecord
{
    public int Handle;                // the record's byte offset in the list
    public int LiveCount; public uint Next, Previous;
    public TrackVector3 Position;     // +0x14/+0x18/+0x1C, 16.16
    public uint DriverRecord, Speed, State, Handler, HandlerArgument, Power, Fire1, Fire2;
}
```

Both are pure layouts with no arbitration: the test on a real dump (when one is present under
`build32/`) checks the numbers [formats/records.md](./formats/records.md) records.

`+0xD0` ("the slot pointer") is **not** exposed: it lies past the `0xAE` stride, so the reference
script that read it was reading into the next record.  The field needs a re-measurement before a
reader may claim it.

## 3. The source picker

```csharp
public enum ContentSourceKind { Folder, IsoImage, LooseMaths }
public sealed class ContentSource : IDisposable
{
    public static ContentResult<ContentSource> Locate(string path);   // file or directory
    public ContentSourceKind Kind { get; }
    public string Root { get; }            // the directory or the image
    public string ArchivePath { get; }     // the resolved .RES (folder/ISO), null for loose
    public string ArchiveName { get; }     // "SLIPCD.RES"
    public ContentResult<ResArchive> OpenArchive();   // a file stream or an ISO extent
}
```

`Locate` accepts:

* a **directory** (a GOG install, a mounted CD, an extracted CD): look for
  `SLIPCD.RES`, `SLIPSTRM.RES`, `SLIPMAX.RES`, `SLIPMED.RES`, `SLIPMIN.RES` in that order
  (case-insensitively); `SLIPCD.RES` first because it is the only archive with MATHS.BIN.  If no
  archive is present but a `MATHS.BIN` is, the source is `LooseMaths` and the caller is told
  `MissingEntry` when anything else is asked for.
* a **file**: `.RES` → that archive; a `.BIN` whose bytes parse as MATHS.BIN → `LooseMaths`;
  otherwise try it as an **ISO 9660 image** (a primary volume descriptor at sector 16 whose root
  directory holds `SLIPCD.RES`).

`Iso9660Volume` is deliberately minimal: sector size 2048, LBA 16 for the PVD, the root directory
record at PVD+156, walk the root's directory records (`;1` stripped), ignore Rock Ridge/Joliet, and
expose `(offset = extent LBA * 2048, length)` for a file.  That is all that is needed to find and
read a 58 MB archive inside a CD image.

Required entries (`ContentRequirements.V1`): `MATHS   .BIN`, and for each of the ten track names
(`CHICAGO CAN NEWYORK AMAZON EGYPT LONDON NORWAY HAWAII TOKYO CAVE`) the `.TRD`, `.TRC`, `.TRK`,
`.CAM`, `.MAT`, `.PAL` entry and the `.ANN` when the archive has one (`CAN` has none).  Tier B adds
its asset sets when the decoders exist.  A missing requirement is reported as `MissingEntry` with
the entry's file name, never as a silent skip.

In the Editor the picker is `Slipstream.Editor.ContentSetup`: the menu item *Slipstream/Extract
original content...* asks for the folder and extracts, and `ContentSetup.Extract(sourcePath,
cacheRoot)` is the scriptable form (`unity command test`/`script eval` use it).  The settings asset it
creates (`Assets/Scripts/Content/ContentSettings.asset`) holds the two paths and nothing else; the
audit scans it like any other asset.

## 4. The cache and its manifest

```
<root>                          %LOCALAPPDATA%\Slipstream 5000\content  (SLIP_CONTENT overrides;
                                                                         a player: `content` beside the exe)
  settings.txt                  one line: the source path last used (advisory, not authority)
  <sourceKey>\                   sourceKey = the first 16 hex chars of SHA-256(the archive region)
    manifest.txt
    entries\CAN.TRD             the extracted entries (Tier A + MATHS today)
    entries\MATHS.BIN
```

`SLIP_CONTENT` **replaces `<root>`** (not the subdirectory), so tests get a private cache with
`SLIP_CONTENT=<temp dir>`.  It is read once per process by `ContentCache.DefaultRoot`.

`ContentPaths.DefaultRoot()`'s order is `SLIP_CONTENT`, then `ContentPaths.GameRoot`, then
`%LOCALAPPDATA%\Slipstream 5000\content`.  The Editor leaves `GameRoot` null so a checkout's cache
never lands in the project; a player sets it once to **`content` beside `Slipstream.exe`**
(`ContentPreview.PortableCacheRoot`, next to the `game` folder the original files were dropped
into), so a built game carries everything it extracted with it and stays portable (section 6).

`manifest.txt` is UTF-8 (ASCII), LF-terminated, and is written to `manifest.txt.tmp` then moved, so a
directory that has a manifest is complete.  Grammar (`#` starts a comment; every value is
space-separated; hex has a `0x` prefix):

```
slipstream-content 1                       # format version of this file
reader 1                                   # the ContentReaders version that wrote it
source-kind folder | iso | loose
source-path C:\Games\Slipstream 5000\SLIPCD.RES
archive-name SLIPCD.RES
archive-bytes 58778788
archive-sha256 3b1f...                     # of the archive region, lowercase hex
entry 0 REFINERY .SMP 0x0 0x1a6e8          # index, trimmed name, extension, offset, size
entry 1 MINEDROP .SMP 0x1a6e8 0x2134
...
extracted CAN.TRD 0x2e66 0x8c0e <sha256>   # file name, size, sha256 of the extracted file
extracted MATHS.BIN 0xa00c <sha256>
```

A second run is a **no-op** when the manifest's `reader` equals `ContentReaders.Version` and its
`archive-sha256` equals the source's hash and every `extracted` file exists with the recorded size.
Anything else re-extracts *all* listed entries into the same directory and rewrites the manifest (the
directory is keyed by the hash, so a different archive lands in a different directory).

`ContentCache.Extract` reports progress through `IProgress<ContentProgress>`:

```csharp
public readonly struct ContentProgress { public string Stage; public string Entry; public int Done; public int Total; }
```

and returns `ContentCacheResult { ContentCacheStatus Status; string Directory; string ManifestPath; }`
with `Status` = `Created`, `AlreadyCurrent` or `Repaired`.  A missing required entry fails with
`MissingEntry` **before** anything is written.

`ContentStore` is the runtime face of the cache:

```csharp
public interface IContentStore
{
    Task<ContentResult<byte[]>> ReadAsync(ContentId id);            // completes synchronously today
    bool TryRead(ContentId id, out byte[] bytes, out ContentProblem problem);
    string ExtractedPath(ContentId id);                            // null when not extracted
    ContentRegistry Registry { get; }
}
```

The `Task`-returning member is the shape hydration components use.  Today it returns
`Task.FromResult(...)`; a later background/AssetBundle layer can replace the implementation without
touching a scene, which is the whole point of putting it on the interface now.

## 5. The ID registry

`ContentId` is the stable name and the only thing a scene stores:

```csharp
public readonly struct ContentId : IEquatable<ContentId>
{
    public string Value { get; }        // canonical lowercase: "can.trd", "maths.bin"
    public string Name { get; }         // "CAN"
    public string Extension { get; }    // ".TRD"
    public Guid Guid { get; }           // deterministic, see below
    public static ContentId FromEntry(string name, string extension);
    public static bool TryParse(string value, out ContentId id);
}
```

* **Canonical form**: `TrimEnd(name).ToLowerInvariant() + extension.ToLowerInvariant()`; the
  extension keeps its dot.  A name/extension pair is unique in every shipped archive (measured), so
  the id is unique too.
* **Deterministic GUID**: the first 16 bytes of `SHA-256("slipstream:" + Value)`, with version 5 and
  the RFC 4122 variant bits set, so every machine that extracts the same archive derives the same
  GUID and an editor reference reconnects without repair.  It is only ever used *inside the
  Editor*; the player stores the string.

```csharp
public sealed class ContentRegistry
{
    public static ContentRegistry FromArchive(ResArchive archive);
    public int Count { get; }
    public IEnumerable<ContentId> Ids { get; }
    public bool TryGet(ContentId id, out ContentEntryInfo entry);
    public IReadOnlyList<ContentId> Missing(IEnumerable<ContentId> required);
}
```

The registry holds **every** entry of the archive (2 448 on `SLIPCD.RES`), not just the extracted
ones: the manifest makes the ids and offsets cheap, and a later decoder can ask for an entry that
was not extracted yet.

## 6. Hydration, and the baked-asset layer

The player is the constraint: it must not contain a byte of the original data, so the scene cannot
*serialise* the mesh, material, sprite or font it shows.  It serialises the **content id** and an
ordinary Unity reference that is null in the player and real in the Editor:

```csharp
public abstract class ContentHydrator : MonoBehaviour
{
    [SerializeField] string assetId;      // "racer0.shp" - the only thing the player needs
    protected abstract void OnContent(ContentId id, byte[] bytes);
    // OnEnable -> ContentRuntime.Store.ReadAsync(id) -> OnContent; a missing id logs a named error.
}
```

The reference next to it is the normal one - `MeshFilter.sharedMesh`, `MeshRenderer.sharedMaterials`,
`Image.sprite`.  `ContentBaker` fills them from the extracted cache into `Assets/Generated/`
(git-ignored, deterministic GUIDs per id), and `ContentBuildStripper` (`IProcessSceneWithReport`)
nulls every reference under that folder in each packed scene, in memory.  So the Editor authors real
assets - a mesh you can move, a material you can tune, a canvas you can lay out - and the player
rehydrates those objects at load.  The design, the folder layout and the strip's rationale are
[asset-pipeline.md](./asset-pipeline.md).

`ContentSettings` (a ScriptableObject in `Assets/Scripts/Content/`) stores **paths only**:
`sourcePath` and an optional `cacheRootOverride`.  It never holds bytes, and no generated original
asset is ever placed next to it.  A scene's content state is the `assetId` string plus the baked
reference the strip removes.  `ContentRuntime` is the static facade that turns the settings into an
open `ContentStore` (and remembers `LastProblem` when it cannot); nothing else in the game opens a
file from the user's copy.

One baked asset type is worth a sentence here because it looks like an exception and is not: a baked
font asset (glyph table, atlas, material in one file) is stripped by the same folder rule as a mesh,
so the player holds the id and `TmpFontHydrator` rebuilds the font from the user's `.FNT`.  Nothing
ships from `Assets/Generated/`, and `BuildAudit` has no special case; see
[asset-pipeline.md](./asset-pipeline.md) sections 4-6.

### The player's `game` folder and the boot screen

A built player has no settings asset (`Resources.Load<ContentSettings>` finds none) and normally no
`SLIP_CONTENT_SOURCE`, so its source is the folder the player is told to fill: **`game` beside
`Slipstream.exe`** (`ContentPreview.DroppedGameFolder`; `Application.dataPath` is the `_Data` folder
inside the executable's folder).  `ContentPreview.ResolveSettings` keeps its order - the settings'
`sourcePath`, `SLIP_CONTENT_SOURCE`, then a guess - and the guess is `res/game` in a checkout and
`<exe folder>\game` in a player; a missing `game` folder is created, so the path the screen names is
one that exists.  The cache is the player's own too: `ContentPaths.GameRoot` is set to `<exe
folder>\content` (section 4), so a copied build folder carries `game` in and `content` out and needs
nothing from `%LOCALAPPDATA%`.  `SLIP_CONTENT_SOURCE` and `SLIP_CONTENT` still override both.

That first start is the only part that is not instant, so `00_Boot` carries `ContentBoot`
([ContentBoot.cs](../../Slipstream%205000/Assets/Scripts/Game/Content/ContentBoot.cs)): a black screen
with the title and one line naming the stage the cache reports (`hash` -> "Reading SLIPCD.RES ...",
`extract` -> "Extracting CAN.TRC   7 / 62", ...).  The extraction runs on a `Task` and its
`IProgress<ContentProgress>` reports go into a queue the coroutine drains every frame - the cache
writes from the worker, the label is only touched on the main thread - and when the store is open the
scene goes on to `11_Menus`.  A fresh install has an empty `game` folder, so the line says what is
missing in the player's words (the folder's own path, the problem's code rather than the reader's
sentence) and waits for **Space to look again or Escape to quit**: the files can be copied in
without restarting, and Escape is the only way out of a missing-source boot (the original's boot
just sat on its DOS prompt).  The boot face is TMP's default font - the menu's font is one of the
things being extracted - at 9/4 px (title/status) against the 320x240 reference; the earlier 18/8
filled the frame with the message.

`SLIPSTRM.EXE` is a hard requirement beside the archive (`ContentBoot.HasMachineExecutable`): the
races and the track previews boot the original machine from it (`MachineHost`), so a `game` folder
holding only `SLIPCD.RES` would extract and open the front end and then have no machine.  The boot
therefore checks the folder before it opens anything: with the archive present and
`SLIPSTRM.EXE` absent the same black screen says so
(`ContentBoot.MissingExecutableText` - the file, the folder and the Space/Escape line) and
stays there, looking again on Space.  An empty folder still gets the extraction failure's
"no SLIPCD.RES (the game's data) in that folder" message, which names the folder too.

### The machine's own folder (`MachineRoot`)

The guest executable runs in a DOS directory and resolves every file name against it (the plugin's
`dos32.c`): measured with `SLIP_TRACE_DOS=1` on the recompiled guest, a boot opens `config.ini`,
`hmidrv.386`, `hmimdrv.386`, `C:\SLIP5000\SLIPSTRM.RES` and `C:\SLIPCD.RES`.  Each is a hard
requirement of the original program, not of the port:

| file | what happens without it (measured in the harness) |
|---|---|
| `CONFIG.INI` | the guest prints *"ERROR: The file CONFIG.INI is missing. Please run INSTALL."* and exits (`INT 21h 4Ch`, code 0) - before any window |
| `HMIDRV.386`, `HMIMDRV.386` | the SOS loader prints *"ERROR: Couldn't initialise sound driver: HMI*.386 File Open Failure."* and exits (code 1); they are the SB16 and AdLib driver modules whose bytes the guest loads into DPMI blocks and the interpreter runs (`tools/README.md`) |
| `SLIPSTRM.RES` | *"CD or file is missing. Please correct problem and try again."* and exit (code 1) - the installed archive the guest opens in `C:\SLIP5000\` |
| `SLIPCD.RES` | the same message: the CD archive, where `MATHS.BIN` lives, is opened from `SourcePath` |

Because the boot now stops at the first missing one, the 2026-12-21 build (with a `game` folder
holding only `SLIPCD.RES` and `SLIPSTRM.EXE`) could not boot the machine at all: the race fixture
capture failed (`the machine did not reach 0x586f2 (the program returned to DOS)`) and the race
fell back to the stale `.simrec` trace.

The port therefore supplies the two files that are data, not original binaries - the same choice it
already makes for `SLIPSTRM.CFG`/`SLIPSTRM.SAV` - and prepares its own DOS folder for the machine
(`MachineRoot.Prepare`, `<cache root>\machine`, i.e. `build\content\machine` in a player and
`%LOCALAPPDATA%\Slipstream 5000\content\machine` in the Editor):

* `CONFIG.INI` is written by the port with the shipped reference install's values
  (`MachineRoot.ConfigText`: `SoundCard=0xe015`, `SoundPort=0x220`, `SoundIRQ=7`, `SoundDMA=1`,
  `MusicCard=0xa002`, `MusicPort=0x388`, `Language=English`, `SourcePath=C:\`,
  `DestinationPath=C:\`, `Installation=Maximum`, `CDTransferRate=1618` - docs/formats/constants.md
  section 11) so the guest's sound card is the one the plugin models.  **The line endings must be
  CRLF**: the shipped file is 230 bytes and the guest's INI reader takes the same text with bare LF
  as no settings at all - the sound card stays 0, the guest skips the SOS sound install (`HMIDRV.386`
  is never opened, no sound module, no voices, so `RaceAudio` has nothing to play) and never applies
  its keyboard control fallback.  That LF mistake was the "no sound effects and no steering" of the
  2026-12-21 build;
* `SLIPSTRM.CFG` is the machine's saved configuration (`MachineRoot.BuildMachineConfig`), which the
  guest opens during boot and validates with a CRC-16 (poly 0x8408 reflected, init 0xFFFF, no final
  inversion, low byte first) over its 0x64D bytes; a missing file or a bad CRC is ignored and the
  image's defaults stay.  The port takes the block from the player's own image (the 0x64D bytes at
  flat offset 0x4924D of `OriginalMachine.BuildImage(SLIPSTRM.EXE)`: the header text, the option
  words and the fastest-lap tables - none of them imported from the shipped `SLIPSTRM.CFG`) and
  rewrites the two 16-byte control records at block offsets 0x6D / 0x7D (image 0x492BA / 0x492CA)
  to the port's keyboard records (`ControlBinding.Player1KeyboardDefault`/`Player2Default`:
  scheme 0, arrows, Space/Alt/Ctrl; and O/P/Q/A, M/X/Z).  With those records the bare boot has a
  working keyboard scheme.  **Device schemes are the host's**: `MachineHost.ApplyConfigurationWords`
  writes both records into guest RAM from the effective session bindings right after the open
  (and again when the walk reaches the race), `ControlBinding.MachineRecord` keeping a joystick
  binding's joystick scheme - the guest's joystick branch then reads the plugin's gameport model
  at port 0x201 (docs/formats/configuration.md, "Machine-path controls and the gameport") instead
  of the keyboard keys.  Before that model existed the port answered 0x201 as "no joystick"
  (`0xf0`), the image's own record (Joystick 1) could not steer at all, and the keyboard records
  here were the only way to move the craft - which routed a gamepad through the guest's keyboard
  ramp (`FUN_00059A05`).  Measured in the editor 2026-12-21 with the prepared folder:
  the guest's record at 0x492BA reads `00 00 4B 00 4D 00 48 00 50 00 39 00 38 00 1D 00`, the sound
  flags `0x4AEB8..A` go from `01 00 00` to `01 01 01` once the race steps (bank installed, sound
  enabled, engine loops wanted), and `SetControls(Throttle|Fire|Right)` gives `[0x54420] = 0x4000`,
  `[0x54424] = 3`; the same probe without `SLIPSTRM.CFG` left `[0x54420..24]` all zero with the
  keyboard keys held;
* the installed archive `SLIPSTRM.RES` is the player's own when the folder has one, otherwise the
  player's `SLIPCD.RES` under that name - the two archives differ by one entry (`MATHS.BIN`) and a
  copy of the CD archive boots and runs as the installed one (measured in the harness);
* `SLIPCD.RES` and the two drivers are hard-linked from the player's folder (copied when the cache
  root is on another volume, as in the Editor); the player's `game` folder is never written to.
  The machine keeps its DOS handles open for the life of the process, so a second race calls
  `Prepare` with the same files and every step finds them already in place (nothing to rewrite).

What the player still has to supply is four files - `SLIPCD.RES`, `SLIPSTRM.EXE`, `HMIDRV.386`,
`HMIMDRV.386` - because the machine loads and runs the two driver binaries.  The boot screen names
whichever is missing: `ContentBoot.MissingSourceText` (nothing there yet, all four listed),
`MissingExecutableText` (`SLIPSTRM.EXE`) and `MissingDriversText` (`HMIDRV.386`/`HMIMDRV.386`).
`RaceSession`, `MenuController` and `TrackPreviewScreen` hand `MachineRoot.Prepare(source)` to
`MachineHost` as its resource root.  Measured in the Editor (2026-12-21): a folder holding only the
four files prepared its machine folder and `MachineHost.StartFromFixture` captured a Practice race
fixture (`Ready`, 1 520 507-byte `race-0x11.slips32`).

Measured on `build\Slipstream.exe` with `res/game` behind `build\game` (2026-12-16): the first frame
of `00_Boot` reported "Reading SLIPCD.RES ..." for ~0.4 s (58.8 MB hashed, 70 entries written to
`build\content\4fa29a38e3697721\entries`), then the menu came up with `MENUFONT`/`GARWEAP`/
`RESULTS` rebuilt from the archive.  With the folder empty the message screen stays up, and after
copying `SLIPCD.RES` and `SLIPSTRM.EXE` in, one Space press went straight to the main menu.

## 7. The build audit

`BuildAudit.Run(repoRoot)` returns a list of findings; each finding names the rule, the path and what
was found.  The EditMode test asserts the list is empty, and a second test proves the audit *fires*.

| rule | what it checks |
|---|---|
| `tracked-extension` | `git ls-files` (fallback: a walk that skips `res/`, `re/`, `build*/`, `Library/`, ...) contains no `.RES .EXE .GDV .SHP .SPR .SMP .PAL .TRD .TRC .TRK .CAM .ANN .FNT .ART .HMP .ZON .BNK .ST0/.ST1/.ST2`.  `.MAT` is **not** in the list: Unity uses it for materials, so an original `.MAT` is caught by its content instead |
| `asset-signature` | every file under `Assets/` except C# and Markdown source contains none of the original signatures, searched **case-sensitively as the archive stores them**: `SOFTWAREREFINERY`, `REFINERY.SMP`, `MINEDROP.SMP`, `BLASTER .SMP`, `CAN.TRD`, `CAN.TRC`, `NORWAY.TRD`, `MATHS   .BIN`.  A scene's lowercase `"can.trd"` id is *not* a signature - it is the intended way to name the content |
| `asset-archive` | every non-source file under `Assets/` that `ResArchive.Detect` accepts as a `.RES` (the trailer/directory shape), so a renamed archive is caught |
| `build-report` | when `BuildReport.GetLatestReport()` exists: no packed asset has an original extension, none comes from an original-content folder, **none comes from `Assets/Generated/`** (a baked mesh, material, sprite, prefab or font the strip missed), and none is rooted outside the project (`Path.IsPathRooted` or a `..` segment) |
| `tracked-generated` | `git ls-files` contains nothing under `Assets/Generated/`: the baked assets are a local derivative of the user's copy, never a repository file |
| `player-data` | for every `*_Data` directory under `build/` and `Slipstream 5000/Builds`: the same signature and `asset-archive` tests as `Assets/` |

The rule names in a finding are `asset-extension`, `asset-signature`, `asset-archive`,
`asset-unreadable`, `player-data-extension`, `player-data-signature`, `player-data-archive`,
`build-report`, `tracked-extension` and `tracked-generated`; the finding's `Path` is absolute, and
`Summary` prints every finding one per line.

The two directions are both tests: `AuditIsCleanOnThisRepository` and
`AuditDetectsACopiedArchive` (copies `res/game/SLIPMIN.RES` to `Assets/__audit_probe/SLIPMIN.RES`
and the same bytes to `disguised.bin`, requires one finding from the extension rule and one from the
content rule, then deletes both in `finally` and requires the audit to be clean again).  The
player-data half was verified the same way by hand: copying `SLIPMIN.RES` into
`build/Slipstream_Data/planted.bin` produced
`player-data-archive: ...\planted.bin - the file parses as a .RES archive with 2 entries`, and
removing it restored a clean audit (no findings, `player data scanned`).

## 8. Tests

| suite | runner | covers |
|---|---|---|
| [tools/contenttests](../tools/contenttests) | `dotnet test`, no Unity | every reader against the real archives, the rejection cases, the ISO reader on a synthesised image, the manifest round trip, the cache's second run and repair, the registry, the deterministic GUID, the `.PAL` decoder against the game's palette buffer, the `.SHP` decode against the game's own mesh copy and the `.MAT` decode against its runtime table, the `.SPR` decode against the game's own framebuffer, the `.ST` string tables (chain, tag sets, CP437), the `.FNT` fonts (all 18 cells, the "One Player" glyph-offset sequence, the letter shapes), and the baked-asset path prefix and role GUIDs (83 tests) |
| `Slipstream.Tests` (EditMode) | `unity command test run` | the build audit both ways, the registry over the real `SLIPCD.RES`, a cache extraction into a temp root, MATHS.BIN through `GameplayTables`, the track readers, the ship mesh and its palette LUT, the asset pipeline - baked GUIDs, bake/rehydrate parity for mesh, sprite and font, the baked glyph colours, strip (27 tests) |
| [tools/simtests](../tools/simtests) | `dotnet test` | unchanged; the proof that `Sim` is engine-free (28 tests) |

The strong proofs are inherited from the formats docs and must keep holding:

* `SLIPCD.RES` → 2 448 entries, directory `0x37FD8DC`, flat payload, `MATHS   .BIN` 40 972 bytes,
  `Refinery` at offset 0, `CAN.TRC` at `0x1C82CF`;
* the extracted MATHS.BIN equals `GameplayTables.Generate()` entry for entry;
* NORWAY's walk equals the 59-slot route recorded from the running game; CAN's ends at `0x10CE`;
* a `.RES`/entry read is byte-identical to the same range read independently from the file.

Nothing original is copied into `Assets/` or committed: the tests read `res/game` (git-ignored) or a
`SLIP_CONTENT_SOURCE` path, and the cache lives outside the repository.
