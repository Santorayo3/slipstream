// The vehicle screen's fade to grey (docs/formats/vehicle-select.md).
//
// The original fades a *palette*, not a picture: on a click it builds a grey version of the screen
// palette (FUN_000458c8 at 0x45b99) by replacing every entry with
//
//     grey = (r * 0x55 >> 8) + (g * 0x55 >> 8) + (b * 0x55 >> 8)      ; (r + g + b) / 3, in six bits
//
// and then, every frame, blends the picture's palette toward that grey one at the level
// [0x462E0] (FUN_0005b9ed: result = colour + (grey - colour) * level / 16384, level 0 = colour,
// 0x4000 = grey) and uploads it (FUN_00032c5c).  The level ramps 0 -> 0x4000 when a craft is picked
// and back to 0 when the panel is cancelled.
//
// A Unity sprite is RGBA, so the equivalent of "each palette entry collapses to its own average" is
// done per pixel: the colour is mixed toward its own mean.  The weights are equal because the
// original's are (85/256 for each of the three channels, not a luma weighting).
Shader "Slipstream/Menu Grey"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _Grey ("Grey (0 = colour, 1 = grey)", Range(0, 1)) = 0

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
            "CanUseSpriteAtlas" = "True"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float4 color  : COLOR;
                float2 uv     : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                fixed4 color  : COLOR;
                float2 uv     : TEXCOORD0;
            };

            sampler2D _MainTex;
            float4 _MainTex_ST;
            float4 _Color;
            float _Grey;

            v2f vert(appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.color = v.color * _Color;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 c = tex2D(_MainTex, i.uv) * i.color;
                fixed mean = (c.r + c.g + c.b) * (1.0 / 3.0);
                c.rgb = lerp(c.rgb, mean.xxx, _Grey);
                return c;
            }
            ENDCG
        }
    }
}
