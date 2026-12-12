Shader "DungeonStory/World/PixelParticles"
{
    Properties { _MainTex("Pixel mask",2D)="white"{} _PixelSize("World pixel",Float)=.015625 _Emission("Self lit",Float)=0 }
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
            TEXTURE2D(_MainTex);SAMPLER(sampler_MainTex);float _PixelSize,_Emission;
            struct Input { float4 position:POSITION;float2 uv:TEXCOORD0;half4 color:COLOR; };
            struct Output { float4 position:SV_POSITION;float2 uv:TEXCOORD0;half4 color:COLOR;float3 world:TEXCOORD1; };
            Output vert(Input v){Output o;o.world=TransformObjectToWorld(v.position.xyz);o.world.xy=round(o.world.xy/_PixelSize)*_PixelSize;o.position=TransformWorldToHClip(o.world);o.uv=v.uv;o.color=v.color;return o;}
            half4 frag(Output v):SV_Target{ DungeonKnowledgeClip(v.world);half a=SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,v.uv).a;return half4(lerp(DungeonLight(v.color.rgb,v.world),v.color.rgb,_Emission),v.color.a*a);}
            ENDHLSL
        }
    }
}
