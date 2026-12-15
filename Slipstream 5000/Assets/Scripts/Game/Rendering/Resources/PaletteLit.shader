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
// and the light term is `ambient + diffuse * dot(normal, light)` (FUN_00019571/0x19560/0x1958f).  The
// track's own light is a constant: FUN_00034caa is called from 0x595dd with direction (0, 0xC000, 0) -
// straight up - ambient 0x4000 and diffuse 0x1000, which FUN_0001958f normalises to 0x3333/0x0CCC.
// So a floor panel reaches the ramp's top, a roof reaches its bottom, and a wall sits at the ambient.
// This is why CAN's tunnel floor is a light grey in the original and not the near-black a nearest-RGB
// read of (4,18,3) gives.
//
// That is the *mode's* shade (`[0x1825c]`, 0x1000).  A panel the walker fills itself - every ordinary
// panel and every low mode's body - takes a shade from its own normal instead (`FUN_0001CE38`:
// `max(0, -(n . L))`, the light straight up, and the data's normals point into the solid, so a floor is
// lit), and its fill is a *stipple* of neighbouring ramp entries (`FUN_0002D614` lays them down in
// error-diffused runs).  `_ShadedFill` selects that; `TrackMeshGroup.IsShadedFill` says which groups.
//
// A `.SHP` solid (a ship's hull) uses the same `FUN_0001CE38` term but without the stipple - one ramp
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
        _Shade ("The shade the panel is painted at (2.14)", Range(0,1)) = 0.25
        // A .SHP solid (a ship part): the ramp is the .MAT record's, walked by the face's own light term
        // (`ShipShading`): `index = base + (top - base) * clamp(ambient + gain * dot(normal, up))`.
        _ShipLit ("A .SHP solid: shade the record's ramp by the face normal", Range(0,1)) = 0
        _ShipShade ("The record's normal-independent shade (2.14)", Range(0,1)) = 0
        _ShipGain ("The record's diffuse factor (2.14)", Range(0,1)) = 0
        // A *shaded* fill (TrackMeshGroup.IsShadedFill): the walker's own fill takes its shade from the
        // panel normal against the track light and then dithers the index across the ramp's neighbours.
        _ShadedFill ("Shade from the panel normal and dither the index", Range(0,1)) = 0
        // A low mode's body takes its shade from the projection, not from the panel normal, so the group
        // carries the measured value instead (TrackMeshGroup.FillShade; 0 = take it from the normal).
        _FillShade ("The shade a low mode's body is painted at (0 = from the normal)", Range(0,1)) = 0
        // A flat record with a non-zero shift is filled with the original's procedural noise
        // (FUN_000312D4, fill mode 4): the truncated ramp index plus a per-pixel draw in 0..mask, where
        // mask = (1 << shift) - 1.  0 = the ordinary flat fill.
        _NoiseMask ("Procedural fill noise mask (0 = none)", Float) = 0
        _Tint ("Tint", Color) = (1,1,1,1)
        _Ambient ("Ambient", Range(0,1)) = 0.62
        // How far one step of the mesh's paint order leans towards the camera in the depth buffer, in NDC
        // (TrackMeshBuilder.LayerDepthBias).  A panel's step is its index in its box's panel list, which is
        // the order the original's drawer paints them in; no vertex moves.
        _LayerDepthBias ("Layer depth bias per paint step", Float) = 0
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
            float _PaletteTop;            float _UseShadeRamp;
            float _PaletteOffset;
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

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                fixed4 color : COLOR;
                // x = the panel's index in its box's panel list (TrackMeshBuilder.PaintChannel)
                float4 paint : TEXCOORD1;
                // x = the placed panel's id in TrackMeshResult.PanelInstances
                float2 panel : TEXCOORD2;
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
                UNITY_FOG_COORDS(1)
            };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                // A panel leans towards the camera by its paint order, so the panel the original paints last
                // wins a coincident tie in the depth test (no vertex moves - the lean is in clip space only).
                // Clip-space z grows towards the camera where the depth range is reversed and shrinks where
                // it is not.
                //
                // The lean is in NDC, so its *world* size grows with the square of the depth: that is what a
                // paint step should be (it only ever settles a coincidence), but a surface that has to clear
                // a real gap is given the gap in world units instead (_ViewDepthBias, d^2 in the divisor).
                float lean = _LayerDepthBias * v.paint.x;
                float depth = max(o.pos.w, 1e-4);
                float worldLean = _ViewDepthBias * 2.0 * _ProjectionParams.y * _ProjectionParams.z /
                                  max(1e-4, _ProjectionParams.z - _ProjectionParams.y) / (depth * depth);
                lean += worldLean;
                #if UNITY_REVERSED_Z
                o.pos.z += lean * o.pos.w;
                #else
                o.pos.z -= lean * o.pos.w;
                #endif
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.color = v.color;
                o.paint = v.paint;
                o.panel = v.panel;
                o.viewDepth = -mul(UNITY_MATRIX_MV, v.vertex).z;
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float panelFog = 0.0;
                if (_UsePanelData > 0.5)
                {
                    float2 data = tex2D(_SlipPanelData,
                        float2((i.panel.x + 0.5) / max(_SlipPanelWidth, 1.0), 0.5)).rg;
                    clip(data.y - 0.5);
                    panelFog = data.x * _SlipFogActive;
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
                    if (_NoiseMask > 0.5)
                    {
                        // Fill mode 4 (`FUN_000312D4`): the flat colour is `FUN_0001CCE9`'s truncated ramp
                        // entry, and each pixel adds `(LCG & mask) + base` with mask = (1 << shift) - 1
                        // (the original walks a 16-bit LCG seeded 0x5a4a across the scanlines; a per-pixel
                        // hash picks the same uniform 0..mask range).  The noise can go above the ramp's
                        // top - the loader already subtracted the mask from the top - so this path clamps
                        // to the palette only, not to [_PaletteIndex, _PaletteTop].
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
                            // The walker's own fill (`FUN_00019DD8` -> `FUN_0001DFA8` -> `FUN_0001CE38`,
                            // 0x1CEA6..0x1CEDC): `shade = max(0, -(n . light)) * ambient`, and the track's
                            // light is straight up (`FUN_00034CAA` sets (0, 0xC000, 0), so `[0x181F7]+0x18..20`
                            // is +-y).  A `.TRC` panel's normal points *into* the surface - CAN's bridge deck
                            // carries n = (0, -1, 0) - so the visible face of a floor is the lit one.
                            float shade = _FillShade > 0.0
                                ? _FillShade
                                : saturate(-normalize(i.worldNormal).y);
                            shade *= (1.0 - saturate(panelFog));
                            float ramp = _PaletteIndex + (_PaletteTop - _PaletteIndex) * shade;
                            // The fill is not one colour: its scanline writer (`FUN_0002D614`) walks the index
                            // ramp with error-diffused runs, so a panel is a *stipple* of neighbouring ramp
                            // entries.  Measured on CAN's bridge (ramp 9..22) the original shows 20, 21 and 22
                            // (8-bit 105, 109, 117) mixed per pixel; `frac(ramp)` is how much of the surface
                            // takes the entry above, and the hash is what makes the stipple irregular.
                            float step = frac(ramp);
                            index = floor(ramp) + (hash < step ? 1.0 : 0.0);
                        }
                        else
                        {
                            // The shade is a constant of the track mode, measured in the running game (it fills
                            // TrackFloor1, ramp 4..18, with 7 and SDYellow, ramp 80..92, with 83 at two depths -
                            // both base + (top - base)/4).  The fog is off during the race, so the depth does
                            // not move it.  A strip fill's spans step one entry inside the same ramp
                            // (`[0x3f06c]`/`[0x3f068]` in FUN_00040FAA - measured 8 and 6 around
                            // TrackFloor1's 7), applied after the shade, which is where the original does it.
                            float shade = _Shade * (1.0 - saturate(panelFog));
                            index = _PaletteIndex + floor((_PaletteTop - _PaletteIndex) * shade + 1e-4);
                        }
                        index = clamp(index, _PaletteIndex, _PaletteTop);
                    }
                    index = clamp(index + _PaletteOffset, 0.0, 255.0);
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
