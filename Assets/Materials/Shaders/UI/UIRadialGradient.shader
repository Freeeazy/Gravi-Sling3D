Shader "GraviSling/UI/Radial Gradient"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _BaseColor ("Base Color", Color) = (0.0235294,0.0588235,0.0705882,1)
        _HighlightColor ("Highlight Color", Color) = (0.0745098,0.2117647,0.1882353,1)
        _Center ("Center (XY, Bottom Left = 0,0)", Vector) = (0.3,1,0,0)
        _Radius ("Radius (Fraction of Farthest Corner)", Range(0.01,2)) = 0.66
        _Stretch ("Ellipse Stretch (XY)", Vector) = (1,1,0,0)
        _Power ("Falloff Power", Range(0.1,5)) = 1

        // Standard uGUI masking and rendering properties.
        [HideInInspector] _StencilComp ("Stencil Comparison", Float) = 8
        [HideInInspector] _Stencil ("Stencil ID", Float) = 0
        [HideInInspector] _StencilOp ("Stencil Operation", Float) = 0
        [HideInInspector] _StencilWriteMask ("Stencil Write Mask", Float) = 255
        [HideInInspector] _StencilReadMask ("Stencil Read Mask", Float) = 255
        [HideInInspector] _ColorMask ("Color Mask", Float) = 15
        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
            "CanUseSpriteAtlas" = "False"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend One OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            Name "UIRadialGradient"
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
                float4 mask : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            float4 _MainTex_ST;
            float4 _TextureSampleAdd;
            float4 _Color;
            float4 _BaseColor;
            float4 _HighlightColor;
            float4 _Center;
            float4 _Stretch;
            float _Radius;
            float _Power;
            float4 _ClipRect;
            float _UIMaskSoftnessX;
            float _UIMaskSoftnessY;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.color = v.color * _Color;

                // Same soft rectangular clipping approach as the standard UI shader.
                float2 pixelSize = o.vertex.w;
                pixelSize /= abs(mul((float2x2)UNITY_MATRIX_P, _ScreenParams.xy));
                float4 rect = clamp(_ClipRect, -2e10, 2e10);
                o.mask = float4(v.vertex.xy * 2.0 - rect.xy - rect.zw,
                    0.25 / (0.25 * float2(_UIMaskSoftnessX, _UIMaskSoftnessY)
                        + abs(pixelSize)));
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                // CSS ellipse at center, with the farthest-corner sizing rule.
                // With default stretch, the farthest corner has a distance of 1.
                float2 farthest = max(abs(_Center.xy), abs(1.0 - _Center.xy));
                float2 axes = max(farthest * 1.41421356 * abs(_Stretch.xy), 0.0001);
                float dist = length((i.uv - _Center.xy) / axes);
                float weight = pow(saturate(1.0 - dist / max(_Radius, 0.0001)),
                                   max(_Power, 0.0001));

                // Match the browser's sRGB gradient over a solid background,
                // even when the Unity project uses linear color space.
                float3 baseRGB = _BaseColor.rgb;
                float3 highlightRGB = _HighlightColor.rgb;
                #ifndef UNITY_COLORSPACE_GAMMA
                    baseRGB = LinearToGammaSpace(baseRGB);
                    highlightRGB = LinearToGammaSpace(highlightRGB);
                #endif

                float3 rgb = lerp(baseRGB, highlightRGB, weight);
                #ifndef UNITY_COLORSPACE_GAMMA
                    rgb = GammaToLinearSpace(rgb);
                #endif

                float4 col = float4(rgb, lerp(_BaseColor.a, _HighlightColor.a, weight));
                col *= i.color;
                // Use the source texture's alpha, not its RGB. A blank RawImage
                // or a full-rect white sprite provides the normal 0..1 UVs.
                col.a *= saturate((tex2D(_MainTex, i.uv) + _TextureSampleAdd).a);

                #ifdef UNITY_UI_CLIP_RECT
                    float2 m = saturate((_ClipRect.zw - _ClipRect.xy - abs(i.mask.xy)) * i.mask.zw);
                    col.a *= m.x * m.y;
                #endif
                #ifdef UNITY_UI_ALPHACLIP
                    clip(col.a - 0.001);
                #endif

                col.rgb *= col.a;
                return col;
            }
            ENDCG
        }
    }
}
