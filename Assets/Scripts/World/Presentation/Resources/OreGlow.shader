Shader "DungeonStory/World/OreGlow"
{
    Properties { _MainTex ("Ore atlas", 2D) = "white" {} }
    SubShader
    {
        Tags { "Queue"="Transparent+5" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZWrite Off ZTest LEqual Blend One One
            ColorMask RGB
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "LocalExploration.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            float _DungeonAmbientTime;
            struct Input
            {
                float4 position : POSITION;
                float2 uv : TEXCOORD0;
                float4 localOwner : TEXCOORD1;
            };
            struct Output
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 local : TEXCOORD1;
                float2 owner : TEXCOORD2;
                float3 world : TEXCOORD3;
                float2 animation : TEXCOORD4;
            };
            Output vert(Input v)
            {
                Output o;
                o.world = TransformObjectToWorld(v.position.xyz);
                o.position = TransformWorldToHClip(o.world);
                o.uv = v.uv;
                o.local = v.localOwner.xy;
                o.owner = v.localOwner.zw;
                float phase = frac(dot(o.owner, float2(.754878, .56984)));
                float cycle = frac(_DungeonAmbientTime * .16 + phase);
                o.animation = float2(1 + .12 * sin(6.283185 * cycle), cycle * 7 - 1.6);
                return o;
            }
            half4 frag(Output v) : SV_Target
            {
                // A hidden deposit must not illuminate the visible side of a fog edge.
                DungeonKnowledgeClipCell(v.owner);
                DungeonKnowledgeClip(v.world);
                half falloff = saturate(1 - dot(v.local, v.local) * .25);
                half3 light = half3(.112, .054, .014) * falloff * falloff * falloff;
                // Only the inner rectangle belongs to this sprite in the atlas.
                if (all(abs(v.local) < 1))
                {
                    half4 ore = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, v.uv, 0);
                    half peak = max(ore.r, max(ore.g, ore.b));
                    half vein = smoothstep(.04, .36, peak - min(ore.r, min(ore.g, ore.b)));
                    half glint = saturate(1 - abs(dot(v.local, float2(1, .4)) - v.animation.y) * 6);
                    light += ore.a * (ore.rgb * (.72 + vein * 1.35)
                        + half3(1, .79, .42) * (vein * .22 + glint * saturate(peak * 3) * .85));
                }
                return half4(light * v.animation.x, 0);
            }
            ENDHLSL
        }
    }
}
