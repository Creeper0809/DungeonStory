Shader "DungeonStory/World/UnderwaterScenery"
{
    Properties
    {
        _MainTex ("Aquatic Atlas", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZWrite Off ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "LocalExploration.hlsl"
            #include "DungeonLighting.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            float4 _MainTex_TexelSize;
            float _DungeonAmbientTime;

            CBUFFER_START(UnityPerMaterial)
            float4x4 _AquaticCellToWorld;
            float _AquaticPixelsPerCell;
            CBUFFER_END

            struct Input
            {
                float4 vertex : POSITION;
                float4 uv0    : TEXCOORD0; // xy = atlas UV, zw = local sprite UV [0..1]
                float4 uv1    : TEXCOORD1; // x = uMin, y = uMax, z = signed swayPixels (sign=flip), w = phaseSeed
                float4 uv2    : TEXCOORD2; // x = glowStrength, y = bobMode (1=surface floater), z = submergeTint, w = waterSurfaceCellY
            };

            struct Output
            {
                float4 vertex   : SV_POSITION;
                float4 uv0      : TEXCOORD0;
                float4 uv1      : TEXCOORD1;
                float4 uv2      : TEXCOORD2;
                float3 worldPos : TEXCOORD3;
            };

            Output vert(Input v)
            {
                Output o;
                float3 world = TransformObjectToWorld(v.vertex.xyz);
                // Floating surface lily pads gently bob +-1 crisp source pixel on the water surface
                if (v.uv2.y > 0.5)
                {
                    float px = max(_AquaticPixelsPerCell, 1.0);
                    float bobPx = round(sin(_DungeonAmbientTime * 1.85 + v.uv1.w * 23.0) * 0.85);
                    world += mul((float3x3)_AquaticCellToWorld, float3(0.0, bobPx / px, 0.0));
                }
                o.vertex = TransformWorldToHClip(world);
                o.uv0 = v.uv0;
                o.uv1 = v.uv1;
                o.uv2 = v.uv2;
                o.worldPos = world;
                return o;
            }

            half4 frag(Output v) : SV_Target
            {
                DungeonKnowledgeClip(v.worldPos);

                float2 uv = v.uv0.xy;
                float localV = v.uv0.w; // 0 at seabed root -> 1 at top tip
                float uMin = v.uv1.x;
                float uMax = v.uv1.y;
                float signedSway = v.uv1.z;
                float swayPx = abs(signedSway);
                float flipSign = signedSway < 0.0 ? -1.0 : 1.0;
                float phase = v.uv1.w;

                // Never allow submerged seabed kelp/props to poke above the actual water surface line!
                if (v.uv2.y < 0.5)
                {
                    float cellY = mul(_DungeonWorldToCell, float4(v.worldPos, 1.0)).y;
                    if (cellY > v.uv2.w) discard;
                }

                // Crisp whole-pixel underwater sway (root stays 100% locked at localV=0!)
                if (swayPx > 0.01 && v.uv2.y < 0.5)
                {
                    float bend = localV * localV;
                    float wave = sin(_DungeonAmbientTime * 2.15 + phase * 19.0 + localV * 3.4);
                    float shiftPx = round(wave * swayPx * bend);
                    float uShift = shiftPx * _MainTex_TexelSize.x * flipSign;
                    float pad = 0.5 * _MainTex_TexelSize.x;
                    float candidateU = uv.x + uShift;
                    if (candidateU < uMin + pad || candidateU > uMax - pad) discard;
                    uv.x = candidateU;
                }

                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv);
                if (tex.a < 0.5h) discard;

                half3 lit = DungeonLight(tex.rgb, v.worldPos);

                // Crisp natural underwater teal integration (#567d95 / #2c3d6a base32 tint) so submerged flora
                // reads clearly through the pond water while feeling genuinely underwater!
                half subTint = (half)v.uv2.z;
                if (subTint > 0.01h)
                {
                    half3 waterBias = half3(0.093h, 0.205h, 0.301h); // #567d95 linear
                    lit = lerp(lit, lit * half3(0.72h, 0.90h, 1.04h) + waterBias * 0.22h, subTint);
                }

                // Soft bioluminescent self-glow for underground cave kelp & submerged crystals
                half glow = (half)v.uv2.x;
                if (glow > 0.01h)
                {
                    float pulse = 0.85 + 0.15 * sin(_DungeonAmbientTime * 2.6 + phase * 31.0);
                    // Only glow bright blue/purple/white tips (keep dark stones & outlines shaded)
                    half lum = dot(tex.rgb, half3(0.2126h, 0.7152h, 0.0722h));
                    half tipMask = saturate((lum - 0.18h) * 2.4h);
                    lit = max(lit, tex.rgb * (half)(glow * pulse) * tipMask);
                }

                return half4(lit, tex.a);
            }
            ENDHLSL
        }
    }
}
