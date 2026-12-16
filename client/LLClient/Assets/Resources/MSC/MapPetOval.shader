Shader "Hidden/LLClient/MapPetOval"
{
    Properties { _MainTex ("Map", 2D) = "white" {} }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always Blend Off
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float2 _RadiusUV;
            fixed4 frag(v2f_img i) : SV_Target
            {
                float d = length((i.uv - 0.5) / _RadiusUV);
                // 从半径的 80% 开始渐隐，边缘用预乘 alpha 混合到桌面。
                float opacity = 1.0 - smoothstep(0.8, 1.0, d);
                return fixed4(tex2D(_MainTex, i.uv).rgb * opacity, opacity);
            }
            ENDCG
        }
    }
}
