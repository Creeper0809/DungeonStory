Shader "Hidden/DungeonStory/World/RadianceCascades2D"
{
    Properties
    {
        _MainTex ("Source", 2D) = "black" {}
    }

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        struct Attributes
        {
            float4 positionOS : POSITION;
            float2 uv : TEXCOORD0;
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float2 uv : TEXCOORD0;
        };

        Varyings Vert(Attributes v)
        {
            Varyings o;
            o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
            o.uv = v.uv;
            return o;
        }

        TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
        TEXTURE2D(_RcSceneTex); SAMPLER(sampler_RcSceneTex);
        TEXTURE2D(_RcSdfTex); SAMPLER(sampler_RcSdfTex);
        TEXTURE2D(_RcUpperCascade); SAMPLER(sampler_RcUpperCascade);
        TEXTURE2D(_DungeonLightField);
        TEXTURE2D(_DungeonFluidDye); SAMPLER(sampler_DungeonFluidDye);

        float4 _DungeonLightSize;
        float4 _DungeonFluidBounds;
        float _DungeonFluidEnabled;
        float4 _RcBounds;     // x=minCellX, y=minCellY, z=spanCellsX, w=spanCellsY
        float4 _RcTexSize;    // x=width, y=height, z=1/width, w=1/height
        float4 _RcSkyColor;   // rgb=sky radiance, a=daylight
        float _RcEmitterCount;
        float4 _RcEmitterPosRad[64]; // xy=cellPos, z=radiusCells, w=isWallBound
        float4 _RcEmitterColor[64];  // rgb=linear hdr radiance, a=pulse
        float _JfaStep;
        float4 _RcCascadeParams; // x=cascadeIndex(0..3), y=side(2,4,8,16), z=tStartTexels, w=tEndTexels
        float4 _RcUpperParams;   // x=upperSide, y=upperProbesX, z=upperProbesY, w=upperTStartTexels (negative if no upper)
        ENDHLSL

        // Pass 0: Build 512x256 Scene Atlas (rgb = emissive radiance, a = occluder mask 0/1)
        Pass
        {
            Name "SceneAtlas"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragScene

            float4 FragScene(Varyings i) : SV_Target
            {
                float2 cellP = _RcBounds.xy + i.uv * _RcBounds.zw;
                int2 cell = (int2)floor(cellP);
                int2 gridSize = (int2)_DungeonLightSize.xy;

                float occluder = 0.0;
                float3 emissive = 0.0;
                bool inGrid = (cell.x >= 0 && cell.y >= 0 && cell.x < gridSize.x && cell.y < gridSize.y);

                if (inGrid)
                {
                    float4 lf = LOAD_TEXTURE2D(_DungeonLightField, cell);
                    if (lf.a < 0.5)
                    {
                        occluder = 1.0;
                    }
                    else
                    {
                        // Solid physical wall/door/floor/roof boundaries (0.18 cells thick -> ~3+ texels, zero ray grazing!)
                        uint edges = (uint)round(lf.b * 255.0);
                        float2 f = frac(cellP);
                        const float thick = 0.18;
                        if (((edges & 1u) != 0u) && f.x < thick) occluder = 1.0;
                        if (((edges & 2u) != 0u) && f.x > 1.0 - thick) occluder = 1.0;
                        if (((edges & 4u) != 0u) && f.y < thick) occluder = 1.0;
                        if (((edges & 8u) != 0u) && f.y > 1.0 - thick) occluder = 1.0;

                        // Exterior sky-exposed air acts as sky dome emitter (pours shafts into cave openings!)
                        if (occluder < 0.5 && lf.g < 0.18)
                        {
                            float skyMask = saturate((0.18 - lf.g) / 0.18);
                            emissive += _RcSkyColor.rgb * skyMask * 1.15;
                        }
                    }
                }
                else
                {
                    if (cellP.y < 0.0) occluder = 1.0;
                    else emissive += _RcSkyColor.rgb * 0.35;
                }

                // Accumulate live facility / dungeon core / torch / crystal / moving rune spell emitters
                int count = (int)_RcEmitterCount;
                for (int e = 0; e < count; e++)
                {
                    float4 pr = _RcEmitterPosRad[e];
                    float2 d = cellP - pr.xy;
                    float distSq = dot(d, d);
                    float r = max(0.16, pr.z);
                    if (distSq < r * r)
                    {
                        float t = 1.0 - sqrt(distSq) / r;
                        float falloff = smoothstep(0.0, 1.0, t);
                        emissive += _RcEmitterColor[e].rgb * falloff;
                        if (t > 0.45) occluder = 0.0;
                    }
                }

                // Participating-Media Coupling: Hot Navier-Stokes fluid fire emits dynamic GI light!
                if (_DungeonFluidEnabled > 0.5 && occluder < 0.5)
                {
                    float2 fUv = (cellP - _DungeonFluidBounds.xy) * _DungeonFluidBounds.zw;
                    if (fUv.x >= 0.0 && fUv.x <= 1.0 && fUv.y >= 0.0 && fUv.y <= 1.0)
                    {
                        float4 fd = SAMPLE_TEXTURE2D_LOD(_DungeonFluidDye, sampler_DungeonFluidDye, fUv, 0.0);
                        if (fd.b > 0.28)
                        {
                            float heat = saturate((fd.b - 0.28) * 1.25);
                            float blastFlash = saturate((fd.b - 1.10) * 0.95);
                            emissive += float3(1.85, 0.62, 0.12) * heat + float3(4.20, 2.15, 0.60) * blastFlash;
                        }
                    }
                }

                return float4(emissive, occluder);
            }
            ENDHLSL
        }

        // Pass 1: JFA Seed (seed BOTH occluders AND bright emitters so sphere-tracing never skips over small lamps!)
        Pass
        {
            Name "JfaSeed"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragSeed

            float4 FragSeed(Varyings i) : SV_Target
            {
                float4 sc = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                bool isSeed = (sc.a > 0.5) || (dot(sc.rgb, float3(1.0, 1.0, 1.0)) > 0.10);
                return isSeed ? float4(i.uv, 0.0, 1.0) : float4(-1.0, -1.0, 0.0, 0.0);
            }
            ENDHLSL
        }

        // Pass 2: Jump Flood Step (9-tap nearest-seed search in exact texel metric)
        Pass
        {
            Name "JfaStep"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragJfa

            float4 FragJfa(Varyings i) : SV_Target
            {
                float2 myPx = i.uv * _RcTexSize.xy;
                float2 bestUv = float2(-1.0, -1.0);
                float bestDistSq = 1e20;

                [unroll]
                for (int dy = -1; dy <= 1; dy++)
                {
                    [unroll]
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        float2 sampleUv = i.uv + float2(dx, dy) * _JfaStep * _RcTexSize.zw;
                        if (sampleUv.x < 0.0 || sampleUv.x > 1.0 || sampleUv.y < 0.0 || sampleUv.y > 1.0) continue;
                        float2 seedUv = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, sampleUv).xy;
                        if (seedUv.x < 0.0) continue;
                        float2 diff = seedUv * _RcTexSize.xy - myPx;
                        float d2 = dot(diff, diff);
                        if (d2 < bestDistSq)
                        {
                            bestDistSq = d2;
                            bestUv = seedUv;
                        }
                    }
                }
                return float4(bestUv, 0.0, bestUv.x >= 0.0 ? 1.0 : 0.0);
            }
            ENDHLSL
        }

        // Pass 3: Convert JFA nearest UV into Euclidean SDF in texels
        Pass
        {
            Name "BuildSdf"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragSdf

            float4 FragSdf(Varyings i) : SV_Target
            {
                float2 seedUv = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).xy;
                if (seedUv.x < 0.0) return float4(512.0, 0.0, 0.0, 1.0);
                float dist = length((seedUv - i.uv) * _RcTexSize.xy);
                return float4(dist, 0.0, 0.0, 1.0);
            }
            ENDHLSL
        }

        // Pass 4: True 2D Radiance Cascades with Bilinear Fix (Zero Light Leaking Across Thin Walls & Pillars!)
        Pass
        {
            Name "CascadeMerge"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragCascade

            float4 SampleUpperProbe(float2 probeCoord, float angleIdx, float upperSide, float2 upperGrid)
            {
                float2 clampedProbe = clamp(probeCoord, float2(0.0, 0.0), upperGrid - 1.0);
                float ax = fmod(angleIdx, upperSide);
                float ay = floor(angleIdx / upperSide);
                float2 texel = clampedProbe * upperSide + float2(ax, ay) + 0.5;
                return SAMPLE_TEXTURE2D_LOD(_RcUpperCascade, sampler_RcUpperCascade, texel * _RcTexSize.zw, 0.0);
            }

            // Raymarch exact segment [origin -> origin + dir * segLen] in texel space.
            // Returns float4(accumulatedRadiance.rgb, remainingVisibility).
            float4 MarchSegment(float2 startPx, float2 dir, float segLen, float baseT, int maxSteps)
            {
                float3 rad = 0.0;
                float vis = 1.0;
                float t = 0.0;

                [loop]
                for (int s = 0; s < maxSteps; s++)
                {
                    if (t >= segLen) break;
                    float2 samplePx = startPx + dir * t;
                    float2 suv = samplePx * _RcTexSize.zw;
                    if (suv.x < 0.0 || suv.x > 1.0 || suv.y < 0.0 || suv.y > 1.0)
                    {
                        break;
                    }

                    float4 sc = SAMPLE_TEXTURE2D_LOD(_RcSceneTex, sampler_RcSceneTex, suv, 0.0);
                    if (sc.a > 0.5)
                    {
                        // Hit solid wall/door/pillar: immediately block ray (zero bleed through wall!)
                        rad += sc.rgb * vis;
                        vis = 0.0;
                        break;
                    }

                    float sdf = SAMPLE_TEXTURE2D_LOD(_RcSdfTex, sampler_RcSdfTex, suv, 0.0).r;
                    float stepLen = clamp(sdf * 0.72, 0.80, 10.0);
                    stepLen = min(stepLen, max(0.50, segLen - t));

                    if (any(sc.rgb > 0.005))
                    {
                        float totalDist = baseT + t;
                        float atten = 1.0 / (1.0 + totalDist * 0.009 + totalDist * totalDist * 0.00005);
                        float contrib = min(1.0, stepLen * 0.48);
                        rad += sc.rgb * contrib * atten * vis;
                        float emitLum = dot(sc.rgb, float3(0.299, 0.587, 0.114));
                        if (emitLum > 0.35)
                        {
                            vis *= saturate(1.0 - contrib * 0.78);
                            if (vis < 0.02) { vis = 0.0; break; }
                        }
                    }

                    // Participating-Media Beer-Lambert attenuation through dense Navier-Stokes smoke clouds!
                    if (_DungeonFluidEnabled > 0.5)
                    {
                        float2 fUv = (_RcBounds.xy + suv * _RcBounds.zw - _DungeonFluidBounds.xy) * _DungeonFluidBounds.zw;
                        if (fUv.x >= 0.0 && fUv.x <= 1.0 && fUv.y >= 0.0 && fUv.y <= 1.0)
                        {
                            float4 fd = SAMPLE_TEXTURE2D_LOD(_DungeonFluidDye, sampler_DungeonFluidDye, fUv, 0.0);
                            float dens = fd.r + fd.g + fd.a * 0.45;
                            if (dens > 0.08) vis *= exp(-dens * stepLen * 0.018);
                        }
                    }

                    t += stepLen;
                }
                return float4(rad, vis);
            }

            float4 FragCascade(Varyings i) : SV_Target
            {
                float side = _RcCascadeParams.y;
                float tStart = _RcCascadeParams.z;
                float tEnd = _RcCascadeParams.w;
                float angleCount = side * side;

                float2 px = floor(i.uv * _RcTexSize.xy);
                float2 probeIdx = floor(px / side);
                float2 localAng = px - probeIdx * side;
                float angIdx = localAng.y * side + localAng.x;

                float2 probeCenter = (probeIdx + 0.5) * side;

                // Top-most cascade (no upper cascade): straight raymarch along [tStart, tEnd]
                if (_RcUpperParams.w < -0.5)
                {
                    float theta = (angIdx + 0.5) / angleCount * TWO_PI;
                    float2 dir = float2(cos(theta), sin(theta));
                    return MarchSegment(probeCenter + dir * tStart, dir, max(0.5, tEnd - tStart), tStart, 28);
                }

                // Official Radiance Cascades Bilinear Fix:
                // For each of the 4 bilinear upper probes P_u and each of the 4 child angular bins:
                // march the EXACT segment from this probe's interval start to P_u's upper interval start!
                // Any wall, closed door, or pillar between this probe and P_u immediately zeroes P_u's contribution ->
                // 100% LEAK-FREE RAZOR-SHARP SHADOWS!
                float upperSide = _RcUpperParams.x;
                float2 upperGrid = _RcUpperParams.yz;
                float upperTStart = _RcUpperParams.w;
                float upperAngleCount = upperSide * upperSide;

                float2 upperPos = (probeCenter / upperSide) - 0.5;
                float2 baseProbe = floor(upperPos);
                float2 fracW = saturate(upperPos - baseProbe);
                float bilinearW[4] = {
                    (1.0 - fracW.x) * (1.0 - fracW.y),
                    fracW.x * (1.0 - fracW.y),
                    (1.0 - fracW.x) * fracW.y,
                    fracW.x * fracW.y
                };
                float2 offsets[4] = {
                    float2(0.0, 0.0),
                    float2(1.0, 0.0),
                    float2(0.0, 1.0),
                    float2(1.0, 1.0)
                };

                // If probe starts strictly inside a solid occluder, do not gather light from behind walls
                float startOcc = SAMPLE_TEXTURE2D_LOD(_RcSceneTex, sampler_RcSceneTex, probeCenter * _RcTexSize.zw, 0.0).a;
                if (startOcc > 0.5)
                {
                    return float4(0.0, 0.0, 0.0, 0.0);
                }

                float baseUpperAng = angIdx * 4.0;
                float3 totalRad = 0.0;
                float totalVis = 0.0;

                [unroll]
                for (int k = 0; k < 4; k++)
                {
                    float ua = baseUpperAng + (float)k;
                    float theta = (ua + 0.5) / upperAngleCount * TWO_PI;
                    float2 dir = float2(cos(theta), sin(theta));
                    float2 segStart = probeCenter + dir * tStart;

                    float3 childRad = 0.0;
                    float childVis = 0.0;

                    [unroll]
                    for (int n = 0; n < 4; n++)
                    {
                        float w = bilinearW[n];
                        if (w < 0.001) continue;

                        float2 uProbe = clamp(baseProbe + offsets[n], float2(0.0, 0.0), upperGrid - 1.0);
                        float2 uCenter = (uProbe + 0.5) * upperSide;
                        float2 segEnd = uCenter + dir * upperTStart;
                        float2 delta = segEnd - segStart;
                        float segLen = length(delta);
                        float2 segDir = segLen > 0.01 ? (delta / segLen) : dir;

                        float4 hit = MarchSegment(segStart, segDir, max(0.5, segLen), tStart, 16);
                        float3 farRad = 0.0;
                        if (hit.a > 0.005)
                        {
                            farRad = SampleUpperProbe(uProbe, ua, upperSide, upperGrid).rgb;
                        }
                        childRad += (hit.rgb + farRad * hit.a) * w;
                        childVis += hit.a * w;
                    }

                    totalRad += childRad * 0.25;
                    totalVis += childVis * 0.25;
                }

                return float4(totalRad, totalVis);
            }
            ENDHLSL
        }

        // Pass 5: Resolve Cascade 0 (2x2 angles per probe -> 256x128 crisp GI irradiance map)
        Pass
        {
            Name "ResolveGi"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragResolve

            float4 FragResolve(Varyings i) : SV_Target
            {
                float2 probeGrid = _RcTexSize.xy * 0.5;
                float2 probeIdx = floor(i.uv * probeGrid);
                float2 basePx = probeIdx * 2.0;

                float3 sum = 0.0;
                [unroll]
                for (int y = 0; y < 2; y++)
                {
                    [unroll]
                    for (int x = 0; x < 2; x++)
                    {
                        float2 uv = (basePx + float2(x, y) + 0.5) * _RcTexSize.zw;
                        sum += SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv, 0.0).rgb;
                    }
                }
                float3 avg = sum * 0.25;
                avg = avg / (1.0 + avg * 0.24);
                return float4(avg, 1.0);
            }
            ENDHLSL
        }
    }
}
