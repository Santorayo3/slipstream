// TMP's bitmap shader with the atlas *colour* kept (docs/formats/fnt.md, docs/asset-pipeline.md).
//
// TMP's own `TextMeshPro/Mobile/Bitmap` takes only the atlas alpha - `fixed4(color.rgb, color.a *
// tex.a)` - which is right for a glyph mask but wrong here: a Slipstream .FNT is palette indices, and
// the blitter at 0x32A92 copies the index into the framebuffer, so the original text is white with a
// grey anti-aliasing ramp and a coloured drop shadow *inside the glyph*.  The bake resolves those
// indices through the screen's palette and stores the result in the atlas RGB, so this shader samples
// the texture colour and lets the vertex colour (the TMP tint, white by default) multiply it.
//
// Everything else is the stock bitmap shader: same properties (TMP and the UI mask code look for them
// by name), same stencil and clip handling, same blend.  It lives in a Resources folder because in a
// player no asset references it - the font is rebuilt at runtime and finds it with Shader.Find.
Shader "Slipstream/TMP Bitmap Palette"
{
    Properties
    {
        _MainTex            ("Font Atlas", 2D) = "white" {}
        _Color              ("Text Color", Color) = (1,1,1,1)
        _DiffusePower       ("Diffuse Power", Range(1.0,4.0)) = 1.0
        _Grey               ("Grey (0 = colour, 1 = grey)", Range(0, 1)) = 0

        _Pattern            ("Dissolve Pattern", 2D) = "black" {}
        _PatternSize        ("Pattern Size", Vector) = (1, 1, 0, 0)
        _Level              ("Level (0..65535, solid at 65535)", Float) = 65535
        _RowRect            ("Row rect in the canvas (x, y, width, height)", Vector) = (0, 0, 1, 1)

        _VertexOffsetX      ("Vertex OffsetX", float) = 0
        _VertexOffsetY      ("Vertex OffsetY", float) = 0
        _MaskSoftnessX      ("Mask SoftnessX", float) = 0
        _MaskSoftnessY      ("Mask SoftnessY", float) = 0

        _ClipRect           ("Clip Rect", vector) = (-32767, -32767, 32767, 32767)

        _StencilComp        ("Stencil Comparison", Float) = 8
        _Stencil            ("Stencil ID", Float) = 0
        _StencilOp          ("Stencil Operation", Float) = 0
        _StencilWriteMask   ("Stencil Write Mask", Float) = 255
        _StencilReadMask    ("Stencil Read Mask", Float) = 255

        _CullMode           ("Cull Mode", Float) = 0
        _ColorMask          ("Color Mask", Float) = 15
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" }

        Stencil
        {
            Ref[_Stencil]
            Comp[_StencilComp]
            Pass[_StencilOp]
            ReadMask[_StencilReadMask]
            WriteMask[_StencilWriteMask]
        }

        Lighting Off
        Cull [_CullMode]
        ZTest [unity_GUIZTestMode]
        ZWrite Off
        Fog { Mode Off }
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask[_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma fragmentoption ARB_precision_hint_fastest

            #pragma multi_compile __ UNITY_UI_CLIP_RECT
            #pragma multi_compile __ UNITY_UI_ALPHACLIP

            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            struct appdata_t
            {
                float4 vertex   : POSITION;
                fixed4 color    : COLOR;
                float2 texcoord0 : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex    : SV_POSITION;
                fixed4 color     : COLOR;
                float2 texcoord0 : TEXCOORD0;
                float4 mask      : TEXCOORD2;
                float2 canvas    : TEXCOORD3;
            };

            sampler2D _MainTex;
            sampler2D _Pattern;
            fixed4 _Color;
            float _DiffusePower;
            float _Grey;
            float4 _PatternSize;
            float _Level;
            float4 _RowRect;

            uniform float _VertexOffsetX;
            uniform float _VertexOffsetY;
            uniform float4 _ClipRect;
            uniform float _MaskSoftnessX;
            uniform float _MaskSoftnessY;
            uniform float _UIMaskSoftnessX;
            uniform float _UIMaskSoftnessY;
            uniform int _UIVertexColorAlwaysGammaSpace;

            v2f vert (appdata_t v)
            {
                v2f OUT;
                float4 vert = v.vertex;
                vert.x += _VertexOffsetX;
                vert.y += _VertexOffsetY;

                vert.xy += (vert.w * 0.5) / _ScreenParams.xy;

                if (_UIVertexColorAlwaysGammaSpace && !IsGammaSpace())
                {
                    v.color.rgb = UIGammaToLinear(v.color.rgb);
                }
                OUT.vertex = UnityPixelSnap(UnityObjectToClipPos(vert));
                OUT.color = v.color;
                OUT.color *= _Color;
                OUT.color.rgb *= _DiffusePower;
                OUT.texcoord0 = v.texcoord0;
                OUT.canvas = v.vertex.xy;      // a UI vertex is in the canvas root's local space

                float2 pixelSize = OUT.vertex.w;
                const float4 clampedRect = clamp(_ClipRect, -2e10, 2e10);
                const half2 maskSoftness = half2(max(_UIMaskSoftnessX, _MaskSoftnessX),
                                                 max(_UIMaskSoftnessY, _MaskSoftnessY));
                OUT.mask = float4(vert.xy * 2 - clampedRect.xy - clampedRect.zw,
                                  0.25 / (0.25 * maskSoftness + pixelSize.xy));

                return OUT;
            }

            fixed4 frag (v2f IN) : COLOR
            {
                // the atlas holds the glyph's own colour, the vertex colour is the tint on top of it -
                // and the tint's *alpha* is what fades a whole label, so it modulates both channels
                fixed4 glyph = tex2D(_MainTex, IN.texcoord0);
                fixed4 color = fixed4(glyph.rgb * IN.color.rgb, glyph.a * IN.color.a);

                // the vehicle screen's fade greyed the *palette* the glyphs were stamped through, and
                // the atlas keeps those colours: the same law per texel - each colour toward its mean
                fixed mean = (color.r + color.g + color.b) * (1.0 / 3.0);
                color.rgb = lerp(color.rgb, mean.xxx, _Grey);

                // the front end dissolves a row's whole bitmap with one 16-bit sequence started at its
                // top-left pixel (FUN_0003259e): the label is drawn over that bitmap, so it reads the
                // same pattern at the pixel the row's own blit would be testing.  Like the picture
                // shader (MenuDissolve) the fragment's canvas vertex (a UI vertex is in the canvas
                // root's local space, not in world space and not SV_POSITION whose y runs down on
                // D3D) is mapped against _RowRect, the row's rect in that same space.  The row's uv
                // runs 0..1 over the whole pattern texture.
                if (_Level < 65534.5)
                {
                    float2 rowUv = float2((IN.canvas.x - _RowRect.x) / max(_RowRect.z, 1e-5),
                                          (_RowRect.y + _RowRect.w - IN.canvas.y) /
                                          max(_RowRect.w, 1e-5));
                    float threshold = tex2D(_Pattern, saturate(float2(rowUv.x, 1.0 - rowUv.y))).r;
                    clip(_Level - threshold - 0.0001);
                }

                #if UNITY_UI_CLIP_RECT
                    half2 m = saturate((_ClipRect.zw - _ClipRect.xy - abs(IN.mask.xy)) * IN.mask.zw);
                    color *= m.x * m.y;
                #endif

                #if UNITY_UI_ALPHACLIP
                    clip(color.a - 0.001);
                #endif

                return color;
            }
            ENDCG
        }
    }
}
