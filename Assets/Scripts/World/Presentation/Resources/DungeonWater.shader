Shader "DungeonStory/World/DungeonWater"
{
    Properties
    {
        [HideInInspector] _LiquidColors ("Liquid surface palette", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "Queue"="Transparent+5" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "LocalExploration.hlsl"
            #include "DungeonLighting.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float _WaterClock;
            float4 _WaterPixel, _WaterStyle, _WaterMotion;
            half4 _WaterGlint;
            CBUFFER_END
            TEXTURE2D(_LiquidColors); SAMPLER(sampler_LiquidColors);
            struct Input { float4 vertex : POSITION; half4 color : COLOR; float4 uv : TEXCOORD0; float4 data : TEXCOORD1; float2 materialUV : TEXCOORD2; };
            struct Output { float4 vertex : SV_POSITION; half4 color : COLOR; float4 uv : TEXCOORD0; float4 data : TEXCOORD1; float3 world : TEXCOORD2; float2 materialUV : TEXCOORD3; };
            Output vert(Input v)
            {
                Output o; o.vertex = TransformObjectToHClip(v.vertex.xyz); o.world = TransformObjectToWorld(v.vertex.xyz);
                o.color = v.color; o.uv = v.uv; o.data = v.data; o.materialUV = v.materialUV; return o;
            }
            float hash(float2 p) { return frac(sin(dot(p,float2(127.1,311.7)))*43758.5453); }
            float SnowBounds(float wx, float cellX, float baseY, float visH, float connMask, float ceilY, float eaveMax, float snowSeed, float2 pixel, out float yTop, out float yBot)
            {
                float lx = (wx + .5) * pixel.x - cellX;
                bool leftConn = fmod(floor(connMask + .5), 2.0) > .5;
                bool rightConn = floor(connMask * .5 + .25) > .5;
                if ((!leftConn && lx < pixel.x) || (!rightConn && lx > 1.0 - pixel.x)) { yTop = baseY; yBot = baseY; return 0; }
                float visPx = max(1.0, round(visH / pixel.y));
                float driftScale = saturate(visPx / 4.5);
                float seedTop  = snowSeed * 1.13 + .7;
                float seedEave = snowSeed * 1.79 + 3.1;
                float freqVar  = .86 + .28 * frac(snowSeed * .317);
                float windSkew = sin(snowSeed * .53) * .55;
                float driftPx = round((sin(wx * .055 * freqVar + seedTop) * 2.4
                                     + cos(wx * .135 / freqVar + seedTop * 1.61) * 1.4
                                     + sin(wx * .31 + seedEave) * .55) * driftScale);
                float taper = 1.0;
                float edgePx = min(8.0, max(2.0, visPx));
                if (!leftConn)
                {
                    float dL = (lx - pixel.x) / pixel.x;
                    if (dL < edgePx) taper = min(taper, sqrt(saturate((dL + .5) / edgePx)));
                }
                if (!rightConn)
                {
                    float dR = (1.0 - pixel.x - lx) / pixel.x;
                    if (dR < edgePx) taper = min(taper, sqrt(saturate((dR + .5) / edgePx)));
                }
                float topPx = max(2.0, round((visPx + driftPx) * taper));
                float eaveMaxPx = floor(eaveMax / pixel.y + .5);
                float eavePx = 0.0;
                if (eaveMaxPx > .5)
                {
                    // Plump rounded hanging snow lobes with per-row / per-storm / per-seed phase & width variation.
                    float eaveFreq = .195 * (.90 + .22 * frac(snowSeed * .713));
                    float phase = wx * eaveFreq + seedEave + sin(wx * .065 + seedTop * .7) * .9 + windSkew * cos(wx * .11 + seedEave);
                    float lobe = pow(abs(sin(phase)), .55);
                    float depthVar = .70 + .30 * sin(wx * .095 + seedEave * 1.37);
                    float ew = 1.0 + 5.8 * lobe * depthVar;
                    eavePx = clamp(round(ew * saturate((visPx + 1.5) / 5.0) * taper), 1.0, eaveMaxPx);
                }
                yTop = min(ceilY - pixel.y, baseY + topPx * pixel.y);
                yBot = baseY - eavePx * pixel.y;
                return step(yBot + pixel.y * .25, yTop);
            }
            bool InsideSnow(float wx, float wy, float cellX, float baseY, float visH, float connMask, float ceilY, float eaveMax, float snowSeed, float2 pixel)
            {
                float yTop, yBot;
                if (SnowBounds(wx, cellX, baseY, visH, connMask, ceilY, eaveMax, snowSeed, pixel, yTop, yBot) < .5) return false;
                float py = (wy + .5) * pixel.y;
                return py >= yBot && py <= yTop;
            }
            half4 frag(Output i) : SV_Target
            { DungeonKnowledgeClip(i.world);
                // Keep the authored pixel grid fixed in world space at every camera zoom.
                float2 pixel = _WaterPixel.xy;
                float2 pxIdx = floor(i.uv.xy / pixel);
                float2 p = (pxIdx + .5) * pixel;
                if (i.uv.w > 3.5)
                {
                    // 1x pixel ice crust: 1px slate border, sunlit top skim & diagonal sheen streaks.
                    float left = i.data.x, right = i.data.y, bot = i.data.z, top = i.data.w;
                    float fromTop = floor((top - p.y) / pixel.y);
                    float fromBot = floor((p.y - bot) / pixel.y);
                    float fromL = floor((p.x - left) / pixel.x);
                    float fromR = floor((right - p.x) / pixel.x);
                    half3 cOut = half3(.318, .439, .529);
                    half3 cMid = lerp(i.color.rgb, half3(.655, .804, .886), .55);
                    half3 cHi  = half3(.886, .949, .980);
                    half3 col = cMid;
                    if (fromTop < .5 || fromBot < .5 || fromL < .5 || fromR < .5)
                    {
                        col = (fromTop < .5 && fmod(abs(pxIdx.x * 7.0), 11.0) < 7.0 && fromL >= .5 && fromR >= .5) ? cHi : cOut;
                    }
                    else
                    {
                        float diag = fmod(abs(pxIdx.x + pxIdx.y * 2.0), 19.0);
                        if (fromTop < 1.5 || diag < 2.0) col = cHi;
                    }
                    return half4(DungeonLight(col, i.world), .94);
                }
                if (i.uv.w > 2.5)
                {
                    // 1x connected 4-tone pixel snow mound + 1px cool-slate outline + wavy eaves + contact shadow.
                    float cellX = i.data.x, visH = i.data.y, connMask = i.data.z, ceilY = i.data.w;
                    float baseY = i.uv.z, eaveMax = i.materialUV.x, snowSeed = i.materialUV.y;
                    float yTop, yBot;
                    float valid = SnowBounds(pxIdx.x, cellX, baseY, visH, connMask, ceilY, eaveMax, snowSeed, pixel, yTop, yBot);
                    bool inside = valid > .5 && p.y >= yBot && p.y <= yTop;
                    if (inside)
                    {
                        float totalH = max(pixel.y, yTop - yBot);
                        float u = saturate((yTop - p.y) / totalH);
                        float fromTop = floor((yTop - p.y) / pixel.y + .01);
                        float fromBot = floor((p.y - yBot) / pixel.y + .01);
                        float hval = hash(pxIdx + floor(snowSeed));
                        half3 cHi  = half3(.957, .980, .992);
                        half3 cLit = half3(.867, .922, .957);
                        half3 cMid = half3(.714, .800, .878);
                        half3 cShd = half3(.529, .635, .725);
                        half3 col;
                        if (fromTop < .5 || (fromTop < 1.5 && hval < .68)) col = cHi;
                        else if (fromBot < 1.0 || (fromBot < 2.0 && hval < .55)) col = cShd;
                        else if (u < .45) col = (u < .24 && hval < .30) ? cHi : cLit;
                        else if (u < .76) col = (hval < .24) ? cLit : cMid;
                        else col = (hval < .55) ? cShd : cMid;
                        return half4(DungeonLight(col, i.world), 1);
                    }
                    bool adj = InsideSnow(pxIdx.x - 1, pxIdx.y, cellX, baseY, visH, connMask, ceilY, eaveMax, snowSeed, pixel)
                            || InsideSnow(pxIdx.x + 1, pxIdx.y, cellX, baseY, visH, connMask, ceilY, eaveMax, snowSeed, pixel)
                            || InsideSnow(pxIdx.x, pxIdx.y - 1, cellX, baseY, visH, connMask, ceilY, eaveMax, snowSeed, pixel)
                            || InsideSnow(pxIdx.x, pxIdx.y + 1, cellX, baseY, visH, connMask, ceilY, eaveMax, snowSeed, pixel);
                    if (adj && p.y <= ceilY)
                    {
                        half3 cOut = half3(.306, .400, .478);
                        return half4(DungeonLight(cOut, i.world), 1);
                    }
                    // Soft 2px contact shadow directly underneath overhanging snow eaves on dry roofs/ground.
                    if (valid > .5 && eaveMax > pixel.y * .5)
                    {
                        float belowOutline = (yBot - pixel.y) - p.y;
                        if (belowOutline >= 0 && belowOutline < pixel.y * 2.0)
                        {
                            half a = belowOutline < pixel.y ? .44 : .20;
                            return half4(half3(.05, .07, .10), a);
                        }
                    }
                    clip(-1);
                }
                if (i.uv.w > 1.5)
                {
                    float2 d = (p - i.data.xy) / i.data.zw;
                    float ring = abs(dot(d,d)-.65);
                    float thickness = max(pixel.x/i.data.z, pixel.y/i.data.w)*1.15;
                    clip(thickness-ring);
                    // A few broken pixels keep expanding rings from looking like vector ellipses.
                    clip(hash(floor(p/pixel)+floor(_WaterClock*8))-.12);
                    return half4(DungeonLight(_WaterGlint.rgb,i.world)*1.25, i.color.a*.65);
                }
                if (i.uv.w > .5) return i.color;
                float clock = floor(_WaterClock*12)/12 * _WaterMotion.y;
                float wave = (sin(p.x*4.1+clock*1.4)+sin(p.x*7.3-clock*.9))*.5;
                // Recede by whole pixels inside the committed surface; never spill into dry cells.
                float surfaceInset = floor((wave*.5+.5)*_WaterMotion.x+.5)*pixel.y;
                float below = i.uv.z-p.y-surfaceInset;
                clip(below + pixel.y*.5);
                below = max(0,below);
                float depth = below / _WaterPixel.z;
                half4 shallow = SAMPLE_TEXTURE2D(_LiquidColors,sampler_LiquidColors,float2(i.materialUV.x,.25));
                half4 deep = SAMPLE_TEXTURE2D(_LiquidColors,sampler_LiquidColors,float2(i.materialUV.x,.75));
                float depthT = saturate(depth / max(.72, _WaterStyle.x * .62));
                half4 tint = lerp(shallow, deep, pow(depthT, .80));
                // Strong progressive underwater depth darkening from bright translucent surface into deep dark-teal basin.
                tint.rgb *= lerp(1.08, .44, depthT);
                float x = p.x-i.data.w;
                float bankL = i.data.x * saturate(1.0 - x / (pixel.x * 4.0));
                float bankR = i.data.y * saturate(1.0 - (1.0 - x) / (pixel.x * 4.0));
                float bedDistance = p.y - floor(p.y-_WaterStyle.z) - _WaterStyle.z;
                float bankB = i.data.z * saturate(1.0 - bedDistance / (pixel.y * 5.0));
                float bank = max(max(bankL, bankR), bankB);
                // Soft contact shade stays inside the actual water footprint without hard boxy seams on stepped basins.
                tint.rgb *= 1-bank*.24;
                float row = floor(below/(pixel.y*2));
                float segment = floor(p.x*6+clock*.36);
                float patch = hash(float2(segment,row));
                float crest = step(.56,patch)*step(frac(p.x*6+clock*.36),.68);
                float skin = 1-step(pixel.y*2,below);
                float subSkin = step(pixel.y*2,below)*(1-step(pixel.y*4,below));
                float sparkle = crest * (1-saturate(depth/.32));
                // Long, irregular underwater caustic/reflection bands drift across depth, fading near the dark floor.
                float streak = step(.78, sin(p.x*11+sin(p.x*3-clock)+clock*.7));
                float band = step(.66, sin(depth*38+sin(p.x*4+clock)*1.8-clock));
                sparkle += streak*band*(1-saturate(depth/1.15))*.45;
                // Translucent near the surface (submerged shoulders/torsos softly visible) -> dense deep teal at basin floor.
                tint.a = saturate(tint.a * lerp(.48, .94, pow(depthT, .72)));
                tint.a = max(tint.a, skin * .90 + subSkin * .62);
                // Crisp sunlit/lantern-lit waterline meniscus + subtle underwater glints.
                tint.rgb = lerp(tint.rgb, _WaterGlint.rgb, saturate(skin*.60 + subSkin*.20 + sparkle*.58) * max(.58, _WaterStyle.y));
                // Water vertices carry an optional pollution tint; alpha is its blend strength.
                tint.rgb = lerp(tint.rgb,i.color.rgb,i.color.a);
                // Keep bilinear light sampling inside the open water cell away from solid banks so adjacent bedrock never bleeds dark boxes onto water.
                float2 lightCell = float2(
                    i.data.w + clamp(x, i.data.x > .5 ? .5 : 0.0, i.data.y > .5 ? .5 : 1.0),
                    max(p.y, floor(p.y) + (i.data.z > .5 ? .5 : 0.0)));
                float4 lightResp;
                return half4(DungeonLightAtCell(tint.rgb, lightCell, lightResp), tint.a);
            }
            ENDHLSL
        }
    }
}
