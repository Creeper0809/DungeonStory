Shader "DungeonStory/World/DetailDecals"
{
    SubShader
    {
        Tags { "Queue"="Transparent+6" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "LocalExploration.hlsl"
            #include "DungeonLighting.hlsl"
            struct Input { float4 position:POSITION; half4 color:COLOR; };
            struct Output { float4 position:SV_POSITION; half4 color:COLOR; float3 world:TEXCOORD0; };
            Output vert(Input v) { Output o;o.position=TransformObjectToHClip(v.position.xyz);o.world=TransformObjectToWorld(v.position.xyz);o.color=v.color;return o; }
            half4 frag(Output v):SV_Target { DungeonKnowledgeClip(v.world); return half4(DungeonLight(v.color.rgb,v.world),v.color.a); }
            ENDHLSL
        }
    }
}
