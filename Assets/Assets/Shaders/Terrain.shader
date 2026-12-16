Shader "ChainDrift/Terrain"
{
    Properties
    {
        _Tint("Màu nhân (trắng = giữ nguyên màu đỉnh)", Color) = (1,1,1,1)
        _Steps("Số nấc sáng tối", Range(2,6)) = 4
        _ShadeStrength("Độ tối phần khuất sáng", Range(0,1)) = 0.4
        _DitherStrength("Độ dither (0 = nấc cứng)", Range(0,1)) = 0.6
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "ForwardUnlit"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                half _Steps;
                half _ShadeStrength;
                half _DitherStrength;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
                half4 color : COLOR;
                half fogFactor : TEXCOORD1;
            };

            Varyings vert(Attributes i)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(i.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                o.color = i.color;
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            static const float BayerTable[16] = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };

            float Bayer4(float2 pix)
            {
                uint x = ((uint)pix.x) & 3u;
                uint y = ((uint)pix.y) & 3u;
                return (BayerTable[y * 4u + x] + 0.5) / 16.0;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float b = Bayer4(i.positionCS.xy);
                float3 n = normalize(i.normalWS);
                Light l = GetMainLight();
                float ndl = saturate(dot(n, l.direction) * 0.5 + 0.5);
                float lv = max(_Steps - 1.0, 1.0);
                float q = saturate(floor(ndl * lv + lerp(0.5, b, _DitherStrength)) / lv);
                half shade = lerp(1.0 - _ShadeStrength, 1.0, q);
                half3 col = i.color.rgb * _Tint.rgb * shade;
                col = MixFog(col, i.fogFactor);
                return half4(col, 1);
            }
            ENDHLSL
        }
    }
}