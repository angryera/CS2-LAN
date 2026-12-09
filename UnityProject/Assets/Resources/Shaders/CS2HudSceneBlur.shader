Shader "Hidden/CS2/HudSceneBlur"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _BlurRadius ("Blur Radius", Float) = 1.8
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Cull Off ZWrite Off ZTest Always

        CGINCLUDE
        #include "UnityCG.cginc"

        sampler2D _MainTex;
        float4 _MainTex_TexelSize;
        float _BlurRadius;

        fixed4 BlurAt(v2f_img input, float2 direction)
        {
            float2 offset = direction * _BlurRadius;
            fixed4 color = tex2D(_MainTex, input.uv) * 0.227027;
            color += tex2D(_MainTex, input.uv + offset * 1.384615) * 0.316216;
            color += tex2D(_MainTex, input.uv - offset * 1.384615) * 0.316216;
            color += tex2D(_MainTex, input.uv + offset * 3.230769) * 0.070270;
            color += tex2D(_MainTex, input.uv - offset * 3.230769) * 0.070270;
            return color;
        }

        fixed4 BlurHorizontal(v2f_img input) : SV_Target
        {
            return BlurAt(input, float2(_MainTex_TexelSize.x, 0));
        }

        fixed4 BlurVertical(v2f_img input) : SV_Target
        {
            return BlurAt(input, float2(0, _MainTex_TexelSize.y));
        }
        ENDCG

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment BlurHorizontal
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment BlurVertical
            ENDCG
        }
    }

    Fallback Off
}
