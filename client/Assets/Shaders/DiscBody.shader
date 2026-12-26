// Visuals pass 3: wave packet discs (sources, flights, transfers) and storage orbitals.
// Two passes on one renderer, in this order:
// 1. "Body" (SRPDefaultUnlit): unlit, vertex-colored, alpha-blended (SrcAlpha OneMinusSrcAlpha),
//    no depth write. color = vertex rgb × _Color.rgb × _DiscBodyBrightness, alpha = vertex alpha ×
//    _DiscBodyOpacity × _Fade. Hides most of the world behind the disc while overlapping rings
//    and packets still mix.
// 2. "Glow" (UniversalForward): the visuals pass 1 additive glow, unchanged (vertex color ×
//    _Color × _Intensity × _Fade, Blend One One), drawn over the body so the white-hot core
//    stays bright and blooms.
// _DiscBodyOpacity and _DiscBodyBrightness are globals set from GlowSettings by GlowPostFx
// (live-tunable; no material asset changes). Per-renderer values (_Color, _Intensity, _Fade)
// come from MaterialPropertyBlocks as before.
Shader "SYSTEM/DiscBody"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _Intensity ("Glow intensity", Float) = 3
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

        HLSLINCLUDE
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

        // Globals (GlowPostFx).
        half _DiscBodyOpacity;
        half _DiscBodyBrightness;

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
        ENDHLSL

        Pass
        {
            Name "Body"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment fragBody
            #pragma target 3.0

            half4 fragBody(Varyings i) : SV_Target
            {
                half3 c = i.color.rgb * _Color.rgb * _DiscBodyBrightness;
                half a = saturate(i.color.a * _Color.a * _DiscBodyOpacity * _Fade);
                return half4(c, a);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Glow"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment fragGlow
            #pragma target 3.0

            half4 fragGlow(Varyings i) : SV_Target
            {
                half soft = lerp((half)1, i.facing * i.facing, _Soft);
                half3 c = i.color.rgb * i.color.a * _Color.rgb * _Color.a * (_Intensity * _Fade * soft);
                return half4(c, 0);
            }
            ENDHLSL
        }
    }
}
