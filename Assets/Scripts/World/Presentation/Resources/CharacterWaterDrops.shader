Shader "DungeonStory/World/CharacterWaterDrops"
{
    SubShader
    {
        Tags { "Queue"="Transparent+11" "RenderType"="Transparent" }
        Pass
        {
            Cull Off ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "LocalExploration.hlsl"
            #include "DungeonLighting.hlsl"
            struct Input { float4 vertex:POSITION; float4 color:COLOR; };
            struct Output { float4 vertex:SV_POSITION; float4 color:COLOR; float3 world:TEXCOORD0; };
            Output vert(Input v){Output o;o.vertex=TransformObjectToHClip(v.vertex.xyz);o.world=TransformObjectToWorld(v.vertex.xyz);o.color=v.color;return o;}
            float4 frag(Output v):SV_Target{ DungeonKnowledgeClip(v.world);float4 light;return float4(DungeonLight(v.color.rgb,v.world,light),v.color.a);}
            ENDHLSL
        }
    }
}
