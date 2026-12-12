// A `.SHP` face's colour (docs/formats/mat.md "the .SHP shade", docs/formats/shp.md "The Unity side").
//
// A ship's material is **not** an RGB colour.  The `.MAT` record is a ramp of palette indices and the
// renderer walks that ramp with the face's own light term:
//
//   FUN_0001CE38, 0x1CEAA..0x1CF03 - the light term
//     AX/BX/CX = the face's (or the vertex's) normal, 1/16384;  EDI = the view record `[0x181F8]`
//     IMUL word [EDI+0x18] / [+0x1C] / [+0x20]   the light; measured `(0, 0xC000, 0)` at every race
//                                                frame (a dump of the record), i.e. straight up.  It is
//                                                read as a *signed* word, so that word is (0, -1, 0) and
//                                                `-(n . L)` is exactly `+n.y`, zero for a face whose
//                                                normal points down.
//     MUL word [0x1825C]                         the diffuse coefficient (measured 13255, 0x33C7)
//     SHRD 14                                    shade = max(0, n.y) * diffuse >> 14
//   FUN_0001C4B6 - the record's own four 2.14 factors
//     shade = (ambient*f18 >> 14) + (f1A*term >> 14), clamped to 0x4000, with `[0x18234]` = the ambient
//     (measured 3128).  A record whose factors are all zero - the lasers - takes ambient + diffuse, i.e.
//     the full light.
//   colour = base + ((top - base) * shade >> 14), base/top = the runtime entry's +0x10/+0x14.
//
// So a material keeps its own colour family - `RedMetal` walks palette 48..63, `GreenMetal` 112..127 - and
// the normal only decides how far into the ramp a face sits.  That is where an opponent's colour comes
// from: `RACER2` is green because its faces name `GREENMETAL`, `RACER7` blue because they name
// `BLUEMETAL`, and drawing every ship at one fixed index (the old nearest-RGB guess) made them all the
// same colour.
//
// The palette entries 48..143 are the same in every track palette, so a ship's colour family does not
// depend on the track; only the flat track surfaces above 186 do.
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    public static class ShipShading
    {
        /// <summary>1.0 in the renderer's 2.14 fixed point.</summary>
        public const int Full = 0x4000;

        /// <summary>`[0x18234]`: the ambient coefficient the race's light setup leaves there (measured).</summary>
        public const int AmbientLight = 3128;

        /// <summary>`[0x1825C]`: the diffuse coefficient of the same light (measured, 0x33C7).</summary>
        public const int DiffuseLight = 13255;

        /// <summary>
        /// The part of the shade that does not depend on the normal: `ambient * f18`, already shifted, or
        /// the whole light for a record with no factors at all.  A record with `Factor16` set takes that
        /// factor as a constant shade instead (`FUN_0001C4B6` 0x1C4B6: the branch `[EDI+0x1C] != 0`, which
        /// no `.SHP` material in `CARS.MAT` takes).
        /// </summary>
        public static int ShadeConstant(MaterialRecord record)
        {
            if (record.Factor16 != 0) return record.Factor16;
            if (record.Factor18 == 0 && record.Factor1A == 0 && record.Factor1C == 0)
                return AmbientLight + DiffuseLight;
            return (AmbientLight * record.Factor18) >> 14;
        }

        /// <summary>The normal-dependent part: the record's diffuse factor (`+0x1A`), in 2.14.</summary>
        public static int ShadeGain(MaterialRecord record)
        {
            if (record.Factor16 != 0) return 0;
            if (record.Factor18 == 0 && record.Factor1A == 0 && record.Factor1C == 0) return 0;
            return record.Factor1A;
        }

        /// <summary>
        /// The palette index a face of this material takes, for a world-space normal whose Y is
        /// <paramref name="normalY"/> (-1 down .. +1 up).  This is the formula above, rounded the way the
        /// renderer's shifts truncate.
        /// </summary>
        public static int RampIndex(MaterialRecord record, float normalY)
        {
            int term = Mathf.Clamp(Mathf.FloorToInt(Mathf.Clamp01(normalY) * Full + 1e-4f), 0, Full);
            int shade = ShadeConstant(record) + ((ShadeGain(record) * term) >> 14);
            if (shade > Full) shade = Full;

            int baseIndex = record.ShadeBase;
            int topIndex = Mathf.Max(baseIndex, record.ShadeTop);
            int index = baseIndex + (((topIndex - baseIndex) * shade) >> 14);
            return Mathf.Clamp(index, baseIndex, topIndex);
        }

        /// <summary>The ramp a face of this material is painted from: its `.MAT` record's base and top.</summary>
        public static void Configure(Material material, MaterialRecord record)
        {
            Configure(material, record.ShadeBase, Mathf.Max(record.ShadeBase, record.ShadeTop),
                      ShadeConstant(record), ShadeGain(record));
        }

        /// <summary>The same, from the numbers a built mesh already carries.</summary>
        public static void Configure(Material material, ShpMeshGroup group)
        {
            Configure(material, group.PaletteIndex, group.PaletteTop, group.ShadeConstant, group.ShadeGain);
        }

        static void Configure(Material material, int baseIndex, int topIndex, int shadeConstant, int shadeGain)
        {
            material.SetFloat("_PaletteIndex", baseIndex);
            material.SetFloat("_PaletteTop", topIndex);
            material.SetFloat("_ShipLit", 1f);
            material.SetFloat("_ShipShade", shadeConstant / (float)Full);
            material.SetFloat("_ShipGain", shadeGain / (float)Full);
        }
    }
}
