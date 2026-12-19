Shader "DungeonStory/World/WindowGlassSheen"
{
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "LocalExploration.hlsl"
            struct Input { float4 position : POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };
            struct Output { float4 position : SV_POSITION; float2 uv : TEXCOORD0; float3 world : TEXCOORD1; float4 color : COLOR; };
            Output vert(Input v)
            {
                Output o;
                o.position = TransformObjectToHClip(v.position.xyz);
                o.world = TransformObjectToWorld(v.position.xyz);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }
            half4 frag(Output v) : SV_Target
            {
                float2 cell = mul(_DungeonLocalWorldToCell, float4(v.world, 1)).xy;
                DungeonKnowledgeClipCell(cell);
                // Crisp subtle recessed inner-frame shadow along top & left of opening
                float topShadow = step(0.93, v.uv.y) * 0.22 + step(0.88, v.uv.y) * (1.0 - step(0.93, v.uv.y)) * 0.10;
                float leftShadow = step(v.uv.x, 0.04) * 0.14;
                float edgeDark = max(topShadow, leftShadow);

                // Clean 45-degree pixel-crisp glass specular reflections over live outdoor sky
                float d = v.uv.x + (1.0 - v.uv.y);
                float glintWide = step(0.46, d) * step(d, 0.56);
                float glintThin = step(0.60, d) * step(d, 0.635);
                float glint = max(glintWide * 0.17, glintThin * 0.24);

                half3 rgb = edgeDark > 0.01 ? half3(0.08, 0.11, 0.15) : half3(0.86, 0.94, 0.98);
                half alpha = edgeDark > 0.01 ? edgeDark : max(0.05, glint);
                return half4(rgb, alpha * v.color.a);
            }
            ENDHLSL
        }
    }
}
