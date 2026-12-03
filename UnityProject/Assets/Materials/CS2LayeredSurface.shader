// Blends a Source 2 lightmapped-generic second layer over the exported base color.
// Blend weights come from glTF TEXCOORD_2 (copied from Source TEXCOORD4 by
// Tools/Restore-CS2LayerBlendUVs.py). COLOR_0 stays white so stock glTF PBR
// never multiplies albedo by those weights.
Shader "CS2/LayeredSurface"
{
    Properties
    {
        baseColorTexture("Base Color", 2D) = "white" {}
        baseColorFactor("Base Color Factor", Color) = (1, 1, 1, 1)
        [NoScaleOffset] normalTexture("Normal", 2D) = "bump" {}
        normalTexture_scale("Normal Scale", Float) = 1
        [NoScaleOffset] metallicRoughnessTexture("ORM", 2D) = "white" {}
        [NoScaleOffset] layer2ColorTexture("Layer 2 Color", 2D) = "white" {}
        [NoScaleOffset] blendModulationTexture("Blend Modulation", 2D) = "gray" {}
        _FancyBlending("Fancy Blending", Float) = 2
        _BlendSoftness("Blend Softness", Float) = 0.01
        _HasOrm("Has ORM", Float) = 1
        _LayerBorderOffset("Layer Border Offset", Float) = 0
        _LayerBorderSoftness("Layer Border Softness", Float) = 0.01
        _LayerBorderStrength("Layer Border Strength", Float) = 0
        _LayerBorderTint("Layer Border Tint", Color) = (1, 1, 1, 1)
        _Layer2Tint("Layer 2 Tint", Color) = (1, 1, 1, 1)
        _Layer2Scale("Layer 2 Scale", Vector) = (1, 1, 0, 0)
        _Layer2Offset("Layer 2 Offset", Vector) = (0, 0, 0, 0)
        _Layer2Rotation("Layer 2 Rotation", Float) = 0
        _Layer2Center("Layer 2 Center", Vector) = (0, 0, 0, 0)
        _BlendScale("Blend Scale", Vector) = (1, 1, 0, 0)
        _BlendOffset("Blend Offset", Vector) = (0, 0, 0, 0)
        _BlendRotation("Blend Rotation", Float) = 0
        _BlendCenter("Blend Center", Vector) = (0, 0, 0, 0)

        [HideInInspector][NoScaleOffset] unity_Lightmaps("unity_Lightmaps", 2DArray) = "" {}
        [HideInInspector][NoScaleOffset] unity_LightmapsInd("unity_LightmapsInd", 2DArray) = "" {}
        [HideInInspector][NoScaleOffset] unity_ShadowMasks("unity_ShadowMasks", 2DArray) = "" {}
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "UniversalMaterialType" = "Lit"
            "Queue" = "Geometry"
        }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex LayeredVertex
            #pragma fragment LayeredFragment

            #pragma shader_feature_local _NORMALMAP
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ LIGHTMAP_SHADOW_MIXING
            #pragma multi_compile _ SHADOWS_SHADOWMASK
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _CLUSTERED_RENDERING
            #pragma multi_compile _ LIGHTMAP_ON
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(baseColorTexture);
            SAMPLER(sampler_baseColorTexture);
            TEXTURE2D(normalTexture);
            SAMPLER(sampler_normalTexture);
            TEXTURE2D(metallicRoughnessTexture);
            SAMPLER(sampler_metallicRoughnessTexture);
            TEXTURE2D(layer2ColorTexture);
            SAMPLER(sampler_layer2ColorTexture);
            TEXTURE2D(blendModulationTexture);
            SAMPLER(sampler_blendModulationTexture);

            CBUFFER_START(UnityPerMaterial)
                float4 baseColorFactor;
                float normalTexture_scale;
                float _FancyBlending;
                float _BlendSoftness;
                float _HasOrm;
                float _LayerBorderOffset;
                float _LayerBorderSoftness;
                float _LayerBorderStrength;
                float4 _LayerBorderTint;
                float4 _Layer2Tint;
                float4 _Layer2Scale;
                float4 _Layer2Offset;
                float _Layer2Rotation;
                float4 _Layer2Center;
                float4 _BlendScale;
                float4 _BlendOffset;
                float _BlendRotation;
                float4 _BlendCenter;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 texcoord : TEXCOORD0;
                float2 staticLightmapUV : TEXCOORD1;
                float2 blendCoord : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                #ifdef _NORMALMAP
                    half4 normalWS : TEXCOORD2;
                    half4 tangentWS : TEXCOORD3;
                    half4 bitangentWS : TEXCOORD4;
                #else
                    half3 normalWS : TEXCOORD2;
                #endif
                half fogFactor : TEXCOORD5;
                float blendWeight : TEXCOORD6;
                #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                    float4 shadowCoord : TEXCOORD7;
                #endif
                DECLARE_LIGHTMAP_OR_SH(staticLightmapUV, vertexSH, 8);
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float2 TransformSecondary(float2 texCoord, float rotation, float2 scale, float2 offset, float2 center)
            {
                float rotationRadians = radians(rotation);
                float sinRot = sin(rotationRadians);
                float cosRot = cos(rotationRadians);
                float2 centered = texCoord - center;
                float u = cosRot * scale.x * centered.x - sinRot * scale.y * centered.y;
                float v = sinRot * scale.x * (texCoord.x + center.x) + cosRot * scale.y * centered.y;
                return float2(u, v) + center + offset;
            }

            float BlendModulation(float blendFactor, float blendMask, float blendSoftness)
            {
                float minb = max(0.0, blendMask - blendSoftness);
                float maxb = min(1.0, blendMask + blendSoftness);
                float span = max(maxb - minb, 1e-4);
                return smoothstep(minb, minb + span, blendFactor);
            }

            Varyings LayeredVertex(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normalInput = GetVertexNormalInputs(input.normalOS, input.tangentOS);
                output.uv = input.texcoord;
                output.positionWS = vertexInput.positionWS;
                output.positionCS = vertexInput.positionCS;
                output.blendWeight = input.blendCoord.x;
                output.fogFactor = ComputeFogFactor(vertexInput.positionCS.z);

                #ifdef _NORMALMAP
                    half3 viewDirWS = GetWorldSpaceViewDir(vertexInput.positionWS);
                    output.normalWS = half4(normalInput.normalWS, viewDirWS.x);
                    output.tangentWS = half4(normalInput.tangentWS, viewDirWS.y);
                    output.bitangentWS = half4(normalInput.bitangentWS, viewDirWS.z);
                #else
                    output.normalWS = NormalizeNormalPerVertex(normalInput.normalWS);
                #endif

                OUTPUT_LIGHTMAP_UV(input.staticLightmapUV, unity_LightmapST, output.staticLightmapUV);
                OUTPUT_SH(output.normalWS.xyz, output.vertexSH);

                #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                    output.shadowCoord = GetShadowCoord(vertexInput);
                #endif
                return output;
            }

            half4 LayeredFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float2 layer2Uv = TransformSecondary(input.uv, _Layer2Rotation, _Layer2Scale.xy, _Layer2Offset.xy, _Layer2Center.xy);
                float2 blendUv = TransformSecondary(input.uv, _BlendRotation, _BlendScale.xy, _BlendOffset.xy, _BlendCenter.xy);
                half4 baseSample = SAMPLE_TEXTURE2D(baseColorTexture, sampler_baseColorTexture, input.uv);
                half4 layer2Sample = SAMPLE_TEXTURE2D(layer2ColorTexture, sampler_layer2ColorTexture, layer2Uv);
                half4 blendSample = SAMPLE_TEXTURE2D(blendModulationTexture, sampler_blendModulationTexture, blendUv);

                float vertexBlend = saturate(input.blendWeight);
                float blendMask = blendSample.g;
                float softness = _FancyBlending < 1.5 ? blendSample.r : _BlendSoftness;
                float factor = BlendModulation(vertexBlend, blendMask, softness);

                half3 color = baseSample.rgb * baseColorFactor.rgb;
                if (_FancyBlending > 1.5 && _LayerBorderStrength > 0)
                {
                    float borderBlend = saturate(vertexBlend + _LayerBorderOffset);
                    float borderEdge = BlendModulation(borderBlend, blendMask, _LayerBorderSoftness);
                    float borderAmount = (1.0 - abs(borderEdge * 2.0 - 1.0)) * _LayerBorderStrength;
                    color = lerp(color, color * _LayerBorderTint.rgb, saturate(borderAmount));
                }
                color = lerp(color, layer2Sample.rgb * _Layer2Tint.rgb, factor);

                half metallic = 0;
                half smoothness = 0.35;
                half occlusion = 1;
                if (_HasOrm > 0.5)
                {
                    half4 orm = SAMPLE_TEXTURE2D(metallicRoughnessTexture, sampler_metallicRoughnessTexture, input.uv);
                    occlusion = orm.r;
                    smoothness = 1.0 - orm.g;
                    metallic = orm.b;
                }

                half3 normalTS = half3(0, 0, 1);
                #ifdef _NORMALMAP
                    half4 packedNormal = SAMPLE_TEXTURE2D(normalTexture, sampler_normalTexture, input.uv);
                    normalTS = UnpackNormalScale(packedNormal, normalTexture_scale);
                #endif

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.positionCS = input.positionCS;
                #ifdef _NORMALMAP
                    half3 viewDirWS = half3(input.normalWS.w, input.tangentWS.w, input.bitangentWS.w);
                    inputData.tangentToWorld = half3x3(input.tangentWS.xyz, input.bitangentWS.xyz, input.normalWS.xyz);
                    inputData.normalWS = TransformTangentToWorld(normalTS, inputData.tangentToWorld);
                #else
                    half3 viewDirWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
                    inputData.normalWS = input.normalWS;
                #endif
                inputData.normalWS = NormalizeNormalPerPixel(inputData.normalWS);
                inputData.viewDirectionWS = SafeNormalize(viewDirWS);
                #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                    inputData.shadowCoord = input.shadowCoord;
                #elif defined(MAIN_LIGHT_CALCULATE_SHADOWS)
                    inputData.shadowCoord = TransformWorldToShadowCoord(inputData.positionWS);
                #else
                    inputData.shadowCoord = float4(0, 0, 0, 0);
                #endif
                inputData.fogCoord = InitializeInputDataFog(float4(input.positionWS, 1), input.fogFactor);
                inputData.vertexLighting = half3(0, 0, 0);
                inputData.bakedGI = SAMPLE_GI(input.staticLightmapUV, input.vertexSH, inputData.normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.shadowMask = SAMPLE_SHADOWMASK(input.staticLightmapUV);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = color;
                surfaceData.metallic = metallic;
                surfaceData.smoothness = smoothness;
                surfaceData.normalTS = normalTS;
                surfaceData.occlusion = occlusion;
                surfaceData.alpha = 1;

                half4 outputColor = UniversalFragmentPBR(inputData, surfaceData);
                outputColor.rgb = MixFog(outputColor.rgb, inputData.fogCoord);
                return outputColor;
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ShadowVertex
            #pragma fragment ShadowFragment
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile_instancing
            // Keep this pass free of Shadows.hlsl. That file needs LerpWhiteTo from
            // CommonMaterial, and including it here fails to compile on URP 12.1.15,
            // which turns every CS2/LayeredSurface material magenta in the player.
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;
            float4 _ShadowBias;

            struct ShadowAttributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct ShadowVaryings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float3 ApplyLayeredShadowBias(float3 positionWS, float3 normalWS, float3 lightDirection)
            {
                float invNdotL = 1.0 - saturate(dot(lightDirection, normalWS));
                float scale = invNdotL * _ShadowBias.y;
                positionWS = lightDirection * _ShadowBias.xxx + positionWS;
                positionWS = normalWS * scale.xxx + positionWS;
                return positionWS;
            }

            ShadowVaryings ShadowVertex(ShadowAttributes input)
            {
                ShadowVaryings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirectionWS = _LightDirection;
                #endif
                float4 positionCS = TransformWorldToHClip(ApplyLayeredShadowBias(positionWS, normalWS, lightDirectionWS));
                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                output.positionCS = positionCS;
                return output;
            }

            half4 ShadowFragment(ShadowVaryings input) : SV_TARGET
            {
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex DepthVertex
            #pragma fragment DepthFragment
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct DepthAttributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            DepthVaryings DepthVertex(DepthAttributes input)
            {
                DepthVaryings output = (DepthVaryings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return output;
            }

            half4 DepthFragment(DepthVaryings input) : SV_TARGET
            {
                return 0;
            }
            ENDHLSL
        }
    }
}
