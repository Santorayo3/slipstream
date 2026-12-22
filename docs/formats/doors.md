# Moving track doors

Some tracks carry sliding panels across the course: the original's `DOORS` subsystem finds them as
flagged panels in a box, creates one scene object per door, animates it along one axis between two
stops, and draws it as a textured rectangle.  The same original machine code that handles collision
against them runs in the Unity port; the presentation is `RaceDoors`.

## Where the code lives

| site | what it does |
|---|---|
| `FUN_0003C324` | scans the `.TRD` group slot runs and the `.TRC` panel lists, fills the door table at `0x339A4`/`0x339A6` (max 8 records of `0x64` bytes) |
| `FUN_0003C75C` | race setup: for every door record creates a scene object (`FUN_00026CC5`), sets its draw/update callback to `FUN_0003BF86`, and calls `FUN_0003C813` |
| `FUN_0003C813` | allocates the door's geometry template / object handles and initialises speed `0x37DC`, state `-1` |
| `FUN_0003BF86` | the door callback (commands `0x104`, `0x102`, `0x106`, `0x107`); command `0x104` is the per-frame move/toggle |
| `FUN_0003C22A` | sets the door's draw clip plane (`0x21DC8`, then `FUN_0003C2EA` draws the textured quad from the template and current object position) |
| `0x339A4` / `0x339A6` | door count (u16) and the door record table (0x64 bytes each) |
| `[0x26628]` / `[0x26632]` | scene-object pool base pointer / slot count; object stride `0xAE` |
| `"DOORS"` `.MAT` record | material name looked up by `FUN_0001A024("DOORS")`; its texture is `doors.spr` (the archive's `DOORS` entry, `0x7AC2CD` + `0x12EE`, 105x46) |

## Finding the doors (`FUN_0003C324`)

The scan walks the `.TRD` group table (`word[.TRD+2]` names its count word) in file order:

1. For each group with a non-zero `+0x04` (its **slot run**), read `u16 count` at that offset and
   visit **all** `count` 0x22-byte slot records at `+2 + i*0x22`.  This is wider than the scenery
   walker, which draws only the first slot of a run.
2. Read the slot's box at `word[slot+0x02]` in the `.TRC`, and scan that box's **first** panel list
   (`box+0x04`) only.  The second (scenery) list is not scanned.
3. A panel with flag bit **`0x20`** (`panel+0x08`) is a door.  Every shipped door panel carries
   `flags = 0x21` and material index 0; the track renderer's gate (`flags & 0x05 == 0`) skips it, so
   the door is drawn only by the door system.  Up to 8 doors are recorded; a ninth is dropped.

Counts on the shipped archive:

| track | doors |
|---|---:|
| CHICAGO | 1 |
| EGYPT | 2 |
| HAWAII | 2 |
| LONDON | 1 |
| TOKYO | 5 |
| AMAZON, CAN, CAVE, NEWYORK, NORWAY | 0 |

The scan records (for each door, in encounter order) the source panel offset, slot offset, box
offset, the matching neighbour slot, and the geometry below.

## Door record geometry (0x64 bytes)

The door record stores the door as 16.16 world coordinates and 2.14 directions:

| record offset | field |
|---|---|
| `+0x00` | speed (initial/reset `0x37DC`) |
| `+0x04` | state: `0` or `-1` |
| `+0x08` | scene-object handle (byte offset into `[0x26628]`'s pool) |
| `+0x0A` | old/resource handle (cleared by `FUN_0003C813` after freeing) |
| `+0x0C` | runtime handle/pointer scratch |
| `+0x10` | source slot pointer/offset |
| `+0x14` | neighbour slot pointer matched through the slot's portal panel offset |
| `+0x18..+0x20` | `Center + motion * halfHeight` |
| `+0x24..+0x2C` | far stop `StopA = Center + motion * (2H - H/16)` |
| `+0x30..+0x38` | starting stop `Start = (StopA + Center) / 2` |
| `+0x3C` | half-width `|c1-c0| / 2` (16.16) |
| `+0x40`, `+0x44` | counters copied on a toggle (`+0x40` -> `+0x44`) |
| `+0x48` | half-height `|c3-c0| / 2` (16.16) |
| `+0x4C..+0x5D` | 3x3 basis, nine 2.14 words, row-major |
| `+0x5E..+0x62` | movement axis, three 2.14 words (the negated edge axis) |

Corner conventions, from `FUN_00038867` and `FUN_0003C324`:

* `c0..c3` are pool vertex indices from the panel's first four indices, with each pool coordinate
  shifted left 6 (1/1024 pool units become 16.16 world units).
* `Center = (c0 + c2)/2 + slot.origin`; `slot.origin` is at `.TRD` slot `+0x12/+0x16/+0x1A`.
* `halfWidth = |c1 - c0|/2`, `halfHeight = |c3 - c0|/2`.
* Horizontal normal `n = normalize(panel.NormalX, 0, panel.NormalZ)` in 2.14.  The basis rows are
  `row0 = (n.z, 0, -n.x)`, `row1 = (0, 0x4000, 0)`, `row2 = (n.x, 0, n.z)`.
* The edge `c0 - c3` normalised to 2.14 gives the movement direction.  If its Y is at least
  `+0x3000` it snaps to `(0, +0x4000, 0)`; if at most `-0x3000` it snaps to `(0, -0x4000, 0)`;
  otherwise its horizontal part is normalised.  The record stores the **negation** of that axis in
  `+0x5E..+0x62`.
* `motion` in `StopA`/`Start` above is the stored axis; `FUN_00021BF4` scales a 2.14 vector by a
  16.16 scalar with `>> 14`.
* The source slot's portal links (`+0x04/+0x06`, `+0x08/+0x0A`, `+0x0C/+0x0E`) are compared by panel
  offset to fill `+0x14`; a panel with no matching portal leaves it 0 (the original prints
  "TrackSlotFindDoor - no link!").

The template mesh (`0x3CA24`, 0x7A bytes) is the local drawing geometry built by
`FUN_0003C813`: four vertices `(-A, +B, 0)`, `(+A, +B, 0)`, `(+A, -B, 0)`, `(-A, -B, 0)`.
`FUN_0003C813` loads the two record half extents, **exchanges them when record +0x60
(`motionY`) is zero**, then truncates each to the template pool's 1/64 unit (`value >> 6`); when
the template is drawn at exponent 6 the effective 16.16 extents are `(value >> 6) << 6` (for
TOKYO door 0: 43904 x 24128, not 43921 x 24128).  Normal `(0, 0, -1)`, UVs `(0,0)`, `(1,0)`,
`(1,1)`, `(0,1)` in the original's top-down V convention.  The picture is
`TrackMaterialBuilder`'s textured path through the DOORS material's `doors.spr`, with the
track's `.PAL`.

## Draw clip plane (`FUN_0003C22A` / `FUN_0003C2EA`)

Before drawing the quad, `FUN_0003C2EA` calls `FUN_0003C22A` (and restores the object matrix
afterwards).  `FUN_0003C22A` builds a camera-space plane from the record and root/camera object
0 (`0x271B0` / `0x2723A`):
* point = record `+0x18` (`PointC = Center + storedAxis * halfHeight`);
* normal = **`-storedAxis`** (record `+0x5E..+0x62` negated).

In world coordinates this is the plane through `PointC` whose normal is the negated stored axis.
`0x18CF4` stores it in the draw globals (`0x211A0` point, `0x211AC` normal) and sets
`[0x18208] = -1`; the polygon clipper (`0x199B8` / `0x1B098`, plane active flag `0x180C8` bit
`4`) marks each vertex whose signed distance is negative with bit `0x2000` and removes that side
(keeps `dot(worldPos - PointC, -storedAxis) >= 0`).

For TOKYO door 0 the stored axis is `+Y` and `PointC` is the tunnel ceiling at Y = 48256
(0.7363 world), so the draw keeps the panel below the ceiling and clips the part that slides
above it.  At the starting position the visible door is the tunnel-height half; as it rises to
`StopA` the portion below the ceiling shrinks until the door is hidden in the ceiling.  Without
this plane the quad pokes through the roof, which is the visible cut-off artifact at an angle.

`FUN_0003C2EA` is the scene wrapper around `FUN_0003C22A` for the **source-slot** node.  The
door is attached to two sector-list nodes (`FUN_00036E57`): the source node (record `+0x10`) gets
`FUN_0003C2EA`, and the neighbour node (record `+0x14`) gets `FUN_0003C22A` directly.  The
wrapper saves the node matrix, negates words 0/2/6/8 of the 3x3 matrix (row 0 and row 2 x/z
entries - a 180-degree rotation about Y), loads the flipped matrix into the object before the
draw, then restores it.  The quad is symmetric so its corner set is unchanged, but the template's
local X and Z axes are reversed at draw time (the texture's U direction is mirrored).  The
sector the camera is in chooses which callback runs, so the Unity presenter uses
`LookRotation(-row2, row1)` on the source side and `LookRotation(row2, row1)` on the neighbour
side (`RaceDoors.IsOnSourceSide`, using the source slot origin and the camera/root position).

## Animation (`FUN_0003BF86`)

Command `0x104` runs the move each frame:

1. The effective axis is the stored record axis when `state == 0`, and its negation when
   `state != 0` (`FUN_0003C1CF`).
2. `step = (speed * [0x12D70]) >> 14`; the predicted move is `axis * step >> 14` added to the
   scene object's current position.
3. When `state == 0` the target is `StopA (+0x24)`; when `state != 0` the target is `Start (+0x30)`.
   The callback compares `(predicted - target)` against the stored axis:
   * `state == 0`: while the dot is negative the predicted position is committed; when it becomes
     non-negative the door clamps to `StopA`.
   * `state != 0`: while the dot is non-negative the predicted position is committed; when it
     becomes negative the door clamps to `Start`.
4. A clamp toggles `state` between `0` and `-1` (`XOR [record+4], -1`), resets speed to `0x37DC`,
   and copies `+0x40` to `+0x44`.
5. A paused/reset path in `FUN_0003BF86` also resets speed/state/counters when `FUN_00013474`
   reports the race inactive; the port's presentation never runs the guest callback itself.

The door's live position is the scene object's `+0x14/+0x18/+0x1C` in the pool at
`[0x26628]` (the handle at record `+0x08` is a byte offset, stride `0xAE`).  On the shipped TOKYO
track door 0 has half extents 43921 x 24128, basis
`[-5694,0,15363; 0,16384,0; -15363,0,-5694]`, stored axis `(0, 16384, 0)`, centre Y 24128,
`PointC` Y 48256, `StopA` Y 70876 and `Start` Y 47502; a machine run at 39845888 polls shows it
clamped at `StopA` with state `-1`, then moving back towards `Start`.

## Unity port

* **Content:** `TrackDoors.cs` parses the table (`TrackDoorTable.BoxOffsets` and `Parse`) exactly as
  above.  `TrackMeshHydrator` adds the group-run box offsets to `TrackGeometry.Parse`, so every door
  box is parsed even when the driving graph/scenery walker did not name it, and exposes the result
  as `TrackMeshHydrator.Doors` (`TrackDoorTable`).
* **Presentation:** `RaceDoors` is attached to the track object by
  `RaceSession.ShowTrackObject`.  In the original-machine race (`session.Machine != null`) it reads
  the live door count (`0x339A4`), the records (`0x339A6`), the object pool pointer
  (`[0x26628]`) and each object's position and 3x3 matrix (`+0x14..+0x5F`) every `LateUpdate`;
  its scale and clip plane come from the live record (`+0x3C/+0x48/+0x60`, `+0x18/+0x5E..62`).
  The guest itself does the movement and collision.  When no machine runs (a trace or fallback),
  it runs `RaceDoors.StepMotion`, the transcription of the `FUN_0003BF86` rule above, using
  `RaceState.DeltaScale`, and uses the content record's basis/extents/plane.
* Each door is a child `MeshRenderer` with one shared unit quad.  The quad supplies explicit
  zero TEXCOORD1/TEXCOORD2 channels (`paint=0`, `recess=0`) because `PaletteTexturedLit` feeds
  both into `SlipTrackDepth`; missing channels otherwise leak undefined vertex data into
  `SV_Depth` and let track walls win the depth test.  Its position is exactly the
  live scene object's `+0x14/+0x18/+0x1C`.  The door has two sector-list draw nodes in the
  original: the source node uses `FUN_0003C2EA`'s flipped orientation, and the neighbour node
  draws `FUN_0003C22A` unflipped.  Its rotation is `Quaternion.LookRotation(sign * row2, row1)`
  from the live object matrix (or the record basis), where `sign = -1` when the camera/root
  position is on the source side of the panel plane and `+1` on the neighbour side
  (`RaceDoors.IsOnSourceSide`, comparing against the record's source-slot origin).  Its scale is
  the template extents `2*((half >> 6) << 6)` after swapping the two extents when `motionY == 0`.
  Its material is the
  DOORS record's textured picture (`Slipstream/PaletteTexturedLit`), with `_UsePanelData=0` and
  `_Cull=0`: the original's door draw body does not test the source box's visibility word, draws
  both sides, and the door object is presented independently of the static track panel gate
  (`flags & 0x05`).  A per-renderer `MaterialPropertyBlock` sets `_SlipClipActive=1` and
  `_SlipClipPlane = (normal, -dot(normal, PointC))` with `normal = -storedAxis` and `PointC` in
  world units; the shader clips `dot(worldPos, normal) + w < 0`, matching the original's bit
  `0x2000` polygon clip.  The door material and texture are built only when the track has doors
  and a DOORS record, and are disposed on a track change or component destruction.
* The static `TrackMeshBuilder` still skips door panels (`flags & 0x05 != 0`) and therefore does
  not include them twice; the door geometry is the separate record-derived quad.
* The under-water fog and the panel-data visibility texture are not applied to the textured door
  material (`PaletteTexturedLit` has no underwater fog branch, matching the original textured
  fills); this is the same Tier B depth/visibility presentation choice as the track's other
  textured surfaces.
