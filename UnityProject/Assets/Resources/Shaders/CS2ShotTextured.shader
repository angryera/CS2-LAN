Shader "CS2/ShotTextured"
{
    Properties
    {
        _MainTex ("Source 2 texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _SrcBlend ("Source blend", Float) = 5
        _DstBlend ("Destination blend", Float) = 10
        _UvMode ("Tracer UV orientation", Float) = 0
        _NeutralModulate ("Neutral-gray decal", Float) = 0
        _Additive ("Additive intensity", Float) = 0
        _UseTextureAlpha ("Use source alpha for additive", Float) = 0
        _TracerLookup ("Source tracer color lookup", Float) = 0
        _FirstPersonTracer ("First person tracer", Float) = 0
        _BloodLookup ("Source blood spray color lookup", Float) = 0
    }
    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderPipeline" = "UniversalPipeline"
        }
        Cull Off
        ZWrite Off
        ZTest LEqual
        Blend [_SrcBlend] [_DstBlend]

        Pass
        {
            Name "ShotTextured"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
                float4 _MainTex_ST;
                float _SrcBlend;
                float _DstBlend;
                float _UvMode;
                float _NeutralModulate;
                float _Additive;
                float _UseTextureAlpha;
                float _TracerLookup;
                float _FirstPersonTracer;
                float _BloodLookup;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float fogFactor : TEXCOORD1;
                half4 color : COLOR;
            };
            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                output.color = input.color;
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                return output;
            }
            half4 frag(Varyings input) : SV_Target
            {
                // LineRenderer maps U along the path. The CS2 tracer image runs
                // vertically, with its bright head at the bottom of the image.
                // The Source spark images spend most of their width on a
                // black border. Sample their lit centre across the Unity
                // trail width so the core survives subpixel rasterization.
                float2 uv = _UvMode > 0.5
                    ? float2(0.28 + input.uv.y * 0.44,
                        _FirstPersonTracer > 0.5
                            ? lerp(0.75, 0.25, input.uv.x)
                            : 1.0 - input.uv.x) : input.uv;
                half4 source = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex,
                    uv * _MainTex_ST.xy + _MainTex_ST.zw);
                if (_TracerLookup > 0.5)
                {
                    // The CS2 graph provides these 1D lookup stops. Sampling
                    // by source brightness is our URP approximation; retain
                    // brightness as a mask to keep the black border clear.
                    half level = max(source.r, max(source.g, source.b));
                    half3 red = half3(1.0h, 0.266667h, 0.082353h);
                    half3 orange = half3(1.0h, 0.647059h, 0.0h);
                    half3 mapped;
                    if (_TracerLookup < 1.5)
                    {
                        mapped = level < 0.470284h
                            ? lerp(red, orange, saturate(
                                (level - 0.377261h) / 0.093023h))
                            : lerp(orange, half3(1.0h, 1.0h, 1.0h),
                                saturate((level - 0.470284h) / 0.529716h));
                    }
                    else
                    {
                        mapped = level < 0.757106h
                            ? lerp(half3(0.0h, 0.0h, 0.0h), red,
                                saturate((level - 0.571059h) / 0.186047h))
                            : level < 0.819121h
                                ? lerp(red, orange, saturate(
                                    (level - 0.757106h) / 0.062015h))
                                : lerp(orange, half3(1.0h, 1.0h, 1.0h),
                                    saturate((level - 0.819121h) / 0.180879h));
                    }
                    source.rgb = mapped * level;
                }
                if (_BloodLookup > 0.5)
                {
                    // blood_impact_low_forw_spray.vpcf uses opposite color
                    // lookups for the spray and its second static-smoke layer.
                    half level = saturate(source.r);
                    #if !defined(UNITY_COLORSPACE_GAMMA)
                        level = LinearToSRGB(level);
                    #endif
                    half3 red = half3(154.0h, 13.0h, 13.0h) / 255.0h;
                    half3 deepRed = half3(127.0h, 15.0h, 15.0h) / 255.0h;
                    half3 darkRed = half3(108.0h, 15.0h, 15.0h) / 255.0h;
                    half3 shadow = half3(34.0h, 3.0h, 36.0h) / 255.0h;
                    half3 blood;
                    if (_BloodLookup < 1.5)
                        blood = level < 0.284238h
                            ? lerp(red, deepRed, level / 0.284238h)
                            : level < 0.524548h
                                ? lerp(deepRed, darkRed,
                                    (level - 0.284238h) / 0.240310h)
                                : lerp(darkRed, shadow,
                                    (level - 0.524548h) / 0.475452h);
                    else
                        blood = level < 0.284238h
                            ? lerp(shadow, deepRed, level / 0.284238h)
                            : level < 0.524548h
                                ? lerp(deepRed, darkRed,
                                    (level - 0.284238h) / 0.240310h)
                                : lerp(darkRed, red,
                                    (level - 0.524548h) / 0.475452h);
                    #if !defined(UNITY_COLORSPACE_GAMMA)
                        blood = SRGBToLinear(blood);
                    #endif
                    source.rgb = blood;
                }
                half4 result = source * _Color * input.color;
                if (_NeutralModulate > 0.5)
                {
                    // CS2 wood bullet decals use neutral gray as their clear
                    // area. Keep the original pixels and derive a soft mask.
                    half gray = dot(source.rgb, half3(0.299, 0.587, 0.114));
                    // The neutral 128/255 texel is ~0.216 after sRGB texture
                    // sampling in a linear URP project.
                    half neutral = 0.21586;
                    #if defined(UNITY_COLORSPACE_GAMMA)
                        neutral = 0.5;
                    #endif
                    result.rgb = _Color.rgb;
                    result.a = saturate((neutral - gray) * 6.0) *
                        source.a * _Color.a;
                }
                if (_Additive > 0.5)
                    result.rgb *= _Color.a * input.color.a *
                        lerp(1.0h, source.a, (half)_UseTextureAlpha);
                else
                    result.rgb = MixFog(result.rgb, input.fogFactor);
                return result;
            }
            ENDHLSL
        }
    }
    Fallback Off
}
