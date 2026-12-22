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
        // 0 off, 1 front, 2 back: a .SHP shape's faces are culled by their own normal
        // (FUN_000193FF), and ShpMeshBuilder winds each fan to agree with it.
        _Cull ("Cull mode (0 off, 1 front, 2 back)", Float) = 0
        _Ambient ("Ambient", Range(0,1)) = 0.6
        // A sprite may name a transparent palette index (docs/formats/spr.md, header +0x08); SpriteTexture
        // uploads those pixels with alpha 0 and the fragment is dropped below this cutoff, exactly as the
        // original's blitter skips them.  -1 keeps every pixel (used to compare a frame with and without).
        _Cutoff ("Alpha cutoff", Float) = 0.5
        // .SHP shapes carry their coplanar-order depth step in TEXCOORD2.y in mesh units; the vertex
        // shader scales it by the object's scale.  Track panels carry world units and leave this 0.
        _RecessInMeshUnits ("Panel recess is in mesh units", Range(0,1)) = 0
        // How far one step of the mesh's paint order leans towards the camera in view depth, in world units
        // (TrackMeshBuilder.LayerDepthBias).  A panel's step is its index in its box's panel list, which is
        // the order the original's drawer paints them in; the fragment shader subtracts it from its view
        // depth before projecting, so the bias is a fixed world distance and cannot grow with distance.
        _LayerDepthBias ("Layer depth bias per paint step (world units)", Float) = 0
        // Track meshes carry a placed panel id in TEXCOORD2.x; the global panel texture's g says whether
        // the current view mask draws that box (TrackVisibility).
        _UsePanelData ("Use per-panel visibility", Range(0,1)) = 0
        // The moving doors are clipped by a plane through the record's fixed point (+0x18) with
        // normal (0x0 - the stored motion axis): the original sets this plane in 0x3C22A before
        // drawing the quad, so the part sliding through the tunnel wall/ceiling is cut off exactly
        // where the wall is (FUN_0003C22A -> 0x21DC8 / 0x18CF4).  The plane is (nx, ny, nz,
        // -dot(n, point)) in world coordinates; zero disables it for ordinary surfaces.
        _SlipClipActive ("Door clip plane active", Range(0,1)) = 0
        _SlipClipPlane ("Door clip plane (xyz normal, w)", Vector) = (0,0,0,0)
        // Water reflection experiment (Tier B): the planar reflection WaterReflection renders into
        // the global _SlipWaterReflectionTex.  0 keeps the ordinary textured panel.
        _WaterReflection ("Water planar reflection", Range(0,1)) = 0
        _WaterReflectionStrength ("Water reflection strength", Range(0,1)) = 0.85
        _WaterDistortion ("Water reflection ripple distortion", Range(0,0.03)) = 0.003
        _WaterReflectionTint ("Water reflection tint", Color) = (0.82, 0.92, 1, 1)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        // the original draws both sides of a polygon, and a tunnel is seen from the inside
        Cull [_Cull]
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            // The original has no depth buffer: a panel drawn later paints over one drawn earlier.  The
            // panels lean by their own paint order (see the fragment shader) and an equal z still passes, so a
            // coincident surface resolves the way the original paints it.
            ZWrite On
            ZTest LEqual
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            float _Cutoff;
            float _RecessInMeshUnits;
            float _LayerDepthBias;
            fixed4 _Tint;
            float _Ambient;
            float _UsePanelData;
            float _SlipClipActive;
            float4 _SlipClipPlane;
            sampler2D _SlipPanelData;
            float _SlipPanelWidth;
            float _WaterReflection;
            float _WaterReflectionStrength;
            float _WaterDistortion;
            fixed4 _WaterReflectionTint;
            sampler2D _SlipWaterReflectionTex;
            float _SlipWaterReflectionActive;
            float _SlipWaterClip;
            float _SlipWaterPlaneY;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
                // x = the panel's index in its box's panel list (TrackMeshBuilder.PaintChannel)
                float4 paint : TEXCOORD1;
                // x = the placed panel's id in TrackMeshResult.PanelInstances (or the .SHP face id);
                // y = its depth recess: world units on track panels, mesh units on .SHP shapes (scaled
                // by the object's scale in vert before SlipTrackDepth adds it)
                float2 panel : TEXCOORD2;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
                fixed4 color : COLOR;
                float2 panel : TEXCOORD3;
                float viewDepth : TEXCOORD4;
                float paint : TEXCOORD5;
                float3 worldPos : TEXCOORD6;
                float4 screenPos : TEXCOORD7;
                UNITY_FOG_COORDS(2)
            };

            v2f vert (appdata v)
            {
                v2f o;
                // The paint-order lean and the duplicate-panel recess are applied per fragment in
                // `SlipTrackDepth` (see PaletteLit.shader) so a panel crossing the eye keeps its
                // exact screen shape and its exact world recess.
                float4 viewPos = mul(UNITY_MATRIX_MV, v.vertex);
                o.pos = mul(UNITY_MATRIX_P, viewPos);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.color = v.color;
                float recessScale = _RecessInMeshUnits > 0.5
                    ? length(float3(UNITY_MATRIX_M._m00, UNITY_MATRIX_M._m10, UNITY_MATRIX_M._m20))
                    : 1.0;
                o.panel = float2(v.panel.x, v.panel.y * recessScale);
                o.viewDepth = -viewPos.z;
                o.paint = v.paint.x;
                o.worldPos = mul(UNITY_MATRIX_M, float4(v.vertex.xyz, 1.0)).xyz;
                o.screenPos = ComputeScreenPos(o.pos);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            // The device depth for a fragment `recess` world units further from the eye (the
            // TrackMeshBuilder.DuplicatePanelRecess of an earlier duplicate panel) and leaned
            // `layerLean` world units towards it at `viewDepth` (the same rule as PaletteLit).
            float SlipTrackDepth (float viewDepth, float recess, float layerLean)
            {
                float leaned = max(viewDepth - layerLean + recess, 1e-3);
                float z = UNITY_MATRIX_P._m33 > 0.5
                    ? UNITY_MATRIX_P._m22 * -leaned + UNITY_MATRIX_P._m23
                    : -UNITY_MATRIX_P._m22 + UNITY_MATRIX_P._m23 / leaned;
                #if defined(UNITY_REVERSED_Z)
                return saturate(z);
                #else
                return saturate(z * 0.5 + 0.5);
                #endif
            }

            fixed4 frag (v2f i, out float outDepth : SV_Depth) : SV_Target
            {
                outDepth = SlipTrackDepth(i.viewDepth, i.panel.y, _LayerDepthBias * i.paint);
                // The mirror pass (WaterReflection): the water panels are double-sided and would cover
                // the whole reflection, so they are dropped; everything below the river plane is cut
                // away so the banks and canyon floor do not occlude the reflected view.
                if (_SlipWaterClip > 0.5)
                {
                    if (_WaterReflection > 0.5) discard;
                    clip(i.worldPos.y - _SlipWaterPlaneY);
                }
                if (_UsePanelData > 0.5)
                {
                    float visible = tex2D(_SlipPanelData,
                        float2((i.panel.x + 0.5) / max(_SlipPanelWidth, 1.0), 0.5)).g;
                    clip(visible - 0.5);
                }
                if (_SlipClipActive > 0.5)
                    clip(dot(i.worldPos, _SlipClipPlane.xyz) + _SlipClipPlane.w);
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
                if (_WaterReflection > 0.5 && _SlipWaterReflectionActive > 0.5)
                {
                    // Planar reflection: the water pixel's own screen position looks up the mirrored
                    // view (a point on the river plane projects to the same pixel in both cameras),
                    // with a small ripple and a Fresnel weight.  The texture's blue band is the water;
                    // the brown bank fringe painted into the picture stays unreflected.
                    float3 viewDir = normalize(_WorldSpaceCameraPos - i.worldPos);
                    float3 normal = normalize(i.worldNormal);
                    float ndv = saturate(abs(dot(normal, viewDir)));
                    float fresnel = 0.18 + 0.82 * pow(1.0 - ndv, 3.0);
                    float waterMask = saturate((tex.b - tex.r) * 8.0);
                    // a vertical waterfall panel (NORWAY) shares the water picture but is not a
                    // horizontal mirror surface
                    float planar = saturate(abs(normal.y));
                    float2 screenUV = i.screenPos.xy / max(i.screenPos.w, 1e-4);
                    float rippleA = sin(i.worldPos.x * 1.7 + _Time.y * 1.1) +
                                    0.5 * sin(i.worldPos.z * 2.3 - _Time.y * 0.7);
                    float rippleB = cos(i.worldPos.z * 2.1 + _Time.y * 0.9) +
                                    0.5 * sin(i.worldPos.x * 2.9 - _Time.y * 1.3);
                    float2 uv = screenUV +
                                float2(rippleA, rippleB) * _WaterDistortion * (0.25 + 0.75 * waterMask);
                    float3 reflected = tex2D(_SlipWaterReflectionTex, saturate(uv)).rgb;
                    float amount = saturate(fresnel * _WaterReflectionStrength * waterMask * planar);
                    c.rgb = lerp(c.rgb, reflected * _WaterReflectionTint.rgb, amount);
                }
                UNITY_APPLY_FOG(i.fogCoord, c);
                return c;
            }
            ENDCG
        }
    }
    FallBack Off
}


