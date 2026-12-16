# `.ART` - the model assemblies (decoded)

11 entries, `0x228` (`DRONE`) .. `0x1848` (`RACER8`): `RACER0`..`RACER9` and `DRONE`.  **Status:
decoded.**  A `.ART` is not artwork.  It is the **assembly table** of a ship: which `.SHP` meshes
make it up, how the hull is split into animated sub-parts (`main`, the jet pods, the rotors, the
shield, the driver) and where the weapon/laser/head/smoke **mount points** sit.  The game never
blits a byte of it.

Two independent proofs:

* **the file is a tree of fixed-size nodes** - the tag/child/sibling/class/position header, the two
  8-slot name banks, the two 4-slot positioned banks and the mount tail are all read at those very
  offsets by the game's own passes, the eleven entries tile exactly (`0x58 + Σ(0x1D0 + 16·mounts)`
  equals the entry's length, the nodes contiguous), and **all 253 names resolve to entries of the
  shipped archive** - a shifted slot layout would have to spell 253 names that all happen to exist;
* **the entry is loaded verbatim and read in place** - an attract race loads all eleven into guest
  RAM (`RACER0` at `0x8BEC18`, `DRONE` at `0x8B6C34`), byte-identical to the file, and
  `GUEST_WATCH_READ` over `RACER0`'s copy logs 504 name bytes = **21 names × 12 bytes × 2 passes**
  plus the four-slot loops and the position words.

## Where it comes from

`FUN_000586F2` (the race-setup body, entered 61 times in a 50 M-poll run) walks the pointer table at
`0x54D78` (`RACER0.ART`..`RACER9.ART`) and stores the ten resource handles at `0x592DC`; `FUN_000593A6`
(entered 10 times) then creates the ten cars, taking each one's `.ART` index from the vehicle record's
first word minus one.  `DRONE.ART` is loaded from `0x4A234`.  A name in a `.ART` is resolved against
the archive directory after **upper-casing all twelve bytes** (`FUN_000257F1` → `FUN_0002578A`): the
text before the dot is the `.SHP` entry, the extension is not part of the lookup.

## Byte map

### Header (`0x00`..`0x57`, then the root node)

| offset | size | meaning |
|---|---|---|
| `+0x00` | `u32` | `0x12` on all eleven files - a format constant like the `.SHP`'s, **not** a node count (`RACER0` has four nodes) |
| `+0x04` | 6 × `i32` | the model's box: `minX, minY, minZ, maxX, maxY, maxZ` |
| `+0x1C` | `u32` | the entry's own length - equal to the entry size on all eleven |
| `+0x20` | `u32` | the root node's offset - `0x58` on all eleven |
| `+0x24` | `i32` | `-1` on all eleven |
| `+0x28` | 12 × `i32` | identical in **all eleven** files (`a208 10ae0 1a360 23be0 2fa80 4a7680 0 0 f7d0 2fa80 3b9200 0`); the six level-of-detail switching distances for bank 1, two spare words, then four for bank 2 - see "The banks are levels of detail" |

The box is the body mesh's box in a unit ~1.199× larger than the `.SHP`'s 1/64 (see "Measured
cross-checks").  Measured boxes: `RACER0` ±2999/3000, ±880, ±4472; `DRONE` ±5632, ±1792, ±5632.

### A node (`0x1CC` bytes plus its mount tail)

```
+0x00  char[4]  tag, stored back to front: 6e 69 61 6d reads "main"
+0x04  u32      first sub-part (0 = none)
+0x08  u32      next sub-part at the same level (0 = last one)
+0x0C  i32      class word
+0x10  i32      x
+0x14  i32      y          the node's position, the unit the mounts use
+0x18  i32      z
+0x1C  8 × { char[12] name; u16 0 }                 bank 1
+0x8C  8 × { char[12] name; u16 0 }                 bank 2
+0xFC  4 × { char[12] name; u16 0x12; i32 x,y,z }   bank 3
+0x164 4 × { char[12] name; u16 0x12; i32 x,y,z }   bank 4
+0x1CC  u32      mount count
+0x1D0  count × { char[4] tag (back to front); i32 x, y, z }
```

An empty name slot is twelve zero bytes.  `0x1C + 8·0x0E + 8·0x0E + 4·0x1A + 4·0x1A = 0x1CC`
exactly, so a node is `0x1D0 + 16·mountCount` bytes long and the nodes tile the entry - `RACER0`:
`0x58 → 0x288 → 0x458 → 0x628`, the last ending at `0x7F8` = EOF.

**The tree.** `+0x04` is the first sub-part and `+0x08` the next one *at the same level*; a list of
two or more is closed by pointing its last member back at its first, which is why the walkers compare
each next offset with the node the list started from (`CMP EBX,EBP` at `0x1207E`, `0x11A2A`).  Measured
trees:

```
DRONE    main

RACER0   main ─┬─ fan1
               └─ shld ── drv1

RACER1   main ─┬─ jet1 ── fan1
               ├─ shld ── drv1
               └─ jet2 ── fan2

RACER8   main ─┬─ jet1 ── fan1
               ├─ shl1 ── drv1
               ├─ shl2 ── drv2
               ├─ jet2 ── fan2
               ├─ jet3 ── fan3
               └─ jet4 ── fan4
```

**The class word** (`+0x0C`) is one of four values: `0` on every root, `4` on the `jet*` pods, `8` on
the `fan*` rotors, `12` on `shld`/`drv*` - with two exceptions, the single fan node of `RACER0` and
`RACER2`, which carries `12`.  It is copied into the runtime record's `+0xE0`; what the renderer does
with it is not established.

**The four banks.**  All of them hold `.SHP` names, resolved into a runtime record this way
(`FUN_00011808`):

| bank | at | slots | contents on a racer's root | runtime destination |
|---|---|---|---|---|
| 1 | `+0x1C` | 8 | `RACERn`, `RACERnA`..`RACERnE` (six of eight) | `+0x3C`, 8 handles |
| 2 | `+0x8C` | 8 | `RACERnS`, `RACERnSS`, `RACERnSD` (three of eight) | `+0x4C`, 8 handles |
| 3 | `+0xFC` | 4 | `R0FRG00`..`R0FRG03`, each with a position | `+0xA0`, `{u16 handle; i32 x,y,z}` ×4, count at `+0x9E` |
| 4 | `+0x164` | 4 | `R0FRG50`..`R0FRG53`, each with a position | `+0x5E`, same form, count at `+0x5C` |

A jet or fan node fills bank 1 with its own meshes (`RACER1J0`..`J3`, `RACER1F0`, `RACER1F1`) and
leaves the other three empty; `DRONE` fills banks 1 and 2 only.  The `u16` at `+0x0C` of a positioned
record is `0x12` on all 88 of them; neither pass reads it.  **What the slots mean** - bank 1 is a node's
level-of-detail chain at falling triangle counts, bank 2 the shadow chain (`FUN_00011EEC`, the vehicle
shadows - [../race-screen.md](../race-screen.md) section 18), banks 3/4 the crash fragments - is "The
banks are levels of detail" below.

**The mount tail.**  On each of the ten racers the root carries six records: `lasl`, `lasr` (a pair
mirrored in x on all ten), `weap`, `head` and `smok` with a position each, and one empty slot.
`DRONE` has none.

## What the code says

* `FUN_00011FA8` → `FUN_00011FCC` is the **resolve** pass (11 and 38 body entries - once per file and
  once per node reached through `+0x04`): `EBX = entry + [entry+0x20]`, then for each node it walks
  `+0x1C` (8 × `0x0E`), `+0x8C` (8 × `0x0E`), `+0xFC` (4 × `0x1A`) and `+0x164`
  (4 × `0x1A`), calls `FUN_00024B4E` (load a named resource) when the slot's first byte is non-zero,
  recurses into `+0x04`, and continues with `+0x08` until it comes back to the node it started from.
* `FUN_000116C3` → `FUN_00011808` is the **record builder** (38 entries in the same run): it copies
  `entry+0x28` (8 dwords) to the runtime record's `+0x7C` and `entry+0x48` (8 dwords) to `+0x9C`,
  stores the node tag at `+0`, the class word at `+0xE0` and the position at `+0x14`/`+0x18`/`+0x1C`,
  and resolves the four banks into `+0x3C`, `+0x4C`, `+0xA0` (count `+0x9E`) and `+0x5E` (count
  `+0x5C`) - reading the positions at record `+0x0E`, `+0x12`, `+0x16` directly from the file.
* `FUN_00012087` → `FUN_000120AC` is the **release** pass over the same four banks (`FUN_00024820`
  finds and `FUN_0002463E` frees each name).  It is not entered during a race (0 entries in the
  50 M-poll run) - it runs when a model is released, so it is evidence of the offsets, not of a
  measurement during the race.
* The cull reads the box (`+0x04`..`+0x18`) and `+0x24` (pc `0x271B0`); the eight words at `+0x28` are
  read at pc `0x233E9`.

## The banks are levels of detail (2026-12-12)

The four banks are **not** four parts of one hull.  A bank-1 slot is not "a part", it is "this node at
that distance":

* The header's words at `+0x28` are copied to the runtime record's `+0x7C` by `FUN_00011808`.  The
  draw body of the car entity (`CALL 0x11E2F` at `0x5949A` - the same call `docs/formats/records.md`
  records for the car) computes `value = ([0x180FC] * depth) >> 16` from `FUN_0002701E`'s camera-space
  depth, then takes the **first** slot `i` whose `+0x7C[i]` is greater than `value`, clamps it up to
  the minimum at `[0x11558]`, and `FUN_00011EBA` reads `word[record + 0x3C + 2*i]` - bank 1's handle at
  that slot.  Small depth therefore means slot 0, so **slot 0 is the nearest and most detailed mesh**.
* The six distances are `41480, 68320, 107360, 146400, 195200, 4880000`, then two spare zeros.  The word
  at `[0x180FC]` scales the depth before the comparison, so the raw values are switch points, not world
  units.  The two zero thresholds can never be "greater" than a non-negative depth, so the ladder has
  six reachable levels - which is exactly how many slots each file fills.
* The second chain `FUN_00011EEC` does the same with the record's `+0x9C` (header `+0x48`: `63440,
  195200, 3904000, 0`) and reads **bank 2** at `record + 0x4C + 2*i`; it is registered at view `+0x40`
  by `FUN_00026F03`.  Bank 2 is the **vehicle shadow** chain: `FUN_00011EEC` is the entity's second
  draw body, called per frame for every entity in the scene pass's shadow list and painted flat black
  (palette index 0) onto the road plane under the craft - see [../race-screen.md](../race-screen.md),
  "The vehicle shadows".  Its meshes are simplified copies of the craft (`RACER0S` 50 vertices / 24
  faces, `RACER0SS` 14/8, `RACER0SD` 7/4; `DRONES` 20/12, `DRONESS` 18/10 - the drone's nearly flat,
  which is why its sheet reads as a silhouette).  `FUN_0004A306` is the spawner that creates the
  timer-spawned entities (`DRONE.ART`, body `0x4A399`, the same second draw body) - not a garage.
* `FUN_00012183` picks a **random** record out of banks 3 and 4 - the positioned banks - and the debris
  spawner `FUN_0004F81F` draws it with body `0x1FB0C`.  Those eight small meshes (`R0FRG00`.. and so
  on) are the crash fragments, never part of the ship.

So a race draws **bank 1 only**, and the name of the level is `RACER0`, `RACER0A` .. `RACER0E` for the
six slots of `RACER0`'s `main`.  Measured triangles for that ladder: **466, 270, 118, 66, 38, 22** -
monotonically falling, which is what makes the reading safe.  Bank 2 starts at 81 (`RACER0S`) and
bank 3's fragments are 2 triangles each.  The slots of the other nodes are the same idea on a smaller
scale: `RACER1`'s pods are `RACER1J0..J3`, its fans `RACER1F0`/`RACER1F1` (with `F1` repeated into the
third slot), and `DRONE` - which has only two models - fills slots 0..2 with `DRONE` and 3..5 with
`DRONEA`.

Every node in all eleven files has a non-empty slot 0 in bank 1 (47 nodes, 47 slot-0 meshes), so slot 0
is never "the empty one".  The port draws it and nothing else: no level of detail, no second chain, no
fragments (`ShipAssemblyBuilder.HighestDetail`, [../assemblies.md](../assemblies.md)).

## Proof (state, not a picture)

An attract race loads all eleven entries verbatim; dump the heap and compare:

```powershell
cd build32
$env:SLIP_RES='..\res\game'
$env:SLIP_PRESS='400000:1c:100000,600000:39:100000,800000:1c:100000'
.\slipstrm32.exe ..\re\import\slipstrm.img --polls 50000000 --dump-mem 8b6000:79000:art_dump.bin
```

The eleven copies and their addresses: `RACER0` `0x8BEC18`, `RACER1` `0x8CB044`, `RACER2` `0x8D8E24`,
`RACER3` `0x8E55EC`, `RACER4` `0x8F0518`, `RACER5` `0x8FA64C`, `RACER6` `0x905634`, `RACER7`
`0x9104E0`, `RACER8` `0x91AFE0`, `RACER9` `0x92CD70`, `DRONE` `0x8B6C34`.  `tools/contenttests`
(`ArtTests.DecodedModelEqualsTheGuestDump`) finds each copy by its header, compares **every byte**
with the decode and then parses the dumped bytes and compares the two models node by node (tag, class,
position, both name banks, both positioned banks, the mounts).

The read watch that pins the offsets:

```powershell
$env:GUEST_WATCH_READ='8bec18:7f8'
.\slipstrm32.exe ..\re\import\slipstrm.img --polls 50000000
```

1450 reads, of which 504 are the name bytes in `FUN_000257F1`'s upper-casing buffer (`RACER0` has
21 names, two passes) and the rest are the eight `CMP byte [ESI], 0` slot tests plus the position and
header words.

## Measured cross-checks

* **The box is the body mesh's box.**  `RACER0`: ART `±2999/3000, ±880, ±4472` against `RACER0.SHP`
  `±3596, ±1055, ±5361` - a ratio of 1.1987, 1.1989, 1.1988.  Nine of the ten racers agree between
  1.1985 and 1.2005 on all six fields, so the two headers describe the same shape in units that
  differ by ~1.199.  `RACER4`'s box matches none of its own meshes (ratios 1.48..1.82) - its body is
  evidently another file.  **The reason for the factor is not known**, so the unit is not claimed
  beyond that relation.
* **The mounts are meaningful.**  `lasl`/`lasr` are exact mirror images in x on all ten racers,
  `weap` and `head` sit on x = 0, and the sixth slot is empty on all ten.
* **Sizes and counts.**  11 entries, 47 nodes, 253 names (165 in the two positional-free banks, 88 in
  the two positioned banks), 60 mount records; `ArtTests.EveryEntryIsSelfConsistent` asserts all four
  totals and that every name resolves.

## Reader

`ArtFile` in
[ArtFile.cs](../../Slipstream%205000/Assets/Scripts/Content/ArtFile.cs):

```csharp
var model = ArtFile.Parse(bytes, "RACER0.ART").Value;
model.Bounds, model.RootOffset, model.Parameters   // the header, verbatim
model.Root.Children                               // the sub-parts, recursively
model.Root.Meshes[0].MeshName                     // "RACER0" - the .SHP entry the game resolves
model.Root.Parts[0].Position                      // a positioned record, bank 3
ArtFile.FindMount(model.Root, "head").Position    // a mount point
model.Nodes                                       // every node, in the walker's order
```

Every way a file can be wrong has a name: `TooShort`, `SizeMismatch` (`+0x1C` against the length),
`BadHeader` (a foreign `+0x00`, a root offset outside the entry, a node or a mount tail that does not
fit, a child list that revisits a node) and `BadFormat` (a name that is not printable ASCII, or whose
part before the dot cannot be an eight-character archive name).

## What is *not* decoded

Written down rather than guessed:

* the class word's meaning beyond the measured distribution (`0`, `4`, `8`, `12`);
* the `0x12` word in every positioned record (nothing reads it), and the spare header words at
  `+0x40`, `+0x44` and `+0x54` that are zero in all eleven files;
* the ~1.199 unit factor between the `.ART` box and the `.SHP` box;
* the sixth mount slot: an empty tag and a zero position on all ten racers - whether the game skips it
  or takes it as a mount at the origin was not followed.

## The visible half - assembled (2026-12-08)

The eleven trees are assembled: `ArtAssembly` (engine-free) turns a model into 253 placements and
60 mounts with accumulated world positions, and `ContentBaker` writes `Assemblies/<id>.prefab` -
nodes as transforms, the drawn mesh (bank 1, slot 0) as a `MeshFilter`/`MeshRenderer` child and mount
tags as anchors - with `ShipAssemblyHydrator` rebuilding the same hierarchy in the player.  The
placements stay decoded in full (all four banks, so the data is not lost); only the hierarchy is the
ship.  Totals, the three placement decisions (positions are relative to the parent; the measured 1.199
unit factor; bank 1's slot 0 is the hull) and the parity test are in
[../assemblies.md](../assemblies.md).
