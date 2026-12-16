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
                float edge = max(fwidth(d), 0.0001);
                float opacity = saturate((1.0 - d) / edge + 0.5);
                return fixed4(tex2D(_MainTex, i.uv).rgb * opacity, opacity);
            }
            ENDCG
        }
    }
}
