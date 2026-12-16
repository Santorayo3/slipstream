# Assemblies: a ship from its `.ART`

The `.ART` decode is in [formats/art.md](./formats/art.md).  This page is the visible half: the eleven
model trees assembled into real Unity prefabs, and what the assembly does and does not claim.

## What an assembly is

`ArtAssembly` (in `Slipstream.Content`, engine-free) turns the decoded tree into **placements** and
**mounts**:

* a **placement** is one mesh the game would draw - the bank (1..4), the slot inside it, the `.SHP`
  name, and the position it lands at.  The position is the node's offset accumulated down the path
  (`main` → `shld` → `drv1`) plus the slot's own offset for the two positioned banks;
* a **mount** is the `<char tag[4]; i32 x,y,z>` record of a node's tail (laser left/right, weapon,
  head, smoke), also with its accumulated position.

The arithmetic stays in the file's integers, so it is exact; a float appears only where Unity needs
one.

Measured totals over the eleven entries: **47 nodes, 253 placements, 60 mounts** - the same 253 names
[art.md](./formats/art.md) proved resolve to archive entries, now with a position each.  The assembly
draws one of them per node: **47 drawn meshes**, because a node's other bank-1 slots are its coarser
levels of detail, not other parts.  `RACER0` alone is 4 nodes, 21 placements (17 on `main`, 2 on
`fan1`, 1 on `shld`, 1 on `drv1`), 4 of which are drawn, and 6 mounts.

## The three placement decisions

All are choices of the port, not readings of the file, and all are testable:

1. **A node's position is relative to its parent's.**  The data says so: `RACER8`'s two drivers are
   both at `(0, 205, 0)` under shields standing at `(0, -8, 1172)` and `(0, -8, -308)`, and `RACER1`'s
   rotors are both at `(0, 0, 840)` under pods at +x and -x.  Reading them as absolute would put every
   second pod's rotor in the same place.
2. **Positions are divided by the measured 1.199 unit factor.**  The `.ART` header box is ~1.199× the
   body mesh's box on nine of the ten racers ([art.md](./formats/art.md), "Measured cross-checks"), so
   a file position meets a vertex at `1 / 1.199 / 64`.  The factor's *cause* is unknown - the tenth
   racer's body is evidently another file - which is why it is `ShipAssemblyBuilder.ArtUnitsPerMeshUnit`
   with the measurement in the comment, not a claim about the format.
3. **Bank 1's slot 0 is the hull.**  The four banks are not four parts of one model: bank 1 is the
   node's level-of-detail chain (nearest first, `FUN_00011E2F` picks the slot from the header's
   `+0x28` distances), bank 2 is the shadow chain (`FUN_00011EEC`, the vehicle shadows - also the body
   the garage and showroom draw), and banks 3/4 are the crash
   fragments a debris record picks from at random ([art.md](./formats/art.md), "The banks are levels of
   detail").  The port has the headroom and wants the detail, so every node draws slot 0 and nothing
   else - `ShipAssemblyBuilder.HighestDetail`.  Bank 2 was measured on the way: `RACER0`'s first
   level is 81 triangles against slot 0's 466, so taking it would have been the *coarser* model.

The axis convention is the game's own, read out of the entity matrix rather than chosen
([shp.md](./formats/shp.md), "The Unity side"): a model's `+Z` is its nose and `+X` its right, so a
file position stays `(x, y, z)` - exactly as a `.SHP` vertex does - and a mount and the mesh it belongs
to stay in one frame, with the track's axes and the entity records' axes too.  There is no per-model
yaw correction anywhere in the port; the craft root's heading is the whole rotation.

## What the bake writes

`Slipstream > Bake original content` writes **eleven prefabs**, `Assemblies/<id>.prefab`
(`racer0.art.prefab` … `drone.art.prefab`), each with the deterministic GUID of `<id>#assembly`:

```
racer0.art              ShipAssemblyHydrator (id, cars.mat, norway.pal)
  main
    bank1[0] RACER0     MeshFilter + MeshRenderer (the baked Mesh and Materials)
    mount[0] lasl       an empty transform, the anchor a laser parents to
    mount[1] lasr
    ...
    mount[5] (empty)    the tail's empty sixth record keeps its place
    fan1
      bank1[0] RACER0F0
    shld
      bank1[0] RACER0SH
      drv1
        bank1[0] RACER0H
```

The bank and the slot come first in the name because a bank may name one mesh twice - `DRONE` fills
three slots with `DRONE` - so a name alone is not an identity, and because the slot says at a glance
which level the object is.

A ships bake reports `280 meshes, 10 palettes, 40 materials, 143 prefabs, 11 assemblies` (a full run
adds the tracks: `290 meshes, 499 materials, 10 tracks`, plus `886 sprites, 18 fonts, 980 sounds,
7 music`).  The 40 materials are one per distinct `.SHP` group name among the race ships; the fragment
meshes' own material name is no longer among them, because banks 3/4 are not in the hierarchy - the
debris spawner builds a fragment's material from the archive at run time (`RaceEffects`), so no baked
material is lost with them.

## The runtime path

`ShipAssemblyHydrator` sits on the prefab root.  In the Editor the hierarchy is the baked one and the
component does nothing; the build strip nulls the generated `Mesh` and `Material` references
*anywhere* in the hierarchy, and in the player the same `ShipAssemblyBuilder.Fill` call that made the
prefab recreates the nodes and attaches meshes rebuilt from the user's `.SHP`, `.MAT` and `.PAL`.  The
strip does not remove GameObjects, so the authored hierarchy (and any anchor a designer parented into
it) survives; only the data is rebuilt.

`AssetPipelineTests.TheBakedAssemblyEqualsTheRuntimeBuild` is the parity test: it collects the
"node/bank[slot] name" paths of both hierarchies in depth-first order and compares them one by one,
then the local positions of every transform, then the mirrored `lasl`/`lasr` pair.  A change to the
builder that broke one side would fail it.

`34_AssemblyPreview.unity` shows the result: the scene instantiates the baked
prefab when it exists and a bare hydrator otherwise, so the scene opens either way.

## What is still open

* **The unit a prefab is authored in.**  A baked assembly is in `.TRC` pool words, not world units: a
  `.SHP` vertex is 1/64 of a pool word ([formats/shp.md](./formats/shp.md)) and a pool word is 1/1024
  world units ([formats/trc-geometry.md](./formats/trc-geometry.md)), so the craft root supplies that
  last factor (`RaceSession.CraftScale`).  Measured 2026-12-10 - a craft assembly is 0.21 x 0.14 x
  0.22 world units against `CAN`'s 5.86 x 1.37 x 12.87 slot box at the player's first race frame,
  i.e. 3.6% of the tunnel's width; the earlier 1/64 root made every craft sixteen times too big.

* **Which bank is the visible hull.**  Answered 2026-12-12: a race draws bank 1's distance-selected
  slot, bank 2 is the shadow chain (`FUN_00011EEC`; the garage/showroom draw it too), and banks 3/4
  are the crash fragments - see
  [art.md](./formats/art.md), "The banks are levels of detail".  The port draws bank 1 slot 0 on every
  node and no level of detail at all; `ShipLodTests` pins both the ladder (466, 270, 118, 66, 38, 22
  triangles on `RACER0`) and that the built hull is the detailed one.  The placements stay decoded in
  full, so the other banks are still available to the screens that need them.
* **The class word** (`+0x0C`: 0, 4, 8, 12) is kept in the reader and not acted on.
* **Animation.**  The nodes are a hierarchy with positions; nothing in the data says how a rotor turns
  or a shield pulses.  That is a simulation question, not a format one, and it belongs to the race
  step.
