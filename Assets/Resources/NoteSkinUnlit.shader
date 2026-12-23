// QoL fork: custom note skins (Assets/Script/Themes/NoteSkins).
// Unlit, alpha-blended textured quad for user-supplied gem images.
// - _MainTex is the gem image; _Color multiplies it (white = untinted, or the colour profile's note colour).
// - Positions go through YargObjectToClipPos (highways.hlsl), like every other highway element,
//   so the gem follows the per-highway camera matrices and curvature.
// - Alpha also fades out with the highway's far-end fade (_YargFadeParams), the same rule as HighwaysAlphaMask.
// Lives in Resources so Shader.Find("YARG/NoteSkinUnlit") works in builds.
Shader "YARG/NoteSkinUnlit"
{
    Properties
    {
        _MainTex ("Gem Image", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
    }

    SubShader
    {
        Tags
        {
            "Queue"="Transparent+10"
            "IgnoreProjector"="True"
            "RenderType"="Transparent"
            "PreviewType"="Plane"
        }

        Cull Off
        Lighting Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
        CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "Assets/Art/Shaders/highways.hlsl"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 worldPos : TEXCOORD1;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.pos = YargTransformWorldToHClip(o.worldPos);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 c = tex2D(_MainTex, i.uv) * _Color;

                if (_YargHighwaysN > 0)
                {
                    int index = WorldPosToIndex(i.worldPos);
                    float fadeStart = _YargFadeParams[index * 2];
                    float fadeEnd = _YargFadeParams[index * 2 + 1];
                    float dist = i.worldPos.z - YargWorldSpaceCameraPos(i.worldPos).z;
                    if (dist > fadeStart)
                    {
                        float t = saturate((dist - fadeStart) / max(fadeEnd - fadeStart, 0.0001));
                        c.a *= 1.0 - smoothstep(0.0, 1.0, t);
                    }
                }

                return c;
            }
        ENDCG
        }
    }
}
