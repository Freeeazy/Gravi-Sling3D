Shader "Gravi-Sling/Density Minimap HUD"
{
    Properties
    {
        [PerRendererData] _MainTex ("Minimap Render Texture", 2D) = "black" {}
        _PlayerColor ("Player Dot Color", Color) = (0.55, 0.95, 1, 1)
        _PlayerRadius ("Player Dot Radius", Range(0, 0.1)) = 0.016
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _PlayerColor;
                float _PlayerRadius;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.uv = input.uv;
                output.color = input.color;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float radius = length(input.uv - 0.5);
                float feather = max(fwidth(radius), 0.0001);
                half mask = 1.0 - smoothstep(0.5 - feather, 0.5, radius);
                half player = 1.0 - smoothstep(_PlayerRadius, _PlayerRadius + feather, radius);
                half3 density = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv).rgb;
                half3 color = lerp(density, _PlayerColor.rgb, player * _PlayerColor.a);
                return half4(color * input.color.rgb, mask * input.color.a);
            }
            ENDHLSL
        }
    }
}
