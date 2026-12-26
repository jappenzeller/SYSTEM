// Visuals pass 2: the lattice sky. A URP skybox (RenderSettings.skybox) drawn behind everything;
// the world sphere hides what is below the horizon and the additive glow draws over it.
// Background: near-black blue base plus cheap procedural stars (hash of the direction on a grid of
// cells), or an optional cubemap instead of the stars. Over it, up to 64 lattice entries fed by
// LatticeSkyView: _EntryPos[i] = (render position xyz, state code), _EntryColor[i] = (color rgb
// already × 1/k, charge fraction). Each entry's direction and angular radius come from the camera
// position (_WorldSpaceCameraPos), so parallax is real and a later real sphere sits exactly here.
// States: 0 linked (bright ring above the bloom threshold, soft inner glow), 1 unlinked (dim
// neutral ring), 2 potential (faint dashed ring plus a solid arc for the charge, starting at the
// projection of world up, or forward for slots straight up or down), 3 isolated (M1a: ring in a
// warning color whose brightness is already in the color, pulsing at .a Hz on _Time), 4 collapsed
// (dead: a grey ring broken into uneven pieces). 128 uniform vectors: inside WebGL 2's minimum of
// 224; states 3 and 4 add no uniforms (_Time is built in).
Shader "SYSTEM/LatticeSky"
{
    Properties
    {
        _BaseColor ("Base color", Color) = (0.006, 0.008, 0.02, 1)
        [NoScaleOffset] _Cubemap ("Background cubemap (optional)", Cube) = "black" {}
        _UseCubemap ("Use cubemap", Float) = 0
        _CubemapIntensity ("Cubemap intensity", Float) = 1
        _StarDensity ("Star cells per unit", Float) = 140
        _StarProbability ("Star probability", Range(0, 1)) = 0.03
        _StarBrightness ("Star brightness", Range(0, 0.75)) = 0.35
        _StarSize ("Star size (cells)", Range(0.01, 0.4)) = 0.1
        _WorldRadius ("World radius", Float) = 300
        _RingWidth ("Ring half-width (share of radius)", Float) = 0.035
        _RingMinPixels ("Ring min half-width (px)", Float) = 1.2
        _DiscOcclusion ("Stars hidden inside worlds", Range(0, 1)) = 1
        _LinkedIntensity ("Linked ring", Float) = 3
        _LinkedGlowIntensity ("Linked inner glow", Float) = 0.3
        _LinkedGlowFalloff ("Linked glow falloff", Float) = 3
        _UnlinkedIntensity ("Unlinked ring", Float) = 0.35
        _DashIntensity ("Potential dashes", Float) = 0.22
        _ArcIntensity ("Potential arc", Float) = 0.6
        _DashCount ("Dashes", Float) = 24
        _EntryCount ("Entry count", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Background"
            "RenderType" = "Background"
            "PreviewType" = "Skybox"
        }
        Cull Off
        ZWrite Off

        Pass
        {
            Name "LatticeSky"

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            #define MAX_ENTRIES 64

            float4 _BaseColor;
            float _UseCubemap, _CubemapIntensity;
            float _StarDensity, _StarProbability, _StarBrightness, _StarSize;
            float _WorldRadius, _RingWidth, _RingMinPixels, _DiscOcclusion;
            float _LinkedIntensity, _LinkedGlowIntensity, _LinkedGlowFalloff;
            float _UnlinkedIntensity, _DashIntensity, _ArcIntensity, _DashCount;
            float _EntryCount;
            float4 _EntryPos[MAX_ENTRIES];
            float4 _EntryColor[MAX_ENTRIES];
            TEXTURECUBE(_Cubemap);
            SAMPLER(sampler_Cubemap);

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 direction : TEXCOORD0;
            };

            Varyings vert(Attributes input)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                // The skybox mesh is centered on the camera and unrotated: object space = direction.
                o.direction = input.positionOS.xyz;
                return o;
            }

            float3 Hash33(float3 p)
            {
                p = frac(p * float3(0.1031, 0.1030, 0.0973));
                p += dot(p, p.yxz + 33.33);
                return frac((p.xxy + p.yxx) * p.zyx);
            }

            // Stars on a grid of direction cells; each kept cell holds one star at a jittered point
            // projected onto the unit sphere. pix = radians per pixel (anti-aliasing).
            float Stars(float3 d, float pix)
            {
                float3 p = d * _StarDensity;
                float3 cell = floor(p);
                float3 h = Hash33(cell);
                float keep = step(h.x, _StarProbability);
                float3 center = normalize(cell + 0.25 + 0.5 * Hash33(cell + 17.0)) * _StarDensity;
                float aa = max(pix * _StarDensity, 1e-4);
                float s = 1.0 - smoothstep(_StarSize, _StarSize + aa, length(p - center));
                return keep * s * _StarBrightness * (0.2 + 0.8 * h.y * h.y);
            }

            float4 frag(Varyings input) : SV_Target
            {
                float3 d = normalize(input.direction);
                float pix = max(length(fwidth(d)), 1e-5);
                float3 cam = _WorldSpaceCameraPos;

                // Entries arrive nearest first; an existing world's disc hides everything farther
                // in the same direction (visible), and the stars behind it (occlusion).
                float occlusion = 0.0;
                float visible = 1.0;
                float3 entries = 0.0;
                int count = (int)_EntryCount;

                [loop]
                for (int i = 0; i < MAX_ENTRIES; i++)
                {
                    if (i >= count) break;
                    float4 a = _EntryPos[i];
                    float4 b = _EntryColor[i];
                    float3 to = a.xyz - cam;
                    float dist = length(to);
                    float3 c = to / dist;
                    float radius = asin(saturate(_WorldRadius / dist));
                    float halfWidth = max(radius * _RingWidth, pix * _RingMinPixels);
                    float reach = radius + halfWidth + 2.0 * pix;
                    float cosA = dot(d, c);
                    if (cosA < cos(min(reach, PI))) continue;

                    float ang = acos(clamp(cosA, -1.0, 1.0));
                    float ring = 1.0 - smoothstep(halfWidth - pix, halfWidth + pix, abs(ang - radius));
                    float inside = 1.0 - smoothstep(radius - pix, radius + pix, ang);
                    int state = (int)(a.w + 0.5);

                    if (state == 0)
                    {
                        float glow = pow(saturate(ang / max(radius, 1e-5)), _LinkedGlowFalloff) * inside;
                        entries += visible * b.rgb * (ring * _LinkedIntensity + glow * _LinkedGlowIntensity);
                        occlusion = max(occlusion, inside);
                        visible *= 1.0 - inside;
                    }
                    else if (state == 1)
                    {
                        entries += visible * b.rgb * ring * _UnlinkedIntensity;
                        occlusion = max(occlusion, inside);
                        visible *= 1.0 - inside;
                    }
                    else if (state == 3)
                    {
                        float pulse = 0.5 + 0.5 * sin(_Time.y * 2.0 * PI * b.a);
                        entries += visible * b.rgb * ring * (0.3 + 0.7 * pulse);
                        occlusion = max(occlusion, inside);
                        visible *= 1.0 - inside;
                    }
                    else if (state == 4)
                    {
                        float3 ref4 = abs(c.y) > 0.9 ? float3(0.0, 0.0, 1.0) : float3(0.0, 1.0, 0.0);
                        float3 u4 = normalize(ref4 - c * dot(ref4, c));
                        float3 v4 = cross(c, u4);
                        float t4 = frac(atan2(dot(d, v4), dot(d, u4)) / (2.0 * PI) + 1.0);
                        // Uneven pieces: 7 segments, each with a gap of its own length.
                        float seg = floor(t4 * 7.0);
                        float gap = 0.2 + 0.45 * frac(sin(seg * 12.9898) * 43758.5453);
                        float piece = step(gap, frac(t4 * 7.0));
                        entries += visible * b.rgb * ring * piece;
                        occlusion = max(occlusion, inside);
                        visible *= 1.0 - inside;
                    }
                    else
                    {
                        // Fixed frame around the slot direction, so the arc doesn't spin with the camera.
                        float3 ref = abs(c.y) > 0.9 ? float3(0.0, 0.0, 1.0) : float3(0.0, 1.0, 0.0);
                        float3 u = normalize(ref - c * dot(ref, c));
                        float3 v = cross(c, u);
                        float t = frac(atan2(dot(d, v), dot(d, u)) / (2.0 * PI) + 1.0);
                        float arc = step(t, b.a) * step(1e-4, b.a);
                        float dash = step(frac(t * _DashCount), 0.5);
                        entries += visible * b.rgb * ring * lerp(dash * _DashIntensity, _ArcIntensity, arc);
                    }
                }

                float background = 1.0 - occlusion * _DiscOcclusion;
                float3 col = _BaseColor.rgb;
                if (_UseCubemap > 0.5)
                    col += SAMPLE_TEXTURECUBE(_Cubemap, sampler_Cubemap, d).rgb * _CubemapIntensity * background;
                else
                    col += Stars(d, pix) * background;
                return float4(col + entries, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
