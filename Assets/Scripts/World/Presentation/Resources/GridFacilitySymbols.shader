Shader "DungeonStory/World/FacilitySymbols"
{
    Properties
    {
        [HideInInspector] _SymbolRowX ("Symbol X", Vector) = (1,0,0,0)
        [HideInInspector] _SymbolRowY ("Symbol Y", Vector) = (0,1,0,0)
        [HideInInspector] _SymbolRowZ ("Symbol Z", Vector) = (0,0,1,0)
    }
    SubShader
    {
        Tags { "Queue"="Geometry+20" "RenderType"="Opaque" "DisableBatching"="True" }
        Pass
        {
            Cull Off
            ZWrite On
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "LocalExploration.hlsl"
            #include "DungeonLighting.hlsl"
            struct Input { float4 vertex : POSITION; float4 color : COLOR; };
            struct Output { float4 vertex : SV_POSITION; float4 color : COLOR; float3 world : TEXCOORD0; };
            CBUFFER_START(UnityPerMaterial)
                float4 _SymbolRowX, _SymbolRowY, _SymbolRowZ;
            CBUFFER_END
            Output vert(Input v)
            {
                Output o;
                float3 local = float3(dot(_SymbolRowX, v.vertex), dot(_SymbolRowY, v.vertex), dot(_SymbolRowZ, v.vertex));
                o.vertex = TransformObjectToHClip(local);
                o.world = TransformObjectToWorld(local);
                o.color = v.color;
                return o;
            }
            float4 frag(Output v) : SV_Target { DungeonKnowledgeClip(v.world); return float4(DungeonLight(v.color.rgb, v.world), v.color.a); }
            ENDHLSL
        }
    }
}
