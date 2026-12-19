Shader "DungeonStory/World/WindowWallCutout"
{
    SubShader
    {
        Tags { "Queue"="Transparent-1" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            ColorMask 0
            Cull Off
            ZWrite Off
            ZTest Always
            Stencil
            {
                Ref 1
                Comp Always
                Pass Replace
            }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct Input { float4 position : POSITION; };
            struct Output { float4 position : SV_POSITION; };
            Output vert(Input v)
            {
                Output o;
                o.position = TransformObjectToHClip(v.position.xyz);
                return o;
            }
            half4 frag(Output v) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }
    }
}
