#ifndef DUNGEON_LIGHTING_INCLUDED
#define DUNGEON_LIGHTING_INCLUDED
TEXTURE2D(_DungeonLightField); SAMPLER(sampler_DungeonLightField);
TEXTURE2D(_DungeonTerrainSurface); SAMPLER(sampler_DungeonTerrainSurface);
float _DungeonEarthShadeDepth;
float4 _DungeonEarthContact;
TEXTURE2D(_DungeonSurfaceDetails);
float _DungeonSurfaceDetailsEnabled;

float4x4 _DungeonWorldToCell;
float4 _DungeonLightSize;
float4 _DungeonDarkTint, _DungeonWarmTint, _DungeonOutsideTint;
float _DungeonLightEnabled;
TEXTURE2D(_DungeonFlameField);
float4 _DungeonFlameRhythm;
float _DungeonFlameEnabled;
float4 _DungeonDayLook;
TEXTURE2D(_DungeonSkyHeights);
float4 _DungeonSkyProjection, _DungeonSkyDirection;

half3 DungeonWetSurface(half3 color,float3 world)
{
    if(_DungeonSurfaceDetailsEnabled<.5) return color;
    float2 p=mul(_DungeonWorldToCell,float4(world,1)).xy;
    int2 cell=(int2)floor(p);
    if(any(cell<0)||any(cell>=(int2)_DungeonLightSize.xy)) return color;
    float wet=LOAD_TEXTURE2D(_DungeonSurfaceDetails,cell).r;
    // Ground is drawn below its logical contact row. Propagate only over the shallow top face.
    int2 above=min(cell+int2(0,1),(int2)_DungeonLightSize.xy-1);
    wet=max(wet,LOAD_TEXTURE2D(_DungeonSurfaceDetails,above).r*smoothstep(.45,.85,frac(p.y)));
    return color*(1-.23*wet);
}

float DungeonSkyVisibility(float2 p)
{
    float anchor = dot(p, float2(_DungeonSkyDirection.y,-_DungeonSkyDirection.x));
    int index = (int)floor((anchor-_DungeonSkyProjection.x)*_DungeonSkyProjection.y);
    if (index < 0 || index >= (int)_DungeonSkyProjection.w) return 1;
    int width = (int)_DungeonSkyProjection.z;
    float hit = LOAD_TEXTURE2D(_DungeonSkyHeights, int2(index % width, index / width)).r;
    return step(hit, dot(p,_DungeonSkyDirection.xy) + 2/_DungeonSkyProjection.y);
}

half3 DungeonSkyShade(half3 color, float2 p)
{
    return color * (1 - _DungeonSkyDirection.w * (1-DungeonSkyVisibility(p)));
}

half3 DungeonLightAtCell(half3 color, float2 p, out float4 response)
{
    response = 0;
    if (_DungeonLightEnabled < .5) return color;
    if (any(p < 0) || any(p >= _DungeonLightSize.xy)) return DungeonSkyShade(color * _DungeonOutsideTint.rgb, p);
    float2 skyPoint = p;
    int2 cell = (int2)floor(p);
    float4 center = LOAD_TEXTURE2D(_DungeonLightField, cell);
    // Solid top faces and floor thickness receive light from the air immediately above them.
    if (center.a < .5)
    {
        if (cell.y + 1 >= (int)_DungeonLightSize.y) return color * _DungeonDarkTint.rgb;
        float4 above = LOAD_TEXTURE2D(_DungeonLightField, cell + int2(0,1));
        if (above.a < .5) return color * _DungeonDarkTint.rgb;
        center = above; cell.y += 1; p.y += 1;
    }
    uint edges = (uint)round(center.b * 255);
    float2 delta = p - cell - .5;
    int2 direction = int2(delta.x < 0 ? -1 : 1, delta.y < 0 ? -1 : 1);
    uint xEdge = direction.x < 0 ? 1u : 2u, yEdge = direction.y < 0 ? 4u : 8u;
    int2 limit = (int2)_DungeonLightSize.xy - 1;
    float4 horizontal = LOAD_TEXTURE2D(_DungeonLightField, clamp(cell + int2(direction.x,0), int2(0,0), limit));
    float4 vertical = LOAD_TEXTURE2D(_DungeonLightField, clamp(cell + int2(0,direction.y), int2(0,0), limit));
    float4 diagonal = LOAD_TEXTURE2D(_DungeonLightField, clamp(cell + direction, int2(0,0), limit));
    float allowX = (edges & xEdge) == 0u ? horizontal.a : 0;
    float allowY = (edges & yEdge) == 0u ? vertical.a : 0;
    // A diagonal sample must have both open routes around the corner. No light through an enclosed corner.
    float allowDiagonal = (((uint)round(horizontal.b*255) & yEdge) == 0u &&
        ((uint)round(vertical.b*255) & xEdge) == 0u) ? allowX * allowY * diagonal.a : 0;
    float2 t = abs(delta);
    float4 weights = float4((1-t.x)*(1-t.y), t.x*(1-t.y)*allowX,
        (1-t.x)*t.y*allowY, t.x*t.y*allowDiagonal);
    float level = dot(weights, float4(center.r,horizontal.r,vertical.r,diagonal.r)) /
        (weights.x+weights.y+weights.z+weights.w);
    half3 sunshine = half3(1+_DungeonDayLook.x*.35, 1+_DungeonDayLook.x*.1, 1-_DungeonDayLook.x);
    half3 lit = lerp(sunshine, _DungeonWarmTint.rgb, center.g);
    // Direction towards brighter accessible neighbours; same wall/roof gates as the base light.
    response = float4((horizontal.r-center.r)*direction.x*allowX,
        (vertical.r-center.r)*direction.y*allowY, saturate(level), center.g);
    half3 shaded = color * lerp(_DungeonDarkTint.rgb, lit, saturate(level));
    // Day-only foreground contrast. Indoor surfaces retain their actual lamp response.
    float contrast = _DungeonDayLook.y * (1-center.g) * saturate(level);
    half3 result = max(0, (shaded-.18)*(1+contrast)+.18);
    if (_DungeonFlameEnabled > .5)
    {
        // Reuse the light field's wall/door gates. Interpolate coefficients, never phase angles.
        float4 rhythm = LOAD_TEXTURE2D(_DungeonFlameField,cell)*weights.x
            + LOAD_TEXTURE2D(_DungeonFlameField,clamp(cell+int2(direction.x,0),int2(0,0),limit))*weights.y
            + LOAD_TEXTURE2D(_DungeonFlameField,clamp(cell+int2(0,direction.y),int2(0,0),limit))*weights.z
            + LOAD_TEXTURE2D(_DungeonFlameField,clamp(cell+direction,int2(0,0),limit))*weights.w;
        result *= 1 + dot(rhythm,_DungeonFlameRhythm)/(weights.x+weights.y+weights.z+weights.w)*saturate(level);
    }
    return lerp(DungeonSkyShade(result,skyPoint), result, center.g);
}
half3 DungeonLight(half3 color, float3 worldPosition, out float4 response)
{
    return DungeonLightAtCell(color, mul(_DungeonWorldToCell, float4(worldPosition, 1)).xy, response);
}
half3 DungeonBoundaryLightAtCell(half3 color, float2 p, bool horizontal)
{
    if (_DungeonLightEnabled < .5) return color;
    float2 q = horizontal ? p.yx : p;
    float2 size = horizontal ? _DungeonLightSize.yx : _DungeonLightSize.xy;
    int boundary = (int)round(q.x);
    // A wall's drawn front face straddles two rooms. Its material receives the brighter
    // adjacent side uniformly across its width; wallpaper and room fields remain separate.
    if (boundary <= 0 || boundary >= (int)size.x) return color * _DungeonOutsideTint.rgb;
    int y = clamp((int)floor(q.y), 0, (int)size.y-1);
    int2 a = int2(boundary-1,y), b = int2(boundary,y);
    float4 left = LOAD_TEXTURE2D(_DungeonLightField, horizontal ? a.yx : a);
    float4 right = LOAD_TEXTURE2D(_DungeonLightField, horizontal ? b.yx : b);
    // Bottom trim uses the same supporting air as other solid top faces.
    if (!horizontal && left.a < .5 && right.a < .5 && y+1 < (int)size.y)
    {
        left = LOAD_TEXTURE2D(_DungeonLightField, int2(boundary-1,y+1));
        right = LOAD_TEXTURE2D(_DungeonLightField, int2(boundary,y+1));
    }
    q.x = boundary + (right.a*right.r > left.a*left.r ? .02 : -.02);
    float4 response;
    return DungeonLightAtCell(color, horizontal ? q.yx : q, response);
}
half3 DungeonBoundaryLight(half3 color, float3 worldPosition, bool horizontal)
{
    return DungeonBoundaryLightAtCell(color, mul(_DungeonWorldToCell, float4(worldPosition, 1)).xy, horizontal);
}
half3 DungeonWallLight(half3 color, float3 worldPosition)
{
    return DungeonBoundaryLight(color, worldPosition, false);
}
half3 DungeonEarthLightAtSurface(half3 color, float3 worldPosition, float surface)
{
    if (_DungeonLightEnabled < .5) return color;
    float2 p = mul(_DungeonWorldToCell, float4(worldPosition,1)).xy;
    float depth = smoothstep(0, max(.5,_DungeonEarthShadeDepth), max(0,surface-p.y));
    half3 result = color * lerp(_DungeonOutsideTint.rgb, _DungeonDarkTint.rgb, depth);
    // One world-space band under the turf's front lip, never a border repeated per tile.
    // Keep the walkable top face untouched and sample the falloff at authored pixel density.
    float belowLip = surface-p.y-_DungeonEarthContact.y;
    float pixelDepth = floor(belowLip*max(1,_DungeonEarthContact.z))/max(1,_DungeonEarthContact.z);
    float contact = smoothstep(0,.10,pixelDepth)*(1-smoothstep(.16,.85,pixelDepth));
    result *= 1-_DungeonEarthContact.x*contact;
    // The grass/soil top shares the shadow of the air above it. Fade it out below the exposed lip.
    float skin = 1-smoothstep(.1,.55,max(0,surface-p.y));
    return lerp(result,DungeonSkyShade(result,float2(p.x,surface+.025)),skin);
}
half3 DungeonEarthLight(half3 color, float3 worldPosition)
{
    if (_DungeonLightEnabled < .5) return color;
    float2 p = mul(_DungeonWorldToCell, float4(worldPosition,1)).xy;
    float surface = SAMPLE_TEXTURE2D_LOD(_DungeonTerrainSurface, sampler_DungeonTerrainSurface,
        float2(p.x*_DungeonLightSize.z,.5),0).r;
    return DungeonEarthLightAtSurface(color,worldPosition,surface);
}
half3 DungeonLight(half3 color, float3 worldPosition)
{
    float4 response;
    return DungeonLight(color, worldPosition, response);
}
#endif
