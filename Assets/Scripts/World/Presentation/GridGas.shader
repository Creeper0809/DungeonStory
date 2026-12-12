Shader "DungeonStory/World/GasOverlay"
{
    Properties
    {
        _CellOpacity ("Cell opacity", 2D) = "black" {}
        _GasTint ("Gas tint", Vector) = (1,1,1,1)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Cull Off
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Resources/LocalExploration.hlsl"
            TEXTURE2D(_CellOpacity); SAMPLER(sampler_CellOpacity);
            float4 _GasTint;
            struct Input { float4 vertex : POSITION; float2 uv : TEXCOORD0; };
            struct Output { float4 vertex : SV_POSITION; float2 uv : TEXCOORD0; float3 world:TEXCOORD1; };
            Output vert(Input input)
            {
                Output output;
                output.vertex = TransformObjectToHClip(input.vertex.xyz);
                output.world=TransformObjectToWorld(input.vertex.xyz);
                output.uv = input.uv;
                return output;
            }
            float4 frag(Output input) : SV_Target
            {
                DungeonKnowledgeClip(input.world);
                return float4(_GasTint.rgb, SAMPLE_TEXTURE2D(_CellOpacity,sampler_CellOpacity,input.uv).r);
            }
            ENDHLSL
        }
    }
}
