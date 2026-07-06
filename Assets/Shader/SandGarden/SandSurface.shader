// 砂面の描画。ハイトマップから法線を起こし、低い角度の光で砂紋の陰影を出す。
Shader "SandGarden/Surface"
{
    Properties
    {
        _HeightTex ("Height", 2D) = "black" {}
        _BaseColor ("Sand Color", Color) = (0.93, 0.89, 0.80, 1)
        _ShadowColor ("Shadow Color", Color) = (0.58, 0.51, 0.42, 1)
        _LightDir ("Light Direction", Vector) = (0.5, 0.6, -0.35, 0)
        _LightColor ("Light Color", Color) = (1.0, 0.96, 0.88, 1)
        _Ambient ("Ambient", Range(0, 1)) = 0.45
        _BumpScale ("Bump Scale", Float) = 3.5
        _GrooveShade ("Groove Shade", Range(0, 1)) = 0.3
        _GrainScale ("Grain Scale", Float) = 900
        _GrainStrength ("Grain Strength", Range(0, 1)) = 0.12
        _Sparkle ("Sparkle", Range(0, 1)) = 0.25
        _UvAspect ("UV Aspect (Y/X)", Float) = 1

    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _HeightTex;
            float4 _HeightTex_TexelSize;
            fixed4 _BaseColor, _ShadowColor, _LightColor;
            float4 _LightDir;
            float _Ambient, _BumpScale, _GrooveShade, _GrainScale, _GrainStrength, _Sparkle, _UvAspect;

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

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }

            float hash(float2 p)
            {
                return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
            }

            float vnoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(
                    lerp(hash(i), hash(i + float2(1, 0)), f.x),
                    lerp(hash(i + float2(0, 1)), hash(i + float2(1, 1)), f.x), f.y);
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float2 tx = _HeightTex_TexelSize.xy;
                float h  = tex2D(_HeightTex, i.uv).r;
                float hl = tex2D(_HeightTex, i.uv - float2(tx.x, 0)).r;
                float hr = tex2D(_HeightTex, i.uv + float2(tx.x, 0)).r;
                float hd = tex2D(_HeightTex, i.uv - float2(0, tx.y)).r;
                float hu = tex2D(_HeightTex, i.uv + float2(0, tx.y)).r;

                // 砂粒ノイズ（法線と色をわずかに揺らす）。縦長の面でも粒が歪まないよう補正
                float2 guv = i.uv * float2(1.0, _UvAspect);
                float g1 = vnoise(guv * _GrainScale);
                float g2 = vnoise(guv * _GrainScale * 0.13 + 31.7);

                float3 n = normalize(float3(
                    (hl - hr) * _BumpScale + (g1 - 0.5) * _GrainStrength,
                    1.0,
                    (hd - hu) * _BumpScale + (g2 - 0.5) * _GrainStrength));

                float3 l = normalize(_LightDir.xyz);
                float ndl = saturate(dot(n, l));

                // 溝の中を暗く、土手を明るく（疑似AO）
                float ao = saturate(1.0 + h * _GrooveShade);

                fixed3 albedo = lerp(_ShadowColor.rgb, _BaseColor.rgb, 0.7 + 0.3 * g2);
                fixed3 col = albedo * (_Ambient + (1.0 - _Ambient) * ndl * _LightColor.rgb) * ao;

                // きらめき（光を向いた砂粒だけがまれに光る）
                float3 v = normalize(_WorldSpaceCameraPos - i.worldPos);
                float3 hv = normalize(l + v);
                float spec = pow(saturate(dot(n, hv)), 24.0);
                float glint = step(0.985, g1);
                col += _LightColor.rgb * spec * glint * _Sparkle * 4.0;

                return fixed4(col, 1);
            }
            ENDCG
        }
    }
}
