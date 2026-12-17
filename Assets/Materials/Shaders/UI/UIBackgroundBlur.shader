Shader "GraviSling/UI/Background Blur"
{
    Properties
    {
        [HideInInspector] _MainTex ("Source", 2D) = "white" {}
        [HideInInspector] _BlurStep ("UV step", Vector) = (0,0,0,0)
        [HideInInspector] _OverlayColor ("Overlay", Color) = (0,0,0,0)
    }

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            Name "GaussianBlur"
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _BlurStep;
            half4 _OverlayColor;

            half4 frag(v2f_img input) : SV_Target
            {
                // Separable nine-tap Gaussian. The script supplies the pass direction.
                float2 uv = input.uv;
                float2 d = _BlurStep.xy;
                half3 rgb = tex2D(_MainTex, uv).rgb * 0.227027;
                rgb += (tex2D(_MainTex, uv + d).rgb + tex2D(_MainTex, uv - d).rgb) * 0.194595;
                rgb += (tex2D(_MainTex, uv + 2*d).rgb + tex2D(_MainTex, uv - 2*d).rgb) * 0.121622;
                rgb += (tex2D(_MainTex, uv + 3*d).rgb + tex2D(_MainTex, uv - 3*d).rgb) * 0.054054;
                rgb += (tex2D(_MainTex, uv + 4*d).rgb + tex2D(_MainTex, uv - 4*d).rgb) * 0.016216;

                // Blend the final tint in display space, like a translucent CSS backdrop.
                if (_OverlayColor.a > 0)
                {
                    #if defined(UNITY_COLORSPACE_GAMMA)
                        rgb = lerp(rgb, _OverlayColor.rgb, _OverlayColor.a);
                    #else
                        half3 source = LinearToGammaSpace(rgb);
                        half3 tint = LinearToGammaSpace(_OverlayColor.rgb);
                        rgb = GammaToLinearSpace(lerp(source, tint, _OverlayColor.a));
                    #endif
                }

                // Framebuffer alpha can be zero even when the screenshot has visible RGB.
                return half4(rgb, 1);
            }
            ENDCG
        }
    }
}
