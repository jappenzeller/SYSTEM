// Visuals pass 1: the one glow shader for wave packet discs (sources, flights, transfers),
// their trails, tunnel halos and nodes. Additive and unlit: color = vertex color × _Color ×
// _Intensity × _Fade, so an intensity above the bloom threshold glows and a fade to 0 is
// invisible (no sorting or alpha). Vertices with alpha 0 (outside the disc) add nothing.
// _Soft > 0 brightens surfaces that face the camera (a node orb's glowing core).
// Per-renderer values (_Intensity, _Fade, _Color) come from MaterialPropertyBlocks.
Shader "SYSTEM/GlowAdditive"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _Intensity ("Intensity", Float) = 3
        _Fade ("Fade", Range(0, 1)) = 1
        _Soft ("Facing falloff", Range(0, 1)) = 0
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "Glow"
            Blend One One
            ZWrite Off
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                half facing : TEXCOORD0;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Intensity;
                half _Fade;
                half _Soft;
                float _Cull;
            CBUFFER_END

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(positionWS);
                o.color = v.color;
                float3 n = SafeNormalize(TransformObjectToWorldNormal(v.normalOS));
                float3 toCamera = SafeNormalize(GetCameraPositionWS() - positionWS);
                o.facing = (half)saturate(abs(dot(n, toCamera)));
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half soft = lerp((half)1, i.facing * i.facing, _Soft);
                half3 c = i.color.rgb * i.color.a * _Color.rgb * _Color.a * (_Intensity * _Fade * soft);
                return half4(c, 0);
            }
            ENDHLSL
        }
    }
}
