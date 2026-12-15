// The race track's sky (docs/race-screen.md section 11; the data is SkyRamp).
//
// The original does not have a sky texture: the track's draw callback fills the sky with a gradient of
// palette entries, in bands parallel to the horizon.  CAN's callback (0x43321) is one fill of material
// record 29 ("Sky", palette indices 144..159 - the palette's own 16-entry blue ramp), and
// FUN_0001D6F7 gives each of its 16 levels a screen offset measured *perpendicular to the horizon*.
// The four uniforms are per track, read from its own callback: every gradient uses 16 levels and the
// same geometry, and the shade (EBP) differs - 0x600 on CAN, CHICAGO, CAVE and EGYPT, 0xC00 on NORWAY,
// 0x1200 on AMAZON, LONDON and NEWYORK, 0x1800 on HAWAII.  Tokyo's callback (0x43698) builds no level
// table at all: it fills the viewport with palette index 1, which is the single-level ramp this shader
// paints flat.
//
//   angle_k = k * 0x200                      ; the sine table's quadrant is 0x4000 = 90 deg,
//                                            ; so one level is 45/16 = 2.8125 deg
//   V_k     = 0x100 * 0xC00 / 0x4000 * tan^2(angle_k) = 48 * tan^2(angle_k)   ; pixels
//
// The 45 degrees and the 0x600 shade are the callback's; 0x100 is the race screen's projection
// constant (256 pixels per tangent unit).  Level 0 (V = 0) is the horizon, at the material's +0x14 =
// 159 (the ramp's lightest entry); level 15 (V = 39 px) is +0x10 = 144, and everything above it is
// 144 as well.  The bands therefore crowd together near the horizon, which is why the horizon line
// reads as a thin light rim over a flat dark sky.
//
// Dividing V_k by the projection constant turns the offsets into elevations - tan(elevation_k) =
// V_k / 0x100 = 0.1875 * tan^2(angle_k) - so the same rule holds in the port's own projection, its
// own field of view and any resolution: the band a pixel is in depends only on the world elevation
// of the ray through it.  A pixel's elevation is what the shader computes below; SkyRamp is the same
// rule in C# for the tests and the document.
Shader "Slipstream/PaletteSky"
{
    Properties
    {
        _Palette ("Palette LUT (256x1)", 2D) = "white" {}
        _TopIndex ("Index at the horizon (the Sky record's +0x14)", Float) = 159
        _BaseIndex ("Index above the last band (the Sky record's +0x10)", Float) = 144
        _Levels ("Ramp levels (the callback's DL)", Float) = 16
        _Compression ("Band compression (2 * EBP / 0x4000)", Float) = 0.1875
        _GroundIndex ("Palette index below the horizon (the Ground record's ramp)", Float) = 159
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off
        ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _Palette;
            float _TopIndex;
            float _BaseIndex;
            float _Levels;
            float _Compression;
            float _GroundIndex;

            struct appdata
            {
                float4 vertex : POSITION;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 ray : TEXCOORD0;
            };

            // The skybox object's matrix is the camera's rotation (the built-in procedural skybox
            // reads its view ray the same way), so the object-space vertex turns into a world
            // direction.
            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.ray = v.vertex.xyz;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                // a single-level ramp is Tokyo's rectangle fill: one index over the whole sky
                if (_Levels < 1.5)
                {
                    fixed4 flat = tex2D(_Palette, float2((_TopIndex + 0.5) / 256.0, 0.5));
                    return fixed4(flat.rgb, 1.0);
                }

                float3 dir = normalize(mul((float3x3)unity_ObjectToWorld, i.ray));
                float horizontal = length(dir.xz);
                // The callback is two fills around the horizon: FUN_0001D3B6 paints the ramp above it and
                // FUN_0001D3F8 the quad below it in the track's "Ground" record's colour (FUN_0001D584 /
                // FUN_0001D614).  The port paints the ground as the skybox's lower hemisphere.
                float tangent = horizontal > 1e-5 ? dir.y / horizontal : (dir.y > 0.0 ? 1e5 : -1e5);
                float index;
                if (tangent < 0.0)
                {
                    index = _GroundIndex;
                }
                else
                {
                    float levelAngle = radians(45.0) / max(_Levels, 1.0);
                    float level = floor(atan(sqrt(tangent / max(_Compression, 1e-6))) / levelAngle);
                    level = min(level, _Levels - 1.0);
                    // FUN_0001D6F7's colour accumulator: top + k * (base - top) / (levels - 1)
                    float span = _Levels > 1.0 ? (_BaseIndex - _TopIndex) / (_Levels - 1.0) : 0.0;
                    index = _TopIndex + floor(level * span + 1e-4);
                    index = clamp(index, min(_TopIndex, _BaseIndex), max(_TopIndex, _BaseIndex));
                }
                // the centre of the texel the palette index names, through the point-filtered LUT
                fixed4 c = tex2D(_Palette, float2((index + 0.5) / 256.0, 0.5));
                return fixed4(c.rgb, 1.0);
            }
            ENDCG
        }
    }
    FallBack Off
}
