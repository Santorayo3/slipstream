// The track's textured material: a .SPR picture (the .MAT record's texture family) through the mesh's
// own texture coordinates, shaded by the material record's colour and a single directional light.
//
// The `.MAT` record's RGB is how the original shades a surface (the runtime table's shade fields), and
// the panel's UVs are already in the mesh, so a panel is `texture * record colour * light`.  Indexing
// the texture through the track palette happens at bake/hydration time (SpriteTexture resolves the
// palette), because the .SPR is a palette-indexed picture and the palette is a per-track asset.
Shader "Slipstream/PaletteTexturedLit"
{
    Properties
    {
        _MainTex ("Texture (.SPR picture)", 2D) = "white" {}
        _Tint ("Tint", Color) = (1,1,1,1)
        _Ambient ("Ambient", Range(0,1)) = 0.6
        // A sprite may name a transparent palette index (docs/formats/spr.md, header +0x08); SpriteTexture
        // uploads those pixels with alpha 0 and the fragment is dropped below this cutoff, exactly as the
        // original's blitter skips them.  -1 keeps every pixel (used to compare a frame with and without).
        _Cutoff ("Alpha cutoff", Float) = 0.5
        // The layer's depth-buffer nudge in NDC (TrackMeshBuilder.LayerDepthBias x overlay rank): the later
        // submesh wins a coincident tie, which is the original's painter's order; no vertex moves.
        _LayerDepthBias ("Layer depth bias", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        // the original draws both sides of a polygon, and a tunnel is seen from the inside
        Cull Off
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            // The original has no depth buffer: a panel drawn later paints over one drawn earlier.  An equal
            // z passes this test, so the later *submesh* wins a coincident tie - the layer order is the
            // mesh's submesh order (TrackMeshBuilder sorts the groups by their overlay rank).
            ZWrite On
            ZTest LEqual
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            float _Cutoff;
            float _LayerDepthBias;
            fixed4 _Tint;
            float _Ambient;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
                fixed4 color : COLOR;
                UNITY_FOG_COORDS(2)
            };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                // a layer leans towards the camera by its rank, so the later submesh wins a coincident tie
                // in the depth test (no vertex moves - the bias is in clip space only)
                o.pos.z -= _LayerDepthBias * o.pos.w;
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.color = v.color;
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                fixed4 tex = tex2D(_MainTex, i.uv);
                // The original's blitter skips a pixel whose index is the sprite's transparent one
                // (docs/formats/spr.md, header +0x08; 0xFFFF means the picture is opaque).  SpriteTexture
                // uploads those pixels with alpha 0, so cutting them out is the same rule - and it is what
                // makes the river's bank strips show the water through their holes (CAN's `cansnd3.spr`).
                clip(tex.a - _Cutoff);
                float3 lightDir = normalize(_WorldSpaceLightPos0.xyz);
                // both faces of a panel are drawn, so the light term takes the absolute dot
                float facing = abs(dot(normalize(i.worldNormal), lightDir));
                float lit = _Ambient + (1.0 - _Ambient) * facing;
                // the vertex colour is the .MAT record's RGB (0..255 stored as 0..1 by the builder)
                fixed3 shade = saturate(i.color.rgb);
                fixed4 c = fixed4(tex.rgb * shade * lit * _Tint.rgb, tex.a * _Tint.a);
                UNITY_APPLY_FOG(i.fogCoord, c);
                return c;
            }
            ENDCG
        }
    }
    FallBack Off
}

