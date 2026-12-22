// The flat-surface material the track feeds (docs/unity-plan.md section 4; docs/formats/pal.md,
// docs/formats/mat.md "the shade ramp").
//
// A 256x1 LUT built from PaletteFile.ToEightBitImage() is the whole colour source, exactly as the
// original hardware maps an index through the DAC: a palette swap is a texture upload, not a material
// rebuild.
//
// A .MAT record's three bytes are NOT a colour - they are a *shade ramp* of palette indices
// (`+0x10` base, `+0x11` top, built into the runtime entry's `+0x10`/`+0x14`).  The renderer paints a
// flat panel by picking an index inside that ramp:
//
//   FUN_0001a290  0x1a313:  EAX = mat[+0x14] - mat[+0x10]
//                  0x1a319:  MUL BP                     ; BP = the light term, 0..0x4000
//                  0x1a31c:  SHRD AX,DX,0xe             ; >> 14, so the product truncates
//                  0x1a321:  ADD EAX,mat[+0x10]
//
// and the shade passed in BP comes from the slot's +0x20 light flag (`FUN_00039ACA`/`FUN_00039427`) and the
// material's factors (`FUN_0001C4B6`/`FUN_0001CCE9`): a full-light slot settles at ambient 3128 / diffuse
// 13255 in 2.14, a dark one at 0.  The walker's flat fill (ordinary panels and low mode bodies) bakes the
// flat shade into TEXCOORD3.x, while a high mode's passes use the slot's diffuse shade in TEXCOORD3.y
// (`TrackShading`, `TrackMeshBuilder.ShadeChannel`); `_UseBakedShade` selects this channel and
// `_FlatShadeSource` picks x or y.  A flat fill is one index (plus the material-shift noise fill when
// `_NoiseMask > 0`); `_PaletteBelow` is the record's B byte returned when a span steps below the ramp base.
// The legacy `_Shade`/`_ShadedFill`/`_FillShade` path remains only for materials baked before this channel.
//
// A `.SHP` solid (a ship's hull) uses the same `FUN_0001CE38` term - one ramp
// entry per face - and it walks the *record's* ramp with the record's own ambient/diffuse factors:
// `_ShipLit`/`_ShipShade`/`_ShipGain`, transcribed in `ShipShading` (docs/formats/mat.md).
Shader "Slipstream/PaletteLit"
{
    Properties
    {
        _MainTex ("Palette LUT (256x1)", 2D) = "white" {}
        _PaletteIndex ("Palette index (the ramp's base)", Float) = 0
        _PaletteTop ("Palette index (the ramp's top)", Float) = 0
        _PaletteOffset ("Steps inside the ramp (a strip span is +1 or -1)", Float) = 0
        _UseLightBlink ("Ceiling light: the quad whose state the phase names is lit", Range(0,1)) = 0
        _LightLit ("Palette index of a lit ceiling light", Float) = 0
        _UseLightPulse ("Refuel quads (mode 0x1E): pulse through the record's ramp", Range(0,1)) = 0
        _UseShadeRamp ("Take the index from the record's shade ramp", Range(0,1)) = 0
        // The original's per-panel shade, baked from the slot's +0x20 light and the material factors
        // (TrackShading, TrackMeshBuilder.ShadeChannel): x = flat fill, y = slot diffuse.
        _UseBakedShade ("Read TEXCOORD3's baked slot-light shade", Range(0,1)) = 0
        _FlatShadeSource ("Use the flat-fill shade (1) or the slot diffuse shade (0)", Range(0,1)) = 0
        _PaletteBelow ("Palette entry below the ramp's base (record B)", Float) = 0
        // Legacy fallback for materials baked before the shade channel existed.
        _Shade ("Legacy constant panel shade (2.14)", Range(0,1)) = 0.25
        // A .SHP solid (a ship part): the ramp is the .MAT record's, walked by the face's own light term
        // (`ShipShading`): `index = base + (top - base) * clamp(ambient + gain * dot(normal, up))`.
        _ShipLit ("A .SHP solid: shade the record's ramp by the face normal", Range(0,1)) = 0
        _ShipShade ("The record's normal-independent shade (2.14)", Range(0,1)) = 0
        _ShipGain ("The record's diffuse factor (2.14)", Range(0,1)) = 0
        // Legacy fallback flags for materials baked before the baked shade channel existed.
        _ShadedFill ("Legacy: shade from the panel normal", Range(0,1)) = 0
        _FillShade ("Legacy: low mode measured body shade", Range(0,1)) = 0
        // A flat record with a non-zero shift is filled with the original's procedural noise
        // (FUN_000312D4, fill mode 4): the truncated ramp index plus a per-pixel draw in 0..mask, where
        // mask = (1 << shift) - 1.  0 = the ordinary flat fill.
        _NoiseMask ("Procedural fill noise mask (0 = none)", Float) = 0
        _Tint ("Tint", Color) = (1,1,1,1)
        // 0 off, 1 front, 2 back.  The original's shape drawer culls a face by its own normal
        // (`FUN_000193FF`), so a `.SHP` solid sets 2 and its fans are wound to agree with that normal
        // (`ShpMeshBuilder`); the track panels keep both sides, as their walker draws them.
        _Cull ("Cull mode (0 off, 1 front, 2 back)", Float) = 0
        _Ambient ("Ambient", Range(0,1)) = 0.62
        // How far one step of the mesh's paint order leans towards the camera in view depth, in world units
        // (TrackMeshBuilder.LayerDepthBias).  A panel's step is its index in its box's panel list, which is
        // the order the original's drawer paints them in; the fragment shader subtracts it from its view
        // depth before projecting, like `_ViewDepthBias`, so the bias is a fixed world distance and cannot
        // grow with distance the way an NDC offset did.
        _LayerDepthBias ("Layer depth bias per paint step (world units)", Float) = 0
        // The same lean for a surface that must clear a *world* gap instead of a paint step: the
        // ceiling lights sit on a roof panel's bilinear surface while the panel is drawn as a fan of its
        // corners, so the two differ by up to 0.008 world units.  A world distance is the right unit - an
        // NDC offset is a world distance that grows with the square of the depth, which draws the lights
        // over walls (TrackMeshBuilder.LightQuadsLean).
        _ViewDepthBias ("Lean towards the camera (world units)", Float) = 0
        // Track meshes carry a placed panel id in TEXCOORD2.x; the global panel texture holds that panel's
        // visibility (g) and fog factor (r) (TrackAtmosphere).  Shapes and crafts leave this off.
        _UsePanelData ("Use per-panel visibility and fog", Range(0,1)) = 0
        // .SHP meshes carry the face id in TEXCOORD2.x; RaceAtmosphere writes each face's min-corner fog
        // factor (FUN_0001cce9's FUN_00019354) into the global shape texture and sets this per renderer.
        _UseShapeFog ("Use per-face shape fog data", Range(0,1)) = 0
        _SlipShapeOffset ("Shape fog face offset", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Cull [_Cull]
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float _PaletteIndex;
            float _PaletteTop;            float _UseShadeRamp;
            float _PaletteOffset;
            float _PaletteBelow;
            float _UseBakedShade;
            float _FlatShadeSource;
            float _UseLightBlink;
            float _LightLit;
            float _UseLightPulse;
            float _Shade;
            float _ShipLit;
            float _ShipShade;
            float _ShipGain;
            float _ShadedFill;
            float _FillShade;
            float _NoiseMask;
            float _LayerDepthBias;
            float _ViewDepthBias;
            fixed4 _Tint;
            float _Ambient;
            float _UsePanelData;
            sampler2D _SlipPanelData;
            float _SlipPanelWidth;
            float _SlipFogActive;
            float _SlipFogStart;
            float _SlipFogEnd;
            float _UseShapeFog;
            float _SlipShapeOffset;
            sampler2D _SlipShapeData;
            float _SlipShapeWidth;
            float _SlipWaterClip;
            float _SlipWaterPlaneY;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                fixed4 color : COLOR;
                // x = the panel's index in its box's panel list (TrackMeshBuilder.PaintChannel)
                float4 paint : TEXCOORD1;
                // x = the placed panel's id in TrackMeshResult.PanelInstances (or the .SHP face id);
                // y = its depth recess: world units on track panels, mesh units on .SHP shapes (scaled
                // by the object's scale in vert before SlipTrackDepth adds it)
                float2 panel : TEXCOORD2;
                // x = flat-fill shade, y = slot diffuse shade, both 2.14 (TrackShading)
                float2 shade : TEXCOORD3;
            };

            // The strip fills (the tunnel floor and the start line) are geometry, not a shader pattern: the
            // mode's pass polygons and spans are transcribed in TrackPatternTable and built into the mesh,
            // and a span's colour is this surface's index stepped by +-1 through _PaletteOffset.

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldNormal : TEXCOORD0;
                fixed4 color : COLOR;
                // y = the ceiling light's state index (TrackLightTable), unused on other surfaces
                float4 paint : TEXCOORD2;
                float2 panel : TEXCOORD3;
                float viewDepth : TEXCOORD4;
                float2 shade : TEXCOORD5;
                float3 worldPos : TEXCOORD6;
                UNITY_FOG_COORDS(1)
            };

            v2f vert (appdata v)
            {
                v2f o;
                // The depth leans (the paint order `_LayerDepthBias` and the world-distance
                // `_ViewDepthBias` / panel recess) are applied per fragment in `SlipTrackDepth`; the
                // rasterized position stays the panel's own, so a polygon crossing the eye keeps its
                // exact screen shape and every fragment gets the same world lean.  (Scaling the
                // vertex along its view ray left a vertex behind the eye unscaled, and the stripe
                // triangles that cross the eye then lost their lean near the camera and disappeared
                // behind the road half.)
                float4 viewPos = mul(UNITY_MATRIX_MV, v.vertex);
                o.pos = mul(UNITY_MATRIX_P, viewPos);
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.color = v.color;
                o.paint = v.paint;
                // .SHP shapes carry their coplanar-order depth step in mesh units; track panels carry
                // world units.  The model matrix supplies the shape's current scale.
                float recessScale = _ShipLit > 0.5
                    ? length(float3(UNITY_MATRIX_M._m00, UNITY_MATRIX_M._m10, UNITY_MATRIX_M._m20))
                    : 1.0;
                o.panel = float2(v.panel.x, v.panel.y * recessScale);
                o.shade = v.shade;
                o.viewDepth = -viewPos.z;
                o.worldPos = mul(UNITY_MATRIX_M, float4(v.vertex.xyz, 1.0)).xyz;
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            // The device depth for a fragment `recess` world units further from the eye (positive) and
            // leaned `_ViewDepthBias` / `layerLean` world units towards it at `viewDepth`.
            // `UNITY_MATRIX_P` is the GPU projection the rasterizer uses, so the formula matches
            // SV_Position's own depth; the world distances are subtracted from the interpolated view depth
            // (not from clip z) and are therefore exact even where the triangle crosses the eye.  A
            // fragment at or behind the near plane clamps to the nearest depth, where the original's
            // paint order still wins.
            float SlipTrackDepth (float viewDepth, float recess, float layerLean)
            {
                float leaned = max(viewDepth - _ViewDepthBias - layerLean + recess, 1e-3);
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
                outDepth = SlipTrackDepth(i.viewDepth, i.panel.y, _LayerDepthBias * i.paint.x);
                // Water reflection pass (WaterReflection): cut away the geometry below the river plane
                // so the canyon floor and walls under the water do not occlude the reflected view.
                if (_SlipWaterClip > 0.5) clip(i.worldPos.y - _SlipWaterPlaneY);
                float4 panelData = float4(0.0, 1.0, -1.0, -1.0);
                float panelFog = 0.0;
                if (_UsePanelData > 0.5)
                {
                    // .rg = min-corner fog / visibility; .ba = the refuel slot's dynamic flat/diffuse
                    // shades (FUN_00039ACA re-lights that slot every frame), or -1 for other panels.
                    panelData = tex2D(_SlipPanelData,
                        float2((i.panel.x + 0.5) / max(_SlipPanelWidth, 1.0), 0.5));
                    clip(panelData.y - 0.5);
                    panelFog = panelData.x * _SlipFogActive;
                }
                fixed4 lut;
                if (_UseLightPulse > 0.5)
                {
                    // Refuel quads (mode 0x1E, FUN_00040865): the polygon fill colour [0x3F004] is FUN_0003F26E's
                    // triangle wave over the same 1/16 ms clock ([0x3F078], 16 000 units a second), mapped
                    // into the record's ramp (SDBLUELIGHT): clock & 0x3FFF, folded at 0x2000, halved,
                    // +0x2000, then base + (top - base) * value >> 14 - 71..75 for CHICAGO's 64..79.
                    float clock = fmod(_Time.y * (16000.0 / 16384.0), 1.0) * 16384.0;
                    if (clock > 8192.0) clock = 16383.0 - clock;
                    float value = 8192.0 + floor(clock * 0.5);
                    float index = floor(_PaletteIndex + (_PaletteTop - _PaletteIndex) * value / 16384.0 + 1e-4);
                    lut = tex2D(_MainTex, float2((index + 0.5) / 256.0, 0.5));
                    fixed4 pulse = fixed4(lut.rgb * _Tint.rgb, lut.a * _Tint.a);
                    UNITY_APPLY_FOG(i.fogCoord, pulse);
                    return pulse;
                }
                if (_UseLightBlink > 0.5)
                {
                    // The ceiling lights (FUN_0003F5BE): every quad in palette index 18, and the ones whose
                    // state is the current phase in index 47.  The phase is
                    // `(([0x3F078] & 0x1FFF) ^ 0x1FFF) >> 11`, i.e. 0..3 counting down over each 0x2000
                    // window of a 1/16 ms clock (16 000 units a second, measured ~1 150 per frame at ~14 Hz),
                    // and the eighth-state group compares `state & 3`.
                    float units = fmod(_Time.y * (16000.0 / 8192.0), 1.0) * 8192.0;
                    float phase = floor((8191.0 - units) / 2048.0);
                    float state = fmod(floor(i.paint.y + 0.5), 4.0);
                    float index = abs(state - phase) < 0.5 ? _LightLit : _PaletteIndex;
                    lut = tex2D(_MainTex, float2((index + 0.5) / 256.0, 0.5));
                    fixed4 light = fixed4(lut.rgb * _Tint.rgb, lut.a * _Tint.a);
                    UNITY_APPLY_FOG(i.fogCoord, light);
                    return light;
                }
                if (_ShipLit > 0.5)
                {
                    // A .SHP solid - a ship's hull, a debris fragment (`ShipShading`).  `FUN_0001CE38`
                    // takes the light term `max(0, -(n . L))` with the race's light straight up
                    // (`[0x181F8]+0x18..20` measured `(0, 0xC000, 0)`, read as a signed word, so the term
                    // is `+n.y`), `FUN_0001C4B6` adds the record's own ambient/diffuse factors, and the
                    // index is `base + (top - base) * shade >> 14`.  A face is one ramp entry, so the
                    // surface stays inside its own colour family - that is where a ship's colour comes
                    // from.  The per-pixel normal is the Gouraud face's interpolated vertex normal.
                    float term = saturate(normalize(i.worldNormal).y);
                    float shade = saturate(_ShipShade + _ShipGain * term);
                    if (_SlipFogActive > 0.5)
                    {
                        float shapeFog;
                        if (_UseShapeFog > 0.5)
                        {
                            shapeFog = tex2D(_SlipShapeData,
                                float2((_SlipShapeOffset + i.panel.x + 0.5) /
                                       max(_SlipShapeWidth, 1.0), 0.5)).r;
                        }
                        else
                        {
                            shapeFog = saturate((i.viewDepth - _SlipFogStart) /
                                                max(_SlipFogEnd - _SlipFogStart, 1e-5));
                        }
                        shade *= (1.0 - shapeFog);
                    }
                    float index = floor(_PaletteIndex + (_PaletteTop - _PaletteIndex) * shade + 1e-4);
                    index = clamp(index, _PaletteIndex, _PaletteTop);
                    lut = tex2D(_MainTex, float2((index + 0.5) / 256.0, 0.5));
                    fixed4 solid = fixed4(lut.rgb * _Tint.rgb, lut.a * _Tint.a);
                    UNITY_APPLY_FOG(i.fogCoord, solid);
                    return solid;
                }
                if (_UseShadeRamp > 0.5)
                {
                    float index;
                    float hash = frac(sin(dot(floor(i.pos.xy), float2(12.9898, 78.233))) * 43758.5453);
                    if (_UseBakedShade > 0.5)
                    {
                        // The original's shade is built on the CPU in 2.14 (TrackShading): the flat fill
                        // uses FUN_0001CCE9's slot ambient/diffuse and material factors, a high mode's
                        // passes use the slot's diffuse shade (FUN_0001A1C8).  The index is the truncated
                        // ramp blend base + ((top-base)*shade >> 14) (0x1A313..0x1A321).  While the refuel
                        // slot is drawn FUN_0001abd1(0x40,0x4F) replaces the record's ramp endpoints for
                        // every shade index; panelData.ba carries that slot's per-frame flat/diffuse shade.
                        bool refuelOverride = panelData.b >= 0.0;
                        float rawShade = _FlatShadeSource > 0.5
                            ? (refuelOverride ? panelData.b : i.shade.x)
                            : (refuelOverride ? panelData.a : i.shade.y);
                        float shade = rawShade * (1.0 - saturate(panelFog)) / 16384.0;
                        float rampBase = refuelOverride ? 64.0 : _PaletteIndex;
                        float rampTop = refuelOverride ? 79.0 : _PaletteTop;
                        index = floor(rampBase + (rampTop - rampBase) * shade + 1e-4);
                        if (_NoiseMask > 0.5)
                        {
                            // Fill mode 4 (FUN_000312D4): the flat colour is FUN_0001CCE9's truncated
                            // ramp entry, and each pixel adds LCG & mask with mask = (1 << shift) - 1.
                            // This can go above the ramp's top, so it clamps to the palette only.
                            index = clamp(index + floor(hash * (_NoiseMask + 1.0)), 0.0, 255.0);
                        }
                        else
                        {
                            index = clamp(index, rampBase, rampTop);
                            if (abs(_PaletteOffset) > 0.5)
                            {
                                // FUN_0001A98C (low span, flat source) returns record B below the base and
                                // has no upper clamp; FUN_0001A1C8 (high pass, diffuse source) clamps at
                                // the top as well.
                                index += _PaletteOffset;
                                if (index < rampBase) index = _PaletteBelow;
                                else if (index > rampTop && _FlatShadeSource < 0.5) index = rampTop;
                                index = clamp(index, 0.0, 255.0);
                            }
                        }
                    }
                    else
                    {
                        // Legacy fallback for materials baked before the shade channel existed.
                        if (_NoiseMask > 0.5)
                        {
                            float shade = _FillShade > 0.0
                                ? _FillShade
                                : saturate(-normalize(i.worldNormal).y);
                            shade *= (1.0 - saturate(panelFog));
                            float ramp = _PaletteIndex + (_PaletteTop - _PaletteIndex) * shade;
                            float baseIndex = clamp(floor(ramp + 1e-4), _PaletteIndex, _PaletteTop);
                            index = clamp(baseIndex + floor(hash * (_NoiseMask + 1.0)), 0.0, 255.0);
                        }
                        else
                        {
                            if (_ShadedFill > 0.5)
                            {
                                float shade = _FillShade > 0.0
                                    ? _FillShade
                                    : saturate(-normalize(i.worldNormal).y);
                                shade *= (1.0 - saturate(panelFog));
                                float ramp = _PaletteIndex + (_PaletteTop - _PaletteIndex) * shade;
                                float step = frac(ramp);
                                index = floor(ramp) + (hash < step ? 1.0 : 0.0);
                            }
                            else
                            {
                                float shade = _Shade * (1.0 - saturate(panelFog));
                                index = _PaletteIndex + floor((_PaletteTop - _PaletteIndex) * shade + 1e-4);
                            }
                            index = clamp(index, _PaletteIndex, _PaletteTop);
                        }
                        index = clamp(index + _PaletteOffset, 0.0, 255.0);
                    }
                    // the centre of the texel the palette index names, through the point-filtered LUT
                    lut = tex2D(_MainTex, float2((index + 0.5) / 256.0, 0.5));
                    fixed4 c = fixed4(lut.rgb * _Tint.rgb, lut.a * _Tint.a);
                    UNITY_APPLY_FOG(i.fogCoord, c);
                    return c;
                }
                // the same LUT entry, shaded by the scene's light: the fallback for content with neither a
                // track ramp nor a .SHP record (an untextured placeholder, a painted quad)
                float u = (_PaletteIndex + 0.5) / 256.0;
                lut = tex2D(_MainTex, float2(u, 0.5));
                float3 lightDir = normalize(_WorldSpaceLightPos0.xyz);
                float facing = abs(dot(normalize(i.worldNormal), lightDir));
                float lit = _Ambient + (1.0 - _Ambient) * facing;
                fixed4 flat = fixed4(lut.rgb * lit * _Tint.rgb, lut.a * _Tint.a);
                UNITY_APPLY_FOG(i.fogCoord, flat);
                return flat;
            }
            ENDCG
        }
    }
    FallBack Off
}
