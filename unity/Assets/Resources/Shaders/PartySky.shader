// 하늘: 위에서 지평선으로 밝아지는 그라디언트 + 해 주변의 빛 + 옅은 구름
Shader "PartyWorld/Sky"
{
    Properties
    {
        _Top ("Top", Color) = (0.2,0.45,0.95,1)
        _Horizon ("Horizon", Color) = (0.8,0.9,1,1)
        _Sun ("Sun direction", Vector) = (0,1,0,0)
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off ZWrite Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"
            half4 _Top, _Horizon;
            float4 _Sun;
            struct V { float4 pos : SV_POSITION; float3 dir : TEXCOORD0; };

            V Vert(float4 v : POSITION)
            {
                V o;
                o.pos = UnityObjectToClipPos(v);
                o.dir = v.xyz;
                return o;
            }

            float Hash(float2 p) { p = frac(p * float2(0.1031, 0.1030)); p += dot(p, p.yx + 33.33); return frac((p.x + p.y) * p.x); }
            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x), lerp(Hash(i + float2(0, 1)), Hash(i + 1.0), f.x), f.y);
            }

            half4 Frag(V i) : SV_Target
            {
                float3 d = normalize(i.dir);
                half3 col = lerp(_Horizon.rgb, _Top.rgb, pow(saturate(d.y * 1.15), 0.65));
                col = lerp(col, _Horizon.rgb * half3(1.0, 0.93, 0.95), saturate(-d.y * 3.0) * 0.5);
                if (d.y > 0.02)
                {
                    float2 p = d.xz / (d.y + 0.25) * 2.6 + _Time.y * 0.006;
                    float c = Noise(p) * 0.6 + Noise(p * 2.3) * 0.28 + Noise(p * 5.1) * 0.12;
                    col = lerp(col, 1.0, smoothstep(0.55, 0.8, c) * smoothstep(0.02, 0.25, d.y) * 0.75);
                }
                float s = saturate(dot(d, normalize(_Sun.xyz)));
                col += half3(1.0, 0.85, 0.6) * (pow(s, 12.0) * 0.18 + smoothstep(0.9985, 0.9992, s) * 0.9);
                return half4(col, 1);
            }
            ENDHLSL
        }
    }
}
