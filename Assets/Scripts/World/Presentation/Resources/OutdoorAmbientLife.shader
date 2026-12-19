Shader "DungeonStory/World/OutdoorAmbientLife"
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
            CBUFFER_START(UnityPerMaterial)
            float4x4 _LifeCellToWorld;
            float4 _LifeState; // x = daylight [0..1], y = clearWeather [0..1], z = spanCells, w = pixelsPerCell
            CBUFFER_END

            struct Input
            {
                float4 vertex : POSITION;
                float4 uv     : TEXCOORD0; // xy = local [0..1], z = kind (0 butterfly, 1 petal, 2 firefly, 3 bird), w = seed
                float4 color  : COLOR;
            };

            struct Output
            {
                float4 vertex : SV_POSITION;
                float4 uv     : TEXCOORD0;
                float4 color  : COLOR;
                float2 cell   : TEXCOORD1;
                float  facing : TEXCOORD2;
            };

            Output vert(Input v)
            {
                Output o;
                float t = _DungeonAmbientTime;
                float kind = v.uv.z;
                float seed = v.uv.w;
                float px = max(_LifeState.w, 1.0);
                float span = max(_LifeState.z, 16.0);

                float2 offsetCells = float2(0.0, 0.0);
                float facing = 1.0;

                if (kind < 0.5)
                {
                    // 0: Butterfly — lively organic Lissajous loop over wildflowers & wheat
                    float sp = 0.85 + 0.55 * frac(seed * 7.31);
                    float ang = t * sp + seed * 41.0;
                    float dx = sin(ang) * 1.45 + sin(ang * 2.1 + seed * 13.0) * 0.45;
                    float dy = sin(ang * 1.7 + seed * 19.0) * 0.42 + cos(ang * 3.2) * 0.14;
                    float vx = cos(ang) * 1.45 + cos(ang * 2.1 + seed * 13.0) * 0.95;
                    facing = vx >= 0.0 ? 1.0 : -1.0;
                    offsetCells = float2(dx, dy);
                }
                else if (kind < 1.5)
                {
                    // 1: Drifting seasonal petal / dandelion fluff / autumn leaf
                    float fallCycle = frac(t * (0.045 + 0.025 * frac(seed * 5.17)) + seed);
                    float sway = sin(t * (1.4 + frac(seed * 9.7)) + seed * 31.0) * 0.55;
                    float driftX = (fallCycle - 0.5) * 4.2 + sway;
                    float driftY = (0.5 - fallCycle) * 5.2;
                    offsetCells = float2(driftX, driftY);
                }
                else if (kind < 2.5)
                {
                    // 2: Dusk/Night firefly — gentle bobbing drift
                    float ang = t * (0.65 + 0.4 * frac(seed * 3.9)) + seed * 29.0;
                    offsetCells = float2(sin(ang) * 0.9, cos(ang * 1.3 + seed * 11.0) * 0.35);
                }
                else
                {
                    // 3: Distant sky bird — steady flock glide across sky with gentle vertical soar
                    float dir = seed < 0.5 ? 1.0 : -1.0;
                    facing = dir;
                    float speed = 0.72 + 0.25 * frac(seed * 11.3);
                    float travel = frac((t * speed * dir) / span + frac(seed * 17.7));
                    float dx = (travel - 0.5) * span;
                    float dy = sin(t * 0.7 + seed * 23.0) * 0.35;
                    offsetCells = float2(dx, dy);
                }

                // Pixel-snap motion cleanly to native 64px/cell grid
                offsetCells = round(offsetCells * px) / px;
                float3 world = TransformObjectToWorld(v.vertex.xyz);
                world += mul((float3x3)_LifeCellToWorld, float3(offsetCells, 0.0));

                o.vertex = TransformWorldToHClip(world);
                o.uv = v.uv;
                o.color = v.color;
                o.cell = mul(_DungeonWorldToCell, float4(world, 1.0)).xy;
                o.facing = facing;
                return o;
            }

            half4 frag(Output v) : SV_Target
            {
                DungeonKnowledgeClipCell(v.cell);
                if (_DungeonLightEnabled < .5) discard;

                float2 cell = v.cell;
                bool inGrid = all(cell >= 0) && all(cell < _DungeonLightSize.xy);
                if (inGrid)
                {
                    float4 light = LOAD_TEXTURE2D(_DungeonLightField, (int2)floor(cell));
                    // Strictly exterior open-sky air (never spawn bugs/petals/birds indoors or underground!)
                    if (light.a < .5 || light.g > .45) discard;
                }

                float t = _DungeonAmbientTime;
                float kind = v.uv.z;
                float seed = v.uv.w;
                float daylight = _LifeState.x;
                float clearWx = _LifeState.y;

                // ------------------------------------------------------------------
                // 0: Pixel-Art Fluttering Butterfly (7x5 grid, 2-frame flapping wings)
                // ------------------------------------------------------------------
                if (kind < 0.5)
                {
                    // Daytime clear/fair weather, Spring/Summer/Autumn (hide in deep Winter)
                    float seasonVis = saturate(1.0 - _DungeonSeasonWeights.w * 0.95);
                    float vis = smoothstep(0.35, 0.65, daylight) * smoothstep(0.25, 0.75, clearWx) * seasonVis;
                    if (vis < 0.05) discard;

                    float2 uv = v.uv.xy;
                    if (v.facing < 0.0) uv.x = 1.0 - uv.x;
                    int ix = (int)floor(uv.x * 7.0);
                    int iy = (int)floor(uv.y * 5.0);
                    float flap = sin(t * (11.0 + 4.0 * frac(seed * 13.7)) + seed * 37.0);
                    bool wingsUp = flap > 0.0;

                    bool body = (ix == 3 && iy >= 1 && iy <= 3);
                    bool wing = false;
                    bool wingTip = false;
                    if (wingsUp)
                    {
                        wing = ((ix == 1 || ix == 2 || ix == 4 || ix == 5) && (iy == 2 || iy == 3))
                            || ((ix == 1 || ix == 5) && iy == 4)
                            || ((ix == 2 || ix == 4) && iy == 1);
                        wingTip = ((ix == 1 || ix == 5) && iy == 4);
                    }
                    else
                    {
                        wing = ((ix == 0 || ix == 1 || ix == 2 || ix == 4 || ix == 5 || ix == 6) && (iy == 1 || iy == 2))
                            || ((ix == 1 || ix == 2 || ix == 4 || ix == 5) && iy == 3);
                        wingTip = ((ix == 0 || ix == 6) && iy == 2);
                    }

                    if (!body && !wing) discard;
                    half3 darkBody = half3(0.012h, 0.004h, 0.004h); // #1d0b0b
                    half3 wingCol = v.color.rgb;
                    half3 tipCol = lerp(wingCol, half3(0.984h, 0.908h, 0.864h), 0.45h); // sunlit ivory edge
                    half3 col = body ? darkBody : (wingTip ? tipCol : wingCol);
                    return half4(col, (half)vis);
                }

                // ------------------------------------------------------------------
                // 1: Drifting Seasonal Petal / Dandelion Seed / Autumn Leaf (3x2 grid)
                // ------------------------------------------------------------------
                if (kind < 1.5)
                {
                    // Hide in deep Winter (snow takes over) and heavy rain
                    float seasonVis = saturate(1.0 - _DungeonSeasonWeights.w);
                    float vis = smoothstep(0.18, 0.55, daylight) * smoothstep(0.15, 0.65, clearWx) * seasonVis;
                    if (vis < 0.05) discard;

                    int ix = (int)floor(v.uv.x * 3.0);
                    int iy = (int)floor(v.uv.y * 2.0);
                    float tumble = sin(t * 4.5 + seed * 27.0);
                    bool hit = tumble > 0.0
                        ? ((ix == 0 && iy == 1) || (ix == 1 && (iy == 0 || iy == 1)) || (ix == 2 && iy == 0))
                        : ((ix == 0 && iy == 0) || (ix == 1 && (iy == 0 || iy == 1)) || (ix == 2 && iy == 1));
                    if (!hit) discard;

                    // Official 32-color seasonal palette (Linear space):
                    half3 springCol = frac(seed * 7.1) > 0.45 ? half3(0.710h, 0.292h, 0.402h) : half3(0.960h, 0.678h, 0.552h); // #db93a9 / #fad6c3
                    half3 summerCol = half3(0.984h, 0.908h, 0.864h); // #fdf3ed dandelion fluff
                    half3 autumnCol = frac(seed * 5.3) > 0.45 ? half3(0.780h, 0.376h, 0.149h) : half3(0.525h, 0.102h, 0.078h); // #e4a46c / #bf5a4e
                    half3 col = springCol;
                    if (_DungeonSeasonWeights.y > 0.5) col = summerCol;
                    else if (_DungeonSeasonWeights.z > 0.5) col = autumnCol;
                    return half4(col, (half)(vis * 0.88));
                }

                // ------------------------------------------------------------------
                // 2: Glowing Dusk/Night Firefly (5x5 pixel core + soft halo)
                // ------------------------------------------------------------------
                if (kind < 2.5)
                {
                    float nightVis = smoothstep(0.68, 0.25, daylight) * smoothstep(0.20, 0.70, clearWx) * saturate(1.0 - _DungeonSeasonWeights.w);
                    if (nightVis < 0.05) discard;
                    float pulse = 0.45 + 0.55 * (0.5 + 0.5 * sin(t * (2.6 + frac(seed * 8.3) * 1.8) + seed * 53.0));
                    int ix = (int)floor(v.uv.x * 5.0);
                    int iy = (int)floor(v.uv.y * 5.0);
                    int d2 = (ix - 2) * (ix - 2) + (iy - 2) * (iy - 2);
                    if (d2 > 2) discard;
                    half3 core = half3(0.935h, 0.686h, 0.254h); // #f7d789
                    half3 halo = half3(0.773h, 0.422h, 0.118h); // #e3ad60
                    half a = d2 == 0 ? (half)(nightVis * pulse) : (half)(nightVis * pulse * (d2 == 1 ? 0.38 : 0.14));
                    return half4(d2 == 0 ? core : halo, a);
                }

                // ------------------------------------------------------------------
                // 3: Distant Sky Bird Silhouette (7x4 pixel V-wing gliding across sky)
                // ------------------------------------------------------------------
                {
                    float vis = smoothstep(0.30, 0.65, daylight) * smoothstep(0.35, 0.80, clearWx);
                    if (vis < 0.05) discard;

                    int ix = (int)floor(v.uv.x * 7.0);
                    int iy = (int)floor(v.uv.y * 4.0);
                    float flap = sin(t * (5.2 + 1.4 * frac(seed * 19.3)) + seed * 43.0);
                    bool hit = false;
                    if (flap > 0.35)
                    {
                        // Wings raised V
                        hit = (ix == 3 && iy == 1) || ((ix == 2 || ix == 4) && iy == 2) || ((ix == 1 || ix == 5) && iy == 3);
                    }
                    else if (flap < -0.35)
                    {
                        // Wings swept down
                        hit = (ix == 3 && iy == 2) || ((ix == 2 || ix == 4) && iy == 1) || ((ix == 1 || ix == 5) && iy == 0);
                    }
                    else
                    {
                        // Soaring glide
                        hit = (ix == 3 && iy == 2) || ((ix == 1 || ix == 2 || ix == 4 || ix == 5) && iy == 2);
                    }
                    if (!hit) discard;
                    // Muted atmospheric charcoal-slate silhouette (#3f3b3c -> #567d95) so birds read calmly in distant sky
                    half3 birdCol = lerp(half3(0.049h, 0.043h, 0.045h), half3(0.114h, 0.240h, 0.341h), 0.55h);
                    return half4(birdCol, (half)(vis * 0.78));
                }
            }
            ENDHLSL
        }
    }
}
