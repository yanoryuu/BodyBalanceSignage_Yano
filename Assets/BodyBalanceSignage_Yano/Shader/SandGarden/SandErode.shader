// 風化: ハイトマップをわずかに平滑化・平坦化し、高さをクランプする
Shader "SandGarden/Erode"
{
    Properties
    {
        _MainTex ("Height", 2D) = "black" {}
        _Smooth ("Smooth", Float) = 0
        _Decay ("Decay", Float) = 0
        _MinHeight ("Min Height", Float) = -4
        _MaxHeight ("Max Height", Float) = 2
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float _Smooth, _Decay, _MinHeight, _MaxHeight;

            float4 frag (v2f_img i) : SV_Target
            {
                float2 tx = _MainTex_TexelSize.xy;
                float h = tex2D(_MainTex, i.uv).r;
                float avg = (tex2D(_MainTex, i.uv + float2(tx.x, 0)).r
                           + tex2D(_MainTex, i.uv - float2(tx.x, 0)).r
                           + tex2D(_MainTex, i.uv + float2(0, tx.y)).r
                           + tex2D(_MainTex, i.uv - float2(0, tx.y)).r) * 0.25;
                h = lerp(h, avg, saturate(_Smooth));
                h = lerp(h, 0.0, saturate(_Decay));
                h = clamp(h, _MinHeight, _MaxHeight);
                return float4(h, 0, 0, 1);
            }
            ENDCG
        }
    }
}
