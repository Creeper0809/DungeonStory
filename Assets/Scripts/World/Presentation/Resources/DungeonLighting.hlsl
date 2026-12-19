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
TEXTURE2D(_DungeonDirectLight);
TEXTURE2D(_DungeonFlameField);
float4 _DungeonFlameRhythm;
float _DungeonFlameEnabled;
float4 _DungeonDayLook;
float4 _DungeonSeasonWeights; // x=spring, y=summer, z=autumn, w=winter
float4 _DungeonSeasonTint;    // rgb=sky/atmosphere tint, a=snowCoverage
TEXTURE2D(_DungeonSkyHeights);
float4 _DungeonSkyProjection, _DungeonSkyDirection;

// Pure GPU seasonal recolor for outdoor foliage & turf (Linear-space aware, 32-color palette aligned).
// Evaluates foliage detection in perceptual sRGB (~sqrt(linear)) so dark-green Linear texels (#406942 -> 0.14 linear)
// recolor cleanly while keeping bark, dark outlines, soil, stone, and metal 100% untouched.
half3 DungeonSeasonalFoliage(half3 rgb, float2 worldPos, bool isCanopy)
{
    float spring = _DungeonSeasonWeights.x;
    float summer = _DungeonSeasonWeights.y;
    float autumn = _DungeonSeasonWeights.z;
    float winter = _DungeonSeasonWeights.w;
    if (spring + summer + autumn + winter < .001) return rgb;
    // Perceptual sRGB approximation from Linear color
    half3 s = sqrt(max(rgb, 0.0h));
    float greenness = s.g - max(s.r, s.b);
    float greenMask = smoothstep(.018, .065, greenness) * smoothstep(.18, .30, s.g);
    if (greenMask < .001) return rgb;
    float lum = dot(s, half3(.299h, .587h, .114h));
    // Pixel-quantized organic clusters (crisp pixel art, zero blurry noise)
    float2 q = floor(worldPos * 12.0);
    float h1 = frac(sin(dot(q, float2(127.1, 311.7))) * 43758.5453);
    float h2 = frac(sin(dot(floor(worldPos * 3.5), float2(269.5, 183.3))) * 43758.5453);
    float bright = saturate((lum - .24) * 2.2);

    half3 sResult = s;
    if (spring > .001)
    {
        if (isCanopy)
        {
            // Full lush cherry-blossom pink canopy with gentle pastel variation (#F5C9CE / #E294A4 / #9C5065)
            half3 sakuraLight = half3(.97h, .81h, .85h);
            half3 sakuraMid   = half3(.88h, .58h, .67h);
            half3 sakuraDeep  = half3(.58h, .31h, .42h);
            half3 sakura = bright > .5 ? lerp(sakuraMid, sakuraLight, (half)((bright - .5) * 2.0))
                                       : lerp(sakuraDeep, sakuraMid, (half)(bright * 2.0));
            // Keep occasional fresh tender spring-green leaf accents mixed in
            half3 springLeaf = half3(s.r * 1.15h, min(1.0h, s.g * 1.18h), s.b * .90h);
            half3 springCanopy = lerp(springLeaf, sakura, (half)(.74 + .22 * h2));
            sResult = lerp(sResult, springCanopy, (half)spring);
        }
        else
        {
            // Fresh sunlit tender spring meadow green + tiny scattered pink/white petal flecks
            half3 springGrass = half3(s.r * 1.16h, min(1.0h, s.g * 1.18h), s.b * .88h);
            if (h1 > .92) springGrass = lerp(springGrass, half3(.95h, .78h, .82h), .65h);
            sResult = lerp(sResult, springGrass, (half)spring);
        }
    }
    if (summer > .001)
    {
        // Deep lush vibrant midsummer emerald foliage & rich green grass
        half3 lushSummer = half3(s.r * .78h, min(1.0h, s.g * 1.18h), s.b * .74h);
        sResult = lerp(sResult, lushSummer, (half)summer);
    }
    if (autumn > .001)
    {
        if (isCanopy)
        {
            // Fiery crimson maple, russet orange, and golden ochre canopy (palette32 tones!)
            half3 mapleDark  = half3(.46h, .17h, .14h); // #762B24
            half3 mapleRed   = half3(.78h, .34h, .26h); // #C75742
            half3 amberGold  = half3(.86h, .55h, .24h); // #DB8C3D
            half3 ochreLight = half3(.94h, .78h, .40h); // #F0C766
            half3 huePick = h2 < .45
                ? lerp(mapleDark, mapleRed, (half)saturate(.35 + bright * .85))
                : lerp(amberGold, ochreLight, (half)saturate(.25 + bright * .90));
            sResult = lerp(sResult, huePick, (half)autumn);
        }
        else
        {
            // Warm golden-amber autumn meadow grass + occasional fallen red/gold leaf
            half3 autumnGrass = half3(min(1.0h, s.g * 1.24h), s.g * .92h, s.b * .54h);
            if (h1 > .90) autumnGrass = lerp(autumnGrass, half3(.80h, .36h, .25h), .65h);
            sResult = lerp(sResult, autumnGrass, (half)autumn);
        }
    }
    if (winter > .001)
    {
        // Cool frosted pine-slate + crisp white/ice-blue snow dusting
        half3 frosted = half3(lum * .78h, lum * .88h, min(1.0h, lum * 1.02h));
        float snowBias = saturate(winter * .65 + _DungeonSeasonTint.a * .55);
        float frostCap = smoothstep(.28, .68, bright + h2 * .32) * snowBias;
        half3 snowTone = h1 > .40 ? half3(.93h, .97h, .99h) : half3(.74h, .83h, .91h);
        frosted = lerp(frosted, snowTone, (half)(frostCap * (isCanopy ? .82 : .72)));
        sResult = lerp(sResult, frosted, (half)winter);
    }
    half3 linearOut = sResult * sResult;
    return lerp(rgb, linearOut, (half)greenMask);
}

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

float DungeonSkySample(float2 p, float anchorOffset)
{
    float anchor = dot(p, float2(_DungeonSkyDirection.y,-_DungeonSkyDirection.x)) + anchorOffset;
    int index = (int)floor((anchor-_DungeonSkyProjection.x)*_DungeonSkyProjection.y);
    if (index < 0 || index >= (int)_DungeonSkyProjection.w) return 1;
    int width = (int)_DungeonSkyProjection.z;
    float hit = LOAD_TEXTURE2D(_DungeonSkyHeights, int2(index % width, index / width)).r;
    return step(hit, dot(p,_DungeonSkyDirection.xy) + 2/_DungeonSkyProjection.y);
}

float DungeonSkyVisibility(float2 p)
{
    // Narrow contact core and a softer outer penumbra, in world space.
    float core = DungeonSkySample(p, 0) * 4;
    [unroll] for (int i=1; i<=3; ++i)
    {
        float offset = i * (0.06 + .023*i);
        core += (DungeonSkySample(p,-offset) + DungeonSkySample(p,offset)) * (4-i);
    }
    return core / 16;
}

// xy points to the dominant direct source. Diffuse illumination alone casts no silhouette.
float DungeonLampShadow(float directStrength)
{
    return .6 * smoothstep(.01,.65,directStrength);
}

float3 DungeonCastLight(float2 foot, out float2 lampCell)
{
    lampCell = -1;
    if (_DungeonLightEnabled < .5 || any(foot < 0) || any(foot >= _DungeonLightSize.xy)) return 0;
    int2 cell = (int2)floor(foot);
    float4 room = LOAD_TEXTURE2D(_DungeonLightField,cell);
    if (room.a < .5) return 0;
    float sky = _DungeonSkyDirection.w * (1-room.g) * DungeonSkyVisibility(foot + float2(0,.15));
    float3 lamp = LOAD_TEXTURE2D(_DungeonDirectLight,cell).xyz;
    float local = DungeonLampShadow(lamp.z);
    if (local > sky)
    {
        lampCell = cell + lamp.xy;
        float2 delta = lamp.xy + float2(.5,.85) - frac(foot);
        return float3(delta * rsqrt(max(.001,dot(delta,delta))), local);
    }
    return float3(_DungeonSkyDirection.xy,sky);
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
    bool horizOpenY = ((uint)round(horizontal.b*255) & yEdge) == 0u;
    bool vertOpenX = ((uint)round(vertical.b*255) & xEdge) == 0u;
    float allowDiagonal = (horizOpenY && vertOpenX) ? allowX * allowY * diagonal.a : 0;
    float2 t = abs(delta);
    // When a wall starts on the neighbouring row/column (allowDiagonal == 0) beside an open edge,
    // taper the blocked-corner axis weight to zero at the open boundary so lighting stays continuous across it.
    float vertCornerFade = (allowX > .5 && !vertOpenX) ? saturate(1.0 - t.x * 2.0) : 1.0;
    float horizCornerFade = (allowY > .5 && !horizOpenY) ? saturate(1.0 - t.y * 2.0) : 1.0;
    float4 weights = float4((1-t.x)*(1-t.y), t.x*(1-t.y)*allowX*horizCornerFade,
        (1-t.x)*t.y*allowY*vertCornerFade, t.x*t.y*allowDiagonal);
    float weightSum = weights.x+weights.y+weights.z+weights.w;
    float level = dot(weights, float4(center.r,horizontal.r,vertical.r,diagonal.r)) / weightSum;
    // Interpolate outdoor/indoor tint through open doorways with the same wall/door gates as level,
    // avoiding a 1-pixel vertical color split on characters or walls straddling an open threshold.
    float warm = dot(weights, float4(center.g,horizontal.g,vertical.g,diagonal.g)) / weightSum;
    half3 sunshine = half3(1+_DungeonDayLook.x*.35, 1+_DungeonDayLook.x*.1, 1-_DungeonDayLook.x);
    half3 lit = lerp(sunshine, _DungeonWarmTint.rgb, warm);
    // Direction towards brighter accessible neighbours; same wall/roof gates as the base light.
    response = float4((horizontal.r-center.r)*direction.x*allowX,
        (vertical.r-center.r)*direction.y*allowY, saturate(level), warm);
    half3 shaded = color * lerp(_DungeonDarkTint.rgb, lit, saturate(level));
    // Day-only foreground contrast. Indoor surfaces retain their actual lamp response.
    float contrast = _DungeonDayLook.y * (1-warm) * saturate(level);
    half3 result = max(0, (shaded-.18)*(1+contrast)+.18);
    if (_DungeonFlameEnabled > .5)
    {
        // Reuse the light field's wall/door gates. Interpolate coefficients, never phase angles.
        float4 rhythm = LOAD_TEXTURE2D(_DungeonFlameField,cell)*weights.x
            + LOAD_TEXTURE2D(_DungeonFlameField,clamp(cell+int2(direction.x,0),int2(0,0),limit))*weights.y
            + LOAD_TEXTURE2D(_DungeonFlameField,clamp(cell+int2(0,direction.y),int2(0,0),limit))*weights.z
            + LOAD_TEXTURE2D(_DungeonFlameField,clamp(cell+direction,int2(0,0),limit))*weights.w;
        result *= 1 + dot(rhythm,_DungeonFlameRhythm)/weightSum*saturate(level);
    }
    return lerp(DungeonSkyShade(result,skyPoint), result, warm);
}
// Recess the wall art near structural edges and natural cave faces. Only the decoration
// receives this shade. Game light, traversal and discovery use the original room geometry.
half DungeonRoomAO(float2 p, out float indoorMask, out float lightLevel)
{
    indoorMask=0; lightLevel=0;
    if (_DungeonLightEnabled < .5 || any(p<0) || any(p>=_DungeonLightSize.xy)) return 1;
    int2 cell=(int2)floor(p);
    float4 center=LOAD_TEXTURE2D(_DungeonLightField,cell);
    if (center.a<.5) return 1;
    indoorMask=center.g;
    lightLevel=center.r;
    if (indoorMask<.05) return 1;
    uint edges=(uint)round(center.b*255);
    int2 limit=(int2)_DungeonLightSize.xy-1;
    float4 open=float4(
        LOAD_TEXTURE2D(_DungeonLightField,max(cell-int2(1,0),0)).a,
        LOAD_TEXTURE2D(_DungeonLightField,min(cell+int2(1,0),limit)).a,
        LOAD_TEXTURE2D(_DungeonLightField,max(cell-int2(0,1),0)).a,
        LOAD_TEXTURE2D(_DungeonLightField,min(cell+int2(0,1),limit)).a);
    float4 cover=max(1-open,float4((edges&1u)!=0u,(edges&2u)!=0u,(edges&4u)!=0u,(edges&8u)!=0u));
    float density=max(1,_DungeonEarthContact.z);
    float2 f=(floor(frac(p)*density)+.5)/density;
    float4 dist=float4(f.x,1-f.x,f.y,1-f.y);
    float4 depth=cover*(1-smoothstep(.015,float4(.36,.36,.28,.52),dist));
    float seam=dot(cover,1-smoothstep(0,.068,dist));
    float corners=max(depth.x,depth.y)*max(depth.z,depth.w);
    float shade=dot(depth,float4(.17,.17,.12,.26))+.10*corners+.09*seam;
    return 1-min(.55,shade)*indoorMask*(1-.35*lightLevel);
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
half3 DungeonEarthAtDepth(half3 color, float belowSurface)
{
    float depth = smoothstep(0, max(.5,_DungeonEarthShadeDepth), max(0,belowSurface));
    half3 result = color * lerp(_DungeonOutsideTint.rgb, _DungeonDarkTint.rgb, depth);
    // One world-space band under the turf's front lip, never a border repeated per tile.
    // Keep the walkable top face untouched and sample the falloff at authored pixel density.
    float belowLip = belowSurface-_DungeonEarthContact.y;
    float pixelDepth = floor(belowLip*max(1,_DungeonEarthContact.z))/max(1,_DungeonEarthContact.z);
    float contact = smoothstep(0,.10,pixelDepth)*(1-smoothstep(.16,.85,pixelDepth));
    result *= 1-_DungeonEarthContact.x*contact;
    return result;
}
half3 DungeonEarthLightAtSurface(half3 color, float3 worldPosition, float surface)
{
    if (_DungeonLightEnabled < .5) return color;
    float2 p = mul(_DungeonWorldToCell, float4(worldPosition,1)).xy;
    half3 result = DungeonEarthAtDepth(color,surface-p.y);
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
