Shader "DungeonStory/World/RuneSkillVfx"
{
    Properties
    {
        _MainTex ("Rune VFX Atlas", 2D) = "white" {}
        _HdrBoost ("Luminous Core Boost", Range(0, 1.5)) = 0.42
    }
    SubShader
    {
        Tags { "Queue"="Transparent+19" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "LocalExploration.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            float _HdrBoost;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                float3 worldPos : TEXCOORD1;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.worldPos = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.worldPos);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                DungeonKnowledgeClip(i.worldPos);

                // Negative UV.x encodes a crisp untextured pixel spark / lightning segment in the same draw call.
                if (i.uv.x < 0.0)
                {
                    half lum = dot(i.color.rgb, half3(0.299h, 0.587h, 0.114h));
                    half3 boosted = i.color.rgb * (1.0h + lum * (half)_HdrBoost);
                    return half4(boosted, i.color.a);
                }

                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                clip(tex.a - 0.04h);
                half3 rgb = tex.rgb * i.color.rgb;
                half lum = dot(rgb, half3(0.299h, 0.587h, 0.114h));
                // Lift bright fiery/electric cores slightly while keeping dark smoke & outlines crisp.
                half coreBoost = saturate((lum - 0.45h) * 1.8h) * (half)_HdrBoost;
                return half4(rgb * (1.0h + coreBoost), tex.a * i.color.a);
            }
            ENDHLSL
        }
    }
}
