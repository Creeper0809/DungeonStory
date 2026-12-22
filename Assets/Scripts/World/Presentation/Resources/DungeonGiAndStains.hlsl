#ifndef DUNGEON_GI_AND_STAINS_INCLUDED
#define DUNGEON_GI_AND_STAINS_INCLUDED

// GPU #1: Real-time 2D Radiance Cascades Global Illumination
TEXTURE2D(_DungeonGiField);
float4 _DungeonGiBounds;  // x=minCellX, y=minCellY, z=1/spanX, w=1/spanY
float4 _DungeonGiTexSize; // x=width, y=height, z=1/width, w=1/height
float _DungeonGiEnabled;

// GPU #5: Persistent World-Space Surface Stain & Erosion Buffer (R=blood, G=soot, B=acid, A=frost)
TEXTURE2D(_DungeonStainField);
float4 _DungeonStainSize;    // x=gridW, y=gridH, z=1/gridW, w=1/gridH
float4 _DungeonStainTexSize; // x=texW, y=texH, z=1/texW, w=1/texH
float _DungeonStainEnabled;

float3 DungeonLoadGiBilinear(float2 cellP)
{
    // Pixel-snap cell coordinate to 8 sub-cells per tile for crisp retro-faithful GI bands
    float2 q = (floor(cellP * 8.0) + 0.5) * 0.125;
    float2 uv = (q - _DungeonGiBounds.xy) * _DungeonGiBounds.zw;
    if (uv.x <= 0.0 || uv.x >= 1.0 || uv.y <= 0.0 || uv.y >= 1.0) return 0.0;

    float2 edge = smoothstep(0.0, 0.04, uv) * smoothstep(0.0, 0.04, 1.0 - uv);
    float fade = edge.x * edge.y;

    float2 tc = uv * _DungeonGiTexSize.xy - 0.5;
    int2 lo = (int2)floor(tc);
    float2 f = frac(tc);
    int2 hi = (int2)_DungeonGiTexSize.xy - 1;
    int2 c00 = clamp(lo, int2(0, 0), hi);
    int2 c10 = clamp(lo + int2(1, 0), int2(0, 0), hi);
    int2 c01 = clamp(lo + int2(0, 1), int2(0, 0), hi);
    int2 c11 = clamp(lo + int2(1, 1), int2(0, 0), hi);

    float3 s00 = LOAD_TEXTURE2D(_DungeonGiField, c00).rgb;
    float3 s10 = LOAD_TEXTURE2D(_DungeonGiField, c10).rgb;
    float3 s01 = LOAD_TEXTURE2D(_DungeonGiField, c01).rgb;
    float3 s11 = LOAD_TEXTURE2D(_DungeonGiField, c11).rgb;

    float3 sx0 = lerp(s00, s10, f.x);
    float3 sx1 = lerp(s01, s11, f.x);
    return lerp(sx0, sx1, f.y) * fade;
}

half3 DungeonApplyGi(half3 litColor, half3 albedo, float3 worldPos, bool isEarth, float warmMask, float lightLevel)
{
    [branch]
    if (_DungeonGiEnabled < 0.5) return litColor;

    float2 p = mul(_DungeonWorldToCell, float4(worldPos, 1)).xy;
    float3 gi = isEarth
        ? max(DungeonLoadGiBilinear(p + float2(0.0, 0.35)), DungeonLoadGiBilinear(p) * 0.78)
        : DungeonLoadGiBilinear(p);

    float giLum = dot(gi, float3(0.299, 0.587, 0.114));
    float3 giChroma = max(0.0, gi - giLum * 0.48);

    if (isEarth)
    {
        float surface = SAMPLE_TEXTURE2D_LOD(_DungeonTerrainSurface, sampler_DungeonTerrainSurface,
            float2(p.x * _DungeonLightSize.z, 0.5), 0).r;
        float deepMask = saturate((surface - p.y) * 0.45);
        float3 earthGi = gi * (0.72 * deepMask) + giChroma * (0.28 + 0.32 * deepMask);
        return litColor + (half3)((float3)albedo * earthGi * 0.65 + giChroma * (0.008 + 0.014 * deepMask));
    }

    // Calm dark-fantasy GI balance with crisp shadow contrast:
    // Outdoors (warmMask ~ 0): preserve natural twilight/daylight foliage, subtle chromatic emitter spill only.
    // Indoors & underground caves (warmMask ~ 1): clean directional Radiance Cascades GI + sharp shadow contrast!
    float indoorMask = smoothstep(0.12, 0.55, warmMask);
    float darkBoost = lerp(0.95, 1.38, 1.0 - saturate(lightLevel));
    float3 giLight = gi * (1.02 * indoorMask * darkBoost) + giChroma * (0.16 + 0.34 * indoorMask);
    return litColor + (half3)((float3)albedo * giLight * 0.78 + giChroma * (0.005 + 0.014 * indoorMask));
}

half3 DungeonApplySurfaceStains(half3 albedo, float3 worldPos)
{
    [branch]
    if (_DungeonStainEnabled < 0.5) return albedo;

    float2 p = mul(_DungeonWorldToCell, float4(worldPos, 1)).xy;
    if (p.x < 0.0 || p.y < 0.0 || p.x >= _DungeonStainSize.x || p.y >= _DungeonStainSize.y) return albedo;

    float2 subPx = floor(p * 16.0);
    float2 uv = (subPx + 0.5) * 0.0625 * _DungeonStainSize.zw;
    int2 hi = (int2)_DungeonStainTexSize.xy - 1;
    int2 tc = clamp((int2)floor(uv * _DungeonStainTexSize.xy), int2(0, 0), hi);
    float4 st = LOAD_TEXTURE2D(_DungeonStainField, tc);
    if (st.r + st.g + st.b + st.a < 0.04) return albedo;

    // 2x2 Bayer pixel-art dither at 16px/cell density (crisp fine pixel-art dithering!)
    float2 bMod = subPx - 2.0 * floor(subPx * 0.5);
    float bCode = bMod.x + bMod.y * 2.0;
    float bayer = bCode < 0.5 ? 0.15 : (bCode < 1.5 ? 0.65 : (bCode < 2.5 ? 0.85 : 0.35));

    float3 col = (float3)albedo;
    float lum = dot(col, float3(0.299, 0.587, 0.114));
    float inkGuard = smoothstep(0.008, 0.032, lum);

    // G = Fire Soot / Scorch (subtle smoky charcoal keeping brick seams crisp)
    float mSoot = saturate((st.g - bayer * 0.28) * 1.35) * (0.35 + 0.65 * inkGuard) * step(0.06, st.g);
    col = lerp(col, col * 0.34 + float3(0.008, 0.007, 0.010), mSoot * 0.72);

    // B = Acid / Slime Corrosion (earthy alchemical moss-verdigris, zero neon lime)
    float mAcid = saturate((st.b - bayer * 0.26) * 1.35) * (0.45 + 0.55 * inkGuard) * step(0.06, st.b);
    float3 acidCol = lerp(float3(0.045, 0.098, 0.028), float3(0.088, 0.175, 0.045), step(0.60, st.b));
    col = lerp(col, acidCol * (0.55 + lum * 0.95), mAcid * 0.64);

    // R = Blood Splatter (coagulated dark crimson-rust, grounded dark fantasy tone)
    float mBlood = saturate((st.r - bayer * 0.24) * 1.40) * (0.45 + 0.55 * inkGuard) * step(0.06, st.r);
    float3 bloodCol = lerp(float3(0.068, 0.009, 0.012), float3(0.135, 0.015, 0.018), step(0.58, st.r));
    col = lerp(col, bloodCol * (0.62 + lum * 0.85), mBlood * 0.72);

    // A = Frost Rime (subtle pale slate-ice rim, never blinding white)
    float mFrost = saturate((st.a - bayer * 0.28) * 1.30) * (0.38 + 0.62 * inkGuard) * step(0.06, st.a);
    float3 frostCol = lerp(float3(0.13, 0.24, 0.35), float3(0.28, 0.44, 0.56), step(0.60, st.a));
    col = lerp(col, frostCol * (0.52 + lum * 0.78), mFrost * 0.58);

    return (half3)col;
}

#endif
