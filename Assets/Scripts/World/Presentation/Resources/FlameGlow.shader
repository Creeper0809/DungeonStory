Shader "DungeonStory/World/FlameGlow"
{
    Properties { _MainTex("Glow mask",2D)="white"{} }
    SubShader
    {
        Tags { "Queue"="Transparent+5" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZWrite Off ZTest LEqual Blend SrcAlpha One
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "LocalExploration.hlsl"
            TEXTURE2D(_MainTex);SAMPLER(sampler_MainTex);
            struct Input { float4 position:POSITION;float2 uv:TEXCOORD0;half4 color:COLOR; };
            struct Output { float4 position:SV_POSITION;float2 uv:TEXCOORD0;half4 color:COLOR;float3 world:TEXCOORD1; };
            Output vert(Input v){Output o;o.world=TransformObjectToWorld(v.position.xyz);o.position=TransformWorldToHClip(o.world);o.uv=v.uv;o.color=v.color;return o;}
            half4 frag(Output v):SV_Target
            {
                DungeonKnowledgeClip(v.world);
                return half4(v.color.rgb,v.color.a*SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,v.uv).a);
            }
            ENDHLSL
        }
    }
}
