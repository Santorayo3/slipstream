// The track renderer's view mask and the underwater fog (docs/formats/track.md, "the draw mask").
//
// Every track box carries a visibility word at +0x16.  `FUN_00039d5a` takes the current slot's box
// (the box of the slot the eye is in, found by FUN_000383f8) and stores `word[box+0x16] & 0x5F` at
// [0x33EF0]; `FUN_00039a6e` then draws a slot's box only when
//
//   (boxWord & mask) != 0
//   and not ((mask & 0x8) == 0 and (boxWord & 0x8) != 0).
//
// A scenery object has its own word at +0x36 and is drawn when `word[obj+0x36] & mask != 0`
// (`FUN_00037931`).  This is what hides the other layers of HAWAII: the surface route has mask 0x1,
// the sea floor masks 0x8 / 0x9 / 0x10 / 0x14 / 0x18 / 0x1C, and only the box layer the eye is in is
// drawn.
//
// The underwater layer is **exactly** mask 0x10 (`FUN_0003aa60` compares `[0x33EF0]` with 0x10):
// instead of the sky callback it fills the viewport with the base palette index of the track's
// "UnderSea" material (FUN_0003984e -> FUN_0001a165 -> FUN_0002cc14), sets the lighting to the
// track light, clamps the far plane to 0xEE480 (`FUN_00018ad9`, restored per object), and enables the
// fog FUN_000195f1(0x3B920, 0x8EF80, 0):
//
//   FUN_0001c57e(depth): 0 up to 0x3B920, (depth - start) * 0x4000 / (end - start) between, 0x4000
//   from 0x8EF80 on - both distances in world units, 16.16 fixed point.
//   FUN_0001a290 / FUN_0001a1c8 / FUN_0001cce9 / FUN_0001c4b6 then blend the shade towards
//   [0x18238] (= 0) by that factor before walking the material's ramp, so distant palette surfaces
//   fade to the ramp's base; textured fills do not call a fog routine and keep their picture.
using System;

namespace Slipstream.Content
{
    /// <summary>The view-mask tests `FUN_00039a6e` and `FUN_00037931` perform.</summary>
    public static class TrackVisibility
    {
        /// <summary>The bits `0x39d5a` keeps from box+0x16 in `[0x33EF0]`.</summary>
        public const int MaskBits = 0x5F;
        /// <summary>
        /// The word `39cd6` stores before resolving the view slot; it stays `0xFFFF` when no slot
        /// contains the eye, which draws every box and scenery object instead of hiding a layer.
        /// </summary>
        public const int NoSlotMask = 0xFFFF;
        /// <summary>The value that selects the underwater background, fog and far clip.</summary>
        public const int Underwater = 0x10;
        /// <summary>The layer bit that also excludes boxes with bit 8 when the mask lacks it.</summary>
        public const int Layer8 = 0x08;

        /// <summary>`word[box+0x16] &amp; 0x5F`: the frame's mask ([0x33EF0]).</summary>
        public static int ViewMask(int boxVisibilityWord) => boxVisibilityWord & MaskBits;

        /// <summary>`FUN_0003aa60`'s underwater branch: the mask is exactly 0x10.</summary>
        public static bool IsUnderwater(int viewMask) => viewMask == Underwater;

        /// <summary>`FUN_00039a6e`'s box gate, including its bit-8 rule.</summary>
        public static bool IsVisible(int boxVisibilityWord, int viewMask)
        {
            if ((boxVisibilityWord & viewMask) == 0) return false;
            if ((viewMask & Layer8) == 0 && (boxVisibilityWord & Layer8) != 0) return false;
            return true;
        }

        /// <summary>`FUN_00037931`'s scenery-object gate: just `word[obj+0x36] &amp; mask`.</summary>
        public static bool IsObjectVisible(int objectVisibilityWord, int viewMask) =>
            (objectVisibilityWord & viewMask) != 0;
    }

    /// <summary>
    /// The underwater fog's constants and arithmetic: `FUN_000195f1(0x3B920, 0x8EF80, 0)`,
    /// `FUN_0001c57e` and the shade blend in `FUN_0001a290`/`FUN_0001c4b6`.
    /// </summary>
    public static class UnderwaterFog
    {
        /// <summary>`[0x18228]`: the fog start distance, 16.16 world units (3.72265625).</summary>
        public const int StartRaw = 0x3B920;
        /// <summary>`[0x1822c]`: the fog end distance, 16.16 world units (8.935546875).</summary>
        public const int EndRaw = 0x8EF80;
        /// <summary>`[0x18238]`: the shade the fog blends to (`ECX = 0` in `FUN_000195f1`).</summary>
        public const int TargetShade = 0x0000;
        /// <summary>`FUN_0003aa60`'s far clip (`FUN_00018ad9(0xEE480)`), 16.16 world units.</summary>
        public const int FarClipRaw = 0xEE480;
        /// <summary>One in the renderer's 2.14 shade fixed point.</summary>
        public const int FullShade = 0x4000;

        public const float StartWorld = StartRaw / 65536f;
        public const float EndWorld = EndRaw / 65536f;
        public const float FarClipWorld = FarClipRaw / 65536f;

        /// <summary>
        /// `FUN_0001c57e`: the fog factor in 0..0x4000 for a projected depth in 16.16 world units.
        /// The original shifts the difference left 30, divides by the range, then shifts the quotient
        /// right 16 - exactly `(depth - start) * 0x4000 / (end - start)` truncated.
        /// </summary>
        public static int FactorRaw(int depthRaw)
        {
            if (depthRaw <= StartRaw) return 0;
            if (depthRaw >= EndRaw) return FullShade;
            long scaled = ((long)(depthRaw - StartRaw) << 30) / (EndRaw - StartRaw);
            return (int)(scaled >> 16);
        }

        /// <summary>`FUN_0001c57e` for a world-space projected depth, as a 0..1 fraction.</summary>
        public static float Factor(float depthWorld)
        {
            if (depthWorld <= StartWorld) return 0f;
            if (depthWorld >= EndWorld) return 1f;
            return (depthWorld - StartWorld) / (EndWorld - StartWorld);
        }

        /// <summary>
        /// The shade after the fog blend: 0 keeps the shade, 0x4000 takes the target.  The original
        /// does `shade += ((target - shade) * factor) >> 14`, clamped to 0..0x4000.
        /// </summary>
        public static int ApplyShade(int shade, int factor)
        {
            if (factor <= 0) return shade;
            if (factor >= FullShade) return TargetShade;
            long product = (long)(TargetShade - shade) * factor;
            int blended = shade + (int)(product >> 14);
            if (blended < 0) return 0;
            if (blended > FullShade) return FullShade;
            return blended;
        }

        /// <summary>The ramp index `base + ((top - base) * shade >> 14)` with the fog applied.</summary>
        public static int ShadeIndex(int baseIndex, int topIndex, int shade, int factor)
        {
            int fogged = ApplyShade(shade, factor);
            return baseIndex + (((topIndex - baseIndex) * fogged) >> 14);
        }
    }
}
