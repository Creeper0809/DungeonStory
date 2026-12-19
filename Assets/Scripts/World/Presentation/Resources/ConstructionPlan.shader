Shader "DungeonStory/World/ConstructionPlan"
{
    Properties { _MainTex ("Batch texture", 2D) = "white" {} }
    SubShader
    {
        Tags { "Queue"="Transparent+1" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZWrite Off ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "LocalExploration.hlsl"

            struct Input { float4 position : POSITION; float4 edges : TEXCOORD1; };
            struct Output { float4 position : SV_POSITION; float3 world : TEXCOORD0; float4 edges : TEXCOORD1; };
            Output vert(Input input)
            {
                Output o;
                o.world = TransformObjectToWorld(input.position.xyz);
                o.position = TransformWorldToHClip(o.world);
                o.edges = input.edges;
                return o;
            }

            half4 frag(Output input) : SV_Target
            {
                float2 footprint = fwidth(input.edges.xy);
                DungeonKnowledgeClip(input.world);
                float2 size = input.edges.xy + input.edges.zw;
                float2 inset = min(input.edges.xy, input.edges.zw);
                float nearest = min(inset.x, inset.y);
                float span = min(size.x, size.y);
                float stroke = max(1.0, max(footprint.x, footprint.y));

                // A narrow wall or floor reservation still needs an open centre for construction progress.
                if (span <= 6.0)
                    return half4(0.57, 0.78, 0.82, nearest < 1.0 ? 0.78 : 0.0);

                float arm = min(9.0, span * 0.25);
                bool corner = max(inset.x, inset.y) < arm;
                if (corner && nearest < 2.0 * stroke) return half4(0.77, 0.97, 0.91, 0.96);
                if (nearest < stroke) return half4(0.54, 0.83, 0.83, 0.76);
                if (nearest < 2.0 * stroke) return half4(0.06, 0.15, 0.20, 0.50);

                // Quantise in plan space, then soften the stripes when several texels share one screen pixel.
                float2 p = floor(input.edges.xy);
                float phase = frac((p.x - p.y) / 16.0);
                float stripe = (1.0 - step(3.0 / 16.0, phase)) * (1.0 - smoothstep(1.0, 4.0, stroke));
                return lerp(half4(0.09, 0.26, 0.32, 0.32), half4(0.48, 0.84, 0.83, 0.30), stripe);
            }
            ENDHLSL
        }
    }
}
