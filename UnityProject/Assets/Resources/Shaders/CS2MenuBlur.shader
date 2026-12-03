Shader "Hidden/CS2/MenuBlur"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _BlurOffset ("Blur Offset", Vector) = (0, 0, 0, 0)
        _Brightness ("Brightness", Range(0.5, 1)) = 0.85
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment BlurFragment
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _BlurOffset;

            fixed4 BlurFragment(v2f_img input) : SV_Target
            {
                float2 offset = _BlurOffset.xy;
                fixed4 color = tex2D(_MainTex, input.uv) * 0.227027;
                color += tex2D(_MainTex, input.uv + offset * 1.384615) * 0.316216;
                color += tex2D(_MainTex, input.uv - offset * 1.384615) * 0.316216;
                color += tex2D(_MainTex, input.uv + offset * 3.230769) * 0.070270;
                color += tex2D(_MainTex, input.uv - offset * 3.230769) * 0.070270;
                return color;
            }
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment DarkenFragment
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float _Brightness;

            fixed4 DarkenFragment(v2f_img input) : SV_Target
            {
                fixed4 color = tex2D(_MainTex, input.uv);
                color.rgb *= _Brightness;
                return color;
            }
            ENDCG
        }
    }

    Fallback Off
}
