Shader "DungeonStory/World/UndergroundScenery"
{
    Properties { _MainTex("Native detail",2D)="white" {} }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZWrite Off Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "LocalExploration.hlsl"
            #include "DungeonLighting.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            struct Input { float4 vertex:POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; float3 lightWorld:TEXCOORD1; };
            struct Output { float4 vertex:SV_POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; float3 world:TEXCOORD1; float3 lightWorld:TEXCOORD2; };
            Output vert(Input v) { Output o; o.world=TransformObjectToWorld(v.vertex.xyz); o.vertex=TransformObjectToHClip(v.vertex.xyz); o.color=v.color; o.uv=v.uv; o.lightWorld=v.lightWorld; return o; }
            half4 frag(Output v):SV_Target
            {
                DungeonKnowledgeClip(v.world);
                half4 color=SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,v.uv)*v.color;
                color.rgb=DungeonLight(color.rgb,v.lightWorld);
                return color;
            }
            ENDHLSL
        }
    }
}
