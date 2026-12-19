Shader "DungeonStory/World/UnderwaterAmbientLife"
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
            float4x4 _UnderCellToWorld;
            float4 _UnderState; // x = daylight [0..1], y = clearWeather [0..1], z = pixelsPerCell, w = unused
            CBUFFER_END

            struct Input
            {
                float4 vertex : POSITION;
                float4 uv0    : TEXCOORD0; // xy = local [0..1], z = kind (0=minnow, 1=bubble, 2=sunbeam), w = seed
                float4 uv1    : TEXCOORD1; // x = travelSpanCells, y = riseSpanCells, z = isCave (0/1), w = unused
                float4 color  : COLOR;
            };

            struct Output
            {
                float4 vertex   : SV_POSITION;
                float4 uv0      : TEXCOORD0;
                float4 uv1      : TEXCOORD1;
                float4 color    : COLOR;
                float3 worldPos : TEXCOORD2;
                float  facing   : TEXCOORD3;
            };

            Output vert(Input v)
            {
                Output o;
                float t = _DungeonAmbientTime;
                float kind = v.uv0.z;
                float seed = v.uv0.w;
                float px = max(_UnderState.z, 1.0);
                float2 offsetCells = float2(0.0, 0.0);
                float facing = 1.0;

                if (kind < 0.5)
                {
                    // 0: Tiny pixel minnow swimming cleanly back and forth inside open water span
                    float halfSpan = max(0.25, v.uv1.x * 0.5);
                    float sp = 0.48 + 0.34 * frac(seed * 7.13);
                    float ang = t * sp + seed * 37.0;
                    float dx = sin(ang) * halfSpan;
                    float dy = sin(ang * 2.3 + seed * 13.0) * min(0.14, v.uv1.y * 0.25);
                    facing = cos(ang) >= 0.0 ? 1.0 : -1.0;
                    offsetCells = float2(dx, dy);
                }
                else if (kind < 1.5)
                {
                    // 1: Rising underwater air bubble drifting gently from seabed up to water surface
                    float riseH = max(0.35, v.uv1.y);
                    float sp = 0.26 + 0.16 * frac(seed * 5.91);
                    float u = frac(t * sp + seed);
                    float dx = sin(u * 12.566 + seed * 29.0) * (2.5 / px);
                    float dy = u * riseH;
                    offsetCells = float2(dx, dy);
                }

                // Pixel-snap motion cleanly to native 64px/cell art grid
                offsetCells = round(offsetCells * px) / px;
                float3 world = TransformObjectToWorld(v.vertex.xyz);
                world += mul((float3x3)_UnderCellToWorld, float3(offsetCells, 0.0));

                o.vertex = TransformWorldToHClip(world);
                o.uv0 = v.uv0;
                o.uv1 = v.uv1;
                o.color = v.color;
                o.worldPos = world;
                o.facing = facing;
                return o;
            }

            // Strict official base32.json linear RGBs
            static const half3 COL_FOAM_HI  = half3(0.982h, 0.896h, 0.847h); // #fdf3ed
            static const half3 COL_CYAN_HI  = half3(0.117h, 0.337h, 0.604h); // #609dcc
            static const half3 COL_NAVY_DK  = half3(0.026h, 0.047h, 0.144h); // #2c3d6a
            static const half3 COL_OUTLINE  = half3(0.034h, 0.011h, 0.010h); // #341c1a
            static const half3 COL_SUN_GOLD = half3(0.930h, 0.679h, 0.250h); // #f7d789

            half4 frag(Output v) : SV_Target
            {
                DungeonKnowledgeClip(v.worldPos);
                float t = _DungeonAmbientTime;
                float kind = v.uv0.z;
                float seed = v.uv0.w;
                float isCave = v.uv1.z;

                // ------------------------------------------------------------------
                // 0: Tiny Pixel Minnow (5x3 pixel fish with animated wagging tail)
                // ------------------------------------------------------------------
                if (kind < 0.5)
                {
                    float2 uv = v.uv0.xy;
                    if (v.facing < 0.0) uv.x = 1.0 - uv.x;
                    int ix = (int)floor(uv.x * 5.0);
                    int iy = (int)floor(uv.y * 3.0);
                    bool wagUp = sin(t * 12.0 + seed * 41.0) > 0.0;

                    bool body = (iy == 1 && ix >= 1 && ix <= 4);
                    bool backFin = (iy == 2 && (ix == 2 || ix == 3));
                    bool tail = (ix == 0 && (iy == (wagUp ? 2 : 0) || iy == 1));
                    if (!body && !backFin && !tail) discard;

                    half3 baseCol = (half3)v.color.rgb;
                    if (ix == 4 && iy == 1) baseCol = COL_OUTLINE; // crisp 1px eye!
                    else if (backFin) baseCol = lerp(baseCol, COL_FOAM_HI, 0.35h);
                    else if (tail) baseCol = lerp(baseCol, COL_NAVY_DK, 0.35h);

                    half3 lit = DungeonLight(baseCol, v.worldPos);
                    if (isCave > 0.5)
                        lit = max(lit, baseCol * 0.65h); // gentle bioluminescent cave fry!
                    return half4(lit, 0.92h);
                }

                // ------------------------------------------------------------------
                // 1: Rising Pixel Air Bubble (3x3 pixel bubble with bright specular dot)
                // ------------------------------------------------------------------
                if (kind < 1.5)
                {
                    int ix = (int)floor(v.uv0.x * 3.0);
                    int iy = (int)floor(v.uv0.y * 3.0);
                    // Crisp 2x2 or 3x3 pixel bubble ring
                    bool corner = (ix == 0 || ix == 2) && (iy == 0 || iy == 2);
                    if (corner) discard;
                    half3 col = (ix == 0 && iy == 1) || (ix == 1 && iy == 2) ? COL_FOAM_HI : COL_CYAN_HI;
                    half alpha = (ix == 1 && iy == 1) ? 0.25h : 0.85h;
                    half3 lit = DungeonLight(col, v.worldPos);
                    lit = lerp(lit, col, 0.35h);
                    return half4(lit, alpha);
                }

                // ------------------------------------------------------------------
                // 2: Soft Daytime Underwater Sunbeam Shaft (strictly exterior daytime!)
                // ------------------------------------------------------------------
                {
                    if (isCave > 0.5) discard;
                    float vis = smoothstep(0.32, 0.68, _UnderState.x) * smoothstep(0.20, 0.70, _UnderState.y);
                    if (vis < 0.04) discard;
                    float2 uv = v.uv0.xy;
                    // Gentle diagonal sunray slanting slightly right as it descends into water
                    float sway = sin(t * 0.9 + seed * 17.0) * 0.08;
                    float slantX = uv.x + (1.0 - uv.y) * 0.32 + sway;
                    float beam = 1.0 - abs(slantX - 0.62) * 3.2;
                    beam = saturate(beam);
                    // Fade gently near seabed and softly shimmer near surface
                    float depthFade = smoothstep(0.0, 0.45, uv.y) * smoothstep(1.0, 0.82, uv.y);
                    half a = (half)(beam * depthFade * vis * 0.16);
                    if (a < 0.01h) discard;
                    half3 rayCol = lerp(COL_CYAN_HI, COL_SUN_GOLD, 0.42h);
                    return half4(rayCol, a);
                }
            }
            ENDHLSL
        }
    }
}
