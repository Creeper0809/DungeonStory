Shader "DungeonStory/World/AmbientMotion"
{
    Properties
    {
        _PixelSnap ("Pixels per cell", Float) = 64
    }
    SubShader
    {
        Tags { "Queue"="Transparent+18" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha
        Cull Off
        ZWrite Off
        ZTest Always

        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Core2D.hlsl"
            #include "LocalExploration.hlsl"

            float _DungeonAmbientTime;

            struct Attributes
            {
                float4 positionOS : POSITION; // cell-space anchor (x, y, depth)
                float4 uv0 : TEXCOORD0;       // xy = corner (-1..+1), zw = halfSizeCells (wx, wy)
                float4 uv1 : TEXCOORD1;       // x = phase(0..1), y = period, z = riseCells, w = swayCells
                float4 uv2 : TEXCOORD2;       // x = mode, y = swayFreq, z = driftXCells, w = scaleGrowth
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 localUv : TEXCOORD0;   // -1..+1
                float4 meta : TEXCOORD1;      // x = mode, y = life(0..1), z = phase, w = time
                half4 color : COLOR;
                float3 world : TEXCOORD2;
            };

            CBUFFER_START(UnityPerMaterial)
                float _PixelSnap;
            CBUFFER_END

            Varyings vert(Attributes v)
            {
                float t = _DungeonAmbientTime;
                float phase = v.uv1.x;
                float period = max(0.15, v.uv1.y);
                float life = frac(t / period + phase);
                float mode = v.uv2.x;
                float rise = v.uv1.z;
                float sway = v.uv1.w;
                float swayFreq = v.uv2.y;
                float driftX = v.uv2.z;
                float growth = v.uv2.w;

                float2 offset = float2(0, 0);
                float scale = 1.0;
                float alphaMul = 1.0;

                if (mode < 0.5)
                {
                    // Mode 0: Crisp rising or falling pixel mote (embers, mana motes, slime bubbles, drips, dust)
                    offset.y = rise * life;
                    offset.x = driftX * life + sin((life * swayFreq + phase) * 6.2831853) * sway;
                    float fadeIn = smoothstep(0.0, 0.14, life);
                    float fadeOut = 1.0 - smoothstep(0.68, 1.0, life);
                    alphaMul = fadeIn * fadeOut;
                    scale = 1.0 + growth * life;
                }
                else if (mode < 1.5)
                {
                    // Mode 1: Soft pixel smoke / hot-spring / cooking steam wisp
                    float curved = pow(life, 0.88);
                    offset.y = rise * curved;
                    offset.x = driftX * curved + sin((life * swayFreq + phase) * 6.2831853) * sway * (0.4 + 0.6 * life);
                    float fadeIn = smoothstep(0.0, 0.22, life);
                    float fadeOut = 1.0 - smoothstep(0.55, 1.0, life);
                    alphaMul = fadeIn * fadeOut;
                    scale = 0.72 + growth * life;
                }
                else if (mode < 2.5)
                {
                    // Mode 2: Dancing pixel flame tongue inside stove / smelter hearth
                    float f1 = sin(t * 7.8 + phase * 6.2831853);
                    float f2 = sin(t * 14.3 + phase * 11.1);
                    float flick = 0.5 + 0.35 * f1 + 0.15 * f2;
                    offset.x = f1 * sway;
                    offset.y = flick * rise;
                    scale = 0.78 + 0.35 * flick;
                    alphaMul = 0.75 + 0.25 * flick;
                }
                else if (mode < 3.5)
                {
                    // Mode 3: Intermittent crackling electric magnet spark
                    float burst = pow(saturate(sin((life * 3.0 + phase) * 6.2831853)), 6.0);
                    float jitter = floor(frac(t * 12.0 + phase * 7.0) * 4.0) * 0.25 - 0.375;
                    offset.x = jitter * sway;
                    offset.y = sin(t * 23.0 + phase * 17.0) * rise;
                    scale = 0.65 + 0.55 * burst;
                    alphaMul = burst;
                }
                else if (mode < 4.5)
                {
                    // Mode 4: Gentle sparkling water surface glint on hot spring pool
                    float wave = sin((life * swayFreq + phase) * 6.2831853);
                    offset.x = wave * sway;
                    float twinkle = pow(sin(life * 3.14159265), 2.2);
                    alphaMul = twinkle;
                    scale = 0.7 + 0.45 * twinkle;
                }
                else if (mode < 5.5)
                {
                    // Mode 5: Fluttering falling oak leaf
                    offset.y = rise * life;
                    offset.x = driftX * life + sin((life * swayFreq + phase) * 6.2831853) * sway;
                    float fadeIn = smoothstep(0.0, 0.10, life);
                    float fadeOut = 1.0 - smoothstep(0.80, 1.0, life);
                    alphaMul = fadeIn * fadeOut;
                    // Gentle tumble squash in Y
                    scale = 1.0;
                }
                else
                {
                    // Mode 6: Lush hazy billowing hot-spring steam cloud bank
                    float curved = pow(life, 0.85);
                    offset.y = rise * curved;
                    offset.x = driftX * curved + sin((life * swayFreq + phase) * 6.2831853) * sway;
                    float fadeIn = smoothstep(0.0, 0.28, life);
                    float fadeOut = 1.0 - smoothstep(0.48, 1.0, life);
                    alphaMul = fadeIn * fadeOut;
                    scale = 0.80 + growth * life;
                }

                // Snap particle center to the 64px/cell pixel grid for crisp authentic pixel-art motion!
                float snap = max(16.0, _PixelSnap);
                float2 centerCell = floor((v.positionOS.xy + offset) * snap + 0.5) / snap;
                float2 halfSize = v.uv0.zw * scale;
                if (mode >= 4.5 && mode < 5.5)
                {
                    // Leaf flutter squash
                    halfSize.y *= (0.55 + 0.45 * abs(cos((life * swayFreq * 1.5 + phase) * 6.2831853)));
                }
                float2 posCell = centerCell + v.uv0.xy * halfSize;

                Varyings o;
                o.world = TransformObjectToWorld(float3(posCell.x, posCell.y, v.positionOS.z));
                o.positionCS = TransformWorldToHClip(o.world);
                o.localUv = v.uv0.xy;
                o.meta = float4(mode, life, phase, t);
                o.color = v.color;
                o.color.a *= (half)alphaMul;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                DungeonKnowledgeClip(i.world);
                if (i.color.a <= 0.005h) discard;

                float mode = i.meta.x;
                float2 p = i.localUv; // -1..+1

                if (mode < 0.5)
                {
                    // Crisp pixel mote (square with tiny corner roundoff on larger motes)
                    float box = max(abs(p.x), abs(p.y));
                    if (box > 1.0) discard;
                    return i.color;
                }
                if (mode < 1.5)
                {
                    // Mode 1: Soft pixel-art smoke cloud (round) OR tall wispy thermal steam ribbon (when growth < 0.7)
                    if (i.meta.y >= 0.0 && i.localUv.y > -2.0)
                    {
                        // Pixel-quantized soft curling wisp/cloud silhouette
                        float2 pq = floor((p * 0.5 + 0.5) * 8.0) / 8.0 * 2.0 - 1.0 + (1.0 / 8.0);
                        float curl = sin(pq.y * 3.2 - i.meta.w * 2.4 + i.meta.z * 6.2831853) * 0.28;
                        float dx = pq.x - curl;
                        float d = length(float2(dx * 1.15, pq.y * 0.92));
                        if (d > 0.94) discard;
                        half puff = (half)pow(saturate(1.0 - d / 0.94), 1.35);
                        return half4(i.color.rgb, i.color.a * puff);
                    }
                }
                if (mode < 2.5)
                {
                    // Tapered pixel flame tongue (wider at base, pointed tip swaying gently)
                    float tipShift = sin(i.meta.w * 11.0 + i.meta.z * 6.2831853) * 0.25 * saturate(p.y * 0.5 + 0.5);
                    float width = lerp(0.95, 0.12, saturate(p.y * 0.5 + 0.5));
                    if (abs(p.x - tipShift) > width) discard;
                    // Brighter warm core near bottom-center
                    float core = saturate(1.0 - length(float2((p.x - tipShift) / max(0.2, width), p.y * 0.65 + 0.25)));
                    half3 flameCol = lerp(i.color.rgb, half3(1.0, 0.96, 0.72), (half)(core * 0.55));
                    return half4(flameCol, i.color.a);
                }
                if (mode < 3.5)
                {
                    // Crisp electric zig-zag spark
                    float zigzag = sin(p.x * 9.0 + floor(i.meta.w * 16.0) * 2.3 + i.meta.z * 11.0) * 0.42;
                    if (abs(p.y - zigzag) > 0.36) discard;
                    return i.color;
                }
                if (mode < 4.5)
                {
                    // Thin horizontal water surface shimmer
                    if (abs(p.y) > 0.65 || abs(p.x) > 0.95) discard;
                    half fadeX = (half)saturate(1.1 - abs(p.x));
                    return half4(i.color.rgb, i.color.a * fadeX);
                }
                if (mode < 5.5)
                {
                    // Mode 5: Tiny pixel leaf / seasonal petal diamond (sakura in spring, emerald in summer, crimson/gold in autumn, frost crystal in winter)
                    if (abs(p.x) + abs(p.y) > 1.15) discard;
                    half3 leafCol = i.color.rgb;
                    float pick = frac(i.meta.z * 13.37);
                    if (_DungeonSeasonWeights.x > .01)
                        leafCol = lerp(leafCol, pick > .45 ? half3(.92h, .58h, .64h) : half3(.78h, .34h, .44h), (half)_DungeonSeasonWeights.x);
                    if (_DungeonSeasonWeights.y > .01)
                        leafCol = lerp(leafCol, pick > .50 ? half3(.28h, .54h, .15h) : half3(.07h, .24h, .07h), (half)_DungeonSeasonWeights.y);
                    if (_DungeonSeasonWeights.z > .01)
                        leafCol = lerp(leafCol, pick < .38 ? half3(.54h, .10h, .07h) : (pick < .72 ? half3(.68h, .26h, .05h) : half3(.82h, .54h, .12h)), (half)_DungeonSeasonWeights.z);
                    if (_DungeonSeasonWeights.w > .01)
                        leafCol = lerp(leafCol, pick > .40 ? half3(.86h, .93h, .96h) : half3(.50h, .63h, .76h), (half)_DungeonSeasonWeights.w);
                    return half4(leafCol, i.color.a);
                }
                // Mode 6: Dreamy hazy multi-lobe billowing hot-spring steam mist
                float2 pq = floor((p * 0.5 + 0.5) * 28.0) / 28.0 * 2.0 - 1.0;
                float wave = sin(pq.x * 3.8 + i.meta.w * 0.8 + i.meta.z * 6.2831853) * 0.08;
                float2 q = pq + float2(0, wave);
                float c1 = saturate(1.0 - length(q * float2(0.95, 1.12)));
                float c2 = saturate(1.0 - length((q - float2(0.38, -0.08)) * float2(1.22, 1.32))) * 0.86;
                float c3 = saturate(1.0 - length((q - float2(-0.36, 0.06)) * float2(1.22, 1.32))) * 0.86;
                float cloud = max(c1, max(c2, c3));
                if (cloud <= 0.02) discard;
                float mist = pow(cloud, 1.55) * (0.82 + 0.18 * cos(q.x * 5.2 - q.y * 3.6 + i.meta.z * 12.56));
                return half4(i.color.rgb, i.color.a * (half)mist);
            }
            ENDHLSL
        }
    }
}
