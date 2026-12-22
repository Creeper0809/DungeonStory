Shader "Hidden/DungeonStory/World/NavierStokesFluid2D"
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
        TEXTURE2D(_FluidVelTex); SAMPLER(sampler_FluidVelTex);
        TEXTURE2D(_FluidDyeTex); SAMPLER(sampler_FluidDyeTex);
        TEXTURE2D(_FluidObsTex); SAMPLER(sampler_FluidObsTex);
        TEXTURE2D(_FluidCurlTex); SAMPLER(sampler_FluidCurlTex);
        TEXTURE2D(_FluidDivTex); SAMPLER(sampler_FluidDivTex);
        TEXTURE2D(_FluidPresTex); SAMPLER(sampler_FluidPresTex);
        TEXTURE2D(_FluidFuelTex); SAMPLER(sampler_FluidFuelTex);
        TEXTURE2D(_DungeonLightField);

        float4 _DungeonLightSize;
        float4 _FluidBounds;    // x=minCellX, y=minCellY, z=spanCellsX, w=spanCellsY
        float4 _FluidTexSize;   // x=width, y=height, z=1/width, w=1/height
        float4 _FluidParams;    // x=dt, y=vorticityStrength, z=buoyancyStrength, w=dissipation
        float4 _FluidShiftUv;   // xy=worldShiftInUv when camera pans
        float _FluidFloorInset; // vertical cells below logical cellY where the wooden/stone floor top face actually sits!
        float _FluidSplatCount;
        float4 _FluidSplatPosRad[24];  // xy=cellPos, z=radiusCells, w=swirlStrength
        float4 _FluidSplatForce[24];   // xy=velImpulse(cells/s), z=heatBoost, w=isRadialBlast
        float4 _FluidSplatDye[24];     // r=smoke, g=toxic, b=heat, a=frostMist
        float _FluidSplatFuel[24];     // combustible suspended dust amount (sawdust/flour/coal/powder)

        float SampleObs(float2 uv)
        {
            if (uv.x < 0.0 || uv.x > 1.0 || uv.y < 0.0 || uv.y > 1.0) return 1.0;
            return SAMPLE_TEXTURE2D_LOD(_FluidObsTex, sampler_FluidObsTex, uv, 0.0).r;
        }

        // Prevent splat kernels from tunneling through solid ceilings, floors, walls, or closed doors
        bool IsSplatOccluded(float2 splatCell, float2 dstUv)
        {
            float2 srcUv = (splatCell - _FluidBounds.xy) / _FluidBounds.zw;
            if (SampleObs(lerp(srcUv, dstUv, 0.28)) > 0.5) return true;
            if (SampleObs(lerp(srcUv, dstUv, 0.55)) > 0.5) return true;
            if (SampleObs(lerp(srcUv, dstUv, 0.80)) > 0.5) return true;
            return false;
        }
        ENDHLSL

        // Pass 0: Build exact solid-wall / closed-door / pillar obstacle mask from _DungeonLightField
        Pass
        {
            Name "BuildObstacles"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragObs

            float4 FragObs(Varyings i) : SV_Target
            {
                float2 cellP = _FluidBounds.xy + i.uv * _FluidBounds.zw;
                int2 cell = (int2)floor(cellP);
                int2 gridSize = (int2)_DungeonLightSize.xy;

                if (cell.x < 0 || cell.y < 0 || cell.x >= gridSize.x || cell.y >= gridSize.y)
                    return cellP.y < 0.0 ? float4(1, 0, 0, 1) : float4(0, 0, 0, 1);

                float4 lf = LOAD_TEXTURE2D(_DungeonLightField, cell);
                float2 f = frac(cellP);
                const float wallThick = 0.16;

                // Visual wooden/stone floor top faces sit _FluidFloorInset cells BELOW the logical cellY boundary!
                // Extend the room's fluid volume down into that floor-top recess strip (while keeping vertical walls/closed doors airtight!).
                if (lf.a < 0.5)
                {
                    if (_FluidFloorInset > 0.001 && f.y >= 1.0 - _FluidFloorInset && cell.y + 1 < gridSize.y)
                    {
                        float4 lfAbove = LOAD_TEXTURE2D(_DungeonLightField, cell + int2(0, 1));
                        if (lfAbove.a >= 0.5)
                        {
                            uint edgesAbove = (uint)round(lfAbove.b * 255.0);
                            float occA = 0.0;
                            if (((edgesAbove & 1u) != 0u) && f.x < wallThick) occA = 1.0;
                            if (((edgesAbove & 2u) != 0u) && f.x > 1.0 - wallThick) occA = 1.0;
                            return float4(occA, 0, 0, 1);
                        }
                    }
                    return float4(1, 0, 0, 1);
                }

                // Open interior/exterior cell: vertical walls & closed doors seal at wallThick;
                // horizontal floor slabs between stacked rooms seal BELOW the floor-top recess (not above the floor!).
                uint edges = (uint)round(lf.b * 255.0);
                float occ = 0.0;
                if (((edges & 1u) != 0u) && f.x < wallThick) occ = 1.0;
                if (((edges & 2u) != 0u) && f.x > 1.0 - wallThick) occ = 1.0;
                if ((edges & 8u) != 0u)
                {
                    bool openAbove = (cell.y + 1 < gridSize.y) && (LOAD_TEXTURE2D(_DungeonLightField, cell + int2(0, 1)).a >= 0.5);
                    if (openAbove && _FluidFloorInset > 0.001)
                    {
                        // Floor slab separating two stacked open rooms sits at [1 - inset - 0.16, 1 - inset]
                        float slabTop = 1.0 - _FluidFloorInset;
                        if (f.y <= slabTop && f.y >= slabTop - 0.16) occ = 1.0;
                    }
                    else if (f.y > 0.96)
                    {
                        occ = 1.0;
                    }
                }
                return float4(occ, 0, 0, 1);
            }
            ENDHLSL
        }

        // Pass 1: Splat velocity impulses (buoyant plumes, flying projectile wake vortices, radial blasts)
        Pass
        {
            Name "SplatVelocity"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragSplatVel

            float4 FragSplatVel(Varyings i) : SV_Target
            {
                if (SampleObs(i.uv) > 0.5) return float4(0, 0, 0, 1);

                // Shift previous velocity by camera pan delta so fluid stays anchored in world space!
                float2 prevUv = i.uv + _FluidShiftUv.xy;
                float2 vel = (prevUv.x >= 0.0 && prevUv.x <= 1.0 && prevUv.y >= 0.0 && prevUv.y <= 1.0)
                    ? SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, prevUv, 0.0).xy
                    : 0.0;

                float2 cellP = _FluidBounds.xy + i.uv * _FluidBounds.zw;
                int count = (int)_FluidSplatCount;

                for (int s = 0; s < count; s++)
                {
                    float4 pr = _FluidSplatPosRad[s];
                    float4 fc = _FluidSplatForce[s];
                    float2 d = cellP - pr.xy;
                    float r = max(0.22, pr.z);
                    float distSq = dot(d, d);
                    if (distSq > r * r * 3.0) continue;
                    if (IsSplatOccluded(pr.xy, i.uv)) continue;

                    float w = exp(-distSq / (r * r));
                    // Directional jet or moving wake impulse
                    vel += fc.xy * w;

                    // Radial explosion blast shockwave impulse
                    if (fc.w > 0.01 && distSq > 1e-4)
                    {
                        float2 nDir = d * rsqrt(distSq);
                        vel += nDir * (fc.w * w);
                    }

                    // Swirling vortex torque (for Karman wakes & roaring furnace draft)
                    if (abs(pr.w) > 0.01)
                    {
                        float2 tang = float2(-d.y, d.x);
                        vel += tang * (pr.w * w);
                    }
                }

                // Clamp extreme speeds for rock-solid unconditional numerical stability
                float spd = length(vel);
                if (spd > 28.0) vel *= (28.0 / spd);
                return float4(vel, 0, 1);
            }
            ENDHLSL
        }

        // Pass 2: Splat dye (R=smoke, G=toxic gas, B=heat/fire, A=frost mist)
        Pass
        {
            Name "SplatDye"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragSplatDye

            float4 FragSplatDye(Varyings i) : SV_Target
            {
                if (SampleObs(i.uv) > 0.5) return float4(0, 0, 0, 0);

                float2 prevUv = i.uv + _FluidShiftUv.xy;
                float4 dye = (prevUv.x >= 0.0 && prevUv.x <= 1.0 && prevUv.y >= 0.0 && prevUv.y <= 1.0)
                    ? SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, prevUv, 0.0)
                    : 0.0;

                float2 cellP = _FluidBounds.xy + i.uv * _FluidBounds.zw;
                int count = (int)_FluidSplatCount;

                for (int s = 0; s < count; s++)
                {
                    float4 pr = _FluidSplatPosRad[s];
                    float4 dy = _FluidSplatDye[s];
                    if (dy.r + dy.g + dy.b + dy.a < 0.001) continue;
                    float2 d = cellP - pr.xy;
                    float r = max(0.20, pr.z);
                    float distSq = dot(d, d);
                    if (distSq > r * r * 2.8) continue;
                    if (IsSplatOccluded(pr.xy, i.uv)) continue;

                    float ang = atan2(d.y, d.x);
                    float lobe = 0.76 + 0.20 * sin(ang * 3.0 + pr.x * 2.1 + pr.y * 1.7) + 0.14 * cos(ang * 5.0 - pr.y * 3.1 + pr.x * 1.3);
                    float effR = max(0.18, r * lobe);
                    float w = exp(-distSq / (effR * effR));
                    dye = min(float4(2.2, 2.2, 2.2, 2.2), dye + dy * w);
                }

                return dye;
            }
            ENDHLSL
        }

        // Pass 3: Compute scalar vorticity (curl of velocity field)
        Pass
        {
            Name "Curl"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragCurl

            float4 FragCurl(Varyings i) : SV_Target
            {
                if (SampleObs(i.uv) > 0.5) return 0;
                float2 tx = _FluidTexSize.zw;
                float2 vL = SampleObs(i.uv - float2(tx.x, 0)) > 0.5 ? 0 : SAMPLE_TEXTURE2D_LOD(_FluidVelTex, sampler_FluidVelTex, i.uv - float2(tx.x, 0), 0).xy;
                float2 vR = SampleObs(i.uv + float2(tx.x, 0)) > 0.5 ? 0 : SAMPLE_TEXTURE2D_LOD(_FluidVelTex, sampler_FluidVelTex, i.uv + float2(tx.x, 0), 0).xy;
                float2 vB = SampleObs(i.uv - float2(0, tx.y)) > 0.5 ? 0 : SAMPLE_TEXTURE2D_LOD(_FluidVelTex, sampler_FluidVelTex, i.uv - float2(0, tx.y), 0).xy;
                float2 vT = SampleObs(i.uv + float2(0, tx.y)) > 0.5 ? 0 : SAMPLE_TEXTURE2D_LOD(_FluidVelTex, sampler_FluidVelTex, i.uv + float2(0, tx.y), 0).xy;

                float curl = 0.5 * ((vR.y - vL.y) - (vT.x - vB.x));
                return float4(curl, 0, 0, 1);
            }
            ENDHLSL
        }

        // Pass 4: Apply Vorticity Confinement + Thermal Buoyancy (Hot rises, Cold sinks!)
        Pass
        {
            Name "VorticityAndBuoyancy"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragVortBuoy

            float4 FragVortBuoy(Varyings i) : SV_Target
            {
                if (SampleObs(i.uv) > 0.5) return float4(0, 0, 0, 1);
                float2 tx = _FluidTexSize.zw;
                float dt = _FluidParams.x;

                float2 vel = SAMPLE_TEXTURE2D_LOD(_FluidVelTex, sampler_FluidVelTex, i.uv, 0).xy;
                float cL = abs(SAMPLE_TEXTURE2D_LOD(_FluidCurlTex, sampler_FluidCurlTex, i.uv - float2(tx.x, 0), 0).r);
                float cR = abs(SAMPLE_TEXTURE2D_LOD(_FluidCurlTex, sampler_FluidCurlTex, i.uv + float2(tx.x, 0), 0).r);
                float cB = abs(SAMPLE_TEXTURE2D_LOD(_FluidCurlTex, sampler_FluidCurlTex, i.uv - float2(0, tx.y), 0).r);
                float cT = abs(SAMPLE_TEXTURE2D_LOD(_FluidCurlTex, sampler_FluidCurlTex, i.uv + float2(0, tx.y), 0).r);
                float cC = SAMPLE_TEXTURE2D_LOD(_FluidCurlTex, sampler_FluidCurlTex, i.uv, 0).r;

                // Vorticity confinement force restores crisp swirling eddies lost to grid diffusion
                float2 grad = float2(cR - cL, cT - cB) * 0.5;
                float len = length(grad) + 1e-4;
                float2 nrm = grad / len;
                float2 vortForce = float2(nrm.y * cC, -nrm.x * cC) * _FluidParams.y;
                vel += vortForce * dt;

                // Balanced gas buoyancy: hot fire rises briskly, smoke billows upward naturally, suspended dust drifts softly
                float4 dye = SAMPLE_TEXTURE2D_LOD(_FluidDyeTex, sampler_FluidDyeTex, i.uv, 0);
                float dust = SAMPLE_TEXTURE2D_LOD(_FluidFuelTex, sampler_FluidFuelTex, i.uv, 0).r;
                float lift = (dye.b * 2.15 + dye.r * 0.52 - dye.g * 0.16 - dye.a * 0.80 - dust * 0.14) * _FluidParams.z;
                vel.y += lift * dt;

                // Balanced aerodynamic gas drag: crisp shockwave braking without sluggish syrupy feel
                float spd = length(vel);
                vel *= max(0.0, 1.0 - 0.58 * dt) / (1.0 + spd * 0.06 * dt);
                return float4(vel, 0, 1);
            }
            ENDHLSL
        }

        // Pass 5: RK2 (Midpoint) Advect Velocity with obstacle no-tunneling guard
        Pass
        {
            Name "AdvectVelocity"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragAdvVel

            float4 FragAdvVel(Varyings i) : SV_Target
            {
                if (SampleObs(i.uv) > 0.5) return float4(0, 0, 0, 1);
                float dt = _FluidParams.x;
                float2 invSpan = 1.0 / _FluidBounds.zw;

                float2 v0 = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, i.uv, 0).xy;
                float2 midUv = i.uv - 0.5 * dt * v0 * invSpan;
                if (SampleObs(midUv) > 0.5) midUv = i.uv;

                float2 vMid = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, midUv, 0).xy;
                float2 srcUv = i.uv - dt * vMid * invSpan;
                if (SampleObs(srcUv) > 0.5) srcUv = i.uv;

                float2 outV = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, saturate(srcUv), 0).xy;
                return float4(outV, 0, 1);
            }
            ENDHLSL
        }

        // Pass 6: Velocity Divergence (exact no-slip wall boundary handling)
        Pass
        {
            Name "Divergence"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragDiv

            float4 FragDiv(Varyings i) : SV_Target
            {
                if (SampleObs(i.uv) > 0.5) return 0;
                float2 tx = _FluidTexSize.zw;
                float2 vL = SampleObs(i.uv - float2(tx.x, 0)) > 0.5 ? 0 : SAMPLE_TEXTURE2D_LOD(_FluidVelTex, sampler_FluidVelTex, i.uv - float2(tx.x, 0), 0).xy;
                float2 vR = SampleObs(i.uv + float2(tx.x, 0)) > 0.5 ? 0 : SAMPLE_TEXTURE2D_LOD(_FluidVelTex, sampler_FluidVelTex, i.uv + float2(tx.x, 0), 0).xy;
                float2 vB = SampleObs(i.uv - float2(0, tx.y)) > 0.5 ? 0 : SAMPLE_TEXTURE2D_LOD(_FluidVelTex, sampler_FluidVelTex, i.uv - float2(0, tx.y), 0).xy;
                float2 vT = SampleObs(i.uv + float2(0, tx.y)) > 0.5 ? 0 : SAMPLE_TEXTURE2D_LOD(_FluidVelTex, sampler_FluidVelTex, i.uv + float2(0, tx.y), 0).xy;

                float burnRate = SAMPLE_TEXTURE2D_LOD(_FluidFuelTex, sampler_FluidFuelTex, i.uv, 0).g;
                // Variable-density deflagration expansion: crisp gas pressure wave!
                float expansion = burnRate * 23.0;
                float div = 0.5 * ((vR.x - vL.x) + (vT.y - vB.y)) - expansion;
                return float4(div, 0, 0, 1);
            }
            ENDHLSL
        }

        // Pass 7: Jacobi Poisson Pressure Solver (Neumann wall boundary condition: dp/dn = 0!)
        Pass
        {
            Name "PressureJacobi"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragPres

            float4 FragPres(Varyings i) : SV_Target
            {
                if (SampleObs(i.uv) > 0.5) return 0;
                float2 tx = _FluidTexSize.zw;
                float pC = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, i.uv, 0).r;
                float pL = SampleObs(i.uv - float2(tx.x, 0)) > 0.5 ? pC : SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, i.uv - float2(tx.x, 0), 0).r;
                float pR = SampleObs(i.uv + float2(tx.x, 0)) > 0.5 ? pC : SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, i.uv + float2(tx.x, 0), 0).r;
                float pB = SampleObs(i.uv - float2(0, tx.y)) > 0.5 ? pC : SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, i.uv - float2(0, tx.y), 0).r;
                float pT = SampleObs(i.uv + float2(0, tx.y)) > 0.5 ? pC : SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, i.uv + float2(0, tx.y), 0).r;

                float div = SAMPLE_TEXTURE2D_LOD(_FluidDivTex, sampler_FluidDivTex, i.uv, 0).r;
                float p = (pL + pR + pB + pT - div) * 0.25;
                return float4(p, 0, 0, 1);
            }
            ENDHLSL
        }

        // Pass 8: Subtract Pressure Gradient -> Incompressible divergence-free velocity field!
        Pass
        {
            Name "GradientSubtract"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragGradSub

            float4 FragGradSub(Varyings i) : SV_Target
            {
                if (SampleObs(i.uv) > 0.5) return float4(0, 0, 0, 1);
                float2 tx = _FluidTexSize.zw;
                float pC = SAMPLE_TEXTURE2D_LOD(_FluidPresTex, sampler_FluidPresTex, i.uv, 0).r;
                float pL = SampleObs(i.uv - float2(tx.x, 0)) > 0.5 ? pC : SAMPLE_TEXTURE2D_LOD(_FluidPresTex, sampler_FluidPresTex, i.uv - float2(tx.x, 0), 0).r;
                float pR = SampleObs(i.uv + float2(tx.x, 0)) > 0.5 ? pC : SAMPLE_TEXTURE2D_LOD(_FluidPresTex, sampler_FluidPresTex, i.uv + float2(tx.x, 0), 0).r;
                float pB = SampleObs(i.uv - float2(0, tx.y)) > 0.5 ? pC : SAMPLE_TEXTURE2D_LOD(_FluidPresTex, sampler_FluidPresTex, i.uv - float2(0, tx.y), 0).r;
                float pT = SampleObs(i.uv + float2(0, tx.y)) > 0.5 ? pC : SAMPLE_TEXTURE2D_LOD(_FluidPresTex, sampler_FluidPresTex, i.uv + float2(0, tx.y), 0).r;

                float2 vel = SAMPLE_TEXTURE2D_LOD(_FluidVelTex, sampler_FluidVelTex, i.uv, 0).xy;
                vel -= 0.5 * float2(pR - pL, pT - pB);
                float spd = length(vel);
                if (spd > 34.0) vel *= (34.0 / spd);
                return float4(vel, 0, 1);
            }
            ENDHLSL
        }

        // Pass 9: RK2 Advect Dye (smoke, toxic, heat, frost) with realistic thermal cooling
        Pass
        {
            Name "AdvectDye"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragAdvDye

            float4 FragAdvDye(Varyings i) : SV_Target
            {
                if (SampleObs(i.uv) > 0.5) return 0;
                float dt = _FluidParams.x;
                float2 invSpan = 1.0 / _FluidBounds.zw;

                float2 v0 = SAMPLE_TEXTURE2D_LOD(_FluidVelTex, sampler_FluidVelTex, i.uv, 0).xy;
                float2 midUv = i.uv - 0.5 * dt * v0 * invSpan;
                if (SampleObs(midUv) > 0.5) midUv = i.uv;

                float2 vMid = SAMPLE_TEXTURE2D_LOD(_FluidVelTex, sampler_FluidVelTex, midUv, 0).xy;
                float2 srcUv = i.uv - dt * vMid * invSpan;
                if (SampleObs(srcUv) > 0.5) srcUv = i.uv;

                float4 dye = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, saturate(srcUv), 0);
                // Inject freshly burned dust combustion products (blinding fireball heat + billowing dark blast soot)
                float burnHere = SAMPLE_TEXTURE2D_LOD(_FluidFuelTex, sampler_FluidFuelTex, i.uv, 0).g;
                float burnSrc = SAMPLE_TEXTURE2D_LOD(_FluidFuelTex, sampler_FluidFuelTex, saturate(srcUv), 0).g;
                float burn = max(burnHere, burnSrc * 0.85);
                if (burn > 0.001)
                {
                    dye.b = min(2.25, dye.b + burn * 3.45);
                    dye.r = min(1.15, dye.r + burn * 0.68);
                }

                // Brisk realistic dissipation so blast smoke breaks apart into curling wisps & clears cleanly
                dye.r *= max(0.0, 1.0 - 1.35 * dt);
                dye.g *= max(0.0, 1.0 - 0.95 * dt);
                dye.b *= max(0.0, 1.0 - 5.50 * dt);
                dye.a *= max(0.0, 1.0 - 1.25 * dt);
                return max(0.0, dye);
            }
            ENDHLSL
        }

        // Pass 10: Clear RenderTexture
        Pass
        {
            Name "Clear"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragClear
            float4 FragClear(Varyings i) : SV_Target { return 0; }
            ENDHLSL
        }

        // Pass 11: Splat combustible suspended dust into fuel.r (with camera pan world-locking)
        Pass
        {
            Name "SplatFuel"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragSplatFuel

            float4 FragSplatFuel(Varyings i) : SV_Target
            {
                if (SampleObs(i.uv) > 0.5) return 0;

                float2 prevUv = i.uv + _FluidShiftUv.xy;
                float dust = (prevUv.x >= 0.0 && prevUv.x <= 1.0 && prevUv.y >= 0.0 && prevUv.y <= 1.0)
                    ? SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, prevUv, 0.0).r
                    : 0.0;

                float2 cellP = _FluidBounds.xy + i.uv * _FluidBounds.zw;
                int count = (int)_FluidSplatCount;

                for (int s = 0; s < count; s++)
                {
                    float fAmt = _FluidSplatFuel[s];
                    if (fAmt < 0.001) continue;
                    float4 pr = _FluidSplatPosRad[s];
                    float2 d = cellP - pr.xy;
                    float r = max(0.22, pr.z);
                    float distSq = dot(d, d);
                    if (distSq > r * r * 2.8) continue;
                    if (IsSplatOccluded(pr.xy, i.uv)) continue;

                    float w = exp(-distSq / (r * r));
                    dust = min(2.2, dust + fAmt * w);
                }

                return float4(dust, 0, 0, 1);
            }
            ENDHLSL
        }

        // Pass 12: Reactive Dust Deflagration (Combustion front spreads across unoccluded fuel.r when ignited by heat!)
        Pass
        {
            Name "ReactCombustion"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragCombust

            float SampleHeatClear(float2 uv, float2 ofs)
            {
                float2 midUv = uv + ofs * 0.5;
                float2 dstUv = uv + ofs;
                if (SampleObs(midUv) > 0.5 || SampleObs(dstUv) > 0.5) return 0.0;
                return SAMPLE_TEXTURE2D_LOD(_FluidDyeTex, sampler_FluidDyeTex, dstUv, 0.0).b;
            }

            float4 FragCombust(Varyings i) : SV_Target
            {
                if (SampleObs(i.uv) > 0.5) return 0;
                float dust = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, i.uv, 0.0).r;
                if (dust < 0.10) return float4(dust, 0, 0, 1);

                float2 tx = _FluidTexSize.zw;
                float ign = SAMPLE_TEXTURE2D_LOD(_FluidDyeTex, sampler_FluidDyeTex, i.uv, 0.0).b;
                // Isotropic unoccluded 1-texel & 2-texel stencil so flame front expands naturally without jumping closed doors!
                ign = max(ign, SampleHeatClear(i.uv, float2( tx.x, 0)) * 0.96);
                ign = max(ign, SampleHeatClear(i.uv, float2(-tx.x, 0)) * 0.96);
                ign = max(ign, SampleHeatClear(i.uv, float2(0,  tx.y)) * 0.96);
                ign = max(ign, SampleHeatClear(i.uv, float2(0, -tx.y)) * 0.96);
                ign = max(ign, SampleHeatClear(i.uv, float2( tx.x * 1.5,  tx.y * 1.5)) * 0.88);
                ign = max(ign, SampleHeatClear(i.uv, float2(-tx.x * 1.5,  tx.y * 1.5)) * 0.88);
                ign = max(ign, SampleHeatClear(i.uv, float2( tx.x * 1.5, -tx.y * 1.5)) * 0.88);
                ign = max(ign, SampleHeatClear(i.uv, float2(-tx.x * 1.5, -tx.y * 1.5)) * 0.88);
                ign = max(ign, SampleHeatClear(i.uv, float2( tx.x * 2.2, 0)) * 0.84);
                ign = max(ign, SampleHeatClear(i.uv, float2(-tx.x * 2.2, 0)) * 0.84);
                ign = max(ign, SampleHeatClear(i.uv, float2(0,  tx.y * 2.2)) * 0.84);
                ign = max(ign, SampleHeatClear(i.uv, float2(0, -tx.y * 2.2)) * 0.84);

                if (ign > 0.34)
                {
                    float dt = _FluidParams.x;
                    float rate = (0.36 + 1.05 * saturate(ign * 0.72)) * dt * 4.2;
                    float burn = min(dust, rate);
                    return float4(max(0.0, dust - burn), burn, 0, 1);
                }
                return float4(dust, 0, 0, 1);
            }
            ENDHLSL
        }

        // Pass 13: RK2 Advect remaining unburned combustible dust through the blast shockwave velocity field!
        Pass
        {
            Name "AdvectFuel"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragAdvFuel

            float4 FragAdvFuel(Varyings i) : SV_Target
            {
                if (SampleObs(i.uv) > 0.5) return 0;
                float dt = _FluidParams.x;
                float2 invSpan = 1.0 / _FluidBounds.zw;

                float2 v0 = SAMPLE_TEXTURE2D_LOD(_FluidVelTex, sampler_FluidVelTex, i.uv, 0).xy;
                float2 midUv = i.uv - 0.5 * dt * v0 * invSpan;
                if (SampleObs(midUv) > 0.5) midUv = i.uv;

                float2 vMid = SAMPLE_TEXTURE2D_LOD(_FluidVelTex, sampler_FluidVelTex, midUv, 0).xy;
                float2 srcUv = i.uv - dt * vMid * invSpan;
                if (SampleObs(srcUv) > 0.5) srcUv = i.uv;

                float dust = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, saturate(srcUv), 0).r;
                // Suspended dust lingers richly in sealed chambers (very slow settling!)
                dust *= max(0.0, 1.0 - 0.04 * dt);
                return float4(max(0.0, dust), 0, 0, 1);
            }
            ENDHLSL
        }
    }
}
