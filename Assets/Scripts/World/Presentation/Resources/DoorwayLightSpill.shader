Shader "DungeonStory/World/DoorwayLightSpill"
{
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Cull Off ZWrite Off
            Blend SrcAlpha One
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "LocalExploration.hlsl"
            float _Night;
            struct Input { float4 vertex : POSITION; float4 color : COLOR; };
            struct Output { float4 vertex : SV_POSITION; float4 color : COLOR; float3 world:TEXCOORD0; };
            Output vert(Input v) { Output o; o.world=TransformObjectToWorld(v.vertex.xyz); o.vertex = TransformObjectToHClip(v.vertex.xyz); o.color = v.color; return o; }
            float4 frag(Output v) : SV_Target { DungeonKnowledgeClip(v.world); return float4(v.color.rgb, v.color.a * _Night * _DungeonLightEnabled); }
            ENDHLSL
        }
    }
}
