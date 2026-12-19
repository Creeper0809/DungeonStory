Shader "DungeonStory/World/GroundwaterSpringMotion"
{
    Properties {}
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

            float _DungeonAmbientTime;

            struct Input
            {
                float4 vertex : POSITION;
                float4 uv     : TEXCOORD0; // xy = local [0..1], z = per-spring phase seed
            };

            struct Output
            {
                float4 vertex   : SV_POSITION;
                float4 uv       : TEXCOORD0;
                float3 worldPos : TEXCOORD1;
            };

            Output vert(Input v)
            {
                Output o;
                float3 world = TransformObjectToWorld(v.vertex.xyz);
                o.vertex = TransformWorldToHClip(world);
                o.uv = v.uv;
                o.worldPos = world;
                return o;
            }

            // Strict official base32.json linear RGB water/foam colors
            static const half3 COL_WATER_MID = half3(0.093h, 0.205h, 0.301h); // #567d95
            static const half3 COL_WATER_HI  = half3(0.117h, 0.337h, 0.604h); // #609dcc
            static const half3 COL_FOAM_LT   = half3(0.610h, 0.638h, 0.644h); // #cdd1d2
            static const half3 COL_FOAM_HI   = half3(0.982h, 0.896h, 0.847h); // #fdf3ed

            // Evaluate one parabolic arcing droplet + landing splash glint on integer pixel grid (56x40)
            void EvalDroplet(float2 px, float t, float phase, float speed, float vx, float apex,
                             inout half3 col, inout half alpha)
            {
                float u = frac(t * speed + phase);
                // Launch point: top of bubbling center boil (28, 10)
                float launchX = 28.0 + sign(vx) * 1.5;
                float launchY = 10.0;
                float landY = 6.0;

                if (u < 0.82)
                {
                    float f = u / 0.82;
                    // True parabolic flight: starts at launchY, peaks at launchY + apex, lands at landY
                    float dx = vx * f;
                    float dy = lerp(launchY, landY, f) + 4.0 * apex * f * (1.0 - f);
                    float2 dp = floor(float2(launchX + dx, dy) + 0.5);

                    // Main sparkling droplet bead (2x2 crisp pixel cluster with bright white top + azure base)
                    float2 d = px - dp;
                    if (abs(d.x) <= 0.5 && abs(d.y) <= 0.5)
                    {
                        col = (d.y >= 0.0) ? ((f < 0.7) ? COL_FOAM_HI : COL_FOAM_LT) : COL_WATER_HI;
                        alpha = 0.98h;
                    }
                    // Subtle 1px azure trailing tail during fast ascent/descent
                    else if (f > 0.10 && f < 0.80)
                    {
                        float fPrev = max(0.0, f - 0.085);
                        float2 tp = floor(float2(launchX + vx * fPrev,
                            lerp(launchY, landY, fPrev) + 4.0 * apex * fPrev * (1.0 - fPrev)) + 0.5);
                        if (all(px == tp) && alpha < 0.5h)
                        {
                            col = COL_WATER_HI;
                            alpha = 0.88h;
                        }
                    }
                }
                else
                {
                    // Tiny splash crown right where the droplet hits the spring pool!
                    float sf = (u - 0.82) / 0.18;
                    float landX = launchX + vx;
                    float hopX = 1.0 + sf * 2.2;
                    float hopY = landY + 2.2 * sin(sf * 3.14159);
                    float2 spL = floor(float2(landX - hopX, hopY) + 0.5);
                    float2 spR = floor(float2(landX + hopX, hopY) + 0.5);
                    if (all(px == spL) || all(px == spR))
                    {
                        col = (sf < 0.5) ? COL_FOAM_HI : COL_FOAM_LT;
                        alpha = (half)(0.9 * (1.0 - sf * 0.65));
                    }
                }
            }

            half4 frag(Output v) : SV_Target
            {
                DungeonKnowledgeClip(v.worldPos);

                // Crisp 56x40 native pixel-art grid (exact 1:1 match with 64px/cell world-props!)
                float2 px = floor(v.uv.xy * float2(56.0, 40.0));
                float t = _DungeonAmbientTime + v.uv.z * 17.3;

                half3 col = half3(0.0h, 0.0h, 0.0h);
                half alpha = 0.0h;

                // 1. Expanding concentric white foam ripple rings across the sunken pool surface (center 28, 6)
                float2 rp = px - float2(28.0, 6.0);
                // Clip ripples cleanly inside the stone basin ellipse (rx=18, ry=4.8)
                float basinDist = length(rp / float2(18.0, 4.8));
                if (basinDist <= 1.0 && px.y >= 2.0 && px.y <= 11.0)
                {
                    [unroll]
                    for (int r = 0; r < 2; r++)
                    {
                        float ru = frac(t * 0.58 + r * 0.5);
                        float rad = 0.24 + ru * 0.72;
                        float ringDiff = abs(basinDist - rad);
                        if (ringDiff < 0.095)
                        {
                            // Subtle broken shimmer so ripple looks like pixel water, not a solid geometric oval
                            float ang = atan2(rp.y, rp.x);
                            float shimmer = sin(ang * 5.0 + t * 2.5 + r * 3.1);
                            if (shimmer > -0.35 && rp.y <= 2.5)
                            {
                                half fade = (half)(1.0 - ru);
                                col = (ru < 0.45) ? COL_FOAM_HI : COL_FOAM_LT;
                                alpha = max(alpha, (half)(0.88 * fade));
                            }
                        }
                    }
                }

                // 2. Breathing, bubbling upwelling water boil emerging from center fissure (28, 5..18)
                float boilWave = sin(t * 5.2) * 0.65 + sin(t * 8.7 + 1.3) * 0.35;
                float boilH = 10.5 + boilWave * 2.8; // smoothly pulses between ~7.7px and ~13.3px tall!
                float swayX = sin(t * 3.8) * 0.95;
                float bx = px.x - (28.0 + swayX);
                float by = px.y - 5.0;
                if (by >= 0.0 && by <= boilH + 1.5)
                {
                    float u = saturate(by / max(1.0, boilH));
                    // Tapered organic boiling dome width
                    float halfW = (7.4 - 3.9 * u * u) + 1.1 * sin(u * 5.5 - t * 9.0);
                    if (abs(bx) <= halfW)
                    {
                        // Upward scrolling internal water streaks
                        float streak = sin(bx * 1.35 + (by - t * 15.0) * 0.75);
                        if (u > 0.70 || (u > 0.48 && abs(bx) < halfW * 0.50 && streak > 0.05))
                        {
                            col = (u > 0.80 || streak > 0.30) ? COL_FOAM_HI : COL_FOAM_LT;
                            alpha = 0.96h;
                        }
                        else if (abs(bx) < halfW * 0.74)
                        {
                            col = (streak > -0.25) ? COL_WATER_HI : COL_WATER_MID;
                            alpha = 0.94h;
                        }
                        else
                        {
                            col = COL_WATER_MID;
                            alpha = 0.86h;
                        }
                    }
                }

                // 3. Two bubbling froth puffs hopping right at the boil shoulders
                float bL = 11.5 + sin(t * 7.4) * 2.0;
                float bR = 11.0 + sin(t * 6.6 + 2.4) * 2.0;
                if (length(px - float2(24.0, bL)) <= 1.2 || length(px - float2(32.0, bR)) <= 1.2)
                {
                    col = COL_FOAM_HI;
                    alpha = 0.94h;
                }

                // 4. Seven staggered parabolic arcing water droplets bursting up and splashing back down!
                EvalDroplet(px, t, 0.00, 0.82, -12.5, 13.5, col, alpha);
                EvalDroplet(px, t, 0.16, 0.88,  11.5, 12.5, col, alpha);
                EvalDroplet(px, t, 0.33, 0.76,  -7.5, 16.5, col, alpha);
                EvalDroplet(px, t, 0.50, 0.90,   7.0, 15.5, col, alpha);
                EvalDroplet(px, t, 0.65, 0.84, -15.0,  9.5, col, alpha);
                EvalDroplet(px, t, 0.80, 0.78,  14.5, 10.0, col, alpha);
                EvalDroplet(px, t, 0.92, 0.94,  -2.5, 18.0, col, alpha);

                if (alpha < 0.05h) discard;
                half3 lit = DungeonLight(col, v.worldPos);
                // Keep sparkling white water crests softly luminous even in twilight
                lit = lerp(lit, col, (half)0.18);
                return half4(lit, alpha);
            }
            ENDHLSL
        }
    }
}
