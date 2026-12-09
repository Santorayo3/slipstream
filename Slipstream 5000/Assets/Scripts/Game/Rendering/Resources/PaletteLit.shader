// The palette-lit material the decoders feed (docs/unity-plan.md, section 4; docs/formats/pal.md).
//
// A 256x1 LUT built from PaletteFile.ToEightBitImage() is the whole colour source, exactly as the
// original hardware maps an index through the DAC: a palette swap is a texture upload, not a material
// rebuild.  _PaletteIndex names the entry this material draws with.
//
// The original shades a solid with Gouraud lighting against its own light direction; this shader does
// the same with a single directional light, because a craft made only of a flat palette colour has no
// readable form (docs/unity-plan.md section 4: presentation is Tier B).  Both faces are drawn - the
// ship and track winding is not decoded - so the light term takes the absolute dot product.
Shader "Slipstream/PaletteLit"
{
    Properties
    {
        _MainTex ("Palette LUT (256x1)", 2D) = "white" {}
        _PaletteIndex ("Palette index", Float) = 0
        _Tint ("Tint", Color) = (1,1,1,1)
        _Ambient ("Ambient", Range(0,1)) = 0.62
        // The layer's depth-buffer nudge in NDC (TrackMeshBuilder.LayerDepthBias x overlay rank): the later
        // submesh wins a coincident tie, which is the original's painter's order; no vertex moves.
        _LayerDepthBias ("Layer depth bias", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Cull Off
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float _PaletteIndex;
            float _LayerDepthBias;
            fixed4 _Tint;
            float _Ambient;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                fixed4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldNormal : TEXCOORD0;
                fixed4 color : COLOR;
                UNITY_FOG_COORDS(1)
            };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                // a layer leans towards the camera by its rank, so the later submesh wins a coincident tie
                // in the depth test (no vertex moves - the bias is in clip space only)
                o.pos.z -= _LayerDepthBias * o.pos.w;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.color = v.color;
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                // the centre of the texel the palette index names, through the point-filtered LUT
                float u = (_PaletteIndex + 0.5) / 256.0;
                fixed4 lut = tex2D(_MainTex, float2(u, 0.5));
                float3 lightDir = normalize(_WorldSpaceLightPos0.xyz);
                float facing = abs(dot(normalize(i.worldNormal), lightDir));
                float lit = _Ambient + (1.0 - _Ambient) * facing;
                fixed4 c = fixed4(lut.rgb * lit * _Tint.rgb, lut.a * _Tint.a);
                UNITY_APPLY_FOG(i.fogCoord, c);
                return c;
            }
            ENDCG
        }
    }
    FallBack Off
}
