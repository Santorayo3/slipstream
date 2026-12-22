// The weapons' tracers and the refuel tunnel's lightning (docs/race-screen.md sections 7.4 and 19).
//
// The original queues a line per shot in FUN_0003D4B7's draw queue and paints it into the 320x200
// frame with the two inks of its word (0xFD00FE: the red rows above and below a yellow core).  The
// port draws that line as a stripe of world geometry instead (RaceProjectiles), so the inks arrive as
// vertex colours and this shader is the whole of the material: unlit, alpha-blended, no depth write,
// and depth-tested against the track the way any other surface is - which is what lets a wall in
// front of a shot hide it.  It is two-sided (`Cull Off`): the stripe is built in the current view's
// own plane, and an opponent shooting across the view or past the eye must never be seen edge-on.
// The refuel tunnel's bolts (RaceRefuelEffect) use the same material for their view-plane ribbons.
Shader "Slipstream/Tracer"
{
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            Cull Off
            Lighting Off
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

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

            // no texture and no light: the stripe's colour is the palette entry its ink names, resolved
            // by the port and carried per vertex (red rows and yellow core)
            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                return i.color;
            }
            ENDCG
        }
    }
    FallBack Off
}
