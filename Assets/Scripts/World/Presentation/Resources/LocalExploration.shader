Shader "DungeonStory/World/LocalExploration"
{
    Properties { _MainTex("Remembered art",2D)="white" {} _RememberedArt("Remembered clipping",Float)=0 }
    SubShader
    {
        Tags { "Queue"="Overlay+900" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZWrite Off ZTest Always Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "LocalExploration.hlsl"
            #include "DungeonLighting.hlsl"
            float _RememberedArt;
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            struct Input { float4 vertex:POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; };
            struct Output { float4 vertex:SV_POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; float3 world:TEXCOORD1; };
            Output vert(Input v) { Output o; o.world=TransformObjectToWorld(v.vertex.xyz); o.vertex=TransformObjectToHClip(v.vertex.xyz); o.color=v.color; o.uv=v.uv; return o; }
            half4 frag(Output v):SV_Target { if(_RememberedArt>.5)
                {
                    float2 cell=mul(_DungeonLocalWorldToCell,float4(v.world,1)).xy;
                    if(_DungeonLocalKnowledgeEnabled<.5 || any(cell<0) || any(cell>=_DungeonLocalKnowledgeSize.xy)) discard;
                    float state=LOAD_TEXTURE2D(_DungeonLocalKnowledge,(int2)floor(cell)).r;
                    clip(state-.25);clip(.7-state);
                }
                float2 p=mul(_DungeonLocalWorldToCell,float4(v.world,1)).xy;
                half3 incident;
                return half4(0,0,0,1-DungeonSurfaceVisibility(p,incident)); }
            ENDHLSL
        }
    }
}
