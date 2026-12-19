Shader "DungeonStory/World/EmbeddedOre"
{
    Properties { _MainTex ("White", 2D) = "white" {} }
    SubShader
    {
        Tags { "Queue"="Transparent+5" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "LocalExploration.hlsl"
            float _DungeonAmbientTime;

            struct Input { float4 position : POSITION; half4 color : COLOR; };
            struct Output
            {
                float4 position : SV_POSITION;
                float2 cell : TEXCOORD0;
                half3 tint : COLOR;
            };
            Output vert(Input v)
            {
                Output o;
                float3 world = TransformObjectToWorld(v.position.xyz);
                o.position = TransformWorldToHClip(world);
                o.cell = mul(_DungeonWorldToCell, float4(world, 1)).xy;
                o.tint = v.color.rgb * v.color.rgb;
                return o;
            }
            float3 noise3(float2 p)
            {
                float3 h = frac(p.xyx * float3(.1031, .1030, .0973));
                h += dot(h, h.yzx + 33.33);
                return frac((h.xxy + h.yzz) * h.zyx);
            }
            half4 frag(Output v) : SV_Target
            {
                DungeonKnowledgeClipCell(v.cell);
                float2 owner;
                if (DungeonSurfaceOwner(v.cell, owner)) discard;
                // One continuous pixel lattice across adjacent ore cells. Staggered
                // facets carry a dark lower edge and a moving glint on their upper cut.
                float2 pixel = floor(v.cell * 32) + .5;
                float2 local = frac(pixel / 32);
                float2 band = float2(pixel.x - floor(pixel.y * .55), pixel.y);
                float2 pitch = float2(10, 8);
                float3 grain = noise3(floor(band / pitch));
                float2 p = (frac(band / pitch) - .5) * pitch - floor(grain.xy * 3 - .5);
                float size = 1.45 + grain.z * 2.15;
                float distance = max(max(abs(p.x) * .82, abs(p.y) * 1.18), (abs(p.x) + abs(p.y)) * .72) - size;
                float edge = min(min(local.x, 1 - local.x), min(local.y, 1 - local.y));
                float seam = abs(local.y - .52 - (local.x - .5) * .42);
                float density = smoothstep(.01, .12, edge) * (1 - smoothstep(.25, .63, seam));
                clip(density + grain.z * .55 - .55);
                half pulse = .5 + .5 * sin(_DungeonAmbientTime * 1.7 + grain.x * 16);
                half glint = smoothstep(.9, 1, pulse) * smoothstep(.52, .88, grain.z);
                half3 tint = v.tint;
                half halo = saturate(1 - max(0, distance) * .23) * density;
                if (distance > .8)
                    return half4(tint * .55, halo * (.31 + .13 * pulse));
                if (distance > 0)
                    return half4(tint * (.055 + .07 * pulse), .85);
                half face = saturate(.46 + p.y * .26 - p.x * .12);
                half3 mineral = tint * (.36 + face * .82 + pulse * .25);
                half ridge = step(.35, p.y - .2 * p.x) * step(-1.6, distance);
                mineral += ridge * (half3(.68,.6,.41) + glint * .78);
                return half4(mineral, .98);
            }
            ENDHLSL
        }
    }
}
