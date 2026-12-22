Shader "Hidden/DungeonStory/World/SurfaceStainBuffer"
{
    Properties
    {
        _MainTex ("Previous Stain Buffer", 2D) = "black" {}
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
        TEXTURE2D(_DungeonLightField);
        TEXTURE2D(_DungeonSurfaceDetails);

        float4 _StainGridSize;      // x=gridW, y=gridH, z=1/gridW, w=1/gridH
        float4 _StainTexSize;       // x=texW, y=texH, z=1/texW, w=1/texH
        float _StainStampCount;
        float4 _StainStampPosRad[32];  // xy=cellPos, z=radiusCells, w=seed
        float4 _StainStampColor[32];   // r=blood, g=soot, b=acid, a=frost
        float4 _StainWashParams;       // x=washDt, y=rainStrength, z=meltFrost, w=dripStrength

        float Hash21(float2 p)
        {
            p = frac(p * float2(123.34, 456.21));
            p += dot(p, p + 45.32);
            return frac(p.x * p.y);
        }

        float ValueNoise(float2 p)
        {
            float2 i = floor(p);
            float2 f = frac(p);
            float a = Hash21(i);
            float b = Hash21(i + float2(1.0, 0.0));
            float c = Hash21(i + float2(0.0, 1.0));
            float d = Hash21(i + float2(1.0, 1.0));
            float2 u = f * f * (3.0 - 2.0 * f);
            return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
        }
        ENDHLSL

        // Pass 0: Stamp up to 32 pixel-art organic battle/fire/acid/frost splatters into the persistent world buffer
        Pass
        {
            Name "StampBatch"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragStamp

            float4 FragStamp(Varyings i) : SV_Target
            {
                float4 cur = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                float2 cellP = i.uv * _StainGridSize.xy;
                int2 cell = clamp((int2)floor(cellP), int2(0, 0), (int2)_StainGridSize.xy - 1);
                float4 lf = LOAD_TEXTURE2D(_DungeonLightField, cell);

                // Don't float stains in empty exterior sky far from ground/walls; allow interior backwalls, caves & solid earth!
                bool isExteriorAir = (lf.a > 0.5 && lf.g < 0.08);
                if (isExteriorAir)
                {
                    int2 below = int2(cell.x, max(0, cell.y - 1));
                    float4 lfBelow = LOAD_TEXTURE2D(_DungeonLightField, below);
                    // Allow shallow splashes near the ground lip (0..0.45 cells above solid ground)
                    bool nearGround = (lfBelow.a < 0.5 && frac(cellP.y) < 0.45);
                    if (!nearGround) return cur;
                }

                // Quantize evaluation to crisp 16-px-per-cell pixel-art grid so splatters match terrain density
                float2 qCell = floor(cellP * 16.0) / 16.0;
                int count = (int)_StainStampCount;

                for (int s = 0; s < count; s++)
                {
                    float4 pr = _StainStampPosRad[s];
                    float4 ch = _StainStampColor[s];
                    float2 d = qCell - pr.xy;
                    float rad = max(0.25, pr.z);

                    // Stretch soot upward (+Y) and blood/acid downward (-Y) for directional realism
                    float isSoot = step(0.15, ch.g) * (1.0 - step(0.2, ch.r + ch.b));
                    float2 shaped = d;
                    if (isSoot > 0.5)
                    {
                        shaped.y *= (d.y > 0.0 ? 0.62 : 1.35);
                    }
                    else
                    {
                        shaped.y *= (d.y < 0.0 ? 0.78 : 1.15);
                    }

                    float dist = length(shaped);
                    if (dist > rad * 1.45) continue;

                    // Multi-frequency organic pixel splatter mask
                    float seed = pr.w;
                    float angle = atan2(d.y, d.x);
                    float rayLobe = ValueNoise(float2(angle * 4.2 + seed * 7.1, seed * 13.3));
                    float grain = Hash21(floor(cellP * 16.0) + seed * 31.7);
                    float blob = ValueNoise(qCell * 4.5 + seed * 19.1);
                    float fine = ValueNoise(qCell * 11.0 + seed * 5.7);

                    float effectiveRad = rad * (0.58 + 0.48 * rayLobe + 0.24 * blob);
                    float core = saturate(1.0 - dist / max(0.05, effectiveRad));

                    // Crisp stepped pixel-art droplets around the perimeter
                    float droplet = (dist < effectiveRad * 1.24 && grain > 0.78 && fine > 0.45) ? 0.72 : 0.0;
                    float mask = max(smoothstep(0.16, 0.58, core + (blob - 0.5) * 0.34 + (fine - 0.5) * 0.16), droplet);
                    if (mask <= 0.01) continue;

                    // Quantize intensity into 3 discrete pixel-art density tiers
                    float qMask = floor(mask * 3.5 + 0.35) / 3.5;
                    cur = saturate(max(cur, ch * qMask) + ch * qMask * 0.20);
                }

                return cur;
            }
            ENDHLSL
        }

        // Pass 1: GPU Gravity Drip & Rain/Water Wash Evolution Pass
        Pass
        {
            Name "GravityWash"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragWash

            float4 FragWash(Varyings i) : SV_Target
            {
                float4 cur = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                float2 cellP = i.uv * _StainGridSize.xy;
                int2 cell = clamp((int2)floor(cellP), int2(0, 0), (int2)_StainGridSize.xy - 1);

                float wet = LOAD_TEXTURE2D(_DungeonSurfaceDetails, cell).r;
                float4 lf = LOAD_TEXTURE2D(_DungeonLightField, cell);
                bool exterior = (lf.g < 0.25);

                // Rain wetness combines live _DungeonSurfaceDetails and active storm intensity on exposed surfaces
                float effectiveWet = max(wet, exterior ? _StainWashParams.y : 0.0);

                // Sample 1 pixel above for gravity drip streaks when wet!
                float2 aboveUv = i.uv + float2(0.0, _StainTexSize.w);
                float4 above = aboveUv.y <= 1.0 ? SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, aboveUv) : 0.0;

                float colHash = Hash21(float2(floor(i.uv.x * _StainTexSize.x), 17.3));
                float dripGate = smoothstep(0.10, 0.65, effectiveWet) * _StainWashParams.w * (0.45 + 0.55 * colHash);

                // Blood (r), Soot (g), Acid (b) streak downward when washed by rain or standing water
                float3 dripped = max(cur.rgb, above.rgb * (0.86 * dripGate));
                float3 resultRgb = lerp(cur.rgb, dripped, saturate(dripGate * 1.4));

                // Wetness slowly washes stains away; dry sheltered indoor walls keep scars permanently!
                float washRate = effectiveWet * _StainWashParams.x;
                resultRgb = max(0.0, resultRgb - washRate * float3(0.45, 0.30, 0.55));

                // Frost (a): melts in warm interiors or under rain, persists in cold zones
                float frost = cur.a;
                frost = max(0.0, frost - (_StainWashParams.z + effectiveWet * 0.25) * _StainWashParams.x);

                return float4(resultRgb, frost);
            }
            ENDHLSL
        }

        // Pass 2: Clear buffer to transparent black
        Pass
        {
            Name "Clear"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragClear

            float4 FragClear(Varyings i) : SV_Target
            {
                return float4(0.0, 0.0, 0.0, 0.0);
            }
            ENDHLSL
        }
    }
}
