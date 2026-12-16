// The vehicle shadows' material (docs/race-screen.md section 18).
//
// The original draws a craft a second time with the flat polygon pen: palette index 0, no texture,
// no lighting and no back-face cull (FUN_00025EFD through FUN_00019F1F / FUN_0001AE47).  The port's
// shadow is that silhouette laid on the road plane (CraftShadow), so the material is one unlit
// constant colour - and it is this shader rather than Unity's `Unlit/Color` because a built player
// has no `Unlit/Color`: no packed scene references a built-in shader either, so Shader.Find returns
// null there, the shadow fell back to the palette shader and came out white.  It lives in a
// Resources folder for the same reason the other run-time shaders do - nothing else brings it into
// the build.
Shader "Slipstream/Shadow"
{
    Properties
    {
        _Color ("Colour", Color) = (0, 0, 0, 1)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Cull Off
            Lighting Off
            ZWrite On
            ZTest LEqual
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _Color;

            struct appdata
            {
                float4 vertex : POSITION;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
            };

            // no texture and no light: the whole of the appearance is the one colour
            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                return _Color;
            }
            ENDCG
        }
    }
    FallBack Off
}
