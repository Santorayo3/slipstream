// The palette-lit material the decoders feed (docs/unity-plan.md §4, docs/formats/pal.md).
//
// A 256×1 LUT built from PaletteFile.ToEightBitImage() is the whole colour source, exactly as the
// original hardware maps an index through the DAC: a palette swap is a texture upload, not a material
// rebuild.  `_PaletteIndex` names the entry this material draws with; the vertex colour is kept
// available for a lit variant.
Shader "Slipstream/PaletteLit"
{
    Properties
    {
        _MainTex ("Palette LUT (256x1)", 2D) = "white" {}
        _PaletteIndex ("Palette index", Float) = 0
        _Tint ("Tint", Color) = (1,1,1,1)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        // the original draws both sides of a polygon, and the .SHP winding is not decoded
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float _PaletteIndex;
            fixed4 _Tint;

            struct appdata
            {
                float4 vertex : POSITION;
                fixed4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                fixed4 color : COLOR;
            };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                // the centre of the texel the palette index names, through the point-filtered LUT
                float u = (_PaletteIndex + 0.5) / 256.0;
                fixed4 lut = tex2D(_MainTex, float2(u, 0.5));
                return lut * _Tint;
            }
            ENDCG
        }
    }
    FallBack Off
}
