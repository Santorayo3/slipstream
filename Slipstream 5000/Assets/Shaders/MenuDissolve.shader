// The front end's palette-independent screen change (docs/formats/mainmenu.md): the original does not
// fade a menu in, it *dissolves* the button bitmaps in with a fixed 16-bit sequence, 70 frames each way.
//
//   FUN_0003259e  BX = level, seed 0x5A4A, per pixel:
//                   v = v + 1; c = v & 1; v >>= 1; if (c) v ^= 0xB400;
//                   store the pixel only when v < level
//
// The sequence is per bitmap, starting at its top-left pixel, so the pattern texture is 120x15 - the
// button size - and is sampled with the Image's own uv.  _Level keeps the original's 0..65535 units so
// the comparison is the same one: discard when pattern >= level.  The buttons are the only thing that
// dissolves; the screen behind them is drawn solid every frame (FUN_0004d2c5 draws MAINMENU.SPR first).
Shader "Slipstream/Menu Dissolve"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _Pattern ("Dissolve Pattern", 2D) = "black" {}
        _Level ("Level (0..65535)", Float) = 65535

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
            sampler2D _Pattern;
            float4 _MainTex_ST;
            float4 _Color;
            float _Level;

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
                // 0xFFFF is the original's "draw it solid" case (FUN_0003259e jumps to the plain
                // blitter), so the one pixel whose sequence value is exactly 0xFFFF is drawn too
                if (_Level < 65534.5)
                {
                    float threshold = tex2D(_Pattern, i.uv).r;
                    clip(_Level - threshold - 0.0001);
                }
                return tex2D(_MainTex, i.uv) * i.color;
            }
            ENDCG
        }
    }
}
