// 高さを「目標値へ置き換える」円形スタンプ（石の凹み用）。
// 加算式と違い、既に彫り込まれた場所でも絶対的な深さのすり鉢を作れる。
Shader "SandGarden/StampSet"
{
    Properties
    {
        _Depth ("Depth", Float) = 2
        _Rim ("Rim Height", Float) = 0.4
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float _Depth, _Rim;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            float4 frag (v2f i) : SV_Target
            {
                float r = length(i.uv - 0.5) * 2.0; // 0=中心 1=縁

                // 目標高さ: 中心が -_Depth のすり鉢、縁に +_Rim の土手
                float bowl = -_Depth * (1.0 - smoothstep(0.2, 0.72, r));
                float rim = _Rim * exp(-pow((r - 0.8) / 0.1, 2.0));
                float target = bowl + rim;

                // マスク: 内側は完全に置き換え、縁で周囲へなじませる
                float mask = 1.0 - smoothstep(0.88, 1.0, r);
                return float4(target, 0, 0, mask);
            }
            ENDCG
        }
    }
}
