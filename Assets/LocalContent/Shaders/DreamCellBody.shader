Shader "DreamRoom/CellBody"
{
    Properties
    {
        [MainTexture] _BaseMap("Album surface", 2D) = "white" {}
        [MainColor] _BaseColor("Tint", Color) = (1,1,1,1)
        _GlowStrength("Neural activity glow", Range(0,3)) = 1.5
        [HideInInspector] _Cull("Cull", Float) = 2
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Pass
        {
            Name "CellForward"
            Tags { "LightMode"="UniversalForward" }
            Cull Back ZWrite On
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half _GlowStrength;
            CBUFFER_END
            struct Attributes { float4 positionOS:POSITION; float3 normalOS:NORMAL; float2 uv:TEXCOORD0; half4 color:COLOR; };
            struct Varyings {
                float4 positionCS:SV_POSITION; float3 positionWS:TEXCOORD0;
                half3 normalWS:TEXCOORD1; float2 uv:TEXCOORD2;
                half4 color:COLOR; half fog:TEXCOORD3; half3 vertexLight:TEXCOORD4;
            };
            Varyings Vertex(Attributes input)
            {
                Varyings output;
                VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = position.positionCS; output.positionWS = position.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.color = input.color; output.fog = ComputeFogFactor(position.positionCS.z);
                output.vertexLight = VertexLighting(position.positionWS, output.normalWS);
                return output;
            }
            half4 Fragment(Varyings input):SV_Target
            {
                half3 normal = normalize(input.normalWS);
                half3 surfaceSample = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).rgb;
                half3 albedo = input.color.rgb * _BaseColor.rgb * lerp(half3(1,1,1), surfaceSample, 0.28);
                Light mainLight = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                half3 illumination = max(SampleSH(normal), half3(0.2,0.2,0.23)) + input.vertexLight;
                illumination += mainLight.color * saturate(dot(normal, mainLight.direction)) * mainLight.shadowAttenuation;
                #ifdef _ADDITIONAL_LIGHTS
                uint count = GetAdditionalLightsCount();
                for (uint i = 0; i < count; i++) {
                    Light light = GetAdditionalLight(i, input.positionWS);
                    illumination += light.color * saturate(dot(normal, light.direction)) * light.distanceAttenuation;
                }
                #endif
                // A soft directional fill keeps each tiny sphere legible in dark rooms.
                illumination += 0.26 * saturate(dot(normal, normalize(half3(-0.4,0.8,-0.5))));
                half3 neural = lerp(half3(0.08,0.65,0.9), half3(0.8,1.0,0.32), saturate(input.color.a));
                half3 color = albedo * illumination + neural * input.color.a * _GlowStrength;
                return half4(MixFog(color, input.fog), 1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
    }
}
