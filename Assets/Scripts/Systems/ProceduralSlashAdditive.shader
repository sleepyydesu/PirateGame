Shader "PirateGame/Procedural Slash Additive"
{
    Properties
    {
        [HDR] _BaseColor ("Material Tint", Color) = (1,1,1,1)
        [HDR] _CoreColor ("Bright Core", Color) = (1,1,1,1)
        [HDR] _EdgeColor ("Outer Edge Tint", Color) = (1,1,1,1)
        _CoreWidth ("Core Width", Range(0.02,0.5)) = 0.16
        _EdgeSoftness ("Edge Softness", Range(0.01,0.5)) = 0.18
        _GlowStrength ("Glow Strength", Range(0,4)) = 1.5
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("Depth Test", Float) = 8
        [Toggle] _UseDepthFade ("Use Depth Fade", Float) = 0
        _DepthFadeDistance ("Depth Fade Distance", Range(0.001,2)) = 0.18
        _UVScrollSpeed ("UV Scroll Speed", Float) = 0
        _DetailStrength ("UV Detail Strength", Range(0,1)) = 0.12
        _SlashTex ("Slash VFX Texture (RGB)", 2D) = "white" {}
        _SlashTexStrength ("Texture Strength", Range(0,1)) = 0.85
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Source Blend", Float) = 5
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Destination Blend", Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Name "SlashAdditive"
            Tags { "LightMode"="UniversalForward" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite Off
            ZTest [_ZTest]
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor; float4 _CoreColor; float4 _EdgeColor;
                float _CoreWidth; float _EdgeSoftness; float _GlowStrength;
                float _UseDepthFade; float _DepthFadeDistance;
                float _UVScrollSpeed; float _DetailStrength;
                float _SlashTexStrength;
                float _SrcBlend; float _DstBlend;
            CBUFFER_END
            TEXTURE2D(_SlashTex); SAMPLER(sampler_SlashTex); float4 _SlashTex_ST;
            struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };
            struct Varyings { float4 positionHCS : SV_POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; float4 screenPos : TEXCOORD1; float eyeDepth : TEXCOORD2; };
            Varyings vert(Attributes input)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(input.positionOS);
                o.positionHCS = p.positionCS; o.screenPos = ComputeScreenPos(p.positionCS);
                o.eyeDepth = -TransformWorldToView(p.positionWS).z;
                o.uv = input.uv; o.color = input.color * _BaseColor;
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                float across = abs(i.uv.y - 0.5) * 2.0;
                float edgeFade = 1.0 - smoothstep(1.0 - _EdgeSoftness, 1.0, across);
                float core = 1.0 - smoothstep(_CoreWidth, _CoreWidth + 0.18, across);
                float2 uv = i.uv; uv.x += _Time.y * _UVScrollSpeed;
                float detail = 1.0 - _DetailStrength * (0.5 + 0.5 * sin(uv.x * 55.0 + sin(uv.y * 12.0)));
                // Slash VFX texture: luminance acts as a streak mask swept along the swing.
                float3 texRgb = SAMPLE_TEXTURE2D(_SlashTex, sampler_SlashTex, TRANSFORM_TEX(uv, _SlashTex)).rgb;
                float lum = dot(texRgb, float3(0.299, 0.587, 0.114));
                float streak = lerp(1.0, saturate(lum * 1.6), _SlashTexStrength);
                float depthFade = 1.0;
                if (_UseDepthFade > 0.5)
                {
                    float2 screenUV = i.screenPos.xy / max(i.screenPos.w, 0.0001);
                    float rawDepth = SampleSceneDepth(screenUV);
                    #if !UNITY_REVERSED_Z
                        rawDepth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, rawDepth);
                    #endif
                    float sceneDepth = LinearEyeDepth(rawDepth, _ZBufferParams);
                    depthFade = saturate(max(0.0, sceneDepth - i.eyeDepth) / max(_DepthFadeDistance, 0.001));
                }
                float3 edgeRgb = i.color.rgb * _EdgeColor.rgb;
                float3 coreRgb = _CoreColor.rgb * i.color.rgb;
                float3 rgb = lerp(edgeRgb, coreRgb, core) * _GlowStrength * streak;
                float alpha = i.color.a * edgeFade * detail * depthFade * lerp(0.72, 1.0, core) * lerp(1.0, streak, 0.5);
                return half4(rgb, alpha);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
