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
[art.md](./formats/art.md) proved resolve to archive entries, now with a position each.
`RACER0` alone is 4 nodes, 21 placements (17 on `main`, 2 on `fan1`, 1 on `shld`, 1 on `drv1`) and 6
mounts.

## The two placement decisions

Both are choices of the port, not readings of the file, and both are testable:

1. **A node's position is relative to its parent's.**  The data says so: `RACER8`'s two drivers are
   both at `(0, 205, 0)` under shields standing at `(0, -8, 1172)` and `(0, -8, -308)`, and `RACER1`'s
   rotors are both at `(0, 0, 840)` under pods at +x and -x.  Reading them as absolute would put every
   second pod's rotor in the same place.
2. **Positions are divided by the measured 1.199 unit factor.**  The `.ART` header box is ~1.199× the
   body mesh's box on nine of the ten racers ([art.md](./formats/art.md), "Measured cross-checks"), so
   a file position meets a vertex at `1 / 1.199 / 64`.  The factor's *cause* is unknown - the tenth
   racer's body is evidently another file - which is why it is `ShipAssemblyBuilder.ArtUnitsPerMeshUnit`
   with the measurement in the comment, not a claim about the format.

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
    bank1[1] RACER0A
    ...
    bank2[0] RACER0S
    bank3[0] R0FRG00    at the slot's own position
    bank4[0] R0FRG50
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
three slots with `DRONE`, and `RACER1`'s rotor bank names `RACER1F1` twice - so a name alone is not
an identity.

A full bake reports `280 meshes, 10 palettes, 41 materials, 143 prefabs, 11 assemblies, 886 sprites,
18 fonts, 980 sounds, 7 music`.  The 41st material is a fragment's material name that the ten racers'
own meshes do not use (`R0FRG*`), now baked because an assembly names it.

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

`34_AssemblyPreview.unity` shows the result: `SceneBuilder.BuildAssemblyObject` instantiates the baked
prefab when it exists and a bare hydrator otherwise, so the scene opens either way.

## What is still open

* **The unit a prefab is authored in.**  A baked assembly is in `.TRC` pool words, not world units: a
  `.SHP` vertex is 1/64 of a pool word ([formats/shp.md](./formats/shp.md)) and a pool word is 1/1024
  world units ([formats/trc-geometry.md](./formats/trc-geometry.md)), so the craft root supplies that
  last factor (`RaceSession.CraftScale`).  Measured 2026-12-10 - a craft assembly is 0.21 x 0.14 x
  0.22 world units against `CAN`'s 5.86 x 1.37 x 12.87 slot box at the player's first race frame,
  i.e. 3.6% of the tunnel's width; the earlier 1/64 root made every craft sixteen times too big.

* **Which bank is the visible hull.**  The four banks are all in the assembly, named, but
  [art.md](./formats/art.md) lists "which bank the renderer picks for which situation" as not decoded.
  The assembly therefore presents every bank rather than pretending `bank1` is the body.
* **The class word** (`+0x0C`: 0, 4, 8, 12) is kept in the reader and not acted on.
* **Animation.**  The nodes are a hierarchy with positions; nothing in the data says how a rotor turns
  or a shield pulses.  That is a simulation question, not a format one, and it belongs to the race
  step.
