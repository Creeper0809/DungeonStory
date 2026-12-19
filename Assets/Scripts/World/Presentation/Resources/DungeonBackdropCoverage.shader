Shader "DungeonStory/World/DungeonBackdropCoverage"
{
    Properties { _Soil("Earth",2D)="white"{} _Sky("Sky",Color)=(.56,.67,.78,1) _Tint("Time tint",Color)=(1,1,1,1) }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZWrite Off ZTest Always Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "DungeonLighting.hlsl"
            #include "LocalExploration.hlsl"
            TEXTURE2D(_Soil); SAMPLER(sampler_Soil);
            TEXTURE2D(_Heights); SAMPLER(sampler_Heights);
            TEXTURE2D(_Turf); SAMPLER(sampler_Turf);
            TEXTURE2D(_Clouds); SAMPLER(sampler_Clouds);
            float _DungeonAmbientTime;
            CBUFFER_START(UnityPerMaterial)
            float4 _Bounds, _Landscape, _SoilRect, _SoilSize, _Sky, _Tint;
            float4 _HeightLookup, _TurfRect, _TurfSize, _PlayableMapBounds;
            float _Seeded, _ScenerySeed, _DarknessOverlay, _HasClouds;
            CBUFFER_END
            struct Input { float4 vertex:POSITION; float2 uv:TEXCOORD0; };
            struct Output { float4 vertex:SV_POSITION; float2 uv:TEXCOORD0; float3 world:TEXCOORD1; };
            Output vert(Input v) { Output o; o.vertex=TransformObjectToHClip(v.vertex.xyz); o.uv=v.uv; o.world=TransformObjectToWorld(v.vertex.xyz); return o; }
            float hash(float n) { return frac(sin((n+_ScenerySeed)*127.1+311.7)*43758.5453); }
            float smoothNoise(float x)
            {
                float k=floor(x), t=frac(x);
                t=t*t*(3.0-2.0*t);
                return lerp(hash(k),hash(k+1.0),t);
            }
            // Ridged alpine silhouette using smooth Hermite octaves (no straight-line polygon artifacts).
            float alpineRidge(float x)
            {
                float a = 1.0 - abs(smoothNoise(x * 0.42) * 2.0 - 1.0);
                float b = 1.0 - abs(smoothNoise(x * 1.15 + 17.3) * 2.0 - 1.0);
                float c = smoothNoise(x * 2.9 + 41.7);
                return a * a * 0.62 + b * b * 0.26 + c * 0.12;
            }
            // High wispy cirrus cloud streaks for extra upper-sky depth layering
            float evalCirrus(float2 q, float bankSpan, float baseAlt, float scaleY, float seedOff)
            {
                float bank = floor(q.x / bankSpan);
                if (hash(bank + seedOff) < 0.32) return 0.0;
                float cx = (bank + 0.15 + 0.70 * hash(bank + seedOff + 5.0)) * bankSpan;
                float cy = baseAlt + scaleY * (0.20 + 1.25 * hash(bank + seedOff + 17.0));
                float w = bankSpan * (0.22 + 0.16 * hash(bank + seedOff + 9.0));
                float h = scaleY * (0.06 + 0.05 * hash(bank + seedOff + 21.0));
                float lx = (q.x - cx) / w;
                float ly = (q.y - cy) / h;
                if (abs(lx) > 1.1 || abs(ly) > 1.2) return 0.0;
                float wave = sin(lx * 4.2 + bank * 2.3) * 0.25;
                float d = lx * lx + (ly - wave) * (ly - wave);
                return step(d, 0.85);
            }
            // Multi-puff pixel-art cumulus cloud evaluator: returns (inside, shade01) where shade01=1 at sunlit crest, 0 at flat underside.
            float2 evalCumulus(float2 q, float bankSpan, float baseAlt, float scaleY, float seedOff)
            {
                float bank = floor(q.x / bankSpan);
                float h0 = hash(bank + seedOff);
                if (h0 < 0.22) return float2(0, 0);
                float cx = (bank + 0.18 + 0.64 * hash(bank + seedOff + 7.0)) * bankSpan;
                float cy = baseAlt + scaleY * (0.28 + 1.15 * hash(bank + seedOff + 19.0));
                float cloudW = bankSpan * (0.14 + 0.09 * hash(bank + seedOff + 11.0));
                float cloudH = scaleY * (0.22 + 0.13 * hash(bank + seedOff + 23.0));
                float lx = (q.x - cx) / cloudW;
                float ly = (q.y - cy) / cloudH;
                if (abs(lx) > 1.45 || ly < 0.0 || ly > 1.45) return float2(0, 0);
                // 7 asymmetric stacked Starbound-style pixel-cluster cumulus puffs over a crisp flat base
                float d = 9.0;
                float puffX[7] = { -0.86, -0.54, -0.22,  0.06,  0.36,  0.66,  0.90 };
                float puffR[7] = {  0.28,  0.42,  0.54,  0.60,  0.46,  0.34,  0.24 };
                float puffY[7] = {  0.22,  0.34,  0.48,  0.56,  0.40,  0.28,  0.21 };
                [unroll]
                for (int i = 0; i < 7; i++)
                {
                    float jitter = (hash(bank * 7.0 + i * 3.1 + seedOff) - 0.5) * 0.14;
                    float2 dp = float2((lx - (puffX[i] + jitter)) * 1.10, (ly - (puffY[i] + jitter * 0.35)) * 1.18);
                    float r = puffR[i] * (0.86 + 0.28 * hash(bank * 11.0 + i * 5.7 + seedOff));
                    d = min(d, length(dp) - r);
                }
                float baseCut = 0.20 - ly;
                float sdf = max(d, baseCut);
                if (sdf >= 0.0) return float2(0, 0);
                // Crisp 3-tier Starbound cloud shading: subtle shaded flat underside, soft body, sunlit upper-left puff crowns
                float underBand = smoothstep(0.20, 0.34, ly);
                float crownRim = saturate((ly - 0.44) * 1.5 - lx * 0.22 + (-sdf < 0.13 ? 0.34 : 0.0));
                float shade = saturate(min(underBand, 0.56) + crownRim * 0.48);
                return float2(1.0, shade);
            }
            half4 frag(Output v):SV_Target
            {
                float pixel=_Landscape.x;
                float2 p=floor((_Bounds.xy+v.uv*_Bounds.zw)/pixel)*pixel;
                float skyPx = pixel * 2.0;
                float2 ps = floor((_Bounds.xy + v.uv * _Bounds.zw) / skyPx) * skyPx;
                float altitude = ps.y - _Landscape.y;
                float mountain = _Landscape.z;
                half3 color;
                float2 surface = _Landscape.yy;
                if (_Seeded > .5)
                {
                    float column = (floor(p.x/_HeightLookup.z)+.5)*_HeightLookup.z;
                    surface = SAMPLE_TEXTURE2D_LOD(_Heights,sampler_Heights,float2((column-_HeightLookup.x)*_HeightLookup.y,.5),0).rg;
                    surface = round(surface/pixel)*pixel;
                }
                if (_DarknessOverlay > .5)
                {
                    if (_DungeonLocalKnowledgeEnabled < .5) discard;
                    float2 cell = mul(_DungeonLocalWorldToCell,float4(v.world,1)).xy;
                    if (all(cell >= 0) && all(cell < _DungeonLocalKnowledgeSize.xy)) discard;
                    half3 incident;
                    float shade=1-DungeonSurfaceVisibility(cell,incident);
                    clip(shade-.001);
                    return half4(0,0,0,shade);
                }
                // Official 32-color palette sky colors in Linear space (sRGB -> Linear approx via square):
                // #609dcc (파랑), #567d95 (청회색), #cdd1d2 (은색), #a6a3a4 (밝은 회색), #fdf3ed (흰색)
                half3 palBlue   = half3(0.141h, 0.379h, 0.640h); // #609dcc
                half3 palSlate  = half3(0.114h, 0.240h, 0.341h); // #567d95
                half3 palSilver = half3(0.646h, 0.672h, 0.678h); // #cdd1d2
                half3 palGray   = half3(0.424h, 0.409h, 0.414h); // #a6a3a4
                half3 palIvory  = half3(0.984h, 0.908h, 0.864h); // #fdf3ed

                // 1. Unified 32-palette atmospheric sky gradient (softly muted so foreground stronghold pops)
                float skyHeight = saturate(altitude / (mountain * 0.95));
                float skyBand = floor(skyHeight * 24.0) / 24.0;
                half3 horizonCol = lerp(palSlate, palSilver, 0.52h);
                half3 midSkyCol  = lerp(palSlate, palBlue,   0.42h);
                half3 zenithCol  = lerp(palSlate, palBlue,   0.22h) * 0.86h;
                color = skyBand < 0.45
                    ? lerp(horizonCol, midSkyCol, skyBand / 0.45)
                    : lerp(midSkyCol, zenithCol, (skyBand - 0.45) / 0.55);

                // 2. Two gentle parallax banks of authentic 32-palette pixel-art clouds drifting with _DungeonAmbientTime
                if (_HasClouds > 0.5)
                {
                    float cloudSpan = pixel * 1536.0;
                    float cloudBandH = pixel * 384.0;
                    // Far high cloud bank (drifts across open upper sky above high peaks)
                    float2 farUv = float2(
                        frac(ps.x / (cloudSpan * 1.18) + _DungeonAmbientTime * 0.0014 + _ScenerySeed * 0.037 + 0.17),
                        (altitude - mountain * 0.28) / (cloudBandH * 1.45));
                    if (farUv.y > 0.002 && farUv.y < 0.998)
                    {
                        half4 fc = SAMPLE_TEXTURE2D_LOD(_Clouds, sampler_Clouds, farUv, 0);
                        if (fc.a > 0.5h)
                            color = lerp(color, fc.rgb, 0.46h);
                    }
                    // Near lower-sky cloud bank (gentle breeze drift framing ridges and lower-elevation vistas)
                    float2 nearUv = float2(
                        frac((ps.x + pixel * 480.0) / cloudSpan + _DungeonAmbientTime * 0.0028 + _ScenerySeed * 0.071),
                        (altitude - mountain * 0.13) / (cloudBandH * 1.35));
                    if (nearUv.y > 0.002 && nearUv.y < 0.998)
                    {
                        half4 nc = SAMPLE_TEXTURE2D_LOD(_Clouds, sampler_Clouds, nearUv, 0);
                        if (nc.a > 0.5h)
                            color = lerp(color, nc.rgb, 0.58h);
                    }
                }
                color *= _Tint.rgb;
                if (_Seeded > .5 && p.y < surface.y)
                    color = _Sky.rgb * half3(.46,.65,.60) * _Tint.rgb;
                bool insidePlayableMap = _PlayableMapBounds.y > .5 && p.x >= _PlayableMapBounds.x && p.x < _PlayableMapBounds.y && p.y >= 0;
                if (p.y < surface.x && !insidePlayableMap && !DungeonKnowledgeIsKnownExterior(v.world))
                {
                    float2 texel=frac(p/_SoilSize.zw);
                    texel=(floor(texel*_SoilSize.xy)+.5)/_SoilSize.xy;
                    half3 soil=SAMPLE_TEXTURE2D(_Soil,sampler_Soil,_SoilRect.xy+texel*_SoilRect.zw).rgb;
                    half3 incident;
                    DungeonSurfaceVisibility(mul(_DungeonLocalWorldToCell,float4(v.world,1)).xy,incident);
                    if (_Seeded < .5) return half4(max(DungeonEarthLight(soil,v.world),soil*incident),1);
                    float ground = surface.x/_HeightLookup.w;
                    if (p.y < surface.x-_TurfSize.w)
                        return half4(max(DungeonEarthLightAtSurface(soil,v.world,ground),soil*incident),1);
                    float2 turfUV = float2(frac(p.x/_TurfSize.z),(p.y-surface.x+_TurfSize.w)/_TurfSize.w);
                    turfUV = (floor(turfUV*_TurfSize.xy)+.5)/_TurfSize.xy;
                    half4 turf = SAMPLE_TEXTURE2D(_Turf,sampler_Turf,_TurfRect.xy+turfUV*_TurfRect.zw);
                    turf.rgb = DungeonSeasonalFoliage(turf.rgb, p, false);
                    color=lerp(color,DungeonEarthLightAtSurface(turf.rgb,v.world,ground),turf.a);
                }
                return half4(color,1);
            }
            ENDHLSL
        }
    }
}
