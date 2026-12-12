Shader "DungeonStory/World/SelectedCharacterPath"
{
    SubShader
    {
        Tags { "Queue"="Overlay" "RenderType"="Transparent" }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest Always
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "LocalExploration.hlsl"
            struct Input { float4 position : POSITION; };
            struct Output { float4 position : SV_POSITION; float3 world : TEXCOORD0; };
            Output vert(Input v)
            {
                Output o;
                o.position = TransformObjectToHClip(v.position.xyz);
                o.world = TransformObjectToWorld(v.position.xyz);
                return o;
            }
            float4 frag(Output v) : SV_Target { DungeonKnowledgeClip(v.world); return float4(1,1,1,1); }
            ENDHLSL
        }
    }
}
