Shader "DungeonStory/World/FluidSmokeOverlay"
{
    SubShader
    {
        Tags { "Queue"="Transparent+14" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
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
            #include "DungeonGiAndStains.hlsl"

            TEXTURE2D(_DungeonFluidDye); SAMPLER(sampler_DungeonFluidDye);
            TEXTURE2D(_DungeonFluidFuel); SAMPLER(sampler_DungeonFluidFuel);
            TEXTURE2D(_DungeonFluidVel); SAMPLER(sampler_DungeonFluidVel);
            TEXTURE2D(_DungeonFluidObs); SAMPLER(sampler_DungeonFluidObs);
            float4 _DungeonFluidBounds;  // x=minCellX, y=minCellY, z=1/spanX, w=1/spanY
            float4 _DungeonFluidTexSize; // x=w, y=h, z=1/w, w=1/h
            float _DungeonFluidTime;
            float _DungeonFluidEnabled;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float2 uv : TEXCOORD1;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.worldPos = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                return o;
            }

            float SampleFluidDensity(float2 cellPos, out float4 outDye, out float outDust)
            {
                float2 uv = (cellPos - _DungeonFluidBounds.xy) * _DungeonFluidBounds.zw;
                if (uv.x <= 0.0 || uv.x >= 1.0 || uv.y <= 0.0 || uv.y >= 1.0)
                {
                    outDye = 0; outDust = 0;
                    return 0.0;
                }
                if (SAMPLE_TEXTURE2D_LOD(_DungeonFluidObs, sampler_DungeonFluidObs, uv, 0).r > 0.5)
                {
                    outDye = 0; outDust = 0;
                    return 0.0;
                }
                outDye = SAMPLE_TEXTURE2D_LOD(_DungeonFluidDye, sampler_DungeonFluidDye, uv, 0);
                outDust = SAMPLE_TEXTURE2D_LOD(_DungeonFluidFuel, sampler_DungeonFluidFuel, uv, 0).r;
                return outDye.r + outDye.g + outDye.a + outDye.b * 0.95 + outDust * 0.85;
            }

            // Coherent pixel-art dust grain evaluator: each 7x7 native pixel cell holds 1 moving grain
            // that glides continuously pixel-by-pixel along the real Navier-Stokes velocity field!
            float DustGrainLayer(float2 advectedSubPx, float seedShift)
            {
                const float tile = 5.0;
                float2 cellId = floor(advectedSubPx / tile);
                float2 local = floor(advectedSubPx) - cellId * tile;
                float h1 = frac(sin(dot(cellId + seedShift, float2(127.1, 311.7))) * 43758.5453);
                float h2 = frac(sin(dot(cellId + seedShift, float2(269.5, 183.3))) * 43758.5453);
                // Keep 55% of tiles populated so grains read as airy drifting powder, not noisy static
                if (h1 > 0.55) return 0.0;
                float2 grainPx = floor(float2(frac(h1 * 7.3), h2) * (tile - 1.0));
                float2 d = abs(local - grainPx);
                return (d.x < 0.5 && d.y < 0.5) ? (0.65 + 0.35 * h2) : 0.0;
            }

            half4 frag(Varyings i) : SV_Target
            {
                if (_DungeonFluidEnabled < 0.5) discard;
                DungeonFloorKnowledgeClip(i.worldPos);

                float2 cellP = mul(_DungeonWorldToCell, float4(i.worldPos, 1)).xy;
                // Chunky 20px/cell pixel-art grid matching DungeonStory's retro tile & prop pixel scale (no dithering!)
                const float pxPerCell = 20.0;
                const float cellPerPx = 1.0 / pxPerCell;
                float2 subPx = floor(cellP * pxPerCell);
                float2 qCell = (subPx + 0.5) * cellPerPx;
                float2 uv = (qCell - _DungeonFluidBounds.xy) * _DungeonFluidBounds.zw;
                if (uv.x <= 0.0 || uv.x >= 1.0 || uv.y <= 0.0 || uv.y >= 1.0) discard;

                float4 dye;
                float dust;
                float density = SampleFluidDensity(qCell, dye, dust);

                // Crisp puff cutoff + gentle flow-advected wisp breakup so thinning smoke tears into separate curling pixel puffs
                float fireAmt = saturate((dye.b - 0.30) * 1.15);
                float smokeAmt = dye.r + dye.g + dye.a;
                float dustOnly = saturate(dust / max(0.01, smokeAmt + dust + fireAmt));
                float cutThresh = lerp(0.42, 0.18, max(dustOnly, fireAmt));
                if (fireAmt < 0.05 && dustOnly < 0.50)
                {
                    float2 wVel = SAMPLE_TEXTURE2D_LOD(_DungeonFluidVel, sampler_DungeonFluidVel, uv, 0).xy;
                    float2 wp = qCell * 1.45 - clamp(wVel, -4.0, 4.0) * 0.12 - float2(0.0, _DungeonFluidTime * 0.55);
                    float wisp = sin(wp.x * 2.1 + cos(wp.y * 1.9)) * cos(wp.y * 2.3 - sin(wp.x * 1.7));
                    density += wisp * 0.14 * saturate(1.1 - density * 0.75);
                }
                if (density < cutThresh) discard;

                // 1-pixel silhouette neighbor test at native 32px/cell -> crisp hand-drawn pixel-art INK OUTLINE matching characters & props!
                float4 dTmp; float fTmp;
                float nL = SampleFluidDensity(qCell - float2(cellPerPx, 0), dTmp, fTmp);
                float nR = SampleFluidDensity(qCell + float2(cellPerPx, 0), dTmp, fTmp);
                float nB = SampleFluidDensity(qCell - float2(0, cellPerPx), dTmp, fTmp);
                float nT = SampleFluidDensity(qCell + float2(0, cellPerPx), dTmp, fTmp);
                bool isOutline = (nL < cutThresh) || (nR < cutThresh) || (nB < cutThresh) || (nT < cutThresh);

                // Sculpted 2.5D cloud normal from fluid density gradient (for 3-tone directional pixel-art puff shading!)
                float2 tx = _DungeonFluidTexSize.zw * 1.6;
                float gL = dot(SAMPLE_TEXTURE2D_LOD(_DungeonFluidDye, sampler_DungeonFluidDye, uv - float2(tx.x, 0), 0), float4(1,1,0.9,1))
                         + SAMPLE_TEXTURE2D_LOD(_DungeonFluidFuel, sampler_DungeonFluidFuel, uv - float2(tx.x, 0), 0).r;
                float gR = dot(SAMPLE_TEXTURE2D_LOD(_DungeonFluidDye, sampler_DungeonFluidDye, uv + float2(tx.x, 0), 0), float4(1,1,0.9,1))
                         + SAMPLE_TEXTURE2D_LOD(_DungeonFluidFuel, sampler_DungeonFluidFuel, uv + float2(tx.x, 0), 0).r;
                float gB = dot(SAMPLE_TEXTURE2D_LOD(_DungeonFluidDye, sampler_DungeonFluidDye, uv - float2(0, tx.y), 0), float4(1,1,0.9,1))
                         + SAMPLE_TEXTURE2D_LOD(_DungeonFluidFuel, sampler_DungeonFluidFuel, uv - float2(0, tx.y), 0).r;
                float gT = dot(SAMPLE_TEXTURE2D_LOD(_DungeonFluidDye, sampler_DungeonFluidDye, uv + float2(0, tx.y), 0), float4(1,1,0.9,1))
                         + SAMPLE_TEXTURE2D_LOD(_DungeonFluidFuel, sampler_DungeonFluidFuel, uv + float2(0, tx.y), 0).r;
                float2 grad = float2(gL - gR, gB - gT);
                float gradLen = length(grad);
                float2 puffNrm = gradLen > 1e-4 ? (grad / gradLen) : float2(0.0, 1.0);
                // Top-lit puff directional factor: >0 on top crest of smoke billows, <0 on shadowed underside!
                float topLit = dot(puffNrm, normalize(float2(-0.22, 0.97))) * saturate(gradLen * 3.2);

                // Fix floor-recess GI cutoff: if pixel sits inside the walkable floor-top lip below logical cellY,
                // sample GI from the open air directly above so there is ZERO dark horizontal seam along the floor!
                float2 giCell = qCell;
                int2 cIdx = (int2)floor(qCell);
                if (cIdx.x >= 0 && cIdx.y >= 0 && cIdx.x < (int)_DungeonLightSize.x && cIdx.y < (int)_DungeonLightSize.y)
                {
                    if (LOAD_TEXTURE2D(_DungeonLightField, cIdx).a < 0.5)
                        giCell.y = floor(qCell.y) + 1.06;
                }
                float3 gi = DungeonLoadGiBilinear(giCell);

                float3 outCol;
                float outAlpha;

                // 1) BLAZING FIRE / DUST DEFLAGRATION FLAME (Hand-drawn 32px/cell 4-tone cel fire + crisp dark-crimson 1px ink outline!)
                if (dye.b > 0.30)
                {
                    float h = saturate((dye.b - 0.30) * 0.58 - dye.r * 0.14 + saturate(gradLen * 1.4) * 0.14);
                    if (isOutline)
                    {
                        // Crisp 1px hand-drawn burnt-crimson ink outline matching character & prop outlines!
                        outCol = float3(0.20, 0.035, 0.025);
                        outAlpha = 0.92;
                    }
                    else
                    {
                        outCol = h > 0.68 ? float3(1.24, 0.96, 0.48)  // Crisp cream-gold incandescent core
                               : h > 0.42 ? float3(1.00, 0.44, 0.09)  // Crisp blazing orange flame body
                               : h > 0.18 ? float3(0.68, 0.16, 0.04)  // Crisp deep vermilion outer tongue
                               : float3(0.32, 0.07, 0.035);           // Dark ember rim
                        outAlpha = h > 0.42 ? 0.94 : 0.86;
                    }
                }
                // 2) SUSPENDED COMBUSTIBLE DUST (Airy 3-tone ochre haze + Navier-Stokes flow-advected moving pixel grains!)
                else if (dustOnly > 0.52)
                {
                    float3 dustHi  = float3(0.44, 0.35, 0.21);
                    float3 dustMid = float3(0.30, 0.23, 0.14);
                    float3 dustShd = float3(0.18, 0.14, 0.085);
                    float3 dustTone = topLit > 0.16 ? dustHi : (topLit < -0.18 ? dustShd : dustMid);
                    outCol = dustTone * (0.65 + gi * 1.35);
                    // Delicate translucent powder mist so moving grains & characters pop cleanly
                    outAlpha = density > 0.56 ? 0.34 : 0.19;

                    // Dual-phase flow-map advection using LIVE GPU Navier-Stokes velocity (_DungeonFluidVel) + gentle gravity settling!
                    // Every single 32px dust grain physically glides & swirls in the actual fluid eddies!
                    float2 vel = SAMPLE_TEXTURE2D_LOD(_DungeonFluidVel, sampler_DungeonFluidVel, uv, 0).xy;
                    float velLen = length(vel);
                    if (velLen > 6.5) vel *= (6.5 / velLen);
                    float2 driftCells = vel * 0.55 + float2(0.0, -0.35);

                    const float cycle = 1.5;
                    float ph0 = frac(_DungeonFluidTime / cycle);
                    float ph1 = frac(_DungeonFluidTime / cycle + 0.5);
                    float w0 = 1.0 - abs(2.0 * ph0 - 1.0); // smooth triangle fade 0->1->0 at cycle seam
                    float w1 = 1.0 - w0;

                    float2 advPx0 = (qCell - driftCells * ph0) * pxPerCell;
                    float2 advPx1 = (qCell - driftCells * ph1) * pxPerCell;
                    float g0 = DustGrainLayer(advPx0, 0.0) * w0;
                    float g1 = DustGrainLayer(advPx1, 37.3) * w1;
                    float grain = max(g0, g1);

                    if (grain > 0.18 && density > 0.20)
                    {
                        outCol = float3(0.76, 0.62, 0.36) * (0.72 + gi * 1.25);
                        outAlpha = max(outAlpha, saturate(0.42 + grain * 0.45));
                    }
                }
                // 3) VOLUMETRIC PIXEL-ART SMOKE / GAS / FROST PUFFS (3-tone directional cel shading + crisp 1px dark ink outline!)
                else
                {
                    float totalMix = max(0.001, dye.r + dye.g + dye.a);
                    // Rich dark-fantasy 3-tone palettes (highlight crest / midtone / cool dark shadow underside)
                    float3 hiPal  = (float3(0.16, 0.17, 0.21) * dye.r + float3(0.12, 0.26, 0.09) * dye.g + float3(0.24, 0.40, 0.52) * dye.a) / totalMix;
                    float3 midPal = (float3(0.085, 0.092, 0.118) * dye.r + float3(0.06, 0.14, 0.05) * dye.g + float3(0.12, 0.22, 0.31) * dye.a) / totalMix;
                    float3 shdPal = (float3(0.036, 0.038, 0.054) * dye.r + float3(0.025, 0.065, 0.028) * dye.g + float3(0.055, 0.10, 0.16) * dye.a) / totalMix;
                    float3 inkPal = (float3(0.018, 0.020, 0.030) * dye.r + float3(0.014, 0.036, 0.016) * dye.g + float3(0.028, 0.055, 0.090) * dye.a) / totalMix;

                    // Quantize local GI into 4 clean pixel-art light steps so lantern & core halos form crisp cel-shaded rings on smoke puffs!
                    float giLum = dot(gi, float3(0.299, 0.587, 0.114));
                    float qGiLum = floor(saturate(giLum * 1.15) * 4.5) / 4.5;
                    float3 qGi = giLum > 0.004 ? gi * (qGiLum / giLum) : 0.0;

                    if (isOutline)
                    {
                        // Delicate translucent 1px ink contour so wisps read as light pixel-art gas
                        outCol = inkPal + qGi * 0.08;
                        outAlpha = density > 0.72 ? 0.38 : 0.24;
                    }
                    else
                    {
                        // Airy 3-tone sculpted cel smoke wisps (keeps walls, traps & characters clearly readable!)
                        float3 puffCol = (topLit > 0.18 || qGiLum > 0.45) ? hiPal
                                       : (topLit < -0.16) ? shdPal
                                       : midPal;
                        outCol = puffCol * 0.92 + (puffCol * 1.45 + float3(0.045, 0.048, 0.060)) * qGi * (0.85 + 0.45 * saturate(topLit + 0.4));
                        outAlpha = density > 0.88 ? 0.42 : density > 0.62 ? 0.30 : 0.18;
                    }
                }

                // Softly fade near fluid window edges
                float2 wEdge = smoothstep(0.0, 0.04, uv) * smoothstep(0.0, 0.04, 1.0 - uv);
                outAlpha *= wEdge.x * wEdge.y;
                return half4((half3)outCol, (half)outAlpha);
            }
            ENDHLSL
        }
    }
}
