Shader "Gravi-Sling/Density Map Surface"
{
    Properties
    {
        [HDR] _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _BaseOpacity ("Base Opacity Multiplier", Range(0, 1)) = 1
        [HideInInspector] _LayerOpacity ("Layer Opacity", Range(0, 1)) = 1
        [HideInInspector] _ClipSphere ("Clip Sphere", Vector) = (0, 0, 0, 0)
        _FresnelPower ("Fresnel Power", Range(0.5, 8)) = 3
        _RimOpacity ("Rim Opacity", Range(0, 1)) = 0.32
        _EmissionStrength ("Rim Emission Strength", Range(0, 4)) = 0.65
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" }

        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float _BaseOpacity;
                float _LayerOpacity;
                float _FresnelPower;
                float _RimOpacity;
                float _EmissionStrength;
                float4 _ClipSphere;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(input.positionOS);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                if (_ClipSphere.w > 0.0)
                {
                    float3 offset = input.positionWS - _ClipSphere.xyz;
                    clip(_ClipSphere.w * _ClipSphere.w - dot(offset, offset));
                }

                float3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                float facing = saturate(abs(dot(SafeNormalize(input.normalWS), view)));
                float rim = pow(1.0 - facing, _FresnelPower);
                float fill = saturate(_BaseOpacity * _LayerOpacity);
                float alpha = saturate(fill + (1.0 - fill) * rim * _RimOpacity);
                return half4(_BaseColor.rgb * (1.0 + rim * _EmissionStrength), alpha * _BaseColor.a);
            }
            ENDHLSL
        }
    }
}
