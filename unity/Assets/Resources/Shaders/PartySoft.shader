// 파스텔 장난감 느낌의 가벼운 조명: 밝은 면과 그늘을 부드럽게 나누고, 그늘은 회색이 아니라 하늘빛이 돈다.
// URP Lit보다 계산이 적어 웹과 휴대폰에서 빠르다. _Pattern = 1 이면 넓은 바닥에 은은한 타일 무늬.
Shader "PartyWorld/Soft"
{
    Properties
    {
        [MainColor] _BaseColor ("Color", Color) = (1,1,1,1)
        _Pattern ("Ground pattern", Float) = 0
        _Rim ("Rim light", Float) = 0.12
        _Toon ("Toon bands", Float) = 0
        _Edge ("Edge darkening", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            half _Pattern;
            half _Rim;
            half _Toon;
            half _Edge;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog

            struct A { float4 pos : POSITION; float3 n : NORMAL; };
            struct V { float4 pos : SV_POSITION; float3 ws : TEXCOORD0; half3 n : TEXCOORD1; half fog : TEXCOORD2; };

            V Vert(A i)
            {
                V o;
                o.ws = TransformObjectToWorld(i.pos.xyz);
                o.pos = TransformWorldToHClip(o.ws);
                o.n = TransformObjectToWorldNormal(i.n);
                o.fog = ComputeFogFactor(o.pos.z);
                return o;
            }

            half4 Frag(V i) : SV_Target
            {
                half3 n = normalize(i.n);
                half3 base = _BaseColor.rgb;
                if (_Pattern > 0.5h && n.y > 0.9h)
                {
                    // 2m 타일: 줄눈은 조금 어둡게, 타일은 번갈아 조금 밝게. 멀어지면 사라져 자글거리지 않는다
                    float2 g = i.ws.xz * 0.5;
                    float2 f = abs(frac(g) - 0.5);
                    float edge = max(f.x, f.y);
                    float w = fwidth(g.x) + fwidth(g.y);
                    half far = saturate(1.0 - w * 4.0);
                    half seam = smoothstep(0.478 - w, 0.49, edge) * far;
                    half check = frac((floor(g.x) + floor(g.y)) * 0.5) * 2.0;
                    base *= 1.0h + (check * 0.07h - 0.035h) * far - seam * 0.09h;
                }
                Light light = GetMainLight();
                half wrap = saturate(dot(n, light.direction) * 0.6h + 0.4h);
                // 빛을 등진 면은 어차피 그늘이라 그림자 지도를 읽지 않는다
                if (wrap > 0.1h) light.shadowAttenuation = GetMainLight(TransformWorldToShadowCoord(i.ws)).shadowAttenuation;
                half shadow = lerp(0.12h, 1.0h, light.shadowAttenuation);
                half lit = smoothstep(0.2h, 0.72h, wrap) * shadow;
                // 툰(캐릭터): 밝은 면과 그늘 두 단으로 또렷하게
                half band = smoothstep(0.38h, 0.54h, wrap) * 0.82h + 0.18h * smoothstep(0.1h, 0.2h, wrap);
                lit = lerp(lit, band * shadow, _Toon);
                half3 shade = lerp(half3(0.36h, 0.35h, 0.52h), half3(0.52h, 0.58h, 0.80h), n.y * 0.5h + 0.5h);
                shade += _Toon * half3(0.13h, 0.08h, 0.06h); // 말랑한 느낌: 캐릭터 그늘은 탁하지 않고 따뜻하게
                half3 col = base * lerp(shade, light.color, lit);
                half3 view = normalize(GetWorldSpaceViewDir(i.ws));
                half side = 1.0h - saturate(dot(n, view));
                half rim = side * side * side * _Rim * (n.y * 0.5h + 0.5h);
                col += rim * half3(1.0h, 0.97h, 0.9h);
                // 가장자리 어둡게: 둥근 부위의 윤곽선처럼 보인다 (외곽선 메시 없이)
                half edge = smoothstep(0.62h, 0.86h, side) * _Edge;
                col *= 1.0h - edge * 0.7h;
                return half4(MixFog(col, i.fog), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            float3 _LightDirection;
            struct A { float4 pos : POSITION; float3 n : NORMAL; };

            float4 Vert(A i) : SV_POSITION
            {
                float3 ws = TransformObjectToWorld(i.pos.xyz);
                float3 n = TransformObjectToWorldNormal(i.n);
                float4 p = TransformWorldToHClip(ApplyShadowBias(ws, n, _LightDirection));
                #if UNITY_REVERSED_Z
                p.z = min(p.z, UNITY_NEAR_CLIP_VALUE);
                #else
                p.z = max(p.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                return p;
            }

            half4 Frag() : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
